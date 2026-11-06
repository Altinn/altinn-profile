using Npgsql;

namespace ResourceCleaner.Clients;

internal class ProfileClient
{
    internal record UserPartyContactInfoResource(
        long UserPartyContactInfoResourceId,
        long UserPartyContactInfoId,
        string ResourceId
    );

    private const string _getDistinctUserPartyContactInfoResourceIds = """
        SELECT DISTINCT resource_id
        FROM professional_notification_settings.user_party_contact_info_resources
        ORDER BY resource_id
    """;

    private readonly NpgsqlDataSource _dataSource;
    private readonly int _commandTimeoutSeconds;

    internal ProfileClient(string connectionString, int commandTimeoutSeconds)
    {
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
        dataSourceBuilder.EnableDynamicJson();
        _dataSource = dataSourceBuilder.Build();
        _commandTimeoutSeconds = commandTimeoutSeconds;
    }

    internal async Task<List<string>> GetDistinctUserPartyResourceIdsAsync()
    {
        await using NpgsqlCommand pgcom = _dataSource.CreateCommand(_getDistinctUserPartyContactInfoResourceIds);
        pgcom.CommandTimeout = _commandTimeoutSeconds;
        List<string> distinctResourceIds = [];
        await using NpgsqlDataReader reader = await pgcom.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            distinctResourceIds.Add(reader.GetString(0));
        }

        return distinctResourceIds;

        // Read all rows from DB
        // Init different lists:
        //   resourcesMatchingIdentifier
        //   otherResourcesNotMatchingIdentifier

    }
}
