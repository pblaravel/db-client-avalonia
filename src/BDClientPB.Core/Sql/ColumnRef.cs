namespace BDClientPB.Core.Sql;

public enum ColumnGeneration
{
    None,
    IdentityByDefault,
    IdentityAlways,
    Computed,
}

public sealed record ColumnRef(
    string Name,
    string DataType,
    bool IsNullable,
    bool IsPrimaryKey,
    int PrimaryKeyOrdinal,
    string? DefaultExpression = null)
{
    public DataTypeKind Kind { get; } = DataTypes.Classify(DataType);
    public ColumnGeneration Generation { get; init; }
    public IReadOnlyList<string> EnumLabels { get; init; } = [];

    public bool IsWritable => Generation is ColumnGeneration.None or ColumnGeneration.IdentityByDefault;
    public bool HasDefault => Generation != ColumnGeneration.None || !string.IsNullOrWhiteSpace(DefaultExpression);
}
