using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Postgres;

public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgresSession? _session;

    public string Schema { get; } = "bdclientpb_it_" + Guid.NewGuid().ToString("N")[..8];

    public PostgresSession Session => _session ?? throw new InvalidOperationException("Нет тестовой базы.");

    public async Task InitializeAsync()
    {
        if (!TestDatabase.IsAvailable)
            return;

        var profile = TestDatabase.Profile();
        _session = await PostgresSession.OpenAsync(profile, profile.Password, CancellationToken.None);
        await RunAsync($"create schema {Schema}");
    }

    public async Task DisposeAsync()
    {
        if (_session is null)
            return;

        await RunAsync($"drop schema {Schema} cascade");
        await _session.DisposeAsync();
    }

    public TableName Table(string name) => new(Schema, name);

    public Task<QueryExecution> RunAsync(string sql, bool readOnly = false, int maxRows = 1000) =>
        Session.ExecuteAsync(sql, maxRows, readOnly, CancellationToken.None);

    public async Task<string?> ScalarAsync(string sql) => (await RunAsync(sql)).Rows[0][0];

    public async Task<IReadOnlyList<string?[]>> ReadAsync(TableName table, string? filter = null, string? sort = null, bool descending = false)
    {
        var columns = await Session.LoadColumnsAsync(table, CancellationToken.None);
        return await Session.LoadPageAsync(new TableRequest(table, filter, sort, descending, 100, 0), columns, CancellationToken.None);
    }
}
