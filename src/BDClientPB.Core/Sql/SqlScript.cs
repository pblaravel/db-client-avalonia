namespace BDClientPB.Core.Sql;

public static class SqlScript
{
    private const int LeadingWordCount = 2;

    public static bool EndsTransaction(string sql) => LeadingWords(sql).Any(words => words
        is ["COMMIT" or "END" or "ROLLBACK" or "ABORT", ..]
        or ["PREPARE", "TRANSACTION"]);

    public static bool ChangesSchema(string sql) => LeadingWords(sql).Any(words => words
        is ["CREATE" or "ALTER" or "DROP", ..]);

    private static IEnumerable<IReadOnlyList<string>> LeadingWords(string sql)
    {
        var words = new List<string>(LeadingWordCount);
        for (var position = 0; position < sql.Length;)
        {
            var current = sql[position];
            if (current == ';')
            {
                yield return words;
                words = new List<string>(LeadingWordCount);
                position++;
            }
            else if (IsWordStart(current))
            {
                var end = WordEnd(sql, position);
                var word = sql[position..end];
                position = end;
                if (end < sql.Length && sql[end] == '\'' && word is "e" or "E")
                    position = SkipQuoted(sql, end, backslashEscapes: true);
                else if (words.Count < LeadingWordCount)
                    words.Add(word.ToUpperInvariant());
            }
            else
            {
                position = SkipToken(sql, position);
            }
        }

        yield return words;
    }

    private static int SkipToken(string sql, int position) => sql[position] switch
    {
        '\'' or '"' => SkipQuoted(sql, position, backslashEscapes: false),
        '$' => SkipDollarQuoted(sql, position),
        '-' when StartsWith(sql, position, "--") => SkipLine(sql, position),
        '/' when StartsWith(sql, position, "/*") => SkipComment(sql, position),
        _ => position + 1,
    };

    private static int SkipQuoted(string sql, int position, bool backslashEscapes)
    {
        var quote = sql[position];
        for (var i = position + 1; i < sql.Length; i++)
        {
            if (backslashEscapes && sql[i] == '\\')
                i++;
            else if (sql[i] == quote && i + 1 < sql.Length && sql[i + 1] == quote)
                i++;
            else if (sql[i] == quote)
                return i + 1;
        }

        return sql.Length;
    }

    private static int SkipDollarQuoted(string sql, int position)
    {
        var end = position + 1;
        if (end < sql.Length && IsWordStart(sql[end]))
            end = WordEnd(sql, end, allowDollar: false);
        if (end >= sql.Length || sql[end] != '$')
            return position + 1;

        var tag = sql[position..(end + 1)];
        var close = sql.IndexOf(tag, end + 1, StringComparison.Ordinal);
        return close < 0 ? sql.Length : close + tag.Length;
    }

    private static int SkipLine(string sql, int position)
    {
        var end = sql.AsSpan(position).IndexOfAny('\n', '\r');
        return end < 0 ? sql.Length : position + end;
    }

    private static int SkipComment(string sql, int position)
    {
        var depth = 0;
        for (var i = position; i < sql.Length; i++)
        {
            if (StartsWith(sql, i, "/*"))
            {
                depth++;
                i++;
            }
            else if (StartsWith(sql, i, "*/"))
            {
                depth--;
                i++;
                if (depth == 0)
                    return i + 1;
            }
        }

        return sql.Length;
    }

    private static int WordEnd(string sql, int position, bool allowDollar = true)
    {
        while (position < sql.Length && (IsWordStart(sql[position]) || char.IsAsciiDigit(sql[position]) || (allowDollar && sql[position] == '$')))
            position++;
        return position;
    }

    private static bool IsWordStart(char value) => char.IsAsciiLetter(value) || value == '_' || value > '\u007f';

    private static bool StartsWith(string sql, int position, string text) =>
        string.CompareOrdinal(sql, position, text, 0, text.Length) == 0;
}
