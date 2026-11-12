using Npgsql;

using ResourceCleaner.Models;

namespace ResourceCleaner.Clients;

internal partial class ProfileClient
{

    private const string _getDistinctUserPartyContactInfoResourceIds = """
        SELECT DISTINCT resource_id
        FROM professional_notification_settings.user_party_contact_info_resources
        ORDER BY resource_id
    """;
    private const string _getUserPartyContactInfoResourceWithResourceIdInArray = """
        SELECT user_party_contact_info_resource_id, user_party_contact_info_id, resource_id
        FROM professional_notification_settings.user_party_contact_info_resources
        WHERE resource_id = ANY($1)
        ORDER BY user_party_contact_info_resource_id ASC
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

    internal async Task<List<UserPartyContactInfoResource>> GetAffectedRows(List<string> oldCodes)
    {
        await using NpgsqlCommand pgcom = _dataSource.CreateCommand(_getUserPartyContactInfoResourceWithResourceIdInArray);
        pgcom.CommandTimeout = _commandTimeoutSeconds;
        pgcom.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Varchar, oldCodes.ToArray());
        List<UserPartyContactInfoResource> resources = [];
        await using NpgsqlDataReader reader = await pgcom.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var resource = new UserPartyContactInfoResource(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
            resources.Add(resource);
        }

        return resources;
    }
}
