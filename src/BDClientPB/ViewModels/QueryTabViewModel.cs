using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Services;

namespace BDClientPB.ViewModels;

public partial class QueryTabViewModel : WorkspaceTabViewModel
{
    public const int MaxRows = 1000;
    private readonly ISessionRegistry _sessions;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private CancellationTokenSource? _runCts;
    private int _runVersion;

    public QueryTabViewModel(
        Guid connectionId,
        string connectionName,
        string accentColor,
        int number,
        string sql,
        ISessionRegistry sessions,
        IDialogService dialogs,
        IClipboardService clipboard,
        Action<WorkspaceTabViewModel> select,
        Action<WorkspaceTabViewModel> close)
        : base(connectionId, connectionName, accentColor, select, close)
    {
        _sessions = sessions;
        _dialogs = dialogs;
        _clipboard = clipboard;
        Number = number;
        Sql = sql;
    }

    public int Number { get; }
    public override string Title => $"SQL {Number}";
    public override string ToolTipText => $"{ConnectionName} · SQL {Number}";

    [ObservableProperty] private string _sql;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private bool _readOnly = true;

    public string RunLabel => IsLoading ? "Отмена" : "Выполнить";
    public bool CanCopy => SelectedCount > 0;
    public bool CanExport => Rows.Count > 0 && !IsLoading;

    protected override void OnLoadingChanged()
    {
        OnPropertyChanged(nameof(RunLabel));
        OnPropertyChanged(nameof(CanExport));
        ExportCommand.NotifyCanExecuteChanged();
    }

    protected override void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(CanCopy));
        CopySelectedCommand.NotifyCanExecuteChanged();
    }

    protected override void OnRowsReplaced() => ExportCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    public async Task ExecuteAsync()
    {
        if (IsLoading)
        {
            _runCts?.Cancel();
            return;
        }

        var readOnly = ReadOnly;

        var session = _sessions.TryGet(ConnectionId);
        if (session is null)
        {
            Error = "Подключение закрыто.";
            Message = null;
            return;
        }

        if (string.IsNullOrWhiteSpace(Sql))
        {
            Error = "Введите запрос.";
            return;
        }

        var cts = new CancellationTokenSource();
        var previous = _runCts;
        _runCts = cts;
        previous?.Cancel();
        var cancellationToken = cts.Token;
        var version = ++_runVersion;
        var started = Stopwatch.GetTimestamp();
        IsLoading = true;
        Error = null;
        Message = readOnly ? "Выполняется в режиме только чтение…" : "Выполняется…";
        MessageIsError = false;
        try
        {
            var result = await session.ExecuteAsync(Sql, MaxRows, cancellationToken, readOnly);
            if (version != _runVersion)
                return;

            var elapsed = DurationText.Format(result.Elapsed);
            if (!result.HasResultSet)
            {
                ClearGrid();
                var affected = result.RowsAffected < 0 ? 0 : result.RowsAffected;
                Message = JoinMessage(WithMode($"Готово · {affected} {Russian.Rows(affected)} · {elapsed}", readOnly), result.Notice);
                return;
            }

            SortColumn = null;
            SortDescending = false;
            SetHeaders(result.Columns);
            ReplaceRows(result.Rows);
            var summary = result.Truncated
                ? $"Показаны первые {result.Rows.Count} {Russian.Rows(result.Rows.Count)}"
                : $"{result.Rows.Count} {Russian.Rows(result.Rows.Count)}";
            if (result.HasMoreResults)
                summary += ". Показан первый набор результатов";
            Message = JoinMessage(WithMode($"{summary} · {elapsed}", readOnly), result.Notice);
        }
        catch (OperationCanceledException)
        {
            if (version == _runVersion)
                Message = "Запрос отменён · " + DurationText.Format(Stopwatch.GetElapsedTime(started));
        }
        catch (Exception exception)
        {
            if (version != _runVersion)
                return;
            Error = DbErrors.Humanize(exception);
            Message = DurationText.Format(Stopwatch.GetElapsedTime(started));
        }
        finally
        {
            if (version == _runVersion)
                IsLoading = false;
            if (ReferenceEquals(_runCts, cts))
                _runCts = null;
            cts.Dispose();
        }
    }

    private static string WithMode(string text, bool readOnly) =>
        readOnly ? "Только чтение · " + text : text;

    public override void SortBy(string columnName)
    {
        var index = Headers.ToList().FindIndex(header => header.Name == columnName);
        if (index < 0 || Rows.Count == 0)
            return;

        var descending = SortColumn == columnName && !SortDescending;
        SortColumn = columnName;
        SortDescending = descending;
        var sorted = Rows
            .OrderBy(row => row.IsNull[index] ? 1 : 0)
            .ThenBy(row => row.Raw[index], Comparer<object?>.Create((left, right) =>
            {
                var comparison = ValueFormatter.Compare(left, right);
                return descending ? -comparison : comparison;
            }))
            .Select(row => row.Raw)
            .ToList();
        UpdateSortMarks();
        ReplaceRows(sorted);
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopySelectedAsync()
    {
        if (SelectedRows.Count == 0)
            return;
        await _clipboard.SetTextAsync(BuildTsv(SelectedRows));
        Message = $"Скопировано: {SelectedCount} {Russian.Rows(SelectedCount)}.";
        MessageIsError = false;
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        var rows = SelectedRows.Count > 0 ? SelectedRows.ToList() : Rows.ToList();
        if (rows.Count == 0)
            return;
        var saved = await _dialogs.SaveTextFileAsync($"query-{Number}.csv", BuildCsv(rows));
        if (saved)
        {
            Message = $"Экспортировано: {rows.Count} {Russian.Rows(rows.Count)}.";
            MessageIsError = false;
        }
    }

    public void Cancel() => _runCts?.Cancel();
}
