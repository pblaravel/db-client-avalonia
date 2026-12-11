using System.Text;

namespace BDClientPB.Core.Data;

public static class DelimitedText
{
    public static string Csv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) =>
        Write(headers, rows, ',');

    public static string Tsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) =>
        Write(headers, rows, '\t');

    public static string Write(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, char separator)
    {
        var builder = new StringBuilder();
        WriteRow(builder, headers, separator);
        foreach (var row in rows)
        {
            builder.Append('\n');
            WriteRow(builder, row, separator);
        }

        return builder.ToString();
    }

    private static void WriteRow(StringBuilder builder, IReadOnlyList<string> cells, char separator)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                builder.Append(separator);
            builder.Append(Escape(cells[i] ?? "", separator));
        }
    }

    public static string Escape(string value, char separator)
    {
        var mustQuote = value.Contains(separator) || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        if (!mustQuote)
            return value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
