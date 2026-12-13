namespace BDClientPB.Core.Workspaces;

public sealed class WorkspaceSwitcher<T> where T : class
{
    private readonly Dictionary<Guid, List<T>> _tabs = [];
    private readonly Dictionary<Guid, T?> _selected = [];
    private Guid? _active;

    public Guid? ActiveConnectionId => _active;

    public IReadOnlyList<T> VisibleTabs =>
        _active is Guid id && _tabs.TryGetValue(id, out var tabs) ? tabs : [];

    public T? SelectedTab =>
        _active is Guid id && _selected.TryGetValue(id, out var selected) ? selected : null;

    public IReadOnlyList<T> TabsOf(Guid connectionId) =>
        _tabs.TryGetValue(connectionId, out var tabs) ? tabs.ToArray() : [];

    public IEnumerable<T> AllTabs => _tabs.Values.SelectMany(tabs => tabs);

    public void Activate(Guid connectionId)
    {
        _tabs.TryAdd(connectionId, []);
        _active = connectionId;
    }

    public void Open(T tab)
    {
        if (_active is not Guid id)
            throw new InvalidOperationException("Нет активного подключения.");

        var tabs = _tabs[id];
        if (!tabs.Contains(tab))
            tabs.Add(tab);
        _selected[id] = tab;
    }

    public void Select(T tab)
    {
        if (_active is not Guid id || !_tabs.TryGetValue(id, out var tabs) || !tabs.Contains(tab))
            return;
        _selected[id] = tab;
    }

    public bool Close(T tab)
    {
        if (_active is not Guid id || !_tabs.TryGetValue(id, out var tabs) || !tabs.Remove(tab))
            return false;

        if (ReferenceEquals(_selected.GetValueOrDefault(id), tab))
            _selected[id] = tabs.Count == 0 ? null : tabs[^1];
        return true;
    }

    public void Forget(Guid connectionId)
    {
        _tabs.Remove(connectionId);
        _selected.Remove(connectionId);
        if (_active == connectionId)
            _active = null;
    }
}
