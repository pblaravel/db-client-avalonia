namespace BDClientPB.Core.Sql;

public static class SqlIdentifier
{
    public static string Quote(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
            throw new ArgumentException("Идентификатор пустой.", nameof(identifier));
        if (identifier.Contains('\0'))
            throw new ArgumentException("Идентификатор содержит недопустимый символ.", nameof(identifier));

        return "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    public static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
