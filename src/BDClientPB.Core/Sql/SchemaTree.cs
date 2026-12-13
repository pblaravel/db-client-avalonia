namespace BDClientPB.Core.Sql;

public sealed record IndexInfo(
    string Schema,
    string Table,
    string Name,
    bool IsUnique,
    bool IsPrimary,
    string Columns);

public sealed record SchemaTreeRelation(
    string Schema,
    string Name,
    DbObjectKind Kind,
    IReadOnlyList<IndexInfo> Indexes);

public sealed record SchemaTreeGroup(
    string Schema,
    string KindLabel,
    IReadOnlyList<SchemaTreeRelation> Relations);

public static class SchemaTree
{
    public static IReadOnlyList<SchemaTreeGroup> Build(
        IReadOnlyList<SchemaObject> objects,
        IReadOnlyList<IndexInfo> indexes)
    {
        var lookup = indexes.ToLookup(index => (index.Schema, index.Table));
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
                    lookup[(item.Schema, item.Name)].OrderBy(index => index.Name, StringComparer.Ordinal).ToArray()))
                .ToArray();
            if (relations.Length == 0)
                return;
            result.Add(new SchemaTreeGroup(schema, label, relations));
        }
    }
}
