using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;
using BDClientPB.Models;

namespace BDClientPB.ViewModels;

public interface IResultPresenter : INotifyPropertyChanged
{
    IReadOnlyList<ColumnHeaderModel> Headers { get; }
    int ColumnsStamp { get; }
    void SortBy(string columnName);
    void SetSelectedRows(IReadOnlyList<ResultRow> rows);
    event EventHandler? SelectionResetRequested;
}

public abstract partial class WorkspaceTabViewModel : ObservableObject, IResultPresenter
{
    private readonly List<ColumnHeaderModel> _headers = [];
    private string _headerSignature = "";
    private List<ResultRow> _selected = [];

    protected WorkspaceTabViewModel(
        Guid connectionId,
        string connectionName,
        string accentColor,
        Action<WorkspaceTabViewModel> select,
        Action<WorkspaceTabViewModel> close)
    {
        ConnectionId = connectionId;
        ConnectionName = connectionName;
        AccentColor = accentColor;
        SelectCommand = new RelayCommand(() => select(this));
        CloseCommand = new RelayCommand(() => close(this));
    }

    public Guid ConnectionId { get; }
    public IRelayCommand SelectCommand { get; }
    public IRelayCommand CloseCommand { get; }
    public ObservableCollection<ResultRow> Rows { get; } = [];
    public IReadOnlyList<ColumnHeaderModel> Headers => _headers;

    [ObservableProperty] private int _columnsStamp;
    [ObservableProperty] private string? _sortColumn;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _connectionName;
    [ObservableProperty] private string _accentColor;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;

    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public abstract string Title { get; }
    public abstract string ToolTipText { get; }

    public event EventHandler? SelectionResetRequested;

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnConnectionNameChanged(string value) => OnPropertyChanged(nameof(ToolTipText));

    partial void OnIsLoadingChanged(bool value) => OnLoadingChanged();

    protected virtual void OnLoadingChanged()
    {
    }

    public void UpdateConnection(string name, string accent)
    {
        ConnectionName = name;
        AccentColor = accent;
    }

    public void SetSelectedRows(IReadOnlyList<ResultRow> rows)
    {
        _selected = rows.ToList();
        SelectedCount = _selected.Count;
        OnSelectionChanged();
    }

    public abstract void SortBy(string columnName);

    protected IReadOnlyList<ResultRow> SelectedRows => _selected;

    protected virtual void OnSelectionChanged()
    {
    }

    protected virtual void OnRowsReplaced()
    {
    }

    protected void ReplaceRows(IReadOnlyList<object?[]> raw)
    {
        Rows.Clear();
        for (var i = 0; i < raw.Count; i++)
            Rows.Add(ResultRow.Create(i, raw[i]));
        RequestSelectionReset();
        OnRowsReplaced();
    }

    protected void RequestSelectionReset()
    {
        _selected.Clear();
        SelectedCount = 0;
        SelectionResetRequested?.Invoke(this, EventArgs.Empty);
        OnSelectionChanged();
    }

    protected void SetHeaders(IReadOnlyList<ColumnRef> columns)
    {
        var signature = string.Join("|", columns.Select(column => $"{column.Name}:{column.DataType}:{column.IsPrimaryKey}:{column.IsNullable}"));
        if (signature == _headerSignature)
        {
            UpdateSortMarks();
            return;
        }

        _headerSignature = signature;
        _headers.Clear();
        foreach (var column in columns)
            _headers.Add(ColumnHeaderModel.From(column));
        UpdateSortMarks();
        ColumnsStamp++;
    }

    protected void UpdateSortMarks()
    {
        foreach (var header in _headers)
            header.SortMark = header.Name == SortColumn ? (SortDescending ? "▼" : "▲") : "";
    }

    protected void ClearGrid()
    {
        _headerSignature = "";
        _headers.Clear();
        ColumnsStamp++;
        Rows.Clear();
        RequestSelectionReset();
    }

    public string BuildTsv(IReadOnlyList<ResultRow> rows)
    {
        var headers = _headers.Select(header => header.Name).ToArray();
        var cells = rows.Select(row => (IReadOnlyList<string>)row.Text).ToArray();
        return DelimitedText.Tsv(headers, cells);
    }

    public string BuildCsv(IReadOnlyList<ResultRow> rows)
    {
        var headers = _headers.Select(header => header.Name).ToArray();
        var cells = rows.Select(row => (IReadOnlyList<string>)row.Text);
        return DelimitedText.Csv(headers, cells);
    }

    protected static string JoinMessage(params string?[] parts)
    {
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part))
                continue;
            if (builder.Length > 0)
                builder.Append('\n');
            builder.Append(part);
        }

        return builder.ToString();
    }
}
