namespace BDClientPB.Core.Sql;

public sealed record IndexInfo(
    string Schema,
    string Table,
    string Name,
    bool IsUnique,
    bool IsPrimary,
    string Columns);

public enum TableKeyKind
{
    Primary,
    Unique,
    Foreign,
}

public sealed record TableKeyInfo(
    string Schema,
    string Table,
    string Name,
    TableKeyKind Kind,
    string Columns);

public sealed record SchemaTreeRelation(
    string Schema,
    string Name,
    DbObjectKind Kind,
    IReadOnlyList<IndexInfo> Indexes,
    IReadOnlyList<TableKeyInfo> Keys);

public sealed record SchemaTreeGroup(
    string Schema,
    string KindLabel,
    IReadOnlyList<SchemaTreeRelation> Relations);

public static class SchemaTree
{
    public static IReadOnlyList<SchemaTreeGroup> Build(
        IReadOnlyList<SchemaObject> objects,
        IReadOnlyList<IndexInfo> indexes,
        IReadOnlyList<TableKeyInfo> keys)
    {
        var indexLookup = indexes.ToLookup(index => (index.Schema, index.Table));
        var keyLookup = keys.ToLookup(key => (key.Schema, key.Table));
        var result = new List<SchemaTreeGroup>();
        foreach (var schema in objects.GroupBy(item => item.Schema).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            Add(schema.Key, "таблицы", schema.Where(item => item.Kind == DbObjectKind.Table));
            Add(schema.Key, "представления", schema.Where(item => item.Kind == DbObjectKind.View));
        }

        return result;

        void Add(string schema, string label, IEnumerable<SchemaObject> items)
        {
            var relations = items
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => new SchemaTreeRelation(
                    item.Schema,
                    item.Name,
                    item.Kind,
                    indexLookup[(item.Schema, item.Name)].OrderBy(index => index.Name, StringComparer.Ordinal).ToArray(),
                    keyLookup[(item.Schema, item.Name)]
                        .OrderBy(key => KeyOrder(key.Kind))
                        .ThenBy(key => key.Name, StringComparer.Ordinal)
                        .ToArray()))
                .ToArray();
            if (relations.Length == 0)
                return;
            result.Add(new SchemaTreeGroup(schema, label, relations));
        }
    }

    private static int KeyOrder(TableKeyKind kind) => kind switch
    {
        TableKeyKind.Primary => 0,
        TableKeyKind.Unique => 1,
        _ => 2,
    };
}
