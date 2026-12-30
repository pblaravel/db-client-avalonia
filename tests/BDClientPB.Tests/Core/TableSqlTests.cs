using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Core;

public class TableSqlTests
{
    private static readonly TableName Orders = new("public", "order\"items");
    private static readonly ColumnRef Id = new("id", "integer", false, true, 1);
    private static readonly ColumnRef Name = new("name", "text", true, false, 0);
    private static readonly ColumnRef Payload = new("payload", "bytea", true, false, 0);
    private static readonly ColumnRef Meta = new("meta", "json", true, false, 0);
    private static readonly ColumnRef[] Columns = [Id, Name, Payload];

    [Fact]
    public void Page_quotes_identifiers_and_keeps_values_out_of_sql()
    {
        var sql = TableSql.Page(new TableRequest(Orders, "'; drop table x; --", "name", true, 100, 20), Columns);

        Assert.Contains("from \"public\".\"order\"\"items\"", sql.Text);
        Assert.Contains("\"name\"::text ilike $1", sql.Text);
        Assert.Contains("order by \"name\" desc nulls last, \"id\" limit $2 offset $3", sql.Text);
        Assert.DoesNotContain("drop table", sql.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"payload\"::text", sql.Text);
        Assert.Equal(["%'; drop table x; --%", "100", "20"], sql.Parameters);
    }

    [Theory]
    [InlineData(0, "1")]
    [InlineData(250, "250")]
    [InlineData(1_000_000, "2000")]
    public void Page_size_is_clamped(int requested, string sent)
    {
        var sql = TableSql.Page(new TableRequest(Orders, null, null, false, requested, 0), Columns);
        Assert.Equal(sent, sql.Parameters[0]);
    }

    [Fact]
    public void Unknown_sort_column_falls_back_to_the_primary_key()
    {
        var sql = TableSql.Page(new TableRequest(Orders, null, "missing", true, 10, 0), Columns);
        Assert.Contains("order by \"id\" limit", sql.Text);
    }

    [Fact]
    public void Descending_key_can_use_its_index()
    {
        var sql = TableSql.Page(new TableRequest(Orders, null, "id", true, 10, 0), Columns);
        Assert.Contains("order by \"id\" desc limit", sql.Text);
    }

    [Fact]
    public void Table_without_a_key_is_not_sorted_until_a_column_is_chosen()
    {
        ColumnRef[] columns = [Meta, Name];

        Assert.DoesNotContain("order by", TableSql.Page(new TableRequest(Orders, null, null, false, 10, 0), columns).Text);
        Assert.Contains("order by \"meta\"::text limit", TableSql.Page(new TableRequest(Orders, null, "meta", false, 10, 0), columns).Text);
    }

    [Fact]
    public void Large_binary_values_are_replaced_with_their_size_unless_they_are_a_key()
    {
        var key = new ColumnRef("hash", "bytea", false, true, 1);
        var sql = TableSql.Page(new TableRequest(Orders, null, null, false, 10, 0), [key, Payload]);

        Assert.StartsWith("select \"hash\", case when octet_length(\"payload\") > 256", sql.Text);
        Assert.True(TableSql.IsSizeOnly(Payload, "5000 байт"));
        Assert.False(TableSql.IsSizeOnly(Payload, @"\x00ff"));
        Assert.False(TableSql.IsSizeOnly(Payload, null));
        Assert.False(TableSql.IsSizeOnly(Name, "5000 байт"));
    }

    [Fact]
    public void Insert_sends_values_as_untyped_parameters()
    {
        var sql = TableSql.Insert(Orders, [new(Id, "4"), new(Name, null)], [Id, Name]);

        Assert.Equal("insert into \"public\".\"order\"\"items\" (\"id\", \"name\") values ($1, $2) returning \"id\", \"name\"", sql.Text);
        Assert.Equal(["4", null], sql.Parameters);
    }

    [Fact]
    public void Insert_without_values_uses_defaults()
    {
        var sql = TableSql.Insert(Orders, [], [Id]);

        Assert.Equal("insert into \"public\".\"order\"\"items\" default values returning \"id\"", sql.Text);
        Assert.Empty(sql.Parameters);
    }

    [Fact]
    public void Update_changes_only_the_given_columns_of_one_row()
    {
        var sql = TableSql.Update(Orders, [new(Name, "new")], [new(Id, "7")], [Id, Name]);

        Assert.Equal("update \"public\".\"order\"\"items\" set \"name\" = $1 where \"id\" = $2 returning \"id\", \"name\"", sql.Text);
        Assert.Equal(["new", "7"], sql.Parameters);
    }

    [Fact]
    public void Delete_uses_every_key_column()
    {
        var sku = new ColumnRef("sku", "text", false, true, 2);
        var sql = TableSql.Delete(new TableName("demo", "products"), [new(Id, "1"), new(sku, "a")]);

        Assert.Equal("delete from \"demo\".\"products\" where \"id\" = $1 and \"sku\" = $2", sql.Text);
    }

    [Fact]
    public void Rows_cannot_be_changed_without_a_complete_key()
    {
        Assert.Throws<ArgumentException>(() => TableSql.Delete(Orders, []));
        Assert.Throws<ArgumentException>(() => TableSql.Delete(Orders, [new(Id, null)]));
        Assert.Throws<ArgumentException>(() => TableSql.Update(Orders, [new(Name, "x")], [], Columns));
        Assert.Throws<ArgumentException>(() => TableSql.Update(Orders, [], [new(Id, "1")], Columns));
    }

    [Fact]
    public void Key_columns_follow_the_constraint_order()
    {
        ColumnRef[] columns = [new("b", "integer", false, true, 2), Name, new("a", "integer", false, true, 1)];
        Assert.Equal(["a", "b"], TableSql.KeyColumns(columns).Select(column => column.Name));
    }
}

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

public class DataTypesTests
{
    [Theory]
    [InlineData("character varying(10)", DataTypeKind.Text)]
    [InlineData("public.citext", DataTypeKind.Text)]
    [InlineData("numeric(10,2)", DataTypeKind.Number)]
    [InlineData("boolean", DataTypeKind.Boolean)]
    [InlineData("timestamp(3) without time zone", DataTypeKind.DateTime)]
    [InlineData("interval day to second", DataTypeKind.DateTime)]
    [InlineData("jsonb", DataTypeKind.Json)]
    [InlineData("bytea", DataTypeKind.Binary)]
    [InlineData("integer[]", DataTypeKind.Array)]
    [InlineData("numeric(10,2)[]", DataTypeKind.Array)]
    [InlineData("uuid", DataTypeKind.Other)]
    [InlineData("\"Role\"", DataTypeKind.Other)]
    public void Classify_ignores_length_and_schema(string dataType, DataTypeKind kind)
    {
        Assert.Equal(kind, DataTypes.Classify(dataType));
    }

    [Theory]
    [InlineData("character varying(10)", 10)]
    [InlineData("character(3)", 3)]
    [InlineData("character varying", null)]
    [InlineData("character varying(10)[]", null)]
    [InlineData("numeric(10,2)", null)]
    public void Max_length_is_known_only_for_limited_text(string dataType, int? length)
    {
        Assert.Equal(length, DataTypes.MaxLength(dataType));
    }
}
