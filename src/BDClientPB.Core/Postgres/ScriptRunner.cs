using System.Diagnostics;
using Npgsql;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

internal static class ScriptRunner
{
    private const int TimeoutSeconds = 60;

    public static async Task<QueryExecution> RunAsync(
        NpgsqlDataSource dataSource,
        string sql,
        int maxRows,
        bool readOnly,
        CancellationToken cancellationToken)
    {
        if (readOnly && SqlScript.EndsTransaction(sql))
            throw new InvalidOperationException("В режиме «Только чтение» нельзя завершать транзакцию: уберите COMMIT, ROLLBACK или END либо снимите флажок.");

        var started = Stopwatch.GetTimestamp();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var notices = new List<string>();
        connection.Notice += (_, args) => notices.Add(args.Notice.MessageText);

        await using var transaction = readOnly
            ? await BeginReadOnlyAsync(connection, cancellationToken).ConfigureAwait(false)
            : null;
        await using var command = new NpgsqlCommand(sql, connection, transaction)
        {
            CommandTimeout = TimeoutSeconds,
            AllResultTypesAreUnknown = true,
        };
        var result = await ReadAsync(command, Math.Max(1, maxRows), stopAtLimit: readOnly, cancellationToken).ConfigureAwait(false);
        return result with
        {
            Notice = notices.Count == 0 ? null : string.Join("\n", notices),
            Elapsed = Stopwatch.GetElapsedTime(started),
        };
    }

    private static async Task<NpgsqlTransaction> BeginReadOnlyAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("set transaction read only; select 1", connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return transaction;
    }

    private static async Task<QueryExecution> ReadAsync(NpgsqlCommand command, int maxRows, bool stopAtLimit, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        QueryExecution? shown = null;
        var hasMoreResults = false;
        do
        {
            if (reader.FieldCount == 0)
                continue;

            if (shown is not null)
            {
                hasMoreResults = true;
                continue;
            }

            shown = await ReadRowsAsync(reader, maxRows, cancellationToken).ConfigureAwait(false);
            if (shown.IsTruncated && stopAtLimit)
            {
                command.Cancel();
                return shown;
            }
        }
        while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

        return (shown ?? new QueryExecution()) with
        {
            HasMoreResults = hasMoreResults,
            RowsAffected = Math.Max(0, reader.RecordsAffected),
        };
    }

    private static async Task<QueryExecution> ReadRowsAsync(NpgsqlDataReader reader, int maxRows, CancellationToken cancellationToken)
    {
        var columns = Enumerable.Range(0, reader.FieldCount)
            .Select(i => new ColumnRef(reader.GetName(i), reader.GetDataTypeName(i), true, false, 0))
            .ToArray();
        var rows = new List<string?[]>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
                return new QueryExecution { Columns = columns, Rows = rows, IsTruncated = true };
            rows.Add(TextRow.Read(reader, columns));
        }

        return new QueryExecution { Columns = columns, Rows = rows };
    }
}
