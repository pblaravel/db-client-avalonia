using Npgsql;
using BDClientPB.Core.Sql;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

public sealed class QueryTabTests : IDisposable
{
    private readonly Workbench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Query_is_read_only_until_the_user_allows_changes()
    {
        var tab = await _bench.OpenQueryAsync("select 1");
        await tab.RunQueryCommand.ExecuteAsync(null);
        tab.IsReadOnly = false;
        await tab.RunQueryCommand.ExecuteAsync(null);

        Assert.Equal([("select 1", true), ("select 1", false)], _bench.Database.Queries);
    }

    [Fact]
    public async Task Selected_text_is_run_instead_of_the_whole_script()
    {
        var tab = await _bench.OpenQueryAsync("select 1; select 2");
        tab.SelectionStart = 18;
        tab.SelectionEnd = 10;
        await tab.RunQueryCommand.ExecuteAsync(null);
        tab.SelectionStart = tab.SelectionEnd = 0;
        await tab.RunQueryCommand.ExecuteAsync(null);

        Assert.Equal(["select 2", "select 1; select 2"], _bench.Database.Queries.Select(query => query.Sql));
    }

    [Fact]
    public async Task Empty_script_is_not_sent()
    {
        var tab = await _bench.OpenQueryAsync("  ");
        await tab.RunQueryCommand.ExecuteAsync(null);

        Assert.Equal("Введите запрос.", tab.Error);
        Assert.Empty(_bench.Database.Queries);
    }

    [Fact]
    public async Task Result_is_described_and_sorted_by_value()
    {
        _bench.Database.Execute = _ => Result(["9"], [null], ["10"]);
        var tab = await _bench.OpenQueryAsync("select n from t");
        await tab.RunQueryCommand.ExecuteAsync(null);
        Assert.StartsWith("3 строки · ", tab.Message);

        tab.Grid.Sort(tab.Grid.Headers[0]);
        Assert.Equal(["9", "10", null], tab.Grid.Rows.Select(row => row.Values[0]));
        tab.Grid.Sort(tab.Grid.Headers[0]);
        Assert.Equal(["10", "9", null], tab.Grid.Rows.Select(row => row.Values[0]));
        Assert.Single(_bench.Database.Queries);
    }

    [Fact]
    public async Task Cut_result_says_so()
    {
        _bench.Database.Execute = _ => Result(["1"]) with { IsTruncated = true, HasMoreResults = true, Notice = "готово" };
        var tab = await _bench.OpenQueryAsync("select 1; select 2");
        await tab.RunQueryCommand.ExecuteAsync(null);

        Assert.StartsWith("Показаны первые 1 строка · показан только первый набор результатов · ", tab.Message);
        Assert.EndsWith("\nготово", tab.Message);
    }

    [Fact]
    public async Task Failed_query_shows_the_place_and_removes_the_old_result()
    {
        _bench.Database.Execute = _ => Result(["1"]);
        var tab = await _bench.OpenQueryAsync("select 1");
        await tab.RunQueryCommand.ExecuteAsync(null);
        Assert.True(tab.HasRows);

        tab.Sql = "select 1,\n  missing";
        _bench.Database.Failure = new PostgresException("column \"missing\" does not exist", "ERROR", "ERROR", "42703", position: 13);
        await tab.RunQueryCommand.ExecuteAsync(null);

        Assert.Equal("Такой колонки нет.\ncolumn \"missing\" does not exist [42703]\nСтрока 2, символ 3", tab.Error);
        Assert.StartsWith("Ошибка · ", tab.Message);
        Assert.False(tab.HasRows);
        Assert.False(tab.HasColumns);
    }

    [Fact]
    public async Task Stopped_query_is_not_an_error()
    {
        var gate = new TaskCompletionSource();
        _bench.Database.Gates.Enqueue(gate.Task);
        var tab = await _bench.OpenQueryAsync("select pg_sleep(60)");
        var run = tab.RunQueryCommand.ExecuteAsync(null);
        Assert.True(tab.IsLoading);

        tab.StopCommand.Execute(null);
        gate.SetResult();
        await run;

        Assert.Null(tab.Error);
        Assert.StartsWith("Остановлено · ", tab.Message);
        Assert.False(tab.IsLoading);
    }

    [Fact]
    public async Task Table_list_is_updated_after_the_schema_changes()
    {
        var tab = await _bench.OpenQueryAsync("create table fresh (id int)");
        tab.IsReadOnly = false;
        _bench.Database.Schema =
        [
            new SchemaTreeGroup("public", DbObjectKind.Table, [new(new TableName("public", "fresh"), DbObjectKind.Table, [], [])]),
        ];
        await tab.RunQueryCommand.ExecuteAsync(null);
        Assert.False(_bench.Node("fresh").IsExpanded);

        _bench.Database.Schema = [];
        tab.Sql = "select 1";
        await tab.RunQueryCommand.ExecuteAsync(null);
        Assert.NotNull(_bench.Node("fresh"));
    }

    [Fact]
    public async Task Refresh_updates_the_table_list_and_never_repeats_the_query()
    {
        var tab = await _bench.OpenQueryAsync("delete from users");
        tab.IsReadOnly = false;
        await tab.RunQueryCommand.ExecuteAsync(null);
        await _bench.Main.RefreshCommand.ExecuteAsync(null);

        Assert.Single(_bench.Database.Queries);
    }

    private static QueryExecution Result(params string?[][] rows) => new()
    {
        Columns = [new ColumnRef("n", "integer", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0)],
        Rows = rows,
        Elapsed = TimeSpan.FromMilliseconds(5),
    };
}
