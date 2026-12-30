using Npgsql;
using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

internal static class CatalogReader
{
    private const int TimeoutSeconds = 30;

    private const string UserSchemasOnly = """
        n.nspname <> 'pg_catalog'
              and n.nspname <> 'information_schema'
              and n.nspname not like 'pg\_toast%'
              and n.nspname not like 'pg\_temp%'
        """;

    public static Task<IReadOnlyList<SchemaObject>> LoadObjectsAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        const string sql = $"""
            select n.nspname,
                   c.relname,
                   c.relkind in ('v', 'm')
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p', 'v', 'm', 'f')
              and {UserSchemasOnly}
            order by n.nspname, 3, c.relname
            """;

        return ReadAsync(dataSource, sql, [], reader => new SchemaObject(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetBoolean(2) ? DbObjectKind.View : DbObjectKind.Table), cancellationToken);
    }

    public static Task<IReadOnlyList<IndexInfo>> LoadIndexesAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        const string sql = $"""
            select n.nspname,
                   t.relname,
                   ic.relname,
                   ix.indisunique,
                   coalesce((
                       select string_agg(pg_catalog.pg_get_indexdef(ix.indexrelid, k + 1, true), ', ' order by k)
                       from generate_subscripts(ix.indkey, 1) as k
                   ), '')
            from pg_catalog.pg_index ix
            join pg_catalog.pg_class t on t.oid = ix.indrelid
            join pg_catalog.pg_class ic on ic.oid = ix.indexrelid
            join pg_catalog.pg_namespace n on n.oid = t.relnamespace
            where t.relkind in ('r', 'p', 'm', 'f')
              and {UserSchemasOnly}
            order by n.nspname, t.relname, ic.relname
            """;

        return ReadAsync(dataSource, sql, [], reader => new IndexInfo(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3),
            reader.GetString(4)), cancellationToken);
    }

    public static Task<IReadOnlyList<TableKeyInfo>> LoadKeysAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        const string sql = $"""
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
                   ), ''),
                   case when c.contype = 'f' then c.confrelid::regclass::text end
            from pg_catalog.pg_constraint c
            join pg_catalog.pg_class t on t.oid = c.conrelid
            join pg_catalog.pg_namespace n on n.oid = t.relnamespace
            where c.contype in ('p', 'u', 'f')
              and t.relkind in ('r', 'p', 'f')
              and {UserSchemasOnly}
            order by n.nspname, t.relname, c.conname
            """;

        return ReadAsync(dataSource, sql, [], reader => new TableKeyInfo(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            ToKeyKind(reader.GetString(3)),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5)), cancellationToken);
    }

    public static Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(
        NpgsqlDataSource dataSource,
        Version engineVersion,
        TableName table,
        CancellationToken cancellationToken)
    {
        var identity = engineVersion.Major >= 10 ? "a.attidentity::text" : "''::text";
        var generated = engineVersion.Major >= 12 ? "a.attgenerated::text" : "''::text";
        var sql = $"""
            select a.attname,
                   pg_catalog.format_type(a.atttypid, a.atttypmod),
                   a.attnotnull,
                   coalesce(array_position(pk.conkey, a.attnum), 0),
                   pg_catalog.pg_get_expr(d.adbin, d.adrelid),
                   {identity},
                   {generated},
                   array(
                       select e.enumlabel::text
                       from pg_catalog.pg_enum e
                       where e.enumtypid = a.atttypid
                       order by e.enumsortorder
                   )
            from pg_catalog.pg_attribute a
            join pg_catalog.pg_class c on c.oid = a.attrelid
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            left join pg_catalog.pg_constraint pk on pk.conrelid = c.oid and pk.contype = 'p'
            left join pg_catalog.pg_attrdef d on d.adrelid = a.attrelid and d.adnum = a.attnum
            where n.nspname = @schema
              and c.relname = @table
              and a.attnum > 0
              and not a.attisdropped
            order by a.attnum
            """;

        return ReadAsync(dataSource, sql, [new("schema", table.Schema), new("table", table.Name)], ToColumn, cancellationToken);
    }

    private static ColumnRef ToColumn(NpgsqlDataReader reader)
    {
        var keyOrdinal = reader.GetInt32(3);
        return new ColumnRef(
            reader.GetString(0),
            reader.GetString(1),
            !reader.GetBoolean(2),
            keyOrdinal > 0,
            keyOrdinal,
            reader.IsDBNull(4) ? null : reader.GetString(4))
        {
            Generation = ToGeneration(reader.GetString(5), reader.GetString(6)),
            EnumLabels = reader.GetFieldValue<string[]>(7),
        };
    }

    private static ColumnGeneration ToGeneration(string identity, string generated)
    {
        if (generated.Length > 0)
            return ColumnGeneration.Computed;
        return identity switch
        {
            "a" => ColumnGeneration.IdentityAlways,
            "d" => ColumnGeneration.IdentityByDefault,
            _ => ColumnGeneration.None,
        };
    }

    private static TableKeyKind ToKeyKind(string constraintType) => constraintType switch
    {
        "p" => TableKeyKind.Primary,
        "u" => TableKeyKind.Unique,
        _ => TableKeyKind.Foreign,
    };

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(
        NpgsqlDataSource dataSource,
        string sql,
        NpgsqlParameter[] parameters,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.CommandTimeout = TimeoutSeconds;
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var items = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            items.Add(map(reader));
        return items;
    }
}
