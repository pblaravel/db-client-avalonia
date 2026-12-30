using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

internal static class TableGateway
{
    private const long EstimateThreshold = 250_000;
    private const int RowTimeoutSeconds = 30;
    private const int CountTimeoutSeconds = 20;

    public static async Task<IReadOnlyList<string?[]>> ReadPageAsync(
        NpgsqlDataSource dataSource,
        TableRequest request,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadRowsAsync(connection, TableSql.Page(request, columns), columns, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<RowCount?> CountAsync(
        NpgsqlDataSource dataSource,
        TableRequest request,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(request.Filter))
        {
            var estimate = await ReadEstimateAsync(connection, request.Table, cancellationToken).ConfigureAwait(false);
            if (estimate > EstimateThreshold)
                return new RowCount(estimate, IsEstimate: true);
        }

        try
        {
            await using var command = CreateCommand(connection, TableSql.Count(request, columns), CountTimeoutSeconds);
            var count = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return new RowCount(Convert.ToInt64(count, CultureInfo.InvariantCulture), IsEstimate: false);
        }
        catch (Exception exception) when (DbErrors.IsTimeout(exception))
        {
            return null;
        }
    }

    public static async Task<string?[]?> InsertAsync(
        NpgsqlDataSource dataSource,
        TableName table,
        IReadOnlyList<ColumnValue> values,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await ReadRowsAsync(connection, TableSql.Insert(table, values, columns), columns, cancellationToken).ConfigureAwait(false);
        return rows.Count > 0 ? rows[0] : null;
    }

    public static async Task<string?[]> UpdateAsync(
        NpgsqlDataSource dataSource,
        TableName table,
        IReadOnlyList<ColumnValue> changes,
        IReadOnlyList<ColumnValue> key,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await ReadRowsAsync(connection, TableSql.Update(table, changes, key, columns), columns, cancellationToken).ConfigureAwait(false);
        if (rows.Count != 1)
            throw new RowConflictException(rows.Count);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return rows[0];
    }

    public static async Task<int> DeleteAsync(
        NpgsqlDataSource dataSource,
        TableName table,
        IReadOnlyList<IReadOnlyList<ColumnValue>> keys,
        CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
            return 0;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(connection, transaction) { Timeout = RowTimeoutSeconds };
        foreach (var key in keys)
        {
            var sql = TableSql.Delete(table, key);
            var command = new NpgsqlBatchCommand(sql.Text);
            AddParameters(command.Parameters, sql);
            batch.BatchCommands.Add(command);
        }

        var affected = await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected > keys.Count)
            throw new RowConflictException(affected);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return affected;
    }

    private static async Task<IReadOnlyList<string?[]>> ReadRowsAsync(
        NpgsqlConnection connection,
        BuiltSql sql,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, sql, RowTimeoutSeconds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<string?[]>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            rows.Add(TextRow.Read(reader, columns));
        return rows;
    }

    private static async Task<long> ReadEstimateAsync(NpgsqlConnection connection, TableName table, CancellationToken cancellationToken)
    {
        const string sql = """
            select c.reltuples::bigint
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where n.nspname = @schema and c.relname = @table
            """;
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = CountTimeoutSeconds };
        command.Parameters.AddWithValue("schema", table.Schema);
        command.Parameters.AddWithValue("table", table.Name);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long estimate ? estimate : 0;
    }

    private static NpgsqlCommand CreateCommand(NpgsqlConnection connection, BuiltSql sql, int timeoutSeconds)
    {
        var command = new NpgsqlCommand(sql.Text, connection)
        {
            CommandTimeout = timeoutSeconds,
            AllResultTypesAreUnknown = true,
        };
        AddParameters(command.Parameters, sql);
        return command;
    }

    private static void AddParameters(NpgsqlParameterCollection parameters, BuiltSql sql)
    {
        foreach (var text in sql.Parameters)
            parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Unknown, Value = (object?)text ?? DBNull.Value });
    }
}
