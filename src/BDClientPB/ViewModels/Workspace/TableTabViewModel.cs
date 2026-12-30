using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;
using BDClientPB.ViewModels.Schema;

namespace BDClientPB.ViewModels.Workspace;

public sealed partial class TableTabViewModel : WorkspaceTabViewModel
{
    private const char KeySeparator = '\0';
    private const int KeyTextLength = 40;

    private readonly IDialogService _dialogs;
    private IReadOnlyList<ColumnRef> _columns = [];
    private int[] _keyIndexes = [];
    private TableRequest _wanted;
    private TableRequest _shown;
    private RowCount? _total;
    private bool _areColumnsStale = true;
    private bool _isTotalStale = true;
    private bool _isLoaded;

    public TableTabViewModel(ConnectionViewModel connection, TableName table, bool isView, AppServices services)
        : base(connection, services, table)
    {
        _dialogs = services.Dialogs;
        Table = table;
        IsView = isView;
        _shown = new TableRequest(table, Filter: null, SortColumn: null, SortDescending: false, Limit: PageSize, Offset: 0);
        _wanted = _shown;
    }

    public static IReadOnlyList<int> PageSizes { get; } = [50, 100, 250, 500, 1000];

    public TableName Table { get; }
    public bool IsView { get; }
    public override string Title => Table.Name;
    public override string Description => Table.ToString();
    public override string Icon => IsView ? "IconView" : "IconTable";
    protected override string ExportName => Table.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterPending))]
    public partial string FilterText { get; set; } = "";

    [ObservableProperty]
    public partial int PageSize { get; set; } = 100;

    [ObservableProperty]
    public partial bool ShowsStructure { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ColumnNode> Structure { get; private set; } = [];

    public bool CanInsert => !IsView && _columns.Count > 0;
    public bool CanModify => !IsView && _keyIndexes.Length > 0;
    public bool CanDelete => CanModify && HasSelection;
    public bool CanDuplicate => CanInsert && HasSingleSelection;
    public bool CanGoBack => _shown.Offset > 0;
    public bool CanGoForward => _total is { IsEstimate: false } exact
        ? _shown.Offset + Grid.Rows.Count < exact.Value
        : Grid.Rows.Count == _shown.Limit;

    public bool IsFiltered => !string.IsNullOrEmpty(_shown.Filter);
    public bool IsFilterPending => FilterText.Trim() != (_shown.Filter ?? "");
    public bool IsEmpty => _isLoaded && !HasRows;
    public string EmptyText => IsFiltered ? $"По запросу «{_shown.Filter}» ничего не найдено" : "Здесь пока нет строк";

    public string OpenRowText => CanModify ? "Изменить" : "Открыть";
    public string DeleteText => Grid.SelectedRows.Count > 1 ? $"Удалить ({Grid.SelectedRows.Count})" : "Удалить";

    public string? ReadOnlyReason => !_isLoaded || CanModify
        ? null
        : IsView
            ? "Это представление: его строки можно только смотреть."
            : "У таблицы нет первичного ключа, поэтому её строки нельзя изменить или удалить.";

    public string? ActionHint => ReadOnlyReason ?? (HasSelection ? null : "Сначала выберите строку в таблице.");

    public string RangeText
    {
        get
        {
            if (!HasRows)
                return _isLoaded ? "Нет строк" : "";

            var range = $"{Russian.Number(_shown.Offset + 1)}–{Russian.Number(_shown.Offset + Grid.Rows.Count)}";
            return _total is { } total
                ? $"{range} из {(total.IsEstimate ? "≈ " : "")}{Russian.Number(total.Value)}"
                : range;
        }
    }

    public override Task RefreshAsync()
    {
        _areColumnsStale = true;
        _isTotalStale = true;
        return LoadAsync(_wanted);
    }

    protected override void Sort(ColumnHeader header)
    {
        var isSorted = _wanted.SortColumn == header.Name;
        _ = LoadAsync(_wanted with
        {
            SortColumn = isSorted && _wanted.SortDescending ? null : header.Name,
            SortDescending = isSorted && !_wanted.SortDescending,
            Offset = 0,
        });
    }

    protected override void ShowRow(ResultRow row) => Editor.Show(_columns, row, CanModify, DescribeKey(row));

    protected override async Task SaveRowAsync(IReadOnlyList<ColumnValue> changes)
    {
        var session = Connection.Session ?? throw new InvalidOperationException("Подключение закрыто.");
        if (Editor.IsCreating)
            await InsertAsync(session, changes);
        else if (Editor.Row is { } row)
            await UpdateAsync(session, row, changes);
    }

    protected override void OnSelectionChanged()
    {
        base.OnSelectionChanged();
        OnPropertyChanged(nameof(ActionHint));
        OnPropertyChanged(nameof(DeleteText));
        DeleteCommand.NotifyCanExecuteChanged();
        DuplicateRowCommand.NotifyCanExecuteChanged();
    }

    partial void OnPageSizeChanged(int value) => _ = LoadAsync(_wanted with { Limit = value, Offset = 0 });

    [RelayCommand]
    private Task ApplyFilterAsync()
    {
        if (!IsFilterPending)
            return Task.CompletedTask;

        _isTotalStale = true;
        return LoadAsync(_wanted with { Filter = FilterText.Trim(), Offset = 0 });
    }

    [RelayCommand]
    private Task ClearFilterAsync()
    {
        FilterText = "";
        return ApplyFilterAsync();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task PreviousPageAsync() => LoadAsync(_shown with { Offset = Math.Max(0, _shown.Offset - _shown.Limit) });

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private Task NextPageAsync() => LoadAsync(_shown with { Offset = _shown.Offset + _shown.Limit });

    [RelayCommand(CanExecute = nameof(CanInsert))]
    private async Task AddRowAsync()
    {
        if (!await Editor.ConfirmDiscardAsync())
            return;
        ShowsStructure = false;
        Editor.StartNew(_columns);
    }

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private async Task DuplicateRowAsync()
    {
        if (Grid.SelectedRows is [var row] && await Editor.ConfirmDiscardAsync())
            Editor.StartNew(_columns, row.Values);
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var rows = Grid.SelectedRows;
        var target = rows is [var single] ? $"Строка {DescribeKey(single)}" : Russian.CountRows(rows.Count);
        var confirmed = await _dialogs.ConfirmAsync(
            rows.Count == 1 ? "Удалить строку?" : "Удалить строки?",
            $"{target} из таблицы {Table}. Вернуть удалённое нельзя.",
            "Удалить",
            danger: true);
        if (!confirmed)
            return;

        var keys = rows.Select(KeyValues).ToArray();
        var deleted = 0;
        if (!await RunAsync(async (session, _) => deleted = await session.DeleteAsync(Table, keys, CancellationToken.None), canInterrupt: false))
            return;

        if (Editor.Row is { } edited && rows.Any(row => KeyOf(row) == KeyOf(edited)))
            Editor.Close();
        _isTotalStale = true;
        await LoadAsync(_shown);
        Connection.ShowStatus(deleted == rows.Count
            ? $"Удалено: {Russian.CountRows(deleted)}"
            : $"Удалено {deleted} из {rows.Count}: остальных строк уже не было");
    }

    private Task LoadAsync(TableRequest request, IReadOnlySet<string>? selectKeys = null)
    {
        _wanted = request;
        return RunAsync(async (session, cancellationToken) =>
        {
            if (_areColumnsStale)
            {
                var columns = await session.LoadColumnsAsync(Table, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                ShowColumns(columns);
                _areColumnsStale = false;
            }

            var rows = await session.LoadPageAsync(request, _columns, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (rows.Count == 0 && request.Offset > 0)
            {
                request = await FindLastPageAsync(session, request, cancellationToken);
                rows = await session.LoadPageAsync(request, _columns, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }

            ShowPage(request, rows, selectKeys);
            if (!_isTotalStale)
                return;

            var total = rows.Count < request.Limit
                ? new RowCount(request.Offset + rows.Count, IsEstimate: false)
                : await session.CountRowsAsync(request, _columns, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _total = total;
            _isTotalStale = false;
            NotifyPage();
        });
    }

    private async Task<TableRequest> FindLastPageAsync(IDatabaseSession session, TableRequest request, CancellationToken cancellationToken)
    {
        var total = await session.CountRowsAsync(request, _columns, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var lastPage = total is { IsEstimate: false, Value: > 0 } exact ? (exact.Value - 1) / request.Limit : 0;
        return request with { Offset = lastPage * request.Limit };
    }

    private async Task InsertAsync(IDatabaseSession session, IReadOnlyList<ColumnValue> values)
    {
        var inserted = await session.InsertAsync(Table, values, _columns, CancellationToken.None);
        _isTotalStale = true;
        if (inserted is null)
        {
            Editor.Close();
            await LoadAsync(_shown);
            Connection.ShowStatus("Сервер принял строку, но триггер таблицы её не вернул");
            return;
        }

        var row = new ResultRow(inserted);
        ShowRow(row);
        await LoadAsync(_shown, new HashSet<string> { KeyOf(row) });
        Connection.ShowStatus(CanModify ? $"Строка добавлена: {DescribeKey(row)}" : "Строка добавлена");
    }

    private async Task UpdateAsync(IDatabaseSession session, ResultRow row, IReadOnlyList<ColumnValue> changes)
    {
        var key = KeyOf(row);
        var values = await session.UpdateAsync(Table, changes, KeyValues(row), _columns, CancellationToken.None);
        foreach (var shown in Grid.Rows.Where(item => KeyOf(item) == key).ToArray())
            shown.Values = values;
        row.Values = values;
        ShowRow(row);
        if (IsLoading)
            await LoadAsync(_wanted);
        Connection.ShowStatus($"Строка сохранена: {DescribeKey(row)}");
    }

    private void ShowColumns(IReadOnlyList<ColumnRef> columns)
    {
        if (SameColumns(_columns, columns))
            return;

        Editor.Close();
        _columns = columns;
        _keyIndexes = TableSql.KeyColumns(columns).Select(key => columns.TakeWhile(column => column != key).Count()).ToArray();
        Structure = columns.Select(column => new ColumnNode(column)).ToArray();
        Grid.ShowColumns(columns);
        OnPropertyChanged(nameof(CanInsert));
        OnPropertyChanged(nameof(CanModify));
        OnPropertyChanged(nameof(OpenRowText));
        AddRowCommand.NotifyCanExecuteChanged();
    }

    private void ShowPage(TableRequest request, IReadOnlyList<string?[]> rows, IReadOnlySet<string>? selectKeys)
    {
        var selected = selectKeys ?? Grid.SelectedRows.Select(KeyOf).ToHashSet();
        var items = rows.Select(values => new ResultRow(values)).ToArray();
        _wanted = _shown = request;
        _isLoaded = true;
        if (_isTotalStale)
            _total = null;
        Grid.MarkSort(Grid.Headers.FirstOrDefault(header => header.Name == request.SortColumn), request.SortDescending);
        Grid.ShowRows(items, _keyIndexes.Length == 0 ? [] : items.Where(row => selected.Contains(KeyOf(row))).ToArray());
        NotifyPage();
    }

    private void NotifyPage()
    {
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(IsFilterPending));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ReadOnlyReason));
        OnPropertyChanged(nameof(ActionHint));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private ColumnValue[] KeyValues(ResultRow row) =>
        _keyIndexes.Select(index => new ColumnValue(_columns[index], row.Values[index])).ToArray();

    private string KeyOf(ResultRow row) => string.Join(KeySeparator, _keyIndexes.Select(index => row.Values[index]));

    private string? DescribeKey(ResultRow row) => _keyIndexes.Length == 0
        ? null
        : string.Join(", ", KeyValues(row).Select(value => $"{value.Column.Name} = {Shorten(value.Text)}"));

    private static string? Shorten(string? text) => text?.Length > KeyTextLength ? text[..KeyTextLength] + "…" : text;

    private static bool SameColumns(IReadOnlyList<ColumnRef> left, IReadOnlyList<ColumnRef> right) =>
        left.Count == right.Count && left.Zip(right).All(pair =>
            pair.First with { EnumLabels = [] } == pair.Second with { EnumLabels = [] }
            && pair.First.EnumLabels.SequenceEqual(pair.Second.EnumLabels));
}
