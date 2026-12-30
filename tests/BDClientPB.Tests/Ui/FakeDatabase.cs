using System.Globalization;
using Npgsql;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Ui;

internal sealed class FakeDatabase
{
    public static readonly TableName Users = new("public", "users");
    public static readonly TableName Orders = new("public", "orders");
    public static readonly TableName Report = new("public", "report");

    public static readonly ColumnRef Id = new("id", "integer", IsNullable: false, IsPrimaryKey: true, PrimaryKeyOrdinal: 1, "nextval('users_id_seq'::regclass)");
    public static readonly ColumnRef Name = new("name", "text", IsNullable: false, IsPrimaryKey: false, PrimaryKeyOrdinal: 0);
    public static readonly ColumnRef Age = new("age", "integer", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0);

    public IReadOnlyList<ColumnRef> Columns { get; set; } = [Id, Name, Age];
    public List<string?[]> Rows { get; } = [];
    public IReadOnlyList<SchemaTreeGroup> Schema { get; set; } = DefaultSchema();
    public Func<RowCount?>? Count { get; set; }
    public Queue<Task> Gates { get; } = [];
    public Func<string, QueryExecution> Execute { get; set; } = _ => new QueryExecution();
    public Exception? Failure { get; set; }

    public List<TableRequest> Pages { get; } = [];
    public List<IReadOnlyList<ColumnValue>> Inserts { get; } = [];
    public List<(IReadOnlyList<ColumnValue> Changes, IReadOnlyList<ColumnValue> Key)> Updates { get; } = [];
    public List<(string Sql, bool ReadOnly)> Queries { get; } = [];
    public int Counts { get; private set; }
    public int ColumnLoads { get; private set; }
    public int OpenSessions { get; private set; }

    public IDatabaseSession Open()
    {
        OpenSessions++;
        return new Session(this);
    }

    public void AddUsers(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var id = Rows.Count + 1;
            Rows.Add([Text(id), "user " + Text(id), Text(20 + (id % 50))]);
        }
    }

    public static PostgresException Error(string sqlState, string message, string? columnName = null) =>
        new(message, "ERROR", "ERROR", sqlState, columnName: columnName);

    private static IReadOnlyList<SchemaTreeGroup> DefaultSchema() =>
    [
        new("public", DbObjectKind.Table,
        [
            new(Orders, DbObjectKind.Table,
                [
                    new("public", "orders", "orders_pkey", TableKeyKind.Primary, "id"),
                    new("public", "orders", "orders_buyer_fkey", TableKeyKind.Foreign, "name", "users"),
                ],
                [new("public", "orders", "orders_age_idx", IsUnique: false, "age")]),
            new(Users, DbObjectKind.Table, [new("public", "users", "users_pkey", TableKeyKind.Primary, "id")], []),
        ]),
        new("public", DbObjectKind.View, [new(Report, DbObjectKind.View, [], [])]),
    ];

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private void ThrowIfFailing()
    {
        if (Failure is not { } failure)
            return;
        Failure = null;
        throw failure;
    }

    private bool HasKey(string?[] row, IReadOnlyList<ColumnValue> key) =>
        key.All(value => row[Columns.ToList().FindIndex(column => column.Name == value.Column.Name)] == value.Text);

    private void Apply(string?[] row, IReadOnlyList<ColumnValue> values)
    {
        foreach (var value in values)
            row[Columns.ToList().FindIndex(column => column.Name == value.Column.Name)] = value.Text;
    }

    private sealed class Session(FakeDatabase database) : IDatabaseSession
    {
        private bool _isClosed;

        public string ServerVersion => "PostgreSQL 16";

        public Task<IReadOnlyList<SchemaTreeGroup>> LoadSchemaAsync(CancellationToken cancellationToken) => Run(() => database.Schema);

        public Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(TableName table, CancellationToken cancellationToken) => Run(() =>
        {
            database.ColumnLoads++;
            return database.Columns;
        });

        public async Task<IReadOnlyList<string?[]>> LoadPageAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken)
        {
            database.Pages.Add(request);
            await PassGateAsync();
            return await Run<IReadOnlyList<string?[]>>(() => Matching(request)
                .Skip((int)request.Offset)
                .Take(request.Limit)
                .Select(row => (string?[])row.Clone())
                .ToArray());
        }

        public Task<RowCount?> CountRowsAsync(TableRequest request, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken) => Run(() =>
        {
            database.Counts++;
            return database.Count is { } count ? count() : new RowCount(Matching(request).Count(), IsEstimate: false);
        });

        public Task<string?[]?> InsertAsync(TableName table, IReadOnlyList<ColumnValue> values, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken) => Run<string?[]?>(() =>
        {
            database.Inserts.Add(values);
            var row = new string?[columns.Count];
            row[0] = Text(database.Rows.Count + 1);
            database.Apply(row, values);
            database.Rows.Add(row);
            return (string?[])row.Clone();
        });

        public Task<string?[]> UpdateAsync(TableName table, IReadOnlyList<ColumnValue> changes, IReadOnlyList<ColumnValue> key, IReadOnlyList<ColumnRef> columns, CancellationToken cancellationToken) => Run(() =>
        {
            database.Updates.Add((changes, key));
            var row = database.Rows.Find(row => database.HasKey(row, key)) ?? throw new RowConflictException(0);
            database.Apply(row, changes);
            return (string?[])row.Clone();
        });

        public Task<int> DeleteAsync(TableName table, IReadOnlyList<IReadOnlyList<ColumnValue>> keys, CancellationToken cancellationToken) => Run(() =>
            database.Rows.RemoveAll(row => keys.Any(key => database.HasKey(row, key))));

        public async Task<QueryExecution> ExecuteAsync(string sql, int maxRows, bool readOnly, CancellationToken cancellationToken)
        {
            database.Queries.Add((sql, readOnly));
            await PassGateAsync();
            return await Run(() => database.Execute(sql));
        }

        public ValueTask DisposeAsync()
        {
            if (!_isClosed)
                database.OpenSessions--;
            _isClosed = true;
            return ValueTask.CompletedTask;
        }

        private Task PassGateAsync() => database.Gates.TryDequeue(out var gate) ? gate : Task.CompletedTask;

        private IEnumerable<string?[]> Matching(TableRequest request)
        {
            var rows = database.Rows.Where(row => string.IsNullOrEmpty(request.Filter) || row.Any(cell => cell?.Contains(request.Filter) == true));
            var index = database.Columns.ToList().FindIndex(column => column.Name == request.SortColumn);
            return index < 0 ? rows : request.SortDescending ? rows.OrderByDescending(row => row[index]) : rows.OrderBy(row => row[index]);
        }

        private async Task<T> Run<T>(Func<T> action)
        {
            await Task.CompletedTask;
            ObjectDisposedException.ThrowIf(_isClosed, this);
            database.ThrowIfFailing();
            return action();
        }
    }
}
