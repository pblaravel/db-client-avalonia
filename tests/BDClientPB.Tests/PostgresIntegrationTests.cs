using BDClientPB.Core.Connections;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;

namespace BDClientPB.Tests;

public class PostgresIntegrationTests
{
    [Fact]
    public async Task Reads_sorted_filtered_rows_when_local_server_accepts_us()
    {
        var profile = new ConnectionProfile
        {
            Name = "integration",
            Host = Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_HOST") ?? "127.0.0.1",
            Port = int.TryParse(Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_PORT"), out var port) ? port : 5432,
            Database = Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_DB") ?? "bdclientpb_test",
            Username = Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_USER") ?? "bdclientpb",
            Password = Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_PASSWORD") ?? "bdclientpb",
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
        var table = "bdclientpb_it_" + Guid.NewGuid().ToString("N")[..8];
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

            var structure = await session.LoadStructureAsync("public", table, CancellationToken.None);
            Assert.Contains(structure, column => column.Name == "id" && column.IsPrimaryKey && !column.IsNullable);
            Assert.Contains(structure, column => column.Name == "name" && column.IsNullable);

            var rejected = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
                session.ExecuteAsync($"delete from {quoted} where id = 1", 10, CancellationToken.None, readOnly: true));
            Assert.Equal(Npgsql.PostgresErrorCodes.ReadOnlySqlTransaction, rejected.SqlState);

            var inserted = await session.InsertAsync("public", table,
            [
                new InsertAssignment("id", "integer", false, "9"),
                new InsertAssignment("name", "text", false, "zeta"),
                new InsertAssignment("qty", "integer", true, null),
            ], CancellationToken.None);
            Assert.Equal(1, inserted);
            var afterInsert = await session.LoadTableAsync(
                new TableRequest("public", table, "zeta", null, false, 50, 0),
                CancellationToken.None);
            Assert.Equal(1, afterInsert.TotalCount);
            Assert.Equal("zeta", ValueFormatter.Format(afterInsert.Rows[0][1]));

            var affected = await session.DeleteAsync("public", table, ["id"], [[2]], CancellationToken.None);
            Assert.Equal(1, affected);

            var view = table + "_v";
            var viewSql = "create view " + SqlIdentifier.Quote(view) + " as select id, name from " + quoted;
            await session.ExecuteAsync(viewSql, 10, CancellationToken.None);
            await session.ExecuteAsync(
                "create unique index " + SqlIdentifier.Quote(table + "_name_key") + " on " + quoted + " (name)",
                10,
                CancellationToken.None);
            var parent = table + "_parent";
            await session.ExecuteAsync(
                "create table " + SqlIdentifier.Quote(parent) + " (id int primary key)",
                10,
                CancellationToken.None);
            await session.ExecuteAsync(
                "alter table " + quoted + " add column parent_id int",
                10,
                CancellationToken.None);
            await session.ExecuteAsync(
                "alter table " + quoted
                + " add constraint " + SqlIdentifier.Quote(table + "_name_uq") + " unique (name)",
                10,
                CancellationToken.None);
            await session.ExecuteAsync(
                "alter table " + quoted
                + " add constraint " + SqlIdentifier.Quote(table + "_parent_fk")
                + " foreign key (parent_id) references " + SqlIdentifier.Quote(parent) + " (id)",
                10,
                CancellationToken.None);

            var listed = await session.LoadCatalogAsync(CancellationToken.None);
            Assert.Contains(listed, item => item.Schema == "public" && item.Name == view && item.Kind == DbObjectKind.View);
            var indexes = await session.LoadIndexesAsync(CancellationToken.None);
            var nameKey = Assert.Single(indexes, index => index.Schema == "public" && index.Table == table && index.Name == table + "_name_key");
            Assert.True(nameKey.IsUnique);
            Assert.False(nameKey.IsPrimary);
            Assert.Contains("name", nameKey.Columns);
            var keys = await session.LoadKeysAsync(CancellationToken.None);
            var primary = Assert.Single(keys, key => key.Schema == "public" && key.Table == table && key.Kind == TableKeyKind.Primary);
            Assert.Equal("id", primary.Columns);
            var unique = Assert.Single(keys, key => key.Schema == "public" && key.Table == table && key.Kind == TableKeyKind.Unique);
            Assert.Equal(table + "_name_uq", unique.Name);
            Assert.Contains("name", unique.Columns);
            var foreign = Assert.Single(keys, key => key.Schema == "public" && key.Table == table && key.Kind == TableKeyKind.Foreign);
            Assert.Equal(table + "_parent_fk", foreign.Name);
            Assert.Contains("parent_id", foreign.Columns);
            var tree = SchemaTree.Build(listed, indexes, keys);
            Assert.Contains(tree, group => group.KindLabel == "представления" && group.Relations.Any(relation => relation.Name == view));
            Assert.Contains(tree, group => group.KindLabel == "таблицы" && group.Relations.Any(relation =>
                relation.Name == table && relation.Indexes.Any(index => index.Name == table + "_name_key")));
            Assert.Contains(tree, group => group.KindLabel == "таблицы" && group.Relations.Any(relation =>
                relation.Name == table
                && relation.Keys.Select(key => key.Kind).SequenceEqual([TableKeyKind.Primary, TableKeyKind.Unique, TableKeyKind.Foreign])));
            Assert.Contains(tree, group => group.KindLabel == "представления" && group.Relations.Any(relation =>
                relation.Name == view && relation.Keys.Count == 0));
        }
        finally
        {
            await session.ExecuteAsync("drop view if exists " + SqlIdentifier.Quote(table + "_v"), 10, CancellationToken.None);
            await session.ExecuteAsync($"drop table if exists {quoted}", 10, CancellationToken.None);
            await session.ExecuteAsync("drop table if exists " + SqlIdentifier.Quote(table + "_parent"), 10, CancellationToken.None);
        }
    }
}
