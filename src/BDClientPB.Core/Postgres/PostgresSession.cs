using System.Diagnostics;
using Npgsql;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

public sealed class PostgresSession : IDisposable, IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    private PostgresSession(NpgsqlDataSource dataSource, string serverVersion, string currentUser, string databaseName)
    {
        _dataSource = dataSource;
        ServerVersion = serverVersion;
        CurrentUser = currentUser;
        DatabaseName = databaseName;
    }

    public string ServerVersion { get; }
    public string CurrentUser { get; }
    public string DatabaseName { get; }

    public static async Task<PostgresSession> OpenAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        var dataSource = new NpgsqlDataSourceBuilder(ConnectionStrings.Build(profile, password)).Build();
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(
                "select current_setting('server_version'), current_user, current_database()",
                connection)
            {
                CommandTimeout = 15,
            };
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Сервер не вернул сведения о подключении.");

            var version = reader.GetString(0).Split(' ', 2)[0];
            if (!version.StartsWith("PostgreSQL", StringComparison.OrdinalIgnoreCase))
                version = "PostgreSQL " + version;
            return new PostgresSession(dataSource, version, reader.GetString(1), reader.GetString(2));
        }
        catch
        {
            await dataSource.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<SchemaObject>> LoadCatalogAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            select n.nspname,
                   c.relname,
                   case when c.relkind in ('v', 'm') then 'view' else 'table' end
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p', 'v', 'm', 'f')
              and n.nspname <> 'pg_catalog'
              and n.nspname <> 'information_schema'
              and n.nspname not like 'pg_toast%'
              and n.nspname not like 'pg_temp%'
            order by n.nspname, 3, c.relname
            """;

        var objects = new List<SchemaObject>();
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var kind = reader.GetString(2) == "view" ? DbObjectKind.View : DbObjectKind.Table;
            objects.Add(new SchemaObject(reader.GetString(0), reader.GetString(1), kind));
        }

        return objects;
    }

    public async Task<IReadOnlyList<IndexInfo>> LoadIndexesAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            select n.nspname,
                   t.relname,
                   ic.relname,
                   ix.indisunique,
                   ix.indisprimary,
                   case
                       when exists (
                           select 1
                           from generate_subscripts(ix.indkey, 1) as k
                           where ix.indkey[k] = 0
                       )
                       then pg_catalog.pg_get_indexdef(ix.indexrelid)
                       else coalesce((
                           select string_agg(pg_catalog.pg_get_indexdef(ix.indexrelid, k, true), ', ' order by k)
                           from generate_subscripts(ix.indkey, 1) as k
                       ), '')
                   end
            from pg_catalog.pg_index ix
            join pg_catalog.pg_class t on t.oid = ix.indrelid
            join pg_catalog.pg_class ic on ic.oid = ix.indexrelid
            join pg_catalog.pg_namespace n on n.oid = t.relnamespace
            where t.relkind in ('r', 'p', 'm', 'f')
              and n.nspname <> 'pg_catalog'
              and n.nspname <> 'information_schema'
              and n.nspname not like 'pg_toast%'
              and n.nspname not like 'pg_temp%'
            order by n.nspname, t.relname, ic.relname
            """;

        var indexes = new List<IndexInfo>();
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            indexes.Add(new IndexInfo(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.GetBoolean(4),
                reader.GetString(5)));
        }

        return indexes;
    }

    public async Task<IReadOnlyList<TableKeyInfo>> LoadKeysAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            select n.nspname,
                   t.relname,
                   c.conname,
                   c.contype::text,
                   coalesce((
                       select string_agg(a.attname::text, ', ' order by k.ord)
                       from unnest(c.conkey) with ordinality as k(attnum, ord)
                       join pg_catalog.pg_attribute a
                         on a.attrelid = t.oid
                        and a.attnum = k.attnum
                        and not a.attisdropped
                   ), '')
            from pg_catalog.pg_constraint c
            join pg_catalog.pg_class t on t.oid = c.conrelid
            join pg_catalog.pg_namespace n on n.oid = t.relnamespace
            where c.contype in ('p', 'u', 'f')
              and t.relkind in ('r', 'p', 'f')
              and n.nspname <> 'pg_catalog'
              and n.nspname <> 'information_schema'
              and n.nspname not like 'pg_toast%'
              and n.nspname not like 'pg_temp%'
            order by n.nspname, t.relname, c.conname
            """;

        var keys = new List<TableKeyInfo>();
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!TryMapKey(reader.GetString(3), out var kind))
                continue;
            keys.Add(new TableKeyInfo(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                kind,
                reader.GetString(4)));
        }

        return keys;
    }

    private static bool TryMapKey(string contype, out TableKeyKind kind)
    {
        switch (contype)
        {
            case "p":
                kind = TableKeyKind.Primary;
                return true;
            case "u":
                kind = TableKeyKind.Unique;
                return true;
            case "f":
                kind = TableKeyKind.Foreign;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public async Task<TableSlice> LoadTableAsync(TableRequest request, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var columns = await LoadColumnsAsync(connection, request.Schema, request.Table, cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            throw new InvalidOperationException($"«{request.Schema}.{request.Table}» не найдена или в ней нет колонок.");

        var read = new TableRead(
            request.Schema,
            request.Table,
            columns,
            request.Filter,
            request.SortColumn,
            request.SortDescending,
            request.Limit,
            request.Offset);
        var filterIgnored = !string.IsNullOrWhiteSpace(request.Filter) && columns.All(column => !TableSql.IsFilterable(column));

        var countTask = ReadCountAsync(read, cancellationToken);
        var pageSql = TableSql.Page(read);
        List<object?[]> rows;
        Exception? pageError = null;
        try
        {
            rows = await ReadPageAsync(pageSql, columns.Count, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            pageError = exception;
            rows = [];
        }

        long? total = null;
        var estimate = false;
        try
        {
            (total, estimate) = await countTask.ConfigureAwait(false);
        }
        catch (Exception exception) when (pageError is not null || DbErrors.IsTimeout(exception))
        {
            total = null;
        }

        if (pageError is not null)
            throw pageError;

        return new TableSlice
        {
            Columns = columns,
            Rows = rows,
            TotalCount = total,
            TotalIsEstimate = estimate,
            FilterIgnored = filterIgnored,
        };
    }

    public async Task<IReadOnlyList<ColumnRef>> LoadStructureAsync(string schema, string table, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var columns = await LoadColumnsAsync(connection, schema, table, cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            throw new InvalidOperationException($"«{schema}.{table}» не найдена или в ней нет колонок.");
        return columns;
    }

    public async Task<int> InsertAsync(
        string schema,
        string table,
        IReadOnlyList<InsertAssignment> assignments,
        CancellationToken cancellationToken)
    {
        var sql = TableSql.Insert(schema, table, assignments);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql.Text, connection) { CommandTimeout = 30 };
        foreach (var parameter in sql.Parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteAsync(
        string schema,
        string table,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<IReadOnlyList<object?>> keys,
        CancellationToken cancellationToken)
    {
        if (keyColumns.Count == 0 || keys.Count == 0)
            return 0;

        var sql = TableSql.Delete(schema, table, keyColumns);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var affected = 0;
        foreach (var key in keys)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 30 };
            for (var i = 0; i < keyColumns.Count; i++)
            {
                var value = key[i] ?? throw new InvalidOperationException("В первичном ключе пустое значение.");
                command.Parameters.AddWithValue("k" + i, value);
            }

            affected += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return affected;
    }

    public async Task<QueryExecution> ExecuteAsync(
        string sql,
        int maxRows,
        CancellationToken cancellationToken,
        bool readOnly = false)
    {
        if (maxRows < 1)
            maxRows = 1;

        var started = Stopwatch.GetTimestamp();
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var notices = new List<string>();
        connection.Notice += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Notice.MessageText))
                notices.Add(args.Notice.MessageText);
        };

        NpgsqlTransaction? transaction = null;
        try
        {
            if (readOnly)
            {
                transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using var mode = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction)
                {
                    CommandTimeout = 15,
                };
                await mode.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            QueryExecution result;
            await using (var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 60 })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                QueryExecution? grid = null;
                do
                {
                    if (reader.FieldCount == 0)
                        continue;
                    if (grid is not null)
                    {
                        grid.HasMoreResults = true;
                        break;
                    }

                    grid = await ReadResultAsync(reader, maxRows, cancellationToken).ConfigureAwait(false);
                }
                while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

                var notice = notices.Count == 0 ? null : string.Join("\n", notices);
                if (grid is null)
                {
                    result = new QueryExecution
                    {
                        HasResultSet = false,
                        RowsAffected = reader.RecordsAffected,
                        Notice = notice,
                    };
                }
                else
                {
                    grid.Notice = notice;
                    result = grid;
                }
            }

            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            result.Elapsed = Stopwatch.GetElapsedTime(started);
            return result;
        }
        catch
        {
            if (transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception rollback)
                {
                    Trace.WriteLine("Rollback failed: " + rollback.Message);
                }
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void Dispose() => _dataSource.Dispose();

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    private async Task<(long? Total, bool Estimate)> ReadCountAsync(TableRead read, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(read.Filter))
        {
            var estimate = await ReadEstimateAsync(read.Schema, read.Table, cancellationToken).ConfigureAwait(false);
            if (estimate > TableSql.EstimateThreshold)
                return (estimate, true);
        }

        var countSql = TableSql.Count(read);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(countSql.Text, connection) { CommandTimeout = 20 };
        AddParameters(command, countSql);
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return (Convert.ToInt64(scalar), false);
    }

    private async Task<long> ReadEstimateAsync(string schema, string table, CancellationToken cancellationToken)
    {
        const string sql = """
            select case when c.reltuples < 0 then 0 else c.reltuples::bigint end
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where n.nspname = @schema and c.relname = @table
            """;
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 15 };
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", table);
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is null or DBNull ? 0 : Convert.ToInt64(scalar);
    }

    private async Task<List<object?[]>> ReadPageAsync(BuiltSql sql, int width, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql.Text, connection) { CommandTimeout = 30 };
        AddParameters(command, sql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<object?[]>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var values = new object?[width];
            for (var i = 0; i < width; i++)
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(values);
        }

        return rows;
    }

    private static async Task<QueryExecution> ReadResultAsync(NpgsqlDataReader reader, int maxRows, CancellationToken cancellationToken)
    {
        var columns = new ColumnRef[reader.FieldCount];
        for (var i = 0; i < reader.FieldCount; i++)
            columns[i] = new ColumnRef(reader.GetName(i), reader.GetDataTypeName(i), true, false, 0);

        var rows = new List<object?[]>();
        while (rows.Count < maxRows && await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var values = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(values);
        }

        var truncated = rows.Count == maxRows && await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new QueryExecution
        {
            HasResultSet = true,
            Columns = columns,
            Rows = rows,
            Truncated = truncated,
            RowsAffected = reader.RecordsAffected,
        };
    }

    private static async Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        CancellationToken cancellationToken)
    {
        const string columnsSql = """
            select a.attname,
                   pg_catalog.format_type(a.atttypid, a.atttypmod),
                   a.attnotnull,
                   pg_catalog.pg_get_expr(d.adbin, d.adrelid)
            from pg_catalog.pg_attribute a
            join pg_catalog.pg_class c on c.oid = a.attrelid
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            left join pg_catalog.pg_attrdef d on d.adrelid = a.attrelid and d.adnum = a.attnum
            where n.nspname = @schema
              and c.relname = @table
              and a.attnum > 0
              and not a.attisdropped
            order by a.attnum
            """;
        const string keySql = """
            select a.attname
            from pg_catalog.pg_index i
            join pg_catalog.pg_class c on c.oid = i.indrelid
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            join lateral generate_subscripts(i.indkey, 1) as k(ord) on true
            join pg_catalog.pg_attribute a on a.attrelid = c.oid and a.attnum = i.indkey[k.ord]
            where i.indisprimary
              and n.nspname = @schema
              and c.relname = @table
              and a.attnum > 0
            order by k.ord
            """;

        var keys = new List<string>();
        await using (var keyCommand = new NpgsqlCommand(keySql, connection) { CommandTimeout = 15 })
        {
            keyCommand.Parameters.AddWithValue("schema", schema);
            keyCommand.Parameters.AddWithValue("table", table);
            await using var reader = await keyCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                keys.Add(reader.GetString(0));
        }

        var columns = new List<ColumnRef>();
        await using var command = new NpgsqlCommand(columnsSql, connection) { CommandTimeout = 15 };
        command.Parameters.AddWithValue("schema", schema);
        command.Parameters.AddWithValue("table", table);
        await using var columnReader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await columnReader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = columnReader.GetString(0);
            var ordinal = keys.IndexOf(name);
            columns.Add(new ColumnRef(
                name,
                columnReader.GetString(1),
                !columnReader.GetBoolean(2),
                ordinal >= 0,
                ordinal >= 0 ? ordinal + 1 : 0,
                columnReader.IsDBNull(3) ? null : columnReader.GetString(3)));
        }

        return columns;
    }

    private static void AddParameters(NpgsqlCommand command, BuiltSql sql)
    {
        foreach (var parameter in sql.Parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
    }
}
