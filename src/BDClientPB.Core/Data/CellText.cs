namespace BDClientPB.Core.Data;

public static class CellText
{
    public const string Null = "NULL";
    public const int PreviewLength = 300;

    public static string Preview(string? value)
    {
        if (value is null)
            return Null;
        if (value.Length <= PreviewLength)
            return value.ReplaceLineEndings(" ");

        var length = char.IsHighSurrogate(value[PreviewLength - 1]) ? PreviewLength - 1 : PreviewLength;
        return value[..length].ReplaceLineEndings(" ") + "…";
    }
}
