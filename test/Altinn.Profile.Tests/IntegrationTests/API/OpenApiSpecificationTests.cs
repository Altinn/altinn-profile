#nullable enable

using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

using Xunit;

namespace Altinn.Profile.Tests.IntegrationTests.API;

public class OpenApiSpecificationTests(ProfileWebApplicationFactory<Program> factory) 
    : IClassFixture<ProfileWebApplicationFactory<Program>>
{
    private readonly ProfileWebApplicationFactory<Program> _factory = factory;

    [Fact]
    public async Task GetOpenApiSpecification_ReturnsOk()
    {
        // Arrange
        HttpClient client = _factory.CreateClient();

        HttpRequestMessage httpRequestMessage = new(HttpMethod.Get, "/swagger");

        // Act
        HttpResponseMessage response = await client.SendAsync(httpRequestMessage, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("ProfileSettingsPatchRequest", "preselectedPartyUuid", "string", "uuid")]
    [InlineData("NotificationSettingsPatchRequest", "emailAddress", "string", null)]
    [InlineData("NotificationSettingsPatchRequest", "phoneNumber", "string", null)]
    [InlineData("NotificationSettingsPatchRequest", "resourceIncludeList", "array", null)]
    public async Task GetOpenApiSpecification_OptionalProperty_IsDescribedAsNullableValue(
        string schema, string property, string type, string? format)
    {
        // Arrange
        HttpClient client = _factory.CreateClient();

        // Act
        string json = await client.GetStringAsync("/swagger/v1/swagger.json", TestContext.Current.CancellationToken);

        // Assert
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        JsonElement actual = schemas.GetProperty(schema).GetProperty("properties").GetProperty(property);

        Assert.True(actual.TryGetProperty("type", out JsonElement actualType), $"Expected an inline schema, got {actual}");
        Assert.Equal(type, actualType.GetString());
        Assert.Equal(format, actual.TryGetProperty("format", out JsonElement actualFormat) ? actualFormat.GetString() : null);
        Assert.True(actual.TryGetProperty("nullable", out JsonElement nullable) && nullable.GetBoolean(), $"Expected null to be allowed, got {actual}");
        Assert.DoesNotContain(schemas.EnumerateObject(), s => s.Name.EndsWith("Optional"));
    }
}
