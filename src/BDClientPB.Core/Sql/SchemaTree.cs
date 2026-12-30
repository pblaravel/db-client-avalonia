namespace BDClientPB.Core.Sql;

public sealed record IndexInfo(
    string Schema,
    string Table,
    string Name,
    bool IsUnique,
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
    string Columns,
    string? ReferencedTable = null);

public sealed record SchemaTreeRelation(
    TableName Table,
    DbObjectKind Kind,
    IReadOnlyList<TableKeyInfo> Keys,
    IReadOnlyList<IndexInfo> Indexes);

public sealed record SchemaTreeGroup(
    string Schema,
    DbObjectKind Kind,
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

        return objects
            .GroupBy(item => (item.Schema, item.Kind))
            .OrderBy(group => group.Key.Schema, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Kind)
            .Select(group => new SchemaTreeGroup(
                group.Key.Schema,
                group.Key.Kind,
                group.OrderBy(item => item.Name, StringComparer.Ordinal).Select(BuildRelation).ToArray()))
            .ToArray();

        SchemaTreeRelation BuildRelation(SchemaObject item)
        {
            var relationKeys = keyLookup[(item.Schema, item.Name)]
                .OrderBy(key => key.Kind)
                .ThenBy(key => key.Name, StringComparer.Ordinal)
                .ToArray();
            var keyIndexes = relationKeys
                .Where(key => key.Kind != TableKeyKind.Foreign)
                .Select(key => key.Name)
                .ToHashSet(StringComparer.Ordinal);
            var ownIndexes = indexLookup[(item.Schema, item.Name)]
                .Where(index => !keyIndexes.Contains(index.Name))
                .OrderBy(index => index.Name, StringComparer.Ordinal)
                .ToArray();
            return new SchemaTreeRelation(new TableName(item.Schema, item.Name), item.Kind, relationKeys, ownIndexes);
        }
    }
}
