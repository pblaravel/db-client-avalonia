using CommunityToolkit.Mvvm.ComponentModel;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels.Workspace;

public enum SortMark
{
    None,
    Ascending,
    Descending,
}

public sealed partial class ColumnHeader(ColumnRef column, int index) : ObservableObject
{
    public int Index { get; } = index;
    public ColumnRef Column { get; } = column;
    public string Name => Column.Name;
    public string DataType { get; } = DataTypes.ShortName(column.DataType);
    public bool IsKey => Column.IsPrimaryKey;
    public bool IsNumber => Column.Kind == DataTypeKind.Number;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortIcon))]
    public partial SortMark Sort { get; set; }

    public string? SortIcon => Sort switch
    {
        SortMark.Ascending => "IconArrowUp",
        SortMark.Descending => "IconArrowDown",
        _ => null,
    };
}
