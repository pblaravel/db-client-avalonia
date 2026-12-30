using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Core;

public class SchemaTreeTests
{
    [Fact]
    public void Build_groups_by_schema_and_puts_tables_before_views()
    {
        var groups = SchemaTree.Build(
            [
                new("public", "orders", DbObjectKind.Table),
                new("public", "totals", DbObjectKind.View),
                new("public", "customers", DbObjectKind.Table),
                new("demo", "products", DbObjectKind.Table),
            ],
            [],
            []);

        Assert.Equal(
            [("demo", DbObjectKind.Table), ("public", DbObjectKind.Table), ("public", DbObjectKind.View)],
            groups.Select(group => (group.Schema, group.Kind)));
        Assert.Equal(["customers", "orders"], groups[1].Relations.Select(relation => relation.Table.Name));
    }

    [Fact]
    public void Build_attaches_primary_unique_and_foreign_keys_in_that_order()
    {
        var relation = Single(
            [],
            [
                new("public", "orders", "orders_customer_fk", TableKeyKind.Foreign, "customer_id", "customers"),
                new("public", "orders", "orders_name_key", TableKeyKind.Unique, "name"),
                new("public", "orders", "orders_pkey", TableKeyKind.Primary, "id"),
                new("other", "orders", "orders_pkey", TableKeyKind.Primary, "id"),
            ]);

        Assert.Equal(["orders_pkey", "orders_name_key", "orders_customer_fk"], relation.Keys.Select(key => key.Name));
        Assert.Equal("customers", relation.Keys[2].ReferencedTable);
    }

    [Fact]
    public void Build_hides_indexes_that_only_support_a_key()
    {
        var relation = Single(
            [
                new("public", "orders", "orders_pkey", true, "id"),
                new("public", "orders", "orders_status_idx", false, "status"),
                new("other", "orders", "orders_other_idx", false, "status"),
            ],
            [new("public", "orders", "orders_pkey", TableKeyKind.Primary, "id")]);

        Assert.Equal(["orders_status_idx"], relation.Indexes.Select(index => index.Name));
    }

    private static SchemaTreeRelation Single(IReadOnlyList<IndexInfo> indexes, IReadOnlyList<TableKeyInfo> keys) =>
        SchemaTree.Build([new SchemaObject("public", "orders", DbObjectKind.Table)], indexes, keys).Single().Relations.Single();
}
