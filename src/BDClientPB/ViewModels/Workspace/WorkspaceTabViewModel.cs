using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;

namespace BDClientPB.ViewModels.Workspace;

public abstract partial class WorkspaceTabViewModel : ObservableObject
{
    private readonly AppServices _services;
    private CancellationTokenSource? _operation;
    private bool _canInterrupt = true;

    protected WorkspaceTabViewModel(ConnectionViewModel connection, AppServices services, TableName? table = null)
    {
        _services = services;
        Connection = connection;
        Grid = new ResultGridViewModel(Sort);
        Editor = new RowEditorViewModel(services.Dialogs, table, SaveRowAsync);
        Grid.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ResultGridViewModel.SelectedRows))
                OnSelectionChanged();
            else if (change.PropertyName == nameof(ResultGridViewModel.Rows))
                OnRowsChanged();
        };
    }

    public abstract string Title { get; }
    public abstract string Description { get; }
    public abstract string Icon { get; }

    public ResultGridViewModel Grid { get; }
    public RowEditorViewModel Editor { get; }
    public bool HasRows => Grid.Rows.Count > 0;
    public bool HasSelection => Grid.SelectedRows.Count > 0;
    public bool HasSingleSelection => Grid.SelectedRows.Count == 1;
    public string? SelectionText => Grid.SelectedRows.Count > 1 ? $"Выбрано: {Russian.CountRows(Grid.SelectedRows.Count)}" : null;
    public bool HasUnsavedChanges => Editor is { IsOpen: true, IsDirty: true };

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; protected set; }
    protected ConnectionViewModel Connection { get; }
    protected abstract string ExportName { get; }

    public abstract Task RefreshAsync();

    public Task<bool> ConfirmCloseAsync()
    {
        if (HasUnsavedChanges)
            Connection.SelectedTab = this;
        return Editor.ConfirmDiscardAsync();
    }

    public void Cancel() => _operation?.Cancel();

    protected abstract void Sort(ColumnHeader header);

    protected abstract void ShowRow(ResultRow row);

    protected virtual string Explain(Exception exception) => DbErrors.Humanize(exception);

    protected virtual Task SaveRowAsync(IReadOnlyList<ColumnValue> changes) => throw new NotSupportedException();

    protected async Task<bool> RunAsync(Func<IDatabaseSession, CancellationToken, Task> operation, bool canInterrupt = true)
    {
        if (_operation is not null && !_canInterrupt)
            return false;

        Cancel();
        if (Connection.Session is not { } session)
        {
            Error = "Подключение закрыто.";
            return false;
        }

        using var current = new CancellationTokenSource();
        _operation = current;
        _canInterrupt = canInterrupt;
        IsLoading = true;
        Error = null;
        try
        {
            await operation(session, current.Token);
            return true;
        }
        catch (Exception) when (current.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            Error = Explain(exception);
            return false;
        }
        finally
        {
            if (_operation == current)
            {
                _operation = null;
                IsLoading = false;
            }
        }
    }

    protected virtual void OnSelectionChanged()
    {
        if (Editor is { IsOpen: true, IsDirty: false, IsCreating: false } && Grid.SelectedRows is [var row])
            ShowRow(row);

        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSingleSelection));
        OnPropertyChanged(nameof(SelectionText));
        OpenRowCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CopyRowsCommand.NotifyCanExecuteChanged();
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    protected virtual void OnRowsChanged()
    {
        OnPropertyChanged(nameof(HasRows));
        ExportCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Select() => Connection.SelectedTab = this;

    [RelayCommand]
    private Task CloseAsync() => Connection.CloseTabAsync(this);

    [RelayCommand]
    private Task CloseOthersAsync() => Connection.CloseOtherTabsAsync(this);

    [RelayCommand]
    private void DismissError() => Error = null;

    [RelayCommand]
    private Task ReloadAsync() => RefreshAsync();

    [RelayCommand(CanExecute = nameof(HasSingleSelection))]
    private async Task OpenRowAsync()
    {
        if (Grid.SelectedRows is not [var row])
            return;

        if (!Editor.IsOpen || Editor.Row != row)
        {
            if (!await Editor.ConfirmDiscardAsync())
                return;
            ShowRow(row);
        }

        Editor.Focus(Grid.CurrentColumn?.Name);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyAsync() => Grid is { SelectedRows: [var row], CurrentColumn: { } column }
        ? CopyTextAsync(row.Values[column.Index] ?? "", $"Скопировано значение: {column.Name}")
        : CopyRowsAsync();

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyRowsAsync() =>
        CopyTextAsync(Grid.ToTsv(Grid.SelectedRows), $"Скопировано: {Russian.CountRows(Grid.SelectedRows.Count)}");

    [RelayCommand(CanExecute = nameof(HasRows))]
    private Task ExportAsync() => ExportRowsAsync(Grid.Rows);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ExportSelectedAsync() => ExportRowsAsync(Grid.SelectedRows);

    private async Task CopyTextAsync(string text, string status)
    {
        try
        {
            await _services.Clipboard.SetTextAsync(text);
            Connection.ShowStatus(status);
        }
        catch (Exception exception)
        {
            Error = "Не удалось скопировать. " + exception.Message;
        }
    }

    private async Task ExportRowsAsync(IReadOnlyList<ResultRow> rows)
    {
        try
        {
            if (await _services.Dialogs.SaveCsvAsync(ExportName + ".csv", Grid.ToCsv(rows)))
                Connection.ShowStatus($"Сохранено в CSV: {Russian.CountRows(rows.Count)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error = "Не удалось сохранить файл. " + exception.Message;
        }
    }
}
