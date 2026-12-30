using System.Text.RegularExpressions;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Data;

public static partial class DefaultValueText
{
    private const string NextNumber = "следующий номер";

    public static string Describe(ColumnRef column)
    {
        if (column.Generation == ColumnGeneration.Computed)
            return "вычислит сервер";
        if (column.Generation != ColumnGeneration.None)
            return NextNumber;

        var expression = column.DefaultExpression?.Trim() ?? "";
        if (expression.StartsWith("nextval(", StringComparison.Ordinal))
            return NextNumber;

        return expression switch
        {
            "now()" or "CURRENT_TIMESTAMP" or "LOCALTIMESTAMP" => "текущее время",
            "CURRENT_DATE" => "сегодняшняя дата",
            "gen_random_uuid()" or "uuid_generate_v4()" => "новый UUID",
            _ => Literal(expression),
        };
    }

    private static string Literal(string expression)
    {
        var match = LiteralPattern().Match(expression);
        if (!match.Success)
            return expression;

        var text = match.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal);
        return text.Length == 0 ? "пустая строка" : text;
    }

    [GeneratedRegex(@"^'((?:[^']|'')*)'(?:::[\w\s.""\[\](),]+)?$")]
    private static partial Regex LiteralPattern();
}
