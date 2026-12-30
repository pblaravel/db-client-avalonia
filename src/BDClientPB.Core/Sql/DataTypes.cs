using System.Text.RegularExpressions;

namespace BDClientPB.Core.Sql;

public enum DataTypeKind
{
    Other,
    Text,
    Number,
    Boolean,
    DateTime,
    Json,
    Binary,
    Array,
}

public static partial class DataTypes
{
    private static readonly HashSet<string> WithoutOrdering = new(StringComparer.Ordinal)
    {
        "json", "xml", "point", "line", "lseg", "box", "path", "polygon", "circle",
    };

    public static DataTypeKind Classify(string dataType)
    {
        var name = BaseName(dataType);
        if (name.EndsWith("[]", StringComparison.Ordinal))
            return DataTypeKind.Array;

        return name switch
        {
            "text" or "character varying" or "character" or "char" or "\"char\"" or "name" or "citext" => DataTypeKind.Text,
            "smallint" or "integer" or "bigint" or "numeric" or "real" or "double precision" or "money" or "oid" => DataTypeKind.Number,
            "boolean" => DataTypeKind.Boolean,
            "date" or "interval" or "time without time zone" or "time with time zone"
                or "timestamp without time zone" or "timestamp with time zone" => DataTypeKind.DateTime,
            "json" or "jsonb" => DataTypeKind.Json,
            "bytea" => DataTypeKind.Binary,
            _ => name.StartsWith("interval ", StringComparison.Ordinal) ? DataTypeKind.DateTime : DataTypeKind.Other,
        };
    }

    public static bool HasOrdering(string dataType) =>
        !WithoutOrdering.Contains(BaseName(dataType).Replace("[]", "", StringComparison.Ordinal));

    public static int? MaxLength(string dataType)
    {
        if (!dataType.StartsWith("character", StringComparison.Ordinal) || dataType.EndsWith(']'))
            return null;

        var open = dataType.IndexOf('(');
        var close = dataType.IndexOf(')');
        return open > 0 && close > open && int.TryParse(dataType.AsSpan(open + 1, close - open - 1), out var length) ? length : null;
    }

    public static string ShortName(string dataType)
    {
        var name = dataType.Replace("character varying", "varchar", StringComparison.Ordinal)
            .Replace("character(", "char(", StringComparison.Ordinal)
            .Replace("bit varying", "varbit", StringComparison.Ordinal);
        return TimeZonePattern().Replace(name, match =>
            match.Groups["type"].Value + (match.Groups["with"].Success ? "tz" : "") + match.Groups["precision"].Value);
    }

    [GeneratedRegex(@"(?<type>timestamp|time)(?<precision>\(\d\))? (?:(?<with>with)|without) time zone")]
    private static partial Regex TimeZonePattern();

    private static string BaseName(string dataType)
    {
        var name = dataType;
        var open = name.IndexOf('(');
        var close = open < 0 ? -1 : name.IndexOf(')', open);
        if (close > open)
            name = name.Remove(open, close - open + 1);

        return name[(name.LastIndexOf('.') + 1)..];
    }
}
