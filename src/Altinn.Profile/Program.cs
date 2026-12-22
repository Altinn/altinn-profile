using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

using Altinn.Common.AccessToken;
using Altinn.Common.AccessToken.Configuration;
using Altinn.Common.AccessToken.Services;
using Altinn.Common.PEP.Authorization;
using Altinn.Common.PEP.Clients;
using Altinn.Common.PEP.Configuration;
using Altinn.Common.PEP.Implementation;
using Altinn.Common.PEP.Interfaces;
using Altinn.Profile.Authorization;
using Altinn.Profile.Configuration;
using Altinn.Profile.Core;
using Altinn.Profile.Core.Extensions;
using Altinn.Profile.Core.Telemetry;
using Altinn.Profile.Core.Utils;
using Altinn.Profile.Extensions;
using Altinn.Profile.Health;
using Altinn.Profile.Integrations;
using Altinn.Profile.Integrations.Extensions;
using Altinn.Profile.Middleware;
using Altinn.Profile.Swagger;

using AltinnCore.Authentication.JwtCookie;

using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

using Swashbuckle.AspNetCore.SwaggerGen;

ILogger logger;

var builder = WebApplication.CreateBuilder(args);

ConfigureWebHostCreationLogging();

SetConfigurationProviders(builder.Configuration);

ConfigureApplicationLogging(builder.Logging);

ConfigureServices(builder.Services, builder.Configuration);

WebApplication app = builder.Build();

if (args.Contains("--run-db-migrations"))
{
    // Migration mode: runs with admin database access
    // For Kubernetes pre-upgrade hooks
    await Migrate();
    return;
}

if (app.Configuration.GetValue<bool>("PostgreSqlSettings:MigrateOnStartup"))
{
    await Migrate();
}

Configure();

await app.RunAsync();

void ConfigureWebHostCreationLogging()
{
    var logFactory = LoggerFactory.Create(builder =>
    {
        builder
            .AddFilter("Altinn.Profile.Program", LogLevel.Debug)
            .AddConsole();
    });

    logger = logFactory.CreateLogger<Program>();
}

void SetConfigurationProviders(ConfigurationManager config)
{
    string basePath = Directory.GetParent(Directory.GetCurrentDirectory()).FullName;
    config.SetBasePath(basePath);
    config.AddJsonFile(basePath + "altinn-appsettings/altinn-dbsettings-secret.json", optional: true, reloadOnChange: true);

    var keyVaultUri = config.GetValue<string>("kvSetting:SecretUri");

    // The mounted settings file above is the legacy way to provide the vault address. When it is not
    // there, use the PLATFORM_KEYVAULT_URI environment variable.
    if (string.IsNullOrEmpty(keyVaultUri))
    {
        keyVaultUri = config.GetValue<string>("PLATFORM_KEYVAULT_URI");

        // KeyVaultSettings is bound from kvSetting, and the platform access token validation reads the
        // public certificates from that vault, so the address has to be set there as well.
        if (!string.IsNullOrEmpty(keyVaultUri))
        {
            config["kvSetting:SecretUri"] = keyVaultUri;
        }
    }

    if (!string.IsNullOrEmpty(keyVaultUri))
    {
        config.AddAzureKeyVault(new Uri(keyVaultUri), new DefaultAzureCredential());
    }
}

void ConfigureApplicationLogging(ILoggingBuilder logging)
{
    logging.AddOpenTelemetry(builder =>
    {
        builder.IncludeFormattedMessage = true;
        builder.IncludeScopes = true;
    });
}

void ConfigureServices(IServiceCollection services, IConfiguration config)
{
    logger.LogInformation("Program // ConfigureServices");

    services.AddOpenTelemetry()
        .ConfigureResource(r =>
            r.AddService(serviceName: Telemetry.AppName, serviceInstanceId: Environment.MachineName))
        .WithMetrics(metrics =>
        {
            metrics.AddAspNetCoreInstrumentation();
            metrics.AddMeter(
                "Microsoft.AspNetCore.Hosting",
                "Microsoft.AspNetCore.Server.Kestrel",
                "System.Net.Http",
                Telemetry.AppName);
        })
        .WithTracing(tracing =>
        {
            tracing.AddSource(Telemetry.AppName);
            tracing.AddAspNetCoreInstrumentation();
            tracing.AddHttpClientInstrumentation();
            tracing.AddEntityFrameworkCoreInstrumentation();

            tracing.AddProcessor(new RequestFilterProcessor(new HttpContextAccessor()));

            if (builder.Environment.IsDevelopment())
            {
                tracing.SetSampler(new AlwaysOnSampler());
            }
        });

    AddAzureMonitorTelemetryExporters(services, config);

    services.AddSingleton<Telemetry>();

    services
        .AddControllers()
        .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.Converters.Add(new OptionalJsonConverterFactory());
    });

    services.AddMemoryCache();
    services.AddHealthChecks().AddCheck<HealthCheck>("profile_health_check");

    services.Configure<GeneralSettings>(config.GetSection("GeneralSettings"));
    services.Configure<KeyVaultSettings>(config.GetSection("kvSetting"));
    services.Configure<AccessTokenSettings>(config.GetSection("AccessTokenSettings"));
    services.Configure<PlatformSettings>(config.GetSection("PlatformSettings"));
    services.Configure<AddressMaintenanceSettings>(config.GetSection("AddressMaintenanceSettings"));
    services.Configure<PortalAccessSettings>(config.GetSection("PortalAccessSettings"));

    services.AddSingleton(config);

    services.AddSingleton<IAuthorizationHandler, AccessTokenHandler>();
    services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
    services.AddSingleton<IPublicSigningKeyProvider, PublicSigningKeyProvider>();

    services.AddHttpClient<AuthorizationApiClient>();
    services.AddSingleton<IPDP, PDPAppSI>();

    services.AddAuthentication(JwtCookieDefaults.AuthenticationScheme)
        .AddJwtCookie(JwtCookieDefaults.AuthenticationScheme, options =>
        {
            GeneralSettings generalSettings = config.GetSection("GeneralSettings").Get<GeneralSettings>();
            options.JwtCookieName = generalSettings.JwtCookieName;
            options.MetadataAddress = generalSettings.OpenIdWellKnownEndpoint;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                ValidateIssuer = false,
                ValidateAudience = false,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };

            if (builder.Environment.IsDevelopment())
            {
                options.RequireHttpsMetadata = false;
            }
        });

    services.AddAuthorizationBuilder()
        .AddPolicy(AuthConstants.PlatformAccess, policy => policy.Requirements.Add(new AccessTokenRequirement()))
        .AddPolicy(AuthConstants.SupportDashboardAccess, policy => policy.Requirements.Add(new ScopeAccessRequirement("altinn:profile.support.admin")))
        .AddPolicy(AuthConstants.CorrespondenceAccess, policy => policy.Requirements.Add(new ScopeAccessRequirement("altinn:profile/correspondence.notificationsettings.read")))
        .AddPolicy(AuthConstants.OrgNotificationAddress_Read, policy => policy.Requirements.Add(new ResourceAccessRequirement("read", "altinn-profil-api-varslingsdaresser-for-virksomheter")))
        .AddPolicy(AuthConstants.OrgNotificationAddress_Write, policy => policy.Requirements.Add(new ResourceAccessRequirement("write", "altinn-profil-api-varslingsdaresser-for-virksomheter")))
        .AddPolicy(AuthConstants.UserPartyAccess, policy => policy.Requirements.Add(new PartyAccessRequirement()))
        .AddPolicy(AuthConstants.PortalEndUserAccess, policy => policy.Requirements.Add(new FeatureToggledScopeAccessRequirement("altinn:portal/enduser")))
        .AddPolicy(AuthConstants.ScopeEnduserOrNotificationSettingsRead, policy => policy.Requirements.Add(new ScopeAccessRequirement(["altinn:portal/enduser", "altinn:profile/enduser:notificationsettings.read"])))
        .AddPolicy(AuthConstants.DenyIdportenEpostAuthentication, policy => policy.Requirements.Add(new DenyAuthenticationMethodRequirement("IdportenEpost")));

    services.AddScoped<IAuthorizationHandler, OrgResourceAccessHandler>();
    services.AddScoped<IAuthorizationHandler, PartyAccessHandler>();
    services.AddScoped<IAuthorizationHandler, ScopeAccessHandler>();
    services.AddScoped<IAuthorizationHandler, FeatureToggledScopeAccessHandler>();
    services.AddScoped<IAuthorizationHandler, DenyAuthenticationMethodHandler>();

    services.AddCoreServices(config);
    services.AddRegisterService(config);
    services.AddMaskinportenClient(config);
    services.AddProblemDetails();

    services.AddTransient<ISerializerDataContractResolver>(provider => new OptionalDataContractResolver(
        new JsonSerializerDataContractResolver(provider.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions)));
    services.AddSwaggerGen(swaggerGenOptions => AddSwaggerGen(swaggerGenOptions));

    services.SetupLeasing();
    services.AddSyncJobs(config);
}

static void AddAzureMonitorTelemetryExporters(IServiceCollection services, IConfiguration config)
{
    if (!string.IsNullOrEmpty(config["OTEL_EXPORTER_OTLP_ENDPOINT"]))
    {
        services.AddOpenTelemetry().UseOtlpExporter();
    }

    var applicationInsightsConnectionString = config.GetValue<string>("ApplicationInsights:ConnectionString");

    if (string.IsNullOrWhiteSpace(applicationInsightsConnectionString))
    {
        return;
    }

    services.Configure<OpenTelemetryLoggerOptions>(logging => logging.AddAzureMonitorLogExporter(o =>
    {
        o.ConnectionString = applicationInsightsConnectionString;
        o.SamplingRatio = 1.0f;
        o.TracesPerSecond = null;
    }));
    services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddAzureMonitorMetricExporter(o =>
    {
        o.ConnectionString = applicationInsightsConnectionString;
        o.SamplingRatio = 1.0f;
        o.TracesPerSecond = null;
    }));
    services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddAzureMonitorTraceExporter(o =>
    {
        o.ConnectionString = applicationInsightsConnectionString;
        o.SamplingRatio = 1.0f;
        o.TracesPerSecond = null;
    }));
}

void AddSwaggerGen(SwaggerGenOptions swaggerGenOptions)
{
    swaggerGenOptions.SwaggerDoc("v1", new OpenApiInfo { Title = "Altinn Profile", Version = "v1" });

    try
    {
        string xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
        string xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        swaggerGenOptions.IncludeXmlComments(xmlPath);
    }
    catch (Exception e)
    {
        logger.LogWarning(e, "Program // Exception when attempting to include the XML comments file.");
    }
}

void Configure()
{
    logger.LogInformation("Program // Configure {AppName}", app.Environment.ApplicationName);

    if (app.Environment.IsDevelopment())
    {
        logger.LogInformation("IsDevelopment");

        // Enable higher level of detail in exceptions related to JWT validation
        IdentityModelEventSource.ShowPII = true;

        app.UseSwagger();
        app.UseSwaggerUI();
    }
    else if (app.Environment.IsStaging())
    {
        logger.LogInformation("IsStaging");

        // Enable higher level of detail in exceptions related to JWT validation
        IdentityModelEventSource.ShowPII = true;
    }

    app.UseExceptionHandler("/profile/api/v1/error");

    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();
    app.MapHealthChecks("/health");
}

async Task Migrate()
{
    try
    {
        await app.RunDatabaseMigrationsAsync(builder.Configuration);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Database migration failed");
        Environment.Exit(1);
    }
}

/// <summary>
/// Startup class.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class Program
{
    private Program()
    {
    }
}
