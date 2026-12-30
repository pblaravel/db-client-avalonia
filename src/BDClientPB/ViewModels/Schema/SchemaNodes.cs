using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels.Schema;

public interface IRelationHost
{
    void OpenRelation(RelationNode relation);

    void OpenInQuery(RelationNode relation);

    Task CopyNameAsync(RelationNode relation);

    Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(TableName table);
}

public sealed partial class SchemaGroupNode(string title, IReadOnlyList<RelationNode> relations, Action changed) : ObservableObject
{
    public string Title { get; } = title;
    public IReadOnlyList<RelationNode> Relations { get; } = relations;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial int Count { get; set; } = relations.Count;

    partial void OnIsExpandedChanged(bool value) => changed();
}

public sealed partial class RelationNode(SchemaTreeRelation relation, IRelationHost host) : ObservableObject
{
    public TableName Table => relation.Table;
    public string Name => relation.Table.Name;
    public bool IsView => relation.Kind == DbObjectKind.View;
    public string Icon => IsView ? "IconView" : "IconTable";

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string? MatchNote { get; private set; }

    [ObservableProperty]
    public partial RelationDetails? Details { get; private set; }

    public bool ApplyFilter(string filter)
    {
        MatchNote = null;
        if (filter.Length == 0 || Contains(Table.ToString(), filter))
            return true;

        MatchNote = relation.Keys.FirstOrDefault(key => Contains(key.Name, filter) || Contains(key.Columns, filter)) is { } key
            ? "ключ " + key.Name
            : relation.Indexes.FirstOrDefault(index => Contains(index.Name, filter) || Contains(index.Columns, filter)) is { } index
                ? "индекс " + index.Name
                : null;
        return MatchNote is not null;
    }

    public void Restore(RelationNode previous)
    {
        if (previous.Details is { } details)
            ShowDetails(details.Columns);
        IsExpanded = previous.IsExpanded;
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && Details is not { Error: null })
            ShowDetails([]);
    }

    private void ShowDetails(IReadOnlyList<ColumnNode> knownColumns)
    {
        Details = new RelationDetails(relation, knownColumns);
        _ = Details.LoadColumnsAsync(host);
    }

    [RelayCommand]
    private void Open() => host.OpenRelation(this);

    [RelayCommand]
    private void OpenInQuery() => host.OpenInQuery(this);

    [RelayCommand]
    private Task CopyNameAsync() => host.CopyNameAsync(this);

    [RelayCommand]
    private void Expand() => IsExpanded = true;

    [RelayCommand]
    private void Collapse() => IsExpanded = false;

    private static bool Contains(string text, string filter) => text.Contains(filter, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class RelationDetails(SchemaTreeRelation relation, IReadOnlyList<ColumnNode> knownColumns) : ObservableObject
{
    public IReadOnlyList<KeyNode> Keys { get; } = relation.Keys.Select(key => new KeyNode(key)).ToArray();
    public IReadOnlyList<IndexNode> Indexes { get; } = relation.Indexes.Select(index => new IndexNode(index)).ToArray();

    public bool IsLoading => Columns.Count == 0 && Error is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public partial IReadOnlyList<ColumnNode> Columns { get; private set; } = knownColumns;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public partial string? Error { get; private set; }

    public async Task LoadColumnsAsync(IRelationHost host)
    {
        try
        {
            var linked = relation.Keys
                .Where(key => key.Kind == TableKeyKind.Foreign)
                .SelectMany(key => key.Columns.Split(", "))
                .ToHashSet(StringComparer.Ordinal);
            var columns = await host.LoadColumnsAsync(relation.Table);
            Columns = columns.Select(column => new ColumnNode(column, linked.Contains(column.Name))).ToArray();
        }
        catch (Exception exception)
        {
            Error = DbErrors.Humanize(exception);
        }
    }
}

public sealed class ColumnNode(ColumnRef column, bool isLinked = false)
{
    public string Name => column.Name;
    public string DataType { get; } = DataTypes.ShortName(column.DataType);
    public string? Icon => column.IsPrimaryKey ? "IconKey" : isLinked ? "IconLink" : null;
    public string Nullability => column.IsNullable ? "может быть NULL" : "обязательная";
    public string? DefaultValue => column.HasDefault ? DefaultValueText.Describe(column) : null;

    public string Description => string.Join("\n", new[]
    {
        column.DataType,
        Nullability,
        DefaultValue is null ? null : "по умолчанию: " + DefaultValue,
    }.OfType<string>());
}

public sealed class KeyNode(TableKeyInfo key)
{
    public string Name => key.Name;
    public string Columns => key.ReferencedTable is null ? key.Columns : $"{key.Columns} → {key.ReferencedTable}";

    public string Icon => key.Kind switch
    {
        TableKeyKind.Primary => "IconKey",
        TableKeyKind.Unique => "IconUnique",
        _ => "IconLink",
    };

    public string Kind => key.Kind switch
    {
        TableKeyKind.Primary => "первичный",
        TableKeyKind.Unique => "уникальный",
        _ => "внешний",
    };
}

public sealed class IndexNode(IndexInfo index)
{
    public string Name => index.Name;
    public string Columns => index.Columns;
    public string? Kind => index.IsUnique ? "уникальный" : null;
}
