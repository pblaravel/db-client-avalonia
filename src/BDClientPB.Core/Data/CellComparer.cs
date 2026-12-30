using System.Globalization;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Data;

public sealed class CellComparer(DataTypeKind kind, bool descending) : IComparer<string?>
{
    public int Compare(string? left, string? right)
    {
        if (left is null || right is null)
            return (left is null).CompareTo(right is null);

        var order = kind == DataTypeKind.Number ? CompareNumbers(left, right) : CompareText(left, right);
        return descending ? -order : order;
    }

    private static int CompareNumbers(string left, string right)
    {
        if (decimal.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var exactLeft)
            && decimal.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var exactRight))
            return exactLeft.CompareTo(exactRight);
        if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var wideLeft)
            && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var wideRight))
            return wideLeft.CompareTo(wideRight);
        return CompareText(left, right);
    }

    private static int CompareText(string left, string right) =>
        string.Compare(left, right, StringComparison.CurrentCultureIgnoreCase);
}
