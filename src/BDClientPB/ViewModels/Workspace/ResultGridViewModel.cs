using CommunityToolkit.Mvvm.ComponentModel;
using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels.Workspace;

public sealed partial class ResultGridViewModel(Action<ColumnHeader> sort) : ObservableObject
{
    [ObservableProperty]
    public partial IReadOnlyList<ColumnHeader> Headers { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ResultRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ResultRow> SelectedRows { get; set; } = [];

    [ObservableProperty]
    public partial ColumnHeader? CurrentColumn { get; set; }

    public void ShowColumns(IReadOnlyList<ColumnRef> columns)
    {
        ShowRows([], []);
        CurrentColumn = null;
        Headers = columns.Select((column, index) => new ColumnHeader(column, index)).ToArray();
    }

    public void ShowRows(IReadOnlyList<ResultRow> rows, IReadOnlyList<ResultRow> selected)
    {
        SelectedRows = [];
        Rows = rows;
        SelectedRows = selected;
    }

    public void Sort(ColumnHeader header) => sort(header);

    public void MarkSort(ColumnHeader? sorted, bool descending)
    {
        foreach (var header in Headers)
            header.Sort = header != sorted ? SortMark.None : descending ? SortMark.Descending : SortMark.Ascending;
    }

    public string ToCsv(IReadOnlyList<ResultRow> rows) => DelimitedText.Csv(Names(), rows.Select(row => row.Values));

    public string ToTsv(IReadOnlyList<ResultRow> rows) => DelimitedText.Tsv(Names(), rows.Select(row => row.Values));

    private string[] Names() => Headers.Select(header => header.Name).ToArray();
}
