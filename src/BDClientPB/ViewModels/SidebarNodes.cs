using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;

namespace BDClientPB.ViewModels;

public sealed class SchemaGroupNode
{
    public required string Name { get; init; }
    public int Count { get; init; }
    public string Label => $"{Name}   ·   {Count}";
}

public partial class RelationNode : ObservableObject
{
    public RelationNode(
        string schema,
        string name,
        DbObjectKind kind,
        Action<RelationNode> open,
        Action<RelationNode> copyName,
        Action<RelationNode> prefill)
    {
        Schema = schema;
        Name = name;
        Kind = kind;
        IsView = kind == DbObjectKind.View;
        Mark = IsView ? "V" : "T";
        OpenCommand = new RelayCommand(() => open(this));
        CopyNameCommand = new RelayCommand(() => copyName(this));
        PrefillCommand = new RelayCommand(() => prefill(this));
    }

    public string Schema { get; }
    public string Name { get; }
    public DbObjectKind Kind { get; }
    public bool IsView { get; }
    public string Mark { get; }
    public IReadOnlyList<IndexNode> Indexes { get; private set; } = [];
    public IReadOnlyList<KeyNode> Keys { get; private set; } = [];
    public bool HasKeys => Keys.Count > 0;
    public string KeyCountText => Keys.Count.ToString();
    public string KeysChevron => IsKeysExpanded ? "▾" : "▸";
    public string QualifiedName => $"{Schema}.{Name}";
    public IRelayCommand OpenCommand { get; }
    public IRelayCommand CopyNameCommand { get; }
    public IRelayCommand PrefillCommand { get; }
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isKeysExpanded;

    partial void OnIsKeysExpandedChanged(bool value) => OnPropertyChanged(nameof(KeysChevron));

    [RelayCommand]
    private void ToggleKeys() => IsKeysExpanded = !IsKeysExpanded;

    public void SetIndexes(IReadOnlyList<IndexInfo> indexes)
    {
        Indexes = indexes.Select(index => new IndexNode(index)).ToArray();
    }

    public void SetKeys(IReadOnlyList<TableKeyInfo> keys)
    {
        Keys = keys.Select(key => new KeyNode(key)).ToArray();
        OnPropertyChanged(nameof(HasKeys));
        OnPropertyChanged(nameof(KeyCountText));
    }
}

public sealed class IndexNode
{
    public IndexNode(IndexInfo index)
    {
        Name = index.Name;
        Columns = index.Columns;
        IsUnique = index.IsUnique;
        IsPrimary = index.IsPrimary;
    }

    public string Name { get; }
    public string Columns { get; }
    public bool IsUnique { get; }
    public bool IsPrimary { get; }
    public string Badge => IsPrimary ? "ключ" : IsUnique ? "уникальный" : "индекс";
}

public sealed class KeyNode
{
    public KeyNode(TableKeyInfo key)
    {
        Name = key.Name;
        Columns = key.Columns;
        Kind = key.Kind;
    }

    public string Name { get; }
    public string Columns { get; }
    public TableKeyKind Kind { get; }
    public string Badge => Kind switch
    {
        TableKeyKind.Primary => "первичный",
        TableKeyKind.Unique => "уникальный",
        _ => "внешний",
    };
}

public partial class ConnectionItemViewModel : ObservableObject
{
    private readonly MainWindowViewModel _owner;
    private readonly List<SchemaBucket> _schemas = [];

    public ConnectionItemViewModel(BDClientPB.Core.Connections.ConnectionProfile profile, MainWindowViewModel owner)
    {
        Profile = profile;
        _owner = owner;
    }

    public BDClientPB.Core.Connections.ConnectionProfile Profile { get; set; }
    public Guid Id => Profile.Id;
    public string Name => string.IsNullOrWhiteSpace(Profile.Name) ? Profile.Database : Profile.Name;
    public string Endpoint => $"{Profile.Host}:{Profile.Port} · {Profile.Database}";
    public string Color => string.IsNullOrWhiteSpace(Profile.Color) ? "#7C6AF2" : Profile.Color;

    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isConnecting;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _serverVersion;
    [ObservableProperty] private string _filterText = "";
    [ObservableProperty] private int _tableCount;

    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public string TreeCaption => IsConnecting
        ? "Подключение…"
        : IsConnected
            ? $"{TableCount} {Russian.Noun(TableCount, "объект", "объекта", "объектов")}"
            : "Не подключено";

    public System.Collections.ObjectModel.ObservableCollection<object> Nodes { get; } = [];

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnIsConnectedChanged(bool value) => OnPropertyChanged(nameof(TreeCaption));

    partial void OnIsConnectingChanged(bool value) => OnPropertyChanged(nameof(TreeCaption));

    partial void OnTableCountChanged(int value) => OnPropertyChanged(nameof(TreeCaption));

    partial void OnFilterTextChanged(string value) => RebuildNodes();

    public void NotifyProfileChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Endpoint));
        OnPropertyChanged(nameof(Color));
    }

    public void ApplyCatalog(IReadOnlyList<SchemaObject> objects, IReadOnlyList<IndexInfo> indexes, IReadOnlyList<TableKeyInfo> keys)
    {
        _schemas.Clear();
        foreach (var group in SchemaTree.Build(objects, indexes, keys))
        {
            var bucket = new SchemaBucket(group.Schema, group.KindLabel);
            foreach (var relation in group.Relations)
            {
                var node = new RelationNode(
                    relation.Schema,
                    relation.Name,
                    relation.Kind,
                    _owner.OpenRelation,
                    _owner.CopyRelationName,
                    _owner.PrefillRelation);
                node.SetIndexes(relation.Indexes);
                node.SetKeys(relation.Keys);
                bucket.Relations.Add(node);
            }

            _schemas.Add(bucket);
        }

        TableCount = objects.Count;
        RebuildNodes();
    }

    public void ClearCatalog()
    {
        _schemas.Clear();
        Nodes.Clear();
        TableCount = 0;
        ServerVersion = null;
    }

    public void MarkActive(string? key)
    {
        foreach (var bucket in _schemas)
        {
            foreach (var relation in bucket.Relations)
                relation.IsActive = key == $"{Id}|{relation.Schema}|{relation.Name}";
        }
    }

    public void RebuildNodes()
    {
        Nodes.Clear();
        var filter = FilterText.Trim();
        foreach (var bucket in _schemas)
        {
            var relations = new List<(RelationNode Relation, IReadOnlyList<IndexNode> Indexes)>();
            foreach (var relation in bucket.Relations)
            {
                var relationMatches = filter.Length == 0
                    || relation.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || relation.Schema.Contains(filter, StringComparison.OrdinalIgnoreCase);
                var indexes = relationMatches
                    ? relation.Indexes
                    : relation.Indexes.Where(index =>
                        index.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || index.Columns.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
                var keyMatches = filter.Length > 0 && relation.Keys.Any(key =>
                    key.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || key.Columns.Contains(filter, StringComparison.OrdinalIgnoreCase));
                if (keyMatches && !relationMatches)
                    relation.IsKeysExpanded = true;
                if (relationMatches || indexes.Count > 0 || keyMatches)
                    relations.Add((relation, indexes));
            }

            if (relations.Count == 0)
                continue;
            Nodes.Add(new SchemaGroupNode { Name = $"{bucket.Name} · {bucket.KindLabel}", Count = relations.Count });
            foreach (var (relation, indexes) in relations)
            {
                Nodes.Add(relation);
                foreach (var index in indexes)
                    Nodes.Add(index);
            }
        }
    }

    [RelayCommand]
    private Task SelectAsync() => _owner.SelectConnectionAsync(this);

    [RelayCommand]
    private Task DisconnectAsync() => _owner.DisconnectAsync(this);

    [RelayCommand]
    private Task RefreshAsync() => _owner.RefreshSchemaAsync(this);

    [RelayCommand]
    private Task EditAsync() => _owner.EditAsync(this);

    [RelayCommand]
    private Task DuplicateAsync() => _owner.DuplicateAsync(this);

    [RelayCommand]
    private Task RemoveAsync() => _owner.RemoveAsync(this);

    private sealed class SchemaBucket(string name, string kindLabel)
    {
        public string Name { get; } = name;
        public string KindLabel { get; } = kindLabel;
        public List<RelationNode> Relations { get; } = [];
    }
}
