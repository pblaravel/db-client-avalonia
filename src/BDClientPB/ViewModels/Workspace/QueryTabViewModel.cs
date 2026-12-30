using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;

namespace BDClientPB.ViewModels.Workspace;

public sealed partial class QueryTabViewModel(ConnectionViewModel connection, int number, string sql, AppServices services)
    : WorkspaceTabViewModel(connection, services)
{
    public const int MaxRows = 1000;

    private IReadOnlyList<ColumnRef> _columns = [];
    private string _script = "";
    private ColumnHeader? _sorted;
    private bool _isDescending;

    public override string Title => $"SQL {number}";
    public override string Description => "Запрос к базе " + Connection.Profile.Database;
    public override string Icon => "IconSql";
    protected override string ExportName => $"query-{number}";

    [ObservableProperty]
    public partial string Sql { get; set; } = sql;

    [ObservableProperty]
    public partial int SelectionStart { get; set; }

    [ObservableProperty]
    public partial int SelectionEnd { get; set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool IsReadOnly { get; set; } = true;

    public bool HasColumns => _columns.Count > 0;

    public override Task RefreshAsync() => Connection.RefreshCommand.ExecuteAsync(null);

    protected override void Sort(ColumnHeader header)
    {
        _isDescending = _sorted == header && !_isDescending;
        _sorted = header;
        Grid.MarkSort(header, _isDescending);
        var comparer = new CellComparer(header.Column.Kind, _isDescending);
        Grid.ShowRows(Grid.Rows.OrderBy(row => row.Values[header.Index], comparer).ToArray(), Grid.SelectedRows);
    }

    protected override string Explain(Exception exception) => DbErrors.Humanize(exception, sql: _script);

    protected override void ShowRow(ResultRow row) => Editor.Show(_columns, row, canEdit: false, caption: null);

    [RelayCommand]
    private async Task RunQueryAsync()
    {
        var selected = SelectedText();
        _script = string.IsNullOrWhiteSpace(selected) ? Sql : selected;
        if (string.IsNullOrWhiteSpace(_script))
        {
            Error = "Введите запрос.";
            return;
        }

        var isReadOnly = IsReadOnly;
        var started = Stopwatch.GetTimestamp();
        Message = "Выполняется…";
        QueryExecution? result = null;
        var finished = await RunAsync(async (session, cancellationToken) =>
        {
            result = await session.ExecuteAsync(_script, MaxRows, isReadOnly, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        });

        if (!finished || result is null)
        {
            ShowResult([], []);
            Message = $"{(Error is null ? "Остановлено" : "Ошибка")} · {DurationText.Format(Stopwatch.GetElapsedTime(started))}";
            return;
        }

        ShowResult(result.Columns, result.Rows);
        Message = Describe(result);
        if (!isReadOnly && SqlScript.ChangesSchema(_script))
            await Connection.RefreshCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void Stop() => Cancel();

    private string SelectedText()
    {
        var start = Math.Clamp(Math.Min(SelectionStart, SelectionEnd), 0, Sql.Length);
        var end = Math.Clamp(Math.Max(SelectionStart, SelectionEnd), 0, Sql.Length);
        return Sql[start..end];
    }

    private void ShowResult(IReadOnlyList<ColumnRef> columns, IReadOnlyList<string?[]> rows)
    {
        Editor.Close();
        _columns = columns;
        _sorted = null;
        _isDescending = false;
        Grid.ShowColumns(columns);
        Grid.ShowRows(rows.Select(values => new ResultRow(values)).ToArray(), []);
        OnPropertyChanged(nameof(HasColumns));
    }

    private static string Describe(QueryExecution result)
    {
        var parts = new List<string>();
        if (!result.HasResultSet)
            parts.Add(result.RowsAffected > 0 ? $"Готово, затронуто: {Russian.CountRows(result.RowsAffected)}" : "Готово");
        else if (result.IsTruncated)
            parts.Add($"Показаны первые {Russian.CountRows(result.Rows.Count)}");
        else
            parts.Add(Russian.CountRows(result.Rows.Count));

        if (result.HasMoreResults)
            parts.Add("показан только первый набор результатов");
        parts.Add(DurationText.Format(result.Elapsed));

        var summary = string.Join(" · ", parts);
        return string.IsNullOrWhiteSpace(result.Notice) ? summary : summary + "\n" + result.Notice;
    }
}
