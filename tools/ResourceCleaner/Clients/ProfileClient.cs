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

    private const string _deleteDuplicateCandidates = """
        WITH mapping(old_id, new_id) AS (SELECT * FROM unnest($1::text[], $2::text[]))
        DELETE FROM professional_notification_settings.user_party_contact_info_resources r
        USING mapping m
        WHERE r.resource_id = m.old_id
        AND (
            -- this contact info already has the target identifier
            EXISTS (SELECT 1 FROM professional_notification_settings.user_party_contact_info_resources x
                    WHERE x.user_party_contact_info_id = r.user_party_contact_info_id
                    AND x.resource_id = m.new_id)
            -- or there's an earlier row with the same old code for this contact info
            OR EXISTS (SELECT 1 FROM professional_notification_settings.user_party_contact_info_resources x
                    WHERE x.user_party_contact_info_id = r.user_party_contact_info_id
                        AND x.resource_id = m.old_id
                        AND x.user_party_contact_info_resource_id < r.user_party_contact_info_resource_id)
        );
    """;

    private const string _selectDuplicateCandidates = """
        WITH mapping(old_id, new_id) AS (SELECT * FROM unnest($1::text[], $2::text[]))
        SELECT * FROM professional_notification_settings.user_party_contact_info_resources r
        JOIN mapping m on r.resource_id = m.old_id 
        WHERE (
            -- this contact info already has the target identifier
            EXISTS (SELECT 1 FROM professional_notification_settings.user_party_contact_info_resources x
                    WHERE x.user_party_contact_info_id = r.user_party_contact_info_id
                    AND x.resource_id = m.new_id)
            -- or there's an earlier row with the same old code for this contact info
            OR EXISTS (SELECT 1 FROM professional_notification_settings.user_party_contact_info_resources x
                    WHERE x.user_party_contact_info_id = r.user_party_contact_info_id
                        AND x.resource_id = m.old_id
                        AND x.user_party_contact_info_resource_id < r.user_party_contact_info_resource_id)
        );
    """;

    private const string _deleteRowsWithGivenResourceIdsWhereOtherResourceIdsExist = """
        DELETE FROM professional_notification_settings.user_party_contact_info_resources r
        WHERE r.resource_id = ANY($1::text[])
        AND (
            EXISTS (SELECT 1
                    FROM professional_notification_settings.user_party_contact_info_resources R1
                    WHERE R1.user_party_contact_info_id = r.user_party_contact_info_id
                    and R1.resource_id <> ALL($1::text[]))
        );
    """;

    private const string _selectRowsWithGivenResourceIdsWhereOtherResourceIdsExist = """
        SELECT * FROM professional_notification_settings.user_party_contact_info_resources r
        WHERE r.resource_id = ANY($1::text[])
        AND (
            EXISTS (SELECT 1
                    FROM professional_notification_settings.user_party_contact_info_resources R1
                    WHERE R1.user_party_contact_info_id = r.user_party_contact_info_id
                    and R1.resource_id <> ALL($1::text[]))
        );
    """;


    private const string _updateResourceIds = """
        UPDATE professional_notification_settings.user_party_contact_info_resources r
        SET resource_id = m.new_id
        FROM unnest($1::text[], $2::text[]) AS m(old_id, new_id)
        WHERE r.resource_id = m.old_id;
    """;

    private const string _insertResourceIds = """
        INSERT INTO professional_notification_settings.user_party_contact_info_resources (user_party_contact_info_id, resource_id)
        SELECT DISTINCT r.user_party_contact_info_id, m.new_id
        FROM professional_notification_settings.user_party_contact_info_resources r
        JOIN unnest($1::text[], $2::text[]) AS m(old_id, new_id) ON r.resource_id = m.old_id
        WHERE NOT EXISTS (
            SELECT 1 FROM professional_notification_settings.user_party_contact_info_resources x
            WHERE x.user_party_contact_info_id = r.user_party_contact_info_id
            AND x.resource_id = m.new_id)
        RETURNING user_party_contact_info_resource_id, user_party_contact_info_id, resource_id;
    """;

    private const string _deleteRowsWithGivenResourceIds = """
        DELETE FROM professional_notification_settings.user_party_contact_info_resources
        WHERE resource_id = ANY($1::text[]);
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
    }

    internal async Task<List<UserPartyContactInfoResource>> GetAffectedRows(List<string> oldCodes)
    {
        await using NpgsqlCommand pgcom = _dataSource.CreateCommand(_getUserPartyContactInfoResourceWithResourceIdInArray);
        pgcom.CommandTimeout = _commandTimeoutSeconds;
        pgcom.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, oldCodes.ToArray());
        List<UserPartyContactInfoResource> resources = [];
        await using NpgsqlDataReader reader = await pgcom.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var resource = new UserPartyContactInfoResource(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
            resources.Add(resource);
        }

        return resources;
    }

    internal async Task<MappingResult> ApplyMappingsAsync(List<string> oldCodes, List<string> newCodes, bool dryRun)
    {
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync();
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync();

        List<UserPartyContactInfoResource> deletedDuplicates = await ExecuteSelectResourceCommandAsync(_selectDuplicateCandidates, conn, tx, oldCodes, newCodes);
        int duplicatesDeleted = await ExecuteNonQueryCommandAsync(_deleteDuplicateCandidates, conn, tx, oldCodes, newCodes);
        int rowsUpdated = await ExecuteNonQueryCommandAsync(_updateResourceIds, conn, tx, oldCodes, newCodes);

        if (dryRun)
        {
            await tx.RollbackAsync();
        }
        else
        {
            await tx.CommitAsync();
        }

        return new MappingResult(duplicatesDeleted, deletedDuplicates, rowsUpdated);
    }

    internal async Task<ExtendedMappingResult> ApplyExtendedMappingsAsync(List<string> oldCodes, List<string> newCodes, bool isDryRun)
    {
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync();
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync();

        List<UserPartyContactInfoResource> rowsInserted = await ExecuteMappingReaderAsync(_insertResourceIds, conn, tx, oldCodes, newCodes);
        int oldRowsDeleted = await ExecuteNonQueryCommandAsync(_deleteRowsWithGivenResourceIds, conn, tx, oldCodes);

        if (isDryRun)
        {
            await tx.RollbackAsync();
        }
        else
        {
            await tx.CommitAsync();
        }

        return new ExtendedMappingResult(oldRowsDeleted, rowsInserted);
    }

    internal async Task<DeleteOldCodesResult> ApplyDeleteOfUnmappableCodesAsync(List<string> oldCodes, bool isDryRun)
    {
        await using NpgsqlConnection conn = await _dataSource.OpenConnectionAsync();
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync();
        await using NpgsqlCommand cmd = new(_selectRowsWithGivenResourceIdsWhereOtherResourceIdsExist, conn, tx);
        cmd.CommandTimeout = _commandTimeoutSeconds;
        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, oldCodes.ToArray());

        List<UserPartyContactInfoResource> selectedRowsForDelete = [];

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var resource = new UserPartyContactInfoResource(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
            selectedRowsForDelete.Add(resource);
        }
        int deletedRowsCount = await ExecuteNonQueryCommandAsync(_deleteRowsWithGivenResourceIdsWhereOtherResourceIdsExist, conn, tx, oldCodes);

        if (isDryRun || deletedRowsCount != selectedRowsForDelete.Count)
        {
            await tx.RollbackAsync();
        }
        else
        {
            await tx.CommitAsync();
        }

        return new DeleteOldCodesResult(deletedRowsCount, selectedRowsForDelete);

    }

    private async Task<List<UserPartyContactInfoResource>> ExecuteSelectResourceCommandAsync(string sql, NpgsqlConnection conn, NpgsqlTransaction tx, List<string> oldCodes, List<string>? newCodes = null)
    {
        await using NpgsqlCommand cmd = new(sql, conn, tx);
        cmd.CommandTimeout = _commandTimeoutSeconds;
        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, oldCodes.ToArray());

        if (newCodes is not null)
        {
            cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, newCodes.ToArray());
        }

        List<UserPartyContactInfoResource> resources = [];
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var resource = new UserPartyContactInfoResource(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
            resources.Add(resource);
        }

        return resources;

    }

    private async Task<int> ExecuteNonQueryCommandAsync(string sql, NpgsqlConnection conn, NpgsqlTransaction tx, List<string> oldCodes, List<string>? newCodes = null)
    {
        await using NpgsqlCommand cmd = new(sql, conn, tx);
        cmd.CommandTimeout = _commandTimeoutSeconds;
        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, oldCodes.ToArray());

        if (newCodes is not null)
        {
            cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, newCodes.ToArray());
        }
        return await cmd.ExecuteNonQueryAsync();
    }

    private async Task<List<UserPartyContactInfoResource>> ExecuteMappingReaderAsync(string sql, NpgsqlConnection conn, NpgsqlTransaction tx, List<string> oldCodes, List<string> newCodes)
    {
        await using NpgsqlCommand cmd = new(sql, conn, tx);
        cmd.CommandTimeout = _commandTimeoutSeconds;
        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, oldCodes.ToArray());

        cmd.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text, newCodes.ToArray());

        List<UserPartyContactInfoResource> insertedResourceRows = [];

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var resource = new UserPartyContactInfoResource(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
            insertedResourceRows.Add(resource);
        }

        return insertedResourceRows;
    }
}

internal record MappingResult(int DuplicatesDeleted, List<UserPartyContactInfoResource> SelectedRowsToBeDeleted, int RowsUpdated);
internal record ExtendedMappingResult(int OldRowsDeleted, List<UserPartyContactInfoResource> RowsInserted);
internal record DeleteOldCodesResult(int RowsDeleted, List<UserPartyContactInfoResource> SelectedRowsToBeDeleted);

