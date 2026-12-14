using Npgsql;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Core.Workspaces;

namespace BDClientPB.Tests;

public class SqlIdentifierTests
{
    [Fact]
    public void Quote_wraps_and_escapes()
    {
        Assert.Equal("\"public\"", SqlIdentifier.Quote("public"));
        Assert.Equal("\"weird\"\"name\"", SqlIdentifier.Quote("weird\"name"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad\0name")]
    public void Quote_rejects_invalid(string value)
    {
        Assert.Throws<ArgumentException>(() => SqlIdentifier.Quote(value));
    }

    [Fact]
    public void EscapeLike_protects_wildcards()
    {
        Assert.Equal(@"100\%\_a\\b", SqlIdentifier.EscapeLike(@"100%_a\b"));
    }
}

public class TableSqlTests
{
    private static readonly ColumnRef[] Columns =
    [
        new("id", "integer", false, true, 1),
        new("name", "text", true, false, 0),
        new("payload", "bytea", true, false, 0),
    ];

    [Fact]
    public void Page_quotes_identifiers_and_keeps_filter_out_of_sql()
    {
        var sql = TableSql.Page(new TableRead("public", "order\"items", Columns, "'; drop table x; --", "name", true, 100, 20));

        Assert.Contains("\"public\".\"order\"\"items\"", sql.Text);
        Assert.Contains("\"name\" desc nulls last", sql.Text);
        Assert.Contains("\"id\" asc nulls last", sql.Text);
        Assert.DoesNotContain("drop table", sql.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bytea", sql.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ilike @q escape '\\'", sql.Text);
        Assert.Equal(100, sql.Parameters.Single(parameter => parameter.Name == "lim").Value);
        Assert.Equal(20L, sql.Parameters.Single(parameter => parameter.Name == "off").Value);
        Assert.Equal("%'; drop table x; --%", sql.Parameters.Single(parameter => parameter.Name == "q").Value);
    }

    [Fact]
    public void Unknown_sort_falls_back_to_primary_key()
    {
        var sql = TableSql.Page(new TableRead("s", "t", Columns, null, "missing", true, 10, 0));
        Assert.Contains("\"id\" asc nulls last", sql.Text);
        Assert.DoesNotContain("desc", sql.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Delete_requires_a_key_and_parameterizes_it()
    {
        Assert.Equal("delete from \"demo\".\"products\" where \"id\" = @k0 and \"sku\" = @k1", TableSql.Delete("demo", "products", ["id", "sku"]));
        Assert.Throws<ArgumentException>(() => TableSql.Delete("demo", "products", []));
    }

    [Fact]
    public void Insert_quotes_columns_and_casts_parameters()
    {
        var sql = TableSql.Insert("public", "order\"items",
        [
            new InsertAssignment("id", "integer", false, "4"),
            new InsertAssignment("name", "text", true, null),
            new InsertAssignment("note", "character varying(40)", false, ""),
        ]);

        Assert.Contains("insert into \"public\".\"order\"\"items\"", sql.Text);
        Assert.Contains("\"id\"", sql.Text);
        Assert.Contains("cast(@v0 as integer)", sql.Text);
        Assert.Contains("cast(@v1 as text)", sql.Text);
        Assert.Contains("cast(@v2 as character varying(40))", sql.Text);
        Assert.Equal("4", sql.Parameters[0].Value);
        Assert.Equal(DBNull.Value, sql.Parameters[1].Value);
        Assert.Equal("", sql.Parameters[2].Value);
    }

    [Fact]
    public void Insert_without_columns_uses_default_values()
    {
        var sql = TableSql.Insert("public", "customers", []);
        Assert.Equal("insert into \"public\".\"customers\" default values", sql.Text);
        Assert.Empty(sql.Parameters);
    }

    [Fact]
    public void Insert_rejects_a_type_that_is_not_a_catalog_type_name()
    {
        Assert.Throws<ArgumentException>(() => TableSql.Insert("public", "customers",
        [
            new InsertAssignment("id", "integer); drop table customers; --", false, "1"),
        ]));
    }
}

public class SchemaTreeTests
{
    [Fact]
    public void Build_splits_views_and_attaches_indexes_to_their_table()
    {
        var objects = new SchemaObject[]
        {
            new("public", "orders", DbObjectKind.Table),
            new("public", "customer_totals", DbObjectKind.View),
            new("demo", "products", DbObjectKind.Table),
        };
        var indexes = new IndexInfo[]
        {
            new("public", "orders", "orders_customer_idx", false, false, "customer_id"),
            new("public", "orders", "orders_pkey", true, true, "id"),
            new("demo", "products", "products_sku_key", true, false, "sku"),
        };

        var groups = SchemaTree.Build(objects, indexes, []);

        Assert.Equal(["demo · таблицы", "public · таблицы", "public · представления"],
            groups.Select(group => group.Schema + " · " + group.KindLabel).ToArray());

        var orders = groups.Single(group => group.Schema == "public" && group.KindLabel == "таблицы").Relations.Single();
        Assert.Equal(["orders_customer_idx", "orders_pkey"], orders.Indexes.Select(index => index.Name).ToArray());
        Assert.True(orders.Indexes.Single(index => index.Name == "orders_pkey").IsPrimary);
        Assert.True(orders.Indexes.Single(index => index.Name == "orders_pkey").IsUnique);
        Assert.Equal("id", orders.Indexes.Single(index => index.Name == "orders_pkey").Columns);

        var views = groups.Single(group => group.KindLabel == "представления").Relations;
        Assert.Equal("customer_totals", views.Single().Name);
        Assert.Empty(views.Single().Indexes);
        Assert.Empty(views.Single().Keys);
        Assert.Equal(DbObjectKind.View, views.Single().Kind);
    }

    [Fact]
    public void Build_attaches_primary_unique_and_foreign_keys_in_that_order()
    {
        var objects = new SchemaObject[]
        {
            new("public", "orders", DbObjectKind.Table),
            new("public", "customer_totals", DbObjectKind.View),
        };
        var keys = new TableKeyInfo[]
        {
            new("public", "orders", "orders_customer_fk", TableKeyKind.Foreign, "customer_id"),
            new("public", "orders", "orders_name_key", TableKeyKind.Unique, "name"),
            new("public", "orders", "orders_pkey", TableKeyKind.Primary, "id"),
            new("public", "missing", "missing_pkey", TableKeyKind.Primary, "id"),
            new("other", "orders", "orders_pkey", TableKeyKind.Primary, "id"),
        };

        var groups = SchemaTree.Build(objects, [], keys);
        var orders = groups.Single(group => group.KindLabel == "таблицы").Relations.Single();
        Assert.Equal(
            [TableKeyKind.Primary, TableKeyKind.Unique, TableKeyKind.Foreign],
            orders.Keys.Select(key => key.Kind).ToArray());
        Assert.Equal(["orders_pkey", "orders_name_key", "orders_customer_fk"], orders.Keys.Select(key => key.Name).ToArray());
        Assert.Equal("id", orders.Keys[0].Columns);
        Assert.Equal("customer_id", orders.Keys[2].Columns);
        Assert.Empty(groups.Single(group => group.KindLabel == "представления").Relations.Single().Keys);
    }
}

public class ConnectionTests
{
    [Fact]
    public void Connection_string_roundtrips_password_and_describe_omits_it()
    {
        var profile = new ConnectionProfile
        {
            Host = "db.internal",
            Port = 5433,
            Database = "shop",
            Username = "app",
            Ssl = SslChoice.Require,
        };
        var connectionString = ConnectionStrings.Build(profile, "p@ss;word");
        var parsed = new NpgsqlConnectionStringBuilder(connectionString);

        Assert.Equal("p@ss;word", parsed.Password);
        Assert.Equal("db.internal", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal(SslMode.Require, parsed.SslMode);
        Assert.Equal("BDClientPB", parsed.ApplicationName);
        Assert.DoesNotContain("p@ss", ConnectionStrings.Describe(profile));
    }

    [Fact]
    public void Validator_reports_missing_fields()
    {
        var errors = ConnectionProfileValidator.Validate(new ConnectionProfile
        {
            Name = " ",
            Host = "",
            Port = 0,
            Database = "",
            Username = "",
        });
        Assert.Equal(5, errors.Count);
    }

    [Fact]
    public void Store_strips_unsaved_password_and_restricts_file()
    {
        var directory = Directory.CreateTempSubdirectory("bdclientpb-store");
        try
        {
            var path = Path.Combine(directory.FullName, "connections.json");
            var store = new ConnectionStore(path);
            var id = Guid.NewGuid();
            store.Save(
            [
                new ConnectionProfile
                {
                    Id = id,
                    Name = "Local",
                    Host = "localhost",
                    Database = "app",
                    Username = "app",
                    Password = "secret",
                    SavePassword = false,
                    Ssl = SslChoice.Prefer,
                },
                new ConnectionProfile
                {
                    Name = "Saved",
                    Host = "localhost",
                    Database = "app",
                    Username = "app",
                    Password = "keep-me",
                    SavePassword = true,
                },
            ]);

            var json = File.ReadAllText(path);
            Assert.DoesNotContain("secret", json);
            Assert.Contains("keep-me", json);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

            var loaded = store.Load();
            Assert.Equal(2, loaded.Count);
            Assert.Null(loaded[0].Password);
            Assert.Equal("keep-me", loaded[1].Password);
            Assert.Equal(id, loaded[0].Id);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Legacy_connection_file_is_copied_once()
    {
        var directory = Directory.CreateTempSubdirectory("bdclientpb-store");
        try
        {
            var legacyDir = Path.Combine(directory.FullName, "PgStudio");
            Directory.CreateDirectory(legacyDir);
            var legacy = Path.Combine(legacyDir, "connections.json");
            File.WriteAllText(legacy, "{\"version\":1,\"connections\":[]}");
            var current = Path.Combine(directory.FullName, "BDClientPB", "connections.json");

            ConnectionStore.MigrateLegacyFile(current, legacy);
            Assert.True(File.Exists(current));
            ConnectionStore.MigrateLegacyFile(current, legacy);
            Assert.Equal("{\"version\":1,\"connections\":[]}", File.ReadAllText(current));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}

public class FormattingTests
{
    [Fact]
    public void ValueFormatter_renders_scalars()
    {
        Assert.Equal("NULL", ValueFormatter.Format(null));
        Assert.Equal("true", ValueFormatter.Format(true));
        Assert.Equal("2024-05-01", ValueFormatter.Format(new DateOnly(2024, 5, 1)));
        Assert.Equal("\\x00ff", ValueFormatter.Format(new byte[] { 0, 255 }));
        Assert.Contains("bytes", ValueFormatter.Format(new byte[40]));
        Assert.Equal("{1,NULL}", ValueFormatter.Format(new int?[] { 1, null }));
    }

    [Fact]
    public void Preview_keeps_text_that_the_grid_truncates()
    {
        var text = new string('a', ValueFormatter.MaxTextLength + 20);
        Assert.EndsWith("…", ValueFormatter.Format(text));
        Assert.Equal(text, ValueFormatter.FormatPreview(text));
    }

    [Fact]
    public void Duration_uses_milliseconds_then_seconds()
    {
        Assert.Equal("250 мс", DurationText.Format(TimeSpan.FromMilliseconds(250)));
        Assert.Equal("1.50 с", DurationText.Format(TimeSpan.FromMilliseconds(1500)));
    }

    [Fact]
    public void Humanize_explains_read_only_transaction()
    {
        var exception = new PostgresException(
            "cannot execute DELETE in a read-only transaction",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.ReadOnlySqlTransaction);
        var text = DbErrors.Humanize(exception);
        Assert.Contains("Только чтение", text);
        Assert.Contains(PostgresErrorCodes.ReadOnlySqlTransaction, text);
    }

    [Fact]
    public void Csv_quotes_special_cells()
    {
        var csv = DelimitedText.Csv(["id", "note"], [["1", "a,b"], ["2", "say \"hi\""]]);
        Assert.Equal("id,note\n1,\"a,b\"\n2,\"say \"\"hi\"\"\"", csv);
    }

    [Theory]
    [InlineData(1, "строка")]
    [InlineData(2, "строки")]
    [InlineData(5, "строк")]
    [InlineData(11, "строк")]
    [InlineData(21, "строка")]
    [InlineData(22, "строки")]
    public void Russian_rows(int count, string word)
    {
        Assert.Equal(word, Russian.Rows(count));
    }
}

public class WorkspaceSwitcherTests
{
    [Fact]
    public void Switching_connection_restores_its_tabs_and_selection()
    {
        var switcher = new WorkspaceSwitcher<string>();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        switcher.Activate(first);
        switcher.Open("orders");
        switcher.Open("sql");
        switcher.Select("orders");

        switcher.Activate(second);
        switcher.Open("users");
        Assert.Equal(["users"], switcher.VisibleTabs);
        Assert.Equal("users", switcher.SelectedTab);

        switcher.Activate(first);
        Assert.Equal(["orders", "sql"], switcher.VisibleTabs);
        Assert.Equal("orders", switcher.SelectedTab);
        Assert.Equal(["users"], switcher.TabsOf(second));

        Assert.True(switcher.Close("orders"));
        Assert.Equal(["sql"], switcher.VisibleTabs);
        Assert.Equal("sql", switcher.SelectedTab);

        switcher.Forget(first);
        Assert.Null(switcher.ActiveConnectionId);
        Assert.Empty(switcher.VisibleTabs);
        Assert.Equal(["users"], switcher.TabsOf(second));
    }

    [Fact]
    public void Open_without_an_active_connection_is_rejected()
    {
        var switcher = new WorkspaceSwitcher<string>();
        Assert.Throws<InvalidOperationException>(() => switcher.Open("sql"));
    }
}
