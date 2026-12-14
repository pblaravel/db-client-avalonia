using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Core.Workspaces;
using BDClientPB.Services;

namespace BDClientPB.ViewModels;

public partial class MainWindowViewModel : ObservableObject, ISessionRegistry, IDisposable
{
    private readonly ConnectionStore _store;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly Dictionary<Guid, PostgresSession> _sessions = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _connectCts = [];
    private readonly object _sessionGate = new();
    private readonly WorkspaceSwitcher<WorkspaceTabViewModel> _workspaces = new();
    private int _queryNumber;

    public MainWindowViewModel(ConnectionStore store, IDialogService dialogs)
        : this(store, dialogs, (IClipboardService)dialogs)
    {
    }

    public MainWindowViewModel(ConnectionStore store, IDialogService dialogs, IClipboardService clipboard)
    {
        _store = store;
        _dialogs = dialogs;
        _clipboard = clipboard;
        Connections.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasConnections));
        Tabs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasTab));
            OnPropertyChanged(nameof(ShowOpenHint));
            if (SelectedTab is not null && !Tabs.Contains(SelectedTab))
                SelectedTab = Tabs.LastOrDefault();
        };
    }

    public ObservableCollection<ConnectionItemViewModel> Connections { get; } = [];
    public ObservableCollection<WorkspaceTabViewModel> Tabs { get; } = [];

    [ObservableProperty] private ConnectionItemViewModel? _selectedConnection;
    [ObservableProperty] private WorkspaceTabViewModel? _selectedTab;
    [ObservableProperty] private string _statusText = "Добавьте подключение к PostgreSQL";

    public bool HasConnections => Connections.Count > 0;
    public bool HasSelectedConnection => SelectedConnection is not null;
    public bool HasTab => Tabs.Count > 0;
    public bool ShowWelcome => !HasConnections;
    public bool ShowOpenHint => HasConnections && !HasTab;
    public string ActiveConnectionLabel => SelectedConnection is null
        ? "Нет подключения"
        : SelectedConnection.IsConnected
            ? $"{SelectedConnection.Name}  ·  {SelectedConnection.Endpoint}"
            : SelectedConnection.Name;

    public PostgresSession? TryGet(Guid connectionId) =>
        _sessions.TryGetValue(connectionId, out var session) ? session : null;

    public void Initialize()
    {
        try
        {
            foreach (var profile in _store.Load())
                Connections.Add(new ConnectionItemViewModel(profile, this));
            StatusText = Connections.Count == 0
                ? "Добавьте подключение к PostgreSQL"
                : "Выберите подключение сверху";
            SelectedConnection = Connections.FirstOrDefault();
        }
        catch (Exception exception)
        {
            StatusText = "Не удалось прочитать сохранённые подключения: " + exception.Message;
        }

        RefreshChrome();
    }

    partial void OnSelectedConnectionChanged(ConnectionItemViewModel? value)
    {
        foreach (var connection in Connections)
            connection.IsSelected = connection == value;
        if (value is not null)
            _workspaces.Activate(value.Id);
        SyncVisibleTabs();
        OnPropertyChanged(nameof(HasSelectedConnection));
        RefreshChrome();
    }

    partial void OnSelectedTabChanged(WorkspaceTabViewModel? value)
    {
        foreach (var tab in Tabs)
            tab.IsSelected = tab == value;
        OnPropertyChanged(nameof(HasTab));
        OnPropertyChanged(nameof(ShowOpenHint));
        MarkActiveRelations();
    }

    [RelayCommand]
    private Task AddConnectionAsync() => CreateConnectionAsync(null);

    public async Task SelectConnectionAsync(ConnectionItemViewModel item)
    {
        SelectedConnection = item;
        if (!item.IsConnected && !item.IsConnecting)
            await ConnectAsync(item);
    }

    public async Task ConnectAsync(ConnectionItemViewModel item)
    {
        if (item.IsConnected || item.IsConnecting)
            return;

        var cts = new CancellationTokenSource();
        _connectCts[item.Id] = cts;
        item.IsConnecting = true;
        item.Error = null;
        RefreshChrome();
        PostgresSession? session = null;
        try
        {
            if (item.Profile.Password is null)
            {
                var entered = await _dialogs.AskPasswordAsync(item.Name);
                if (entered is null || cts.IsCancellationRequested)
                {
                    item.Error = cts.IsCancellationRequested ? null : "Подключение отменено.";
                    return;
                }

                item.Profile.Password = entered;
            }

            session = await PostgresSession.OpenAsync(item.Profile, item.Profile.Password, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            var committed = false;
            lock (_sessionGate)
            {
                if (!cts.IsCancellationRequested)
                {
                    _sessions[item.Id] = session;
                    session = null;
                    item.ServerVersion = _sessions[item.Id].ServerVersion;
                    item.IsConnected = true;
                    item.Error = null;
                    committed = true;
                }
            }

            if (!committed)
                return;

            await PublishCatalogAsync(item, cts.Token);
            lock (_sessionGate)
            {
                if (!_sessions.ContainsKey(item.Id))
                {
                    item.IsConnected = false;
                    item.ClearCatalog();
                    return;
                }
            }
            if (item.Profile.SavePassword)
                SaveConnections();
            StatusText = $"Подключено к {item.Name} · {item.ServerVersion}";
        }
        catch (OperationCanceledException)
        {
            item.Error = null;
        }
        catch (Exception exception)
        {
            if (DbErrors.IsAuthFailure(exception))
                item.Profile.Password = null;
            item.Error = DbErrors.Humanize(exception);
            item.IsConnected = false;
            StatusText = "Не удалось подключиться";
        }
        finally
        {
            if (session is not null)
                await session.DisposeAsync();
            _connectCts.Remove(item.Id);
            item.IsConnecting = false;
            RefreshChrome();
            cts.Dispose();
        }
    }

    public async Task DisconnectAsync(ConnectionItemViewModel item)
    {
        PostgresSession? session = null;
        lock (_sessionGate)
        {
            if (_connectCts.TryGetValue(item.Id, out var cts))
                cts.Cancel();
            if (_sessions.Remove(item.Id, out var open))
                session = open;
            item.IsConnected = false;
        }

        if (session is not null)
            await session.DisposeAsync();
        item.ClearCatalog();
        CloseTabsFor(item.Id);
        StatusText = $"Отключено от {item.Name}";
        RefreshChrome();
    }

    public async Task RefreshSchemaAsync(ConnectionItemViewModel item)
    {
        if (!_sessions.ContainsKey(item.Id))
            return;
        try
        {
            item.IsConnecting = true;
            await PublishCatalogAsync(item, CancellationToken.None);
            item.Error = null;
            StatusText = $"Список таблиц обновлён · {item.Name}";
            MarkActiveRelations();
        }
        catch (Exception exception)
        {
            item.Error = DbErrors.Humanize(exception);
        }
        finally
        {
            item.IsConnecting = false;
        }
    }

    public async Task EditAsync(ConnectionItemViewModel item)
    {
        var result = await _dialogs.EditConnectionAsync(item.Profile.Clone(), isNew: false);
        if (result is null)
            return;

        result.Id = item.Profile.Id;
        var changed = !item.Profile.SameServer(result);
        if (changed && (item.IsConnected || item.IsConnecting))
            await DisconnectAsync(item);
        item.Profile = result;
        item.NotifyProfileChanged();
        foreach (var tab in Tabs.Where(tab => tab.ConnectionId == item.Id))
            tab.UpdateConnection(item.Name, item.Color);
        SaveConnections();
        RefreshChrome();
        StatusText = changed
            ? $"«{item.Name}» обновлено. Подключитесь снова."
            : $"«{item.Name}» сохранено.";
    }

    public async Task DuplicateAsync(ConnectionItemViewModel item)
    {
        var draft = item.Profile.Clone();
        draft.Id = Guid.NewGuid();
        draft.Name += " копия";
        draft.Color = ConnectionColors.ForIndex(Connections.Count);
        var result = await _dialogs.EditConnectionAsync(draft, isNew: true);
        if (result is null)
            return;
        result.Id = draft.Id;
        result.Color = draft.Color;
        Connections.Add(new ConnectionItemViewModel(result, this));
        SaveConnections();
        StatusText = $"Добавлено «{result.Name}».";
    }

    public async Task RemoveAsync(ConnectionItemViewModel item)
    {
        var confirmed = await _dialogs.ConfirmAsync(
            "Удалить подключение",
            $"Удалить «{item.Name}» из списка? База на сервере не изменится.",
            "Удалить",
            danger: true);
        if (!confirmed)
            return;

        await DisconnectAsync(item);
        Connections.Remove(item);
        if (SelectedConnection == item)
            SelectedConnection = Connections.FirstOrDefault();
        SaveConnections();
        StatusText = "Подключение удалено.";
        RefreshChrome();
    }

    public void OpenRelation(RelationNode node)
    {
        if (SelectedConnection is not { IsConnected: true } connection)
            return;

        var key = $"{connection.Id}|{node.Schema}|{node.Name}";
        var existing = _workspaces.TabsOf(connection.Id).OfType<TableTabViewModel>().FirstOrDefault(tab => tab.Key == key);
        if (existing is not null)
        {
            _workspaces.Select(existing);
            SyncVisibleTabs();
            return;
        }

        var tab = new TableTabViewModel(
            connection.Id,
            connection.Name,
            connection.Color,
            node.Schema,
            node.Name,
            node.IsView,
            this,
            _dialogs,
            _clipboard,
            SelectTab,
            CloseTab);
        _workspaces.Open(tab);
        SyncVisibleTabs();
        _ = tab.LoadAsync();
    }

    public void CopyRelationName(RelationNode node)
    {
        _ = _clipboard.SetTextAsync(node.QualifiedName);
        StatusText = $"Скопировано {node.QualifiedName}";
    }

    public void PrefillRelation(RelationNode node)
    {
        if (SelectedConnection is not { IsConnected: true } connection)
            return;
        var sql = $"select *\nfrom {SqlIdentifier.Quote(node.Schema)}.{SqlIdentifier.Quote(node.Name)}\nlimit 100;";
        OpenQuery(connection, sql);
    }

    [RelayCommand]
    private void NewQuery()
    {
        if (SelectedConnection is not { IsConnected: true } connection)
        {
            StatusText = "Сначала подключитесь к базе.";
            return;
        }

        OpenQuery(connection, "select current_database() as database, current_user as \"user\", version() as version;");
    }

    [RelayCommand]
    private async Task RefreshSelectedAsync()
    {
        switch (SelectedTab)
        {
            case TableTabViewModel table:
                await table.RefreshAsync();
                break;
            case QueryTabViewModel query:
                await query.ExecuteAsync();
                break;
            default:
                if (SelectedConnection is { IsConnected: true } connection)
                    await RefreshSchemaAsync(connection);
                break;
        }
    }

    [RelayCommand]
    private async Task RunQueryAsync()
    {
        if (SelectedTab is QueryTabViewModel query)
            await query.ExecuteAsync();
    }

    public void Dispose()
    {
        foreach (var cts in _connectCts.Values)
            cts.Cancel();
        foreach (var tab in _workspaces.AllTabs)
        {
            if (tab is TableTabViewModel table)
                table.Cancel();
            if (tab is QueryTabViewModel query)
                query.Cancel();
        }

        lock (_sessionGate)
        {
            foreach (var session in _sessions.Values)
                session.Dispose();
            _sessions.Clear();
        }
    }

    private async Task CreateConnectionAsync(ConnectionProfile? source)
    {
        var draft = source ?? new ConnectionProfile
        {
            Name = "Подключение " + (Connections.Count + 1),
            Color = ConnectionColors.ForIndex(Connections.Count),
            Host = "localhost",
            Port = 5432,
            Database = "postgres",
            Username = "postgres",
            Ssl = SslChoice.Prefer,
        };
        var result = await _dialogs.EditConnectionAsync(draft, isNew: true);
        if (result is null)
            return;
        if (result.Id == Guid.Empty || Connections.Any(connection => connection.Id == result.Id))
            result.Id = Guid.NewGuid();
        if (string.IsNullOrWhiteSpace(result.Color))
            result.Color = ConnectionColors.ForIndex(Connections.Count);
        var item = new ConnectionItemViewModel(result, this);
        Connections.Add(item);
        SaveConnections();
        await SelectConnectionAsync(item);
    }

    private void OpenQuery(ConnectionItemViewModel connection, string sql)
    {
        var tab = new QueryTabViewModel(
            connection.Id,
            connection.Name,
            connection.Color,
            ++_queryNumber,
            sql,
            this,
            _dialogs,
            _clipboard,
            SelectTab,
            CloseTab);
        _workspaces.Open(tab);
        SyncVisibleTabs();
    }

    private void SelectTab(WorkspaceTabViewModel tab)
    {
        _workspaces.Select(tab);
        SelectedTab = tab;
    }

    private void CloseTab(WorkspaceTabViewModel tab)
    {
        if (tab is TableTabViewModel table)
            table.Cancel();
        if (tab is QueryTabViewModel query)
            query.Cancel();
        _workspaces.Close(tab);
        SyncVisibleTabs();
    }

    private void CloseTabsFor(Guid connectionId)
    {
        foreach (var tab in _workspaces.TabsOf(connectionId))
        {
            if (tab is TableTabViewModel table)
                table.Cancel();
            if (tab is QueryTabViewModel query)
                query.Cancel();
        }

        _workspaces.Forget(connectionId);
        if (SelectedConnection?.Id == connectionId)
            SyncVisibleTabs();
    }

    private void SyncVisibleTabs()
    {
        Tabs.Clear();
        foreach (var tab in _workspaces.VisibleTabs)
            Tabs.Add(tab);
        SelectedTab = _workspaces.SelectedTab;
        MarkActiveRelations();
    }

    private async Task PublishCatalogAsync(ConnectionItemViewModel item, CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(item.Id, out var session))
            return;
        var catalog = await session.LoadCatalogAsync(cancellationToken);
        var indexes = await session.LoadIndexesAsync(cancellationToken);
        var keys = await session.LoadKeysAsync(cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;
        item.ApplyCatalog(catalog, indexes, keys);
    }

    private void MarkActiveRelations()
    {
        string? key = SelectedTab is TableTabViewModel table ? table.Key : null;
        foreach (var connection in Connections)
            connection.MarkActive(connection.Id == SelectedTab?.ConnectionId ? key : null);
    }

    private void SaveConnections()
    {
        try
        {
            _store.Save(Connections.Select(connection => connection.Profile));
        }
        catch (Exception exception)
        {
            StatusText = "Не удалось сохранить подключения: " + exception.Message;
        }
    }

    private void RefreshChrome()
    {
        OnPropertyChanged(nameof(ActiveConnectionLabel));
        OnPropertyChanged(nameof(ShowWelcome));
        OnPropertyChanged(nameof(ShowOpenHint));
        OnPropertyChanged(nameof(HasConnections));
        OnPropertyChanged(nameof(HasSelectedConnection));
    }
}
