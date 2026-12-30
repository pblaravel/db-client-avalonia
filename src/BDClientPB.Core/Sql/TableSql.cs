using System.Globalization;
using System.Text;

namespace BDClientPB.Core.Sql;

public static class TableSql
{
    public const int MaxPageSize = 2000;
    public const int FullBinaryLength = 256;

    private const string HexPrefix = @"\x";

    public static BuiltSql Page(TableRequest request, IReadOnlyList<ColumnRef> columns)
    {
        if (columns.Count == 0)
            throw new ArgumentException("У таблицы нет колонок.", nameof(columns));

        var sql = new Writer();
        sql.Append($"select {Cells(columns)} from {request.Table.ToSql()}");
        AppendFilter(sql, request.Filter, columns);
        AppendOrder(sql, request, columns);
        sql.Append($" limit {sql.Add(Number(Math.Clamp(request.Limit, 1, MaxPageSize)))}");
        sql.Append($" offset {sql.Add(Number(Math.Max(0, request.Offset)))}");
        return sql.Build();
    }

    public static BuiltSql Count(TableRequest request, IReadOnlyList<ColumnRef> columns)
    {
        var sql = new Writer();
        sql.Append($"select count(*) from {request.Table.ToSql()}");
        AppendFilter(sql, request.Filter, columns);
        return sql.Build();
    }

    public static BuiltSql Insert(TableName table, IReadOnlyList<ColumnValue> values, IReadOnlyList<ColumnRef> columns)
    {
        var sql = new Writer();
        sql.Append($"insert into {table.ToSql()}");
        if (values.Count == 0)
        {
            sql.Append(" default values");
        }
        else
        {
            sql.Append($" ({string.Join(", ", values.Select(value => SqlIdentifier.Quote(value.Column.Name)))})");
            sql.Append($" values ({string.Join(", ", values.Select(value => sql.Add(value.Text)))})");
        }

        sql.Append($" returning {Cells(columns)}");
        return sql.Build();
    }

    public static BuiltSql Update(
        TableName table,
        IReadOnlyList<ColumnValue> changes,
        IReadOnlyList<ColumnValue> key,
        IReadOnlyList<ColumnRef> columns)
    {
        if (changes.Count == 0)
            throw new ArgumentException("Нет изменённых колонок.", nameof(changes));

        var sql = new Writer();
        sql.Append($"update {table.ToSql()} set ");
        sql.Append(string.Join(", ", changes.Select(change => Assign(sql, change))));
        AppendKey(sql, key);
        sql.Append($" returning {Cells(columns)}");
        return sql.Build();
    }

    public static BuiltSql Delete(TableName table, IReadOnlyList<ColumnValue> key)
    {
        var sql = new Writer();
        sql.Append($"delete from {table.ToSql()}");
        AppendKey(sql, key);
        return sql.Build();
    }

    public static IReadOnlyList<ColumnRef> KeyColumns(IReadOnlyList<ColumnRef> columns) =>
        columns.Where(column => column.IsPrimaryKey).OrderBy(column => column.PrimaryKeyOrdinal).ToArray();

    public static bool IsFilterable(ColumnRef column) => column.Kind != DataTypeKind.Binary;

    public static bool IsSizeOnly(ColumnRef column, string? text) =>
        column.Kind == DataTypeKind.Binary && text is not null && !text.StartsWith(HexPrefix, StringComparison.Ordinal);

    private static string Cells(IReadOnlyList<ColumnRef> columns) => string.Join(", ", columns.Select(Cell));

    private static string Cell(ColumnRef column)
    {
        var name = SqlIdentifier.Quote(column.Name);
        return column.Kind == DataTypeKind.Binary && !column.IsPrimaryKey
            ? $@"case when octet_length({name}) > {FullBinaryLength} then octet_length({name}) || ' байт' else E'\\x' || encode({name}, 'hex') end"
            : name;
    }

    private static string Assign(Writer sql, ColumnValue value) =>
        $"{SqlIdentifier.Quote(value.Column.Name)} = {sql.Add(value.Text)}";

    private static void AppendKey(Writer sql, IReadOnlyList<ColumnValue> key)
    {
        if (key.Count == 0 || key.Any(value => value.Text is null))
            throw new ArgumentException("Нужны все значения первичного ключа.", nameof(key));

        sql.Append($" where {string.Join(" and ", key.Select(value => Assign(sql, value)))}");
    }

    private static void AppendFilter(Writer sql, string? filter, IReadOnlyList<ColumnRef> columns)
    {
        var text = filter?.Trim();
        var searched = columns.Where(IsFilterable).ToArray();
        if (string.IsNullOrEmpty(text) || searched.Length == 0)
            return;

        var pattern = sql.Add($"%{SqlIdentifier.EscapeLike(text)}%");
        sql.Append($" where ({string.Join(" or ", searched.Select(column => $"{SqlIdentifier.Quote(column.Name)}::text ilike {pattern}"))})");
    }

    private static void AppendOrder(Writer sql, TableRequest request, IReadOnlyList<ColumnRef> columns)
    {
        var chosen = columns.FirstOrDefault(column => column.Name == request.SortColumn);
        var terms = KeyColumns(columns)
            .Where(column => column != chosen)
            .Select(column => SqlIdentifier.Quote(column.Name))
            .ToList();
        if (chosen is not null)
            terms.Insert(0, SortTerm(chosen, request.SortDescending));
        if (terms.Count > 0)
            sql.Append($" order by {string.Join(", ", terms)}");
    }

    private static string SortTerm(ColumnRef column, bool descending)
    {
        var term = SqlIdentifier.Quote(column.Name) + (DataTypes.HasOrdering(column.DataType) ? "" : "::text");
        if (!descending)
            return term;
        return term + (column.IsNullable ? " desc nulls last" : " desc");
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class Writer
    {
        private readonly StringBuilder _text = new();
        private readonly List<string?> _parameters = [];

        public void Append(string text) => _text.Append(text);

        public string Add(string? value)
        {
            _parameters.Add(value);
            return "$" + Number(_parameters.Count);
        }

        public BuiltSql Build() => new(_text.ToString(), _parameters);
    }
}
