using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;

namespace BDClientPB.ViewModels;

public interface ISessionRegistry
{
    PostgresSession? TryGet(Guid connectionId);
}

public partial class TableTabViewModel : WorkspaceTabViewModel
{
    private readonly ISessionRegistry _sessions;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private CancellationTokenSource? _loadCts;
    private int _loadVersion;
    private bool _loadedOnce;
    private IReadOnlyList<string> _keyColumns = [];

    public TableTabViewModel(
        Guid connectionId,
        string connectionName,
        string accentColor,
        string schema,
        string tableName,
        bool isView,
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
        Schema = schema;
        TableName = tableName;
        IsView = isView;
    }

    public string Schema { get; }
    public string TableName { get; }
    public bool IsView { get; }
    public string Key => $"{ConnectionId}|{Schema}|{TableName}";
    public int[] PageSizes { get; } = [50, 100, 250, 500];

    public override string Title => TableName;
    public override string ToolTipText => $"{ConnectionName} · {Schema}.{TableName}";

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _page = 1;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private int _pageSize = 100;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private long _totalRows;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _totalKnown;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _totalIsEstimate;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string _filterText = "";
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string? _hint;
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool _deleteSupported;

    public string PageLabel => TotalKnown && PageCount > 0 ? $"{Page} из {PageCount}" : Page.ToString();
    public int PageCount => TotalKnown ? Math.Max(1, (int)Math.Ceiling(TotalRows / (double)PageSize)) : 0;
    public bool CanGoPrevious => Page > 1 && !IsLoading;
    public bool CanGoNext => !IsLoading && (TotalKnown ? Page * (long)PageSize < TotalRows : Rows.Count == PageSize);
    public string RangeLabel
    {
        get
        {
            if (Rows.Count == 0)
                return TotalKnown && TotalRows == 0 ? "0 строк" : "нет строк";
            var start = (Page - 1L) * PageSize + 1;
            var end = start + Rows.Count - 1;
            var total = !TotalKnown ? "?" : TotalIsEstimate ? "~" + TotalRows.ToString("N0") : TotalRows.ToString("N0");
            return $"{start}–{end} из {total}";
        }
    }

    public string DeleteLabel => $"Удалить {SelectedCount} {Russian.Noun(SelectedCount, "строку", "строки", "строк")}";
    public bool CanDeleteSelected => DeleteSupported && SelectedCount > 0 && !IsLoading;
    public bool ShowDeleteHint => SelectedCount > 0 && !DeleteSupported;
    public string DeleteHint => IsView
        ? "Представление нельзя удалять построчно."
        : "У таблицы нет первичного ключа.";
    public bool HasSelection => SelectedCount > 0;
    public bool CanCopy => SelectedCount > 0;
    public bool CanExport => Rows.Count > 0 && !IsLoading;

    partial void OnPageChanged(int value) => NotifyPaging();

    partial void OnPageSizeChanged(int value)
    {
        if (!_loadedOnce || value < 1)
            return;
        Page = 1;
        _ = LoadAsync();
    }

    protected override void OnLoadingChanged()
    {
        NotifyPaging();
        ExportPageCommand.NotifyCanExecuteChanged();
        DeleteSelectedCommand.NotifyCanExecuteChanged();
    }

    protected override void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(DeleteLabel));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(ShowDeleteHint));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanCopy));
        DeleteSelectedCommand.NotifyCanExecuteChanged();
        CopySelectedCommand.NotifyCanExecuteChanged();
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    protected override void OnRowsReplaced()
    {
        NotifyPaging();
        ExportPageCommand.NotifyCanExecuteChanged();
    }

    public async Task LoadAsync()
    {
        var session = _sessions.TryGet(ConnectionId);
        if (session is null)
        {
            Error = "Подключение закрыто.";
            return;
        }

        _loadedOnce = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var cancellationToken = _loadCts.Token;
        var version = ++_loadVersion;
        IsLoading = true;
        Error = null;
        Hint = null;
        try
        {
            TableSlice? slice = null;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                slice = await session.LoadTableAsync(
                    new TableRequest(Schema, TableName, FilterText, SortColumn, SortDescending, PageSize, (Page - 1L) * PageSize),
                    cancellationToken);
                if (slice.Rows.Count == 0 && Page > 1)
                {
                    Page--;
                    continue;
                }

                break;
            }

            if (version != _loadVersion || slice is null)
                return;

            SetHeaders(slice.Columns);
            _keyColumns = slice.Columns.Where(column => column.IsPrimaryKey)
                .OrderBy(column => column.PrimaryKeyOrdinal)
                .Select(column => column.Name)
                .ToArray();
            DeleteSupported = !IsView && _keyColumns.Count > 0;
            ReplaceRows(slice.Rows);
            TotalKnown = slice.TotalCount is not null;
            TotalRows = slice.TotalCount ?? 0;
            TotalIsEstimate = slice.TotalIsEstimate;
            if (slice.FilterIgnored)
                Hint = "В таблице только bytea — фильтр по значениям пропущен.";
            else if (slice.TotalIsEstimate)
                Hint = "Число строк оценочное: таблица большая, точный COUNT не запускался.";
            NotifyPaging();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (version == _loadVersion)
                Error = DbErrors.Humanize(exception);
        }
        finally
        {
            if (version == _loadVersion)
                IsLoading = false;
        }
    }

    public override void SortBy(string columnName)
    {
        if (SortColumn == columnName)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = columnName;
            SortDescending = false;
        }

        UpdateSortMarks();
        Page = 1;
        _ = LoadAsync();
    }

    [RelayCommand]
    private async Task ApplyFilterAsync()
    {
        Page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearFilterAsync()
    {
        FilterText = "";
        Page = 1;
        await LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private async Task PreviousPageAsync()
    {
        if (!CanGoPrevious)
            return;
        Page--;
        await LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextPageAsync()
    {
        if (!CanGoNext)
            return;
        Page++;
        await LoadAsync();
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelected))]
    private async Task DeleteSelectedAsync()
    {
        if (!CanDeleteSelected)
            return;
        var confirmed = await _dialogs.ConfirmAsync(
            "Удалить строки",
            $"Удалить {SelectedCount} {Russian.Noun(SelectedCount, "строку", "строки", "строк")} из {Schema}.{TableName}? Это действие нельзя отменить.",
            "Удалить",
            danger: true);
        if (!confirmed)
            return;

        var session = _sessions.TryGet(ConnectionId);
        if (session is null)
        {
            Error = "Подключение закрыто.";
            return;
        }

        try
        {
            var indexes = _keyColumns.Select(name => Headers.ToList().FindIndex(header => header.Name == name)).ToArray();
            if (indexes.Any(index => index < 0))
            {
                Error = "Не удалось сопоставить первичный ключ.";
                return;
            }

            var keys = SelectedRows.Select(row => (IReadOnlyList<object?>)indexes.Select(index => row.Raw[index]).ToArray()).ToArray();
            var affected = await session.DeleteAsync(Schema, TableName, _keyColumns, keys, CancellationToken.None);
            Hint = $"Удалено: {affected} {Russian.Rows(affected)}.";
            await LoadAsync();
        }
        catch (Exception exception)
        {
            Error = DbErrors.Humanize(exception);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopySelectedAsync()
    {
        if (SelectedRows.Count == 0)
            return;
        await _clipboard.SetTextAsync(BuildTsv(SelectedRows));
        Hint = $"Скопировано: {SelectedCount} {Russian.Rows(SelectedCount)}.";
    }

    [RelayCommand]
    private void ClearSelection() => RequestSelectionReset();

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportPageAsync() => await ExportAsync(Rows.ToList(), $"{TableName}.csv");

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task ExportSelectedAsync() => await ExportAsync(SelectedRows.ToList(), $"{TableName}-selected.csv");

    private async Task ExportAsync(IReadOnlyList<Models.ResultRow> rows, string fileName)
    {
        if (rows.Count == 0)
            return;
        var saved = await _dialogs.SaveTextFileAsync(fileName, BuildCsv(rows));
        if (saved)
            Hint = $"Экспортировано: {rows.Count} {Russian.Rows(rows.Count)}.";
    }

    private void NotifyPaging()
    {
        OnPropertyChanged(nameof(PageLabel));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(RangeLabel));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(CanExport));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    public void Cancel()
    {
        _loadCts?.Cancel();
    }
}
