using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;

namespace BDClientPB.ViewModels.Workspace;

public enum RowEditorMode
{
    View,
    Edit,
    Create,
}

public sealed partial class RowEditorViewModel(
    IDialogService dialogs,
    TableName? table,
    Func<IReadOnlyList<ColumnValue>, Task> save) : ObservableObject
{
    private IReadOnlyList<ColumnRef> _columns = [];

    [ObservableProperty]
    public partial IReadOnlyList<RowFieldViewModel> Fields { get; private set; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string? Caption { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(SaveText), nameof(IsEditable), nameof(IsCreating))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial RowEditorMode Mode { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(ResetCommand))]
    public partial bool IsDirty { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(ResetCommand))]
    public partial bool IsSaving { get; private set; }

    public event Action<RowFieldViewModel>? FocusRequested;

    public ResultRow? Row { get; private set; }
    public bool IsEditable => Mode != RowEditorMode.View;
    public bool IsCreating => Mode == RowEditorMode.Create;
    public string Title => IsCreating ? "Новая строка" : "Строка";
    public string SaveText => IsCreating ? "Добавить строку" : "Сохранить";

    private bool CanSave => !IsSaving && (IsCreating || (IsEditable && IsDirty));
    private bool CanReset => !IsSaving && IsDirty;

    public void Show(IReadOnlyList<ColumnRef> columns, ResultRow row, bool canEdit, string? caption)
    {
        UseColumns(columns);
        Row = row;
        Mode = canEdit ? RowEditorMode.Edit : RowEditorMode.View;
        Caption = caption;
        Error = null;
        for (var i = 0; i < Fields.Count; i++)
            Fields[i].ShowValue(row.Values[i], canEdit);
        IsOpen = true;
    }

    public void StartNew(IReadOnlyList<ColumnRef> columns, string?[]? template = null)
    {
        UseColumns(columns);
        Row = null;
        Mode = RowEditorMode.Create;
        Caption = table?.ToString();
        Error = null;
        for (var i = 0; i < Fields.Count; i++)
        {
            Fields[i].ShowBlank();
            if (template is not null)
                Fields[i].Fill(template[i]);
        }

        IsOpen = true;
        Focus(null);
    }

    public void Focus(string? columnName)
    {
        var field = Fields.FirstOrDefault(field => field.Name == columnName)
            ?? Fields.FirstOrDefault(field => field.State == FieldState.Missing)
            ?? Fields.FirstOrDefault(field => !field.IsReadOnly && !field.IsDefault);
        if (field is not null)
            FocusRequested?.Invoke(field);
    }

    public void Close()
    {
        Row = null;
        IsOpen = false;
        foreach (var field in Fields)
            field.Reset();
    }

    public Task<bool> ConfirmDiscardAsync() => IsOpen && IsDirty
        ? dialogs.ConfirmAsync("Закрыть без сохранения?", "Вы изменили строку, но не сохранили её.", "Не сохранять", danger: true)
        : Task.FromResult(true);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var missing = Fields.Where(field => !field.Validate()).ToArray();
        if (missing.Length > 0)
        {
            Error = "Заполните обязательные поля: " + string.Join(", ", missing.Select(field => field.Name));
            FocusRequested?.Invoke(missing[0]);
            return;
        }

        var changes = Fields
            .Where(field => field.IsChanged)
            .Select(field => new ColumnValue(field.Column, field.Value))
            .ToArray();
        Error = null;
        IsSaving = true;
        try
        {
            await save(changes);
        }
        catch (Exception exception)
        {
            ShowError(exception, changes);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        Error = null;
        foreach (var field in Fields)
            field.Reset();
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (!IsSaving && await ConfirmDiscardAsync())
            Close();
    }

    private void UseColumns(IReadOnlyList<ColumnRef> columns)
    {
        if (ReferenceEquals(_columns, columns))
            return;

        _columns = columns;
        Fields = columns.Select(column => new RowFieldViewModel(column, UpdateDirty)).ToArray();
    }

    private void UpdateDirty() => IsDirty = IsEditable && Fields.Any(field => field.IsChanged);

    private void ShowError(Exception exception, IReadOnlyList<ColumnValue> changes)
    {
        Error = DbErrors.Humanize(exception, table);
        var column = DbErrors.FindColumn(exception, changes);
        if (Fields.FirstOrDefault(field => field.Name == column) is not { } field)
            return;

        field.HasError = true;
        FocusRequested?.Invoke(field);
    }
}
