using Npgsql;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

internal static class TextRow
{
    public static string?[] Read(NpgsqlDataReader reader, IReadOnlyList<ColumnRef> columns)
    {
        var values = new string?[columns.Count];
        for (var i = 0; i < values.Length; i++)
        {
            if (!reader.IsDBNull(i))
                values[i] = Normalize(reader.GetString(i), columns[i].Kind);
        }

        return values;
    }

    private static string Normalize(string text, DataTypeKind kind) => (kind, text) switch
    {
        (DataTypeKind.Boolean, "t") => "true",
        (DataTypeKind.Boolean, "f") => "false",
        _ => text,
    };
}
