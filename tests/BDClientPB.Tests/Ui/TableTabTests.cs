using BDClientPB.Core.Sql;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

public sealed class TableTabTests : IDisposable
{
    private readonly Workbench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Pages_go_forward_and_back_and_the_total_is_counted_once()
    {
        _bench.Database.AddUsers(250);
        var tab = await _bench.OpenTableAsync();
        Assert.Equal("1–100 из 250", tab.RangeText);
        Assert.False(tab.PreviousPageCommand.CanExecute(null));

        await tab.NextPageCommand.ExecuteAsync(null);
        await tab.NextPageCommand.ExecuteAsync(null);
        Assert.Equal("201–250 из 250", tab.RangeText);
        Assert.Equal("201", tab.Grid.Rows[0].Values[0]);
        Assert.False(tab.NextPageCommand.CanExecute(null));

        await tab.PreviousPageCommand.ExecuteAsync(null);
        Assert.Equal("101–200 из 250", tab.RangeText);
        Assert.Equal(1, _bench.Database.Counts);
        Assert.Equal(1, _bench.Database.ColumnLoads);
    }

    [Theory]
    [InlineData(true, "1–100 из ≈ 90")]
    [InlineData(false, "1–100")]
    public async Task Inexact_total_does_not_block_the_next_page(bool isEstimated, string range)
    {
        _bench.Database.AddUsers(150);
        _bench.Database.Count = () => isEstimated ? new RowCount(90, IsEstimate: true) : null;
        var tab = await _bench.OpenTableAsync();

        Assert.Equal(range, tab.RangeText);
        Assert.True(tab.NextPageCommand.CanExecute(null));
        await tab.NextPageCommand.ExecuteAsync(null);
        Assert.Equal(50, tab.Grid.Rows.Count);
        Assert.False(tab.NextPageCommand.CanExecute(null));
    }

    [Fact]
    public async Task Typed_but_not_applied_search_does_not_affect_paging()
    {
        _bench.Database.AddUsers(150);
        var tab = await _bench.OpenTableAsync();
        tab.FilterText = "user 1";
        Assert.True(tab.IsFilterPending);

        await tab.NextPageCommand.ExecuteAsync(null);

        Assert.Null(_bench.Database.Pages[^1].Filter);
        Assert.Equal("101–150 из 150", tab.RangeText);
    }

    [Fact]
    public async Task Search_starts_from_the_first_page_and_can_be_cleared()
    {
        _bench.Database.AddUsers(150);
        var tab = await _bench.OpenTableAsync();
        await tab.NextPageCommand.ExecuteAsync(null);

        tab.FilterText = " user 149 ";
        await tab.ApplyFilterCommand.ExecuteAsync(null);
        Assert.Equal("1–1 из 1", tab.RangeText);
        Assert.True(tab.IsFiltered);
        Assert.False(tab.IsFilterPending);

        tab.FilterText = "нет такого";
        await tab.ApplyFilterCommand.ExecuteAsync(null);
        Assert.True(tab.IsEmpty);
        Assert.Equal("По запросу «нет такого» ничего не найдено", tab.EmptyText);

        await tab.ClearFilterCommand.ExecuteAsync(null);
        Assert.Equal("1–100 из 150", tab.RangeText);
        Assert.False(tab.IsFiltered);
    }

    [Fact]
    public async Task Header_sorts_up_then_down_then_not_at_all()
    {
        _bench.Database.AddUsers(120);
        var tab = await _bench.OpenTableAsync();
        await tab.NextPageCommand.ExecuteAsync(null);
        var header = tab.Grid.Headers[1];

        tab.Grid.Sort(header);
        Assert.Equal(("name", false, 0L), LastSort());
        Assert.Equal(SortMark.Ascending, header.Sort);
        tab.Grid.Sort(header);
        Assert.Equal(("name", true, 0L), LastSort());
        Assert.Equal(SortMark.Descending, header.Sort);
        tab.Grid.Sort(header);
        Assert.Equal((null, false, 0L), LastSort());
        Assert.Equal(SortMark.None, header.Sort);
        Assert.Equal(1, _bench.Database.Counts);
    }

    [Fact]
    public async Task Late_answer_does_not_replace_a_newer_page()
    {
        _bench.Database.AddUsers(3);
        var tab = await _bench.OpenTableAsync();
        var gate = new TaskCompletionSource();
        _bench.Database.Gates.Enqueue(gate.Task);

        var late = tab.RefreshAsync();
        tab.Grid.Sort(tab.Grid.Headers[0]);
        tab.Grid.Sort(tab.Grid.Headers[0]);
        gate.SetResult();
        await late;

        Assert.Equal(["3", "2", "1"], tab.Grid.Rows.Select(row => row.Values[0]));
        Assert.False(tab.IsLoading);
        Assert.Null(tab.Error);
    }

    [Fact]
    public async Task Rows_are_deleted_only_after_confirmation_and_the_message_stays()
    {
        _bench.Database.AddUsers(4);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = [tab.Grid.Rows[1], tab.Grid.Rows[2]];
        Assert.Equal("Удалить (2)", tab.DeleteText);

        _bench.Dialogs.Confirmations.Enqueue(false);
        await tab.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(4, _bench.Database.Rows.Count);

        _bench.Dialogs.Confirmations.Enqueue(true);
        await tab.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(["1", "4"], tab.Grid.Rows.Select(row => row.Values[0]));
        Assert.Equal("1–2 из 2", tab.RangeText);
        Assert.Equal("Удалить строки? 2 строки из таблицы public.users. Вернуть удалённое нельзя.", _bench.Dialogs.Questions[^1]);
        Assert.Equal("Удалено: 2 строки", _bench.Main.StatusText);
    }

    [Fact]
    public async Task Failed_delete_keeps_the_rows_and_shows_the_reason()
    {
        _bench.Database.AddUsers(2);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = [tab.Grid.Rows[0]];
        _bench.Dialogs.Confirmations.Enqueue(true);
        _bench.Database.Failure = FakeDatabase.Error("42501", "permission denied");

        await tab.DeleteCommand.ExecuteAsync(null);

        Assert.StartsWith("Недостаточно прав", tab.Error);
        Assert.Equal(2, tab.Grid.Rows.Count);
        Assert.Equal("Удалить строку? Строка id = 1 из таблицы public.users. Вернуть удалённое нельзя.", _bench.Dialogs.Questions[^1]);
    }

    [Fact]
    public async Task Deleting_the_last_row_of_the_last_page_shows_the_previous_page()
    {
        _bench.Database.AddUsers(101);
        var tab = await _bench.OpenTableAsync();
        await tab.NextPageCommand.ExecuteAsync(null);
        tab.Grid.SelectedRows = [tab.Grid.Rows[0]];
        _bench.Dialogs.Confirmations.Enqueue(true);

        await tab.DeleteCommand.ExecuteAsync(null);

        Assert.Equal("1–100 из 100", tab.RangeText);
        Assert.False(tab.PreviousPageCommand.CanExecute(null));
    }

    [Fact]
    public async Task Page_past_the_end_returns_to_the_start_without_looping()
    {
        _bench.Database.AddUsers(150);
        _bench.Database.Count = () => new RowCount(5000, IsEstimate: true);
        var tab = await _bench.OpenTableAsync();
        _bench.Database.Rows.RemoveRange(40, 110);
        var before = _bench.Database.Pages.Count;

        await tab.NextPageCommand.ExecuteAsync(null);

        Assert.Equal([100L, 0L], _bench.Database.Pages.Skip(before).Select(page => page.Offset));
        Assert.Equal(40, tab.Grid.Rows.Count);
    }

    [Fact]
    public async Task Selection_follows_the_rows_after_a_reload()
    {
        _bench.Database.AddUsers(5);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = [tab.Grid.Rows[3]];
        _bench.Database.Rows.RemoveAt(0);

        await tab.ReloadCommand.ExecuteAsync(null);

        Assert.Equal("4", Assert.Single(tab.Grid.SelectedRows).Values[0]);
        Assert.Same(tab.Grid.Rows[2], tab.Grid.SelectedRows[0]);
    }

    [Fact]
    public async Task New_column_appears_after_a_refresh()
    {
        _bench.Database.AddUsers(1);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = tab.Grid.Rows;
        await tab.OpenRowCommand.ExecuteAsync(null);
        _bench.Database.Columns = [.. _bench.Database.Columns, new ColumnRef("city", "text", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0)];
        _bench.Database.Rows[0] = [.. _bench.Database.Rows[0], "Кишинёв"];

        await tab.ReloadCommand.ExecuteAsync(null);

        Assert.Equal(["id", "name", "age", "city"], tab.Grid.Headers.Select(header => header.Name));
        Assert.Equal(4, tab.Structure.Count);
        Assert.False(tab.Editor.IsOpen);
    }

    [Fact]
    public async Task View_is_read_only()
    {
        _bench.Database.AddUsers(1);
        var tab = await _bench.OpenTableAsync("report");
        tab.Grid.SelectedRows = tab.Grid.Rows;

        Assert.False(tab.AddRowCommand.CanExecute(null));
        Assert.False(tab.DeleteCommand.CanExecute(null));
        Assert.Equal("Открыть", tab.OpenRowText);
        Assert.Contains("представление", tab.ReadOnlyReason);

        await tab.OpenRowCommand.ExecuteAsync(null);
        Assert.True(tab.Editor.IsOpen);
        Assert.All(tab.Editor.Fields, field => Assert.True(field.IsReadOnly));
        Assert.False(tab.Editor.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Table_without_a_primary_key_accepts_new_rows_only()
    {
        _bench.Database.Columns = [FakeDatabase.Name, FakeDatabase.Age];
        _bench.Database.Rows.Add(["Анна", "30"]);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = tab.Grid.Rows;

        Assert.True(tab.AddRowCommand.CanExecute(null));
        Assert.False(tab.DeleteCommand.CanExecute(null));
        Assert.Contains("нет первичного ключа", tab.ReadOnlyReason);
    }

    [Fact]
    public async Task Copy_and_csv_keep_whole_values()
    {
        var text = new string('я', 5000);
        _bench.Database.Rows.Add(["1", text, null]);
        _bench.Database.Rows.Add(["2", "", "7"]);
        var tab = await _bench.OpenTableAsync();

        tab.Grid.SelectedRows = [tab.Grid.Rows[0]];
        tab.Grid.CurrentColumn = tab.Grid.Headers[1];
        await tab.CopyCommand.ExecuteAsync(null);
        Assert.Equal(text, _bench.Clipboard.Text);

        await tab.CopyRowsCommand.ExecuteAsync(null);
        Assert.Equal($"id\tname\tage\n1\t{text}\t", _bench.Clipboard.Text);

        await tab.ExportCommand.ExecuteAsync(null);
        Assert.Equal($"id,name,age\n1,{text},\n2,\"\",7", _bench.Dialogs.SavedCsv);
        Assert.Equal("Сохранено в CSV: 2 строки", _bench.Main.StatusText);
    }

    [Fact]
    public async Task Failed_export_is_shown_in_the_tab()
    {
        _bench.Database.AddUsers(1);
        var tab = await _bench.OpenTableAsync();
        _bench.Dialogs.SaveFailure = new UnauthorizedAccessException("Нет доступа к папке");

        await tab.ExportCommand.ExecuteAsync(null);

        Assert.Equal("Не удалось сохранить файл. Нет доступа к папке", tab.Error);
        tab.DismissErrorCommand.Execute(null);
        Assert.Null(tab.Error);
    }

    [Fact]
    public async Task Failed_page_keeps_the_previous_rows_and_can_be_repeated()
    {
        _bench.Database.AddUsers(150);
        var tab = await _bench.OpenTableAsync();
        _bench.Database.Failure = new TimeoutException("Сеть пропала");
        await tab.NextPageCommand.ExecuteAsync(null);

        Assert.StartsWith("Сервер не ответил вовремя", tab.Error);
        Assert.Equal("1–100 из 150", tab.RangeText);

        await tab.NextPageCommand.ExecuteAsync(null);
        Assert.Null(tab.Error);
        Assert.Equal("101–150 из 150", tab.RangeText);
    }

    private (string? Column, bool Descending, long Offset) LastSort()
    {
        var request = _bench.Database.Pages[^1];
        return (request.SortColumn, request.SortDescending, request.Offset);
    }
}
