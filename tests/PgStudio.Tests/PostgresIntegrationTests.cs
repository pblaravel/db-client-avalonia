using PgStudio.Core.Connections;
using PgStudio.Core.Data;
using PgStudio.Core.Postgres;
using PgStudio.Core.Sql;

namespace PgStudio.Tests;

public class PostgresIntegrationTests
{
    [Fact]
    public async Task Reads_sorted_filtered_rows_when_local_server_accepts_us()
    {
        var profile = new ConnectionProfile
        {
            Name = "integration",
            Host = Environment.GetEnvironmentVariable("PGSTUDIO_TEST_HOST") ?? "127.0.0.1",
            Port = int.TryParse(Environment.GetEnvironmentVariable("PGSTUDIO_TEST_PORT"), out var port) ? port : 5432,
            Database = Environment.GetEnvironmentVariable("PGSTUDIO_TEST_DB") ?? "pgstudio_test",
            Username = Environment.GetEnvironmentVariable("PGSTUDIO_TEST_USER") ?? "pgstudio",
            Password = Environment.GetEnvironmentVariable("PGSTUDIO_TEST_PASSWORD") ?? "pgstudio",
            Ssl = SslChoice.Disable,
        };

        PostgresSession session;
        try
        {
            session = await PostgresSession.OpenAsync(profile, profile.Password, CancellationToken.None);
        }
        catch (Exception exception) when (exception is Npgsql.NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
        {
            return;
        }

        await using var _ = session;
        var table = "pgstudio_it_" + Guid.NewGuid().ToString("N")[..8];
        var quoted = "public." + SqlIdentifier.Quote(table);
        await session.ExecuteAsync(
            $"create table {quoted} (id int primary key, name text, qty int)",
            10,
            CancellationToken.None);
        try
        {
            await session.ExecuteAsync(
                $"insert into {quoted} (id, name, qty) values (1, 'alpha', 3), (2, null, 5)",
                10,
                CancellationToken.None);

            var catalog = await session.LoadCatalogAsync(CancellationToken.None);
            Assert.Contains(catalog, item => item.Schema == "public" && item.Name == table && item.Kind == DbObjectKind.Table);

            var slice = await session.LoadTableAsync(
                new TableRequest("public", table, "alp", "id", false, 50, 0),
                CancellationToken.None);
            Assert.Equal(1, slice.TotalCount);
            Assert.False(slice.TotalIsEstimate);
            Assert.Single(slice.Rows);
            Assert.Equal("alpha", ValueFormatter.Format(slice.Rows[0][1]));
            Assert.Contains(slice.Columns, column => column.Name == "id" && column.IsPrimaryKey);

            var descending = await session.LoadTableAsync(
                new TableRequest("public", table, null, "id", true, 50, 0),
                CancellationToken.None);
            Assert.Equal(2, descending.Rows.Count);
            Assert.Equal(2, descending.Rows[0][0]);
            Assert.Null(descending.Rows[0][1]);

            var affected = await session.DeleteAsync("public", table, ["id"], [[2]], CancellationToken.None);
            Assert.Equal(1, affected);
        }
        finally
        {
            await session.ExecuteAsync($"drop table if exists {quoted}", 10, CancellationToken.None);
        }
    }
}
