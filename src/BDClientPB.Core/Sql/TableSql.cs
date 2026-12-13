using System.Text;
using System.Text.RegularExpressions;

namespace BDClientPB.Core.Sql;

public enum DbObjectKind
{
    Table,
    View,
}

public sealed record SchemaObject(string Schema, string Name, DbObjectKind Kind);

public sealed record ColumnRef(
    string Name,
    string DataType,
    bool IsNullable,
    bool IsPrimaryKey,
    int PrimaryKeyOrdinal,
    string? DefaultExpression = null);

public sealed record TableRequest(
    string Schema,
    string Table,
    string? Filter,
    string? SortColumn,
    bool SortDescending,
    int Limit,
    long Offset);

public sealed record TableRead(
    string Schema,
    string Table,
    IReadOnlyList<ColumnRef> Columns,
    string? Filter,
    string? SortColumn,
    bool SortDescending,
    int Limit,
    long Offset);

public sealed record SqlParameter(string Name, object Value);

public sealed record InsertAssignment(string Column, string DataType, bool IsNull, string? Text);

public sealed record BuiltSql(string Text, IReadOnlyList<SqlParameter> Parameters);

public sealed class TableSlice
{
    public required IReadOnlyList<ColumnRef> Columns { get; init; }
    public required IReadOnlyList<object?[]> Rows { get; init; }
    public long? TotalCount { get; init; }
    public bool TotalIsEstimate { get; init; }
    public bool FilterIgnored { get; init; }
}

public sealed class QueryExecution
{
    public bool HasResultSet { get; init; }
    public IReadOnlyList<ColumnRef> Columns { get; init; } = [];
    public IReadOnlyList<object?[]> Rows { get; init; } = [];
    public bool Truncated { get; init; }
    public bool HasMoreResults { get; set; }
    public int RowsAffected { get; init; }
    public string? Notice { get; set; }
    public TimeSpan Elapsed { get; set; }
}

public static class TableSql
{
    public const int MaxPageSize = 2000;
    public const long EstimateThreshold = 250_000;

    public static BuiltSql Page(TableRead read)
    {
        var columns = RequireColumns(read);
        var parameters = new List<SqlParameter>();
        var sql = new StringBuilder();
        sql.Append("select ");
        sql.Append(string.Join(", ", columns.Select(column => SqlIdentifier.Quote(column.Name))));
        sql.Append(" from ");
        AppendTarget(sql, read);
        AppendWhere(sql, read, parameters);
        AppendOrder(sql, read);
        sql.Append(" limit @lim offset @off");
        parameters.Add(new SqlParameter("lim", Math.Clamp(read.Limit, 1, MaxPageSize)));
        parameters.Add(new SqlParameter("off", Math.Max(0, read.Offset)));
        return new BuiltSql(sql.ToString(), parameters);
    }

    public static BuiltSql Count(TableRead read)
    {
        RequireColumns(read);
        var parameters = new List<SqlParameter>();
        var sql = new StringBuilder("select count(*) from ");
        AppendTarget(sql, read);
        AppendWhere(sql, read, parameters);
        return new BuiltSql(sql.ToString(), parameters);
    }

    public static string Delete(string schema, string table, IReadOnlyList<string> keyColumns)
    {
        if (keyColumns.Count == 0)
            throw new ArgumentException("Для удаления нужен первичный ключ.", nameof(keyColumns));

        var sql = new StringBuilder();
        sql.Append("delete from ");
        sql.Append(SqlIdentifier.Quote(schema));
        sql.Append('.');
        sql.Append(SqlIdentifier.Quote(table));
        sql.Append(" where ");
        for (var i = 0; i < keyColumns.Count; i++)
        {
            if (i > 0)
                sql.Append(" and ");
            sql.Append(SqlIdentifier.Quote(keyColumns[i]));
            sql.Append(" = @k");
            sql.Append(i);
        }

        return sql.ToString();
    }

    public static bool IsFilterable(ColumnRef column) =>
        !column.DataType.Contains("bytea", StringComparison.OrdinalIgnoreCase);

    public static BuiltSql Insert(string schema, string table, IReadOnlyList<InsertAssignment> assignments)
    {
        var target = SqlIdentifier.Quote(schema) + "." + SqlIdentifier.Quote(table);
        if (assignments.Count == 0)
            return new BuiltSql("insert into " + target + " default values", []);

        var columns = new StringBuilder();
        var values = new StringBuilder();
        var parameters = new List<SqlParameter>();
        for (var i = 0; i < assignments.Count; i++)
        {
            var assignment = assignments[i];
            if (!IsSafeTypeName(assignment.DataType))
                throw new ArgumentException($"Тип «{assignment.DataType}» нельзя подставить в INSERT.", nameof(assignments));

            if (i > 0)
            {
                columns.Append(", ");
                values.Append(", ");
            }

            columns.Append(SqlIdentifier.Quote(assignment.Column));
            values.Append("cast(@v");
            values.Append(i);
            values.Append(" as ");
            values.Append(assignment.DataType);
            values.Append(')');
            parameters.Add(new SqlParameter("v" + i, assignment.IsNull ? DBNull.Value : assignment.Text ?? ""));
        }

        return new BuiltSql(
            "insert into " + target + " (" + columns + ") values (" + values + ")",
            parameters);
    }

    internal static bool IsSafeTypeName(string dataType) => SafeTypeName.IsMatch(dataType);

    private static readonly Regex SafeTypeName = new(
        @"^(?:[A-Za-z_][A-Za-z0-9_]*)(?:\s+[A-Za-z_][A-Za-z0-9_]*){0,4}(?:\(\d+(?:\s*,\s*\d+)?\))?(?:\[\])*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static IReadOnlyList<ColumnRef> RequireColumns(TableRead read)
    {
        if (read.Columns.Count == 0)
            throw new ArgumentException("У отношения нет колонок.", nameof(read));
        return read.Columns;
    }

    private static void AppendTarget(StringBuilder sql, TableRead read)
    {
        sql.Append(SqlIdentifier.Quote(read.Schema));
        sql.Append('.');
        sql.Append(SqlIdentifier.Quote(read.Table));
    }

    private static void AppendWhere(StringBuilder sql, TableRead read, List<SqlParameter> parameters)
    {
        var filter = read.Filter?.Trim();
        if (string.IsNullOrEmpty(filter))
            return;

        var columns = read.Columns.Where(IsFilterable).ToList();
        if (columns.Count == 0)
            return;

        parameters.Add(new SqlParameter("q", "%" + SqlIdentifier.EscapeLike(filter) + "%"));
        sql.Append(" where (");
        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
                sql.Append(" or ");
            sql.Append(SqlIdentifier.Quote(columns[i].Name));
            sql.Append("::text ilike @q escape '\\'");
        }

        sql.Append(')');
    }

    private static void AppendOrder(StringBuilder sql, TableRead read)
    {
        var order = new List<ColumnRef>();
        var chosen = read.Columns.FirstOrDefault(column => column.Name == read.SortColumn);
        if (chosen is not null)
            order.Add(chosen);
        else if (read.Columns.FirstOrDefault(column => column.IsPrimaryKey) is { } primary)
            order.Add(primary);
        else
            order.Add(read.Columns[0]);

        foreach (var key in read.Columns.Where(column => column.IsPrimaryKey).OrderBy(column => column.PrimaryKeyOrdinal))
        {
            if (order.All(column => column.Name != key.Name))
                order.Add(key);
        }

        sql.Append(" order by ");
        sql.Append(string.Join(", ", order.Select(column =>
        {
            var direction = read.SortDescending && column.Name == read.SortColumn ? "desc" : "asc";
            return SqlIdentifier.Quote(column.Name) + " " + direction + " nulls last";
        })));
    }
}
