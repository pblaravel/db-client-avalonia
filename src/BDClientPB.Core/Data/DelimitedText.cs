using System.Text;

namespace BDClientPB.Core.Data;

public static class DelimitedText
{
    public static string Csv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows) =>
        Write(headers, rows, ',', quoteEmpty: true);

    public static string Tsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows) =>
        Write(headers, rows, '\t', quoteEmpty: false);

    private static string Write(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, char separator, bool quoteEmpty)
    {
        var builder = new StringBuilder();
        WriteRow(builder, headers, separator, quoteEmpty);
        foreach (var row in rows)
        {
            builder.Append('\n');
            WriteRow(builder, row, separator, quoteEmpty);
        }

        return builder.ToString();
    }

    private static void WriteRow(StringBuilder builder, IReadOnlyList<string?> cells, char separator, bool quoteEmpty)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                builder.Append(separator);
            if (cells[i] is { } text)
                WriteCell(builder, text, separator, quoteEmpty);
        }
    }

    private static void WriteCell(StringBuilder builder, string text, char separator, bool quoteEmpty)
    {
        var mustQuote = text.Length == 0 ? quoteEmpty : text.AsSpan().IndexOfAny([separator, '"', '\n', '\r']) >= 0;
        if (!mustQuote)
        {
            builder.Append(text);
            return;
        }

        builder.Append('"').Append(text.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }
}
