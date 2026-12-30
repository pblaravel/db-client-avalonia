namespace BDClientPB.Core.Sql;

public enum DbObjectKind
{
    Table,
    View,
}

public sealed record SchemaObject(string Schema, string Name, DbObjectKind Kind);

public sealed record TableName(string Schema, string Name)
{
    public string ToSql() => SqlIdentifier.Quote(Schema) + "." + SqlIdentifier.Quote(Name);

    public override string ToString() => $"{Schema}.{Name}";
}

public sealed record TableRequest(
    TableName Table,
    string? Filter,
    string? SortColumn,
    bool SortDescending,
    int Limit,
    long Offset);

public sealed record ColumnValue(ColumnRef Column, string? Text);

public readonly record struct RowCount(long Value, bool IsEstimate);

public sealed record BuiltSql(string Text, IReadOnlyList<string?> Parameters);

public sealed record QueryExecution
{
    public IReadOnlyList<ColumnRef> Columns { get; init; } = [];
    public IReadOnlyList<string?[]> Rows { get; init; } = [];
    public bool IsTruncated { get; init; }
    public bool HasMoreResults { get; init; }
    public int RowsAffected { get; init; }
    public string? Notice { get; init; }
    public TimeSpan Elapsed { get; init; }

    public bool HasResultSet => Columns.Count > 0;
}
