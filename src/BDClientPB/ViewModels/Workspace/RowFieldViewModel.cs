using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels.Workspace;

public enum FieldState
{
    Value,
    Null,
    Default,
    Missing,
}

public sealed partial class RowFieldViewModel : ObservableObject
{
    public const int MaxEditableLength = 50_000;

    private const int ShortTextLength = 100;
    private const int PartialLength = 2_000;

    private readonly Action _changed;
    private FieldState _initialState;
    private string _initialText = "";
    private bool _isApplying;

    public RowFieldViewModel(ColumnRef column, Action changed)
    {
        _changed = changed;
        Column = column;
        DataType = DataTypes.ShortName(column.DataType);
        Choices = column.Kind == DataTypeKind.Boolean ? ["true", "false"] : column.EnumLabels;
    }

    public ColumnRef Column { get; }
    public string Name => Column.Name;
    public string DataType { get; }
    public IReadOnlyList<string> Choices { get; }
    public bool HasChoices => Choices.Count > 0;
    public bool IsCode => Column.Kind is DataTypeKind.Json or DataTypeKind.Binary;

    public bool IsMultiline => Column.Kind switch
    {
        DataTypeKind.Text => DataTypes.MaxLength(Column.DataType) is not <= ShortTextLength,
        DataTypeKind.Json or DataTypeKind.Array or DataTypeKind.Other => true,
        _ => false,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Choice))]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNull), nameof(IsDefault), nameof(Placeholder), nameof(Choice))]
    public partial FieldState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBeNull), nameof(CanBeDefault), nameof(CanBeNow))]
    public partial bool IsReadOnly { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBeDefault))]
    public partial bool IsNew { get; private set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? Note { get; private set; }

    public bool IsNull => State == FieldState.Null;
    public bool IsDefault => State == FieldState.Default;
    public bool CanBeNull => Column.IsNullable && !IsReadOnly;
    public bool CanBeDefault => IsNew && Column.HasDefault && !IsReadOnly;
    public bool CanBeNow => !IsReadOnly && NowFormat is not null;
    public string NowText => DataType == "date" ? "Сегодня" : "Сейчас";
    public bool IsChanged => State != _initialState || Text != _initialText;
    public string? Value => State == FieldState.Value ? Text : null;

    public string? Choice
    {
        get => Value;
        set
        {
            if (value is not null)
                Text = value;
        }
    }

    public string Placeholder => State switch
    {
        FieldState.Null => CellText.Null,
        FieldState.Default => DefaultValueText.Describe(Column),
        FieldState.Missing => "обязательное поле",
        _ => "пустая строка",
    };

    private string? NowFormat => Column.Kind != DataTypeKind.DateTime
        ? null
        : DataType.Split('(')[0] switch
        {
            "date" => "yyyy-MM-dd",
            "timestamp" => "yyyy-MM-dd HH:mm:ss",
            "timestamptz" => "yyyy-MM-dd HH:mm:sszzz",
            "time" => "HH:mm:ss",
            "timetz" => "HH:mm:sszzz",
            _ => null,
        };

    public void ShowValue(string? value, bool canEdit)
    {
        var isTooLong = value?.Length > MaxEditableLength;
        Note = isTooLong ? $"Показано начало: в значении {Russian.Number(value!.Length)} символов." : null;
        IsNew = false;
        IsReadOnly = !canEdit || !Column.IsWritable || isTooLong || TableSql.IsSizeOnly(Column, value);
        _initialState = value is null ? FieldState.Null : FieldState.Value;
        _initialText = isTooLong ? value![..PartialLength] + "…" : Shown(value);
        Reset();
    }

    public void ShowBlank()
    {
        Note = null;
        IsNew = true;
        IsReadOnly = !Column.IsWritable;
        _initialState = Column.HasDefault ? FieldState.Default : Column.IsNullable ? FieldState.Null : FieldState.Missing;
        _initialText = "";
        Reset();
    }

    public void Fill(string? value)
    {
        if (IsReadOnly || TableSql.IsSizeOnly(Column, value) || (Column.IsPrimaryKey && Column.HasDefault))
            return;
        Apply(value is null ? FieldState.Null : FieldState.Value, Shown(value));
    }

    public void Reset() => Apply(_initialState, _initialText);

    public bool Validate()
    {
        HasError = State == FieldState.Missing;
        return !HasError;
    }

    partial void OnTextChanged(string value)
    {
        if (_isApplying)
            return;

        HasError = false;
        State = !string.IsNullOrEmpty(value) || Column.Kind == DataTypeKind.Text ? FieldState.Value : ClearedState();
        _changed();
    }

    [RelayCommand]
    private void SetNull() => Apply(IsNull && Column.Kind == DataTypeKind.Text ? FieldState.Value : FieldState.Null, "");

    [RelayCommand]
    private void SetDefault() => Apply(FieldState.Default, "");

    [RelayCommand]
    private void SetNow() => Text = DateTimeOffset.Now.ToString(NowFormat, CultureInfo.InvariantCulture);

    private FieldState ClearedState() => IsNew ? _initialState : Column.IsNullable ? FieldState.Null : FieldState.Missing;

    private string Shown(string? value) => value is null ? "" : Column.Kind == DataTypeKind.Json ? JsonText.Indent(value) : value;

    private void Apply(FieldState state, string text)
    {
        _isApplying = true;
        Text = text;
        _isApplying = false;
        State = state;
        HasError = false;
        _changed();
    }
}
