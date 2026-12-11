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
    public string QualifiedName => $"{Schema}.{Name}";
    public IRelayCommand OpenCommand { get; }
    public IRelayCommand CopyNameCommand { get; }
    public IRelayCommand PrefillCommand { get; }
    [ObservableProperty] private bool _isActive;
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

    public void ApplyCatalog(IReadOnlyList<SchemaObject> objects)
    {
        _schemas.Clear();
        SchemaBucket? current = null;
        foreach (var item in objects)
        {
            if (current is null || current.Name != item.Schema)
            {
                current = new SchemaBucket(item.Schema);
                _schemas.Add(current);
            }

            current.Relations.Add(new RelationNode(
                item.Schema,
                item.Name,
                item.Kind,
                _owner.OpenRelation,
                _owner.CopyRelationName,
                _owner.PrefillRelation));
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
            var relations = bucket.Relations.Where(relation =>
                filter.Length == 0
                || relation.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || relation.Schema.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            if (relations.Count == 0)
                continue;
            Nodes.Add(new SchemaGroupNode { Name = bucket.Name, Count = relations.Count });
            foreach (var relation in relations)
                Nodes.Add(relation);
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

    private sealed class SchemaBucket(string name)
    {
        public string Name { get; } = name;
        public List<RelationNode> Relations { get; } = [];
    }
}
