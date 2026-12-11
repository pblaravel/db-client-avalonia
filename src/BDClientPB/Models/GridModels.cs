using CommunityToolkit.Mvvm.ComponentModel;
using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;

namespace BDClientPB.Models;

public partial class ColumnHeaderModel : ObservableObject
{
    public required string Name { get; init; }
    public required string DataType { get; init; }
    public bool IsPrimaryKey { get; init; }
    public int PrimaryKeyOrdinal { get; init; }
    [ObservableProperty] private string _sortMark = "";

    public string Badge => TypeBadges.For(DataType);

    public static ColumnHeaderModel From(ColumnRef column) => new()
    {
        Name = column.Name,
        DataType = column.DataType + (column.IsNullable ? " · null" : " · not null"),
        IsPrimaryKey = column.IsPrimaryKey,
        PrimaryKeyOrdinal = column.PrimaryKeyOrdinal,
    };
}

public static class TypeBadges
{
    public static string For(string dataType)
    {
        var type = dataType.ToLowerInvariant();
        if (type.Contains("bool"))
            return "B";
        if (type.Contains("json"))
            return "J";
        if (type.Contains("uuid"))
            return "U";
        if (type.Contains("interval") || type.Contains("date") || type.Contains("time"))
            return "D";
        if (type.Contains("[]"))
            return "[]";
        if (type.Contains("bytea"))
            return "X";
        if (type.Contains("int") || type.Contains("numeric") || type.Contains("decimal")
            || type.Contains("double") || type.Contains("real") || type.Contains("float")
            || type.Contains("money") || type.Contains("serial"))
            return "#";
        if (type.Contains("char") || type.Contains("text") || type.Contains("name")
            || type.Contains("xml") || type.Contains("citext"))
            return "T";
        return "•";
    }
}

public sealed class ResultRow
{
    public required int Index { get; init; }
    public required object?[] Raw { get; init; }
    public required string[] Text { get; init; }
    public required bool[] IsNull { get; init; }

    public static ResultRow Create(int index, object?[] raw)
    {
        var text = new string[raw.Length];
        var isNull = new bool[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            isNull[i] = raw[i] is null;
            text[i] = ValueFormatter.Format(raw[i]);
        }

        return new ResultRow
        {
            Index = index,
            Raw = raw,
            Text = text,
            IsNull = isNull,
        };
    }
}
