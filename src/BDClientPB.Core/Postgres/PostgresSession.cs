using Npgsql;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

public sealed class PostgresSession : IDatabaseSession
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly Version _engineVersion;

    private PostgresSession(NpgsqlDataSource dataSource, Version engineVersion, string serverVersion)
    {
        _dataSource = dataSource;
        _engineVersion = engineVersion;
        ServerVersion = serverVersion;
    }

    public string ServerVersion { get; }

    public static async Task<PostgresSession> OpenAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        var dataSource = NpgsqlDataSource.Create(ConnectionStrings.Build(profile, password));
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand("select current_setting('server_version')", connection)
            {
                CommandTimeout = 15,
            };
            if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string version)
                throw new InvalidOperationException("Сервер не вернул сведения о подключении.");

            return new PostgresSession(dataSource, connection.PostgreSqlVersion, "PostgreSQL " + version.Split(' ', 2)[0]);
        }
        catch
        {
            await dataSource.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<SchemaTreeGroup>> LoadSchemaAsync(CancellationToken cancellationToken)
    {
        var objects = CatalogReader.LoadObjectsAsync(_dataSource, cancellationToken);
        var indexes = CatalogReader.LoadIndexesAsync(_dataSource, cancellationToken);
        var keys = CatalogReader.LoadKeysAsync(_dataSource, cancellationToken);
        await Task.WhenAll(objects, indexes, keys).ConfigureAwait(false);
        return SchemaTree.Build(await objects.ConfigureAwait(false), await indexes.ConfigureAwait(false), await keys.ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(TableName table, CancellationToken cancellationToken)
    {
        var columns = await CatalogReader.LoadColumnsAsync(_dataSource, _engineVersion, table, cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            throw new InvalidOperationException($"«{table}» не найдена или в ней нет колонок.");
        return columns;
    }

    public Task<IReadOnlyList<string?[]>> LoadPageAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken) =>
        TableGateway.ReadPageAsync(_dataSource, request, columns, cancellationToken);

    public Task<RowCount?> CountRowsAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken) =>
        TableGateway.CountAsync(_dataSource, request, columns, cancellationToken);

    public Task<string?[]?> InsertAsync(
        TableName table,
        IReadOnlyList<ColumnValue> values,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken) =>
        TableGateway.InsertAsync(_dataSource, table, values, columns, cancellationToken);

    public Task<string?[]> UpdateAsync(
        TableName table,
        IReadOnlyList<ColumnValue> changes,
        IReadOnlyList<ColumnValue> key,
        IReadOnlyList<ColumnRef> columns,
        CancellationToken cancellationToken) =>
        TableGateway.UpdateAsync(_dataSource, table, changes, key, columns, cancellationToken);

    public Task<int> DeleteAsync(TableName table, IReadOnlyList<IReadOnlyList<ColumnValue>> keys, CancellationToken cancellationToken) =>
        TableGateway.DeleteAsync(_dataSource, table, keys, cancellationToken);

    public Task<QueryExecution> ExecuteAsync(string sql, int maxRows, bool readOnly, CancellationToken cancellationToken) =>
        ScriptRunner.RunAsync(_dataSource, sql, maxRows, readOnly, cancellationToken);

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
}
