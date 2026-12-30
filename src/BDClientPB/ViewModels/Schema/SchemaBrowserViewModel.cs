using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels.Schema;

public sealed partial class SchemaBrowserViewModel(IRelationHost host) : ObservableObject
{
    private const string DefaultSchema = "public";

    private IReadOnlyList<SchemaGroupNode> _groups = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial IReadOnlyList<object> Nodes { get; private set; } = [];

    [ObservableProperty]
    public partial string FilterText { get; set; } = "";

    public string? EmptyText => Nodes.Count > 0
        ? null
        : _groups.Count == 0 ? "В базе пока нет таблиц." : "Ничего не найдено.";

    private IEnumerable<RelationNode> Relations => _groups.SelectMany(group => group.Relations);

    public void Show(IReadOnlyList<SchemaTreeGroup> groups)
    {
        var opened = Relations.Where(relation => relation.Details is not null).ToDictionary(relation => relation.Table);
        var collapsed = _groups.Where(group => !group.IsExpanded).Select(group => group.Title).ToHashSet();
        var showSchema = groups.Any(group => group.Schema != DefaultSchema);

        _groups = groups.Select(group => CreateGroup(group, showSchema)).ToArray();
        foreach (var group in _groups)
            group.IsExpanded = !collapsed.Contains(group.Title);
        foreach (var relation in Relations)
        {
            if (opened.TryGetValue(relation.Table, out var previous))
                relation.Restore(previous);
        }

        Rebuild();
    }

    public void MarkActive(TableName? table)
    {
        foreach (var relation in Relations)
            relation.IsActive = relation.Table == table;
    }

    partial void OnFilterTextChanged(string value) => Rebuild();

    [RelayCommand]
    private void ClearFilter() => FilterText = "";

    private SchemaGroupNode CreateGroup(SchemaTreeGroup group, bool showSchema)
    {
        var kind = group.Kind == DbObjectKind.View ? "Представления" : "Таблицы";
        var title = showSchema ? $"{group.Schema} · {kind.ToLowerInvariant()}" : kind;
        return new SchemaGroupNode(title, group.Relations.Select(relation => new RelationNode(relation, host)).ToArray(), Rebuild);
    }

    private void Rebuild()
    {
        var filter = FilterText.Trim();
        var nodes = new List<object>();
        foreach (var group in _groups)
        {
            var matches = group.Relations.Where(relation => relation.ApplyFilter(filter)).ToArray();
            group.Count = matches.Length;
            if (matches.Length == 0)
                continue;

            nodes.Add(group);
            if (group.IsExpanded || filter.Length > 0)
                nodes.AddRange(matches);
        }

        Nodes = nodes;
    }
}
