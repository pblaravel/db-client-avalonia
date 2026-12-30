using BDClientPB.Core.Sql;

namespace BDClientPB.Core.Postgres;

public interface IDatabaseSession : IAsyncDisposable
{
    string ServerVersion { get; }

    Task<IReadOnlyList<SchemaTreeGroup>> LoadSchemaAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(TableName table, CancellationToken cancellationToken);

    Task<IReadOnlyList<string?[]>> LoadPageAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken);

    Task<RowCount?> CountRowsAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken);

    Task<string?[]?> InsertAsync(TableName table, IReadOnlyList<ColumnValue> values, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken);

    Task<string?[]> UpdateAsync(TableName table, IReadOnlyList<ColumnValue> changes, IReadOnlyList<ColumnValue> key, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken);

    Task<int> DeleteAsync(TableName table, IReadOnlyList<IReadOnlyList<ColumnValue>> keys, CancellationToken cancellationToken);

    Task<QueryExecution> ExecuteAsync(string sql, int maxRows, bool readOnly, CancellationToken cancellationToken);
}
