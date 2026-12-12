using System.Globalization;

namespace BDClientPB.Core.Data;

public static class ValueFormatter
{
    public const int MaxTextLength = 2000;
    public const int MaxPreviewLength = 100_000;

    public static string Format(object? value) => FormatLimited(value, MaxTextLength);

    public static string FormatPreview(object? value) => FormatLimited(value, MaxPreviewLength);

    private static string FormatLimited(object? value, int maxLength)
    {
        switch (value)
        {
            case null or DBNull:
                return "NULL";
            case bool boolean:
                return boolean ? "true" : "false";
            case byte[] bytes:
                if (bytes.Length > 32)
                    return $"bytea ({bytes.Length} bytes)";
                return bytes.Length == 0 ? "" : "\\x" + Convert.ToHexString(bytes).ToLowerInvariant();
            case DateTime dateTime:
                return dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            case DateTimeOffset dateTimeOffset:
                return dateTimeOffset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
            case DateOnly date:
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            case TimeOnly time:
                return time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            case Array array:
                return Limit(FormatArray(array, maxLength), maxLength);
            default:
                return Limit(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "", maxLength);
        }
    }

    public static int Compare(object? left, object? right)
    {
        if (left is null && right is null)
            return 0;
        if (left is null)
            return 1;
        if (right is null)
            return -1;
        if (left is IComparable comparable && left.GetType() == right.GetType())
            return comparable.CompareTo(right);
        return string.Compare(Format(left), Format(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatArray(Array array, int maxLength)
    {
        var parts = new string[array.Length];
        for (var i = 0; i < array.Length; i++)
            parts[i] = FormatLimited(array.GetValue(i), maxLength);
        return "{" + string.Join(",", parts) + "}";
    }

    private static string Limit(string text, int maxLength)
    {
        if (maxLength < 1 || text.Length <= maxLength)
            return text;
        return text[..maxLength] + "…";
    }
}
