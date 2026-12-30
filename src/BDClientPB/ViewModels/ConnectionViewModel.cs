using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;
using BDClientPB.Services;
using BDClientPB.ViewModels.Schema;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.ViewModels;

public interface IConnectionHost
{
    Task SelectAsync(ConnectionViewModel connection);

    Task EditAsync(ConnectionViewModel connection);

    Task DuplicateAsync(ConnectionViewModel connection);

    Task RemoveAsync(ConnectionViewModel connection);

    void SaveConnections(string? doneText = null);

    void ShowStatus(string text);
}

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
}

public sealed partial class ConnectionViewModel : ObservableObject, IRelationHost, IAsyncDisposable
{
    private readonly IConnectionHost _host;
    private readonly AppServices _services;
    private CancellationTokenSource? _connecting;
    private int _queryNumber;

    public ConnectionViewModel(ConnectionProfile profile, IConnectionHost host, AppServices services)
    {
        Profile = profile;
        _host = host;
        _services = services;
        Browser = new SchemaBrowserViewModel(this);
    }

    public ConnectionProfile Profile { get; private set; }
    public IDatabaseSession? Session { get; private set; }
    public SchemaBrowserViewModel Browser { get; }
    public ObservableCollection<WorkspaceTabViewModel> Tabs { get; } = [];

    public string Name => string.IsNullOrWhiteSpace(Profile.Name) ? Profile.Database : Profile.Name;
    public string Color => Profile.Color;
    public string Endpoint => $"{Profile.Host}:{Profile.Port} · {Profile.Database}";
    public string? ServerVersion => Session?.ServerVersion;
    public string Details => ServerVersion is null ? Endpoint : $"{Endpoint} · {ServerVersion}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(IsConnecting), nameof(IsDisconnected), nameof(Details), nameof(ServerVersion), nameof(ShowsTabs), nameof(ShowsHint))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(NewQueryCommand))]
    public partial ConnectionState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTabs), nameof(ShowsHint))]
    public partial WorkspaceTabViewModel? SelectedTab { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public bool IsConnected => State == ConnectionState.Connected;
    public bool IsConnecting => State == ConnectionState.Connecting;
    public bool IsDisconnected => State == ConnectionState.Disconnected;
    public bool ShowsTabs => IsConnected && SelectedTab is not null;
    public bool ShowsHint => IsConnected && SelectedTab is null;
    public bool HasUnsavedChanges => Tabs.Any(tab => tab.HasUnsavedChanges);

    public async Task ConnectAsync()
    {
        if (!IsDisconnected)
            return;

        using var connecting = new CancellationTokenSource();
        _connecting = connecting;
        State = ConnectionState.Connecting;
        Error = null;
        IDatabaseSession? session = null;
        try
        {
            session = await OpenSessionAsync(connecting.Token);
            if (session is null)
                return;

            var groups = await session.LoadSchemaAsync(connecting.Token);
            connecting.Token.ThrowIfCancellationRequested();
            Session = session;
            session = null;
            ShowSchema(groups);
            State = ConnectionState.Connected;
        }
        catch (OperationCanceledException) when (connecting.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Error = DbErrors.Humanize(exception);
        }
        finally
        {
            _connecting = null;
            if (IsConnecting)
                State = ConnectionState.Disconnected;
            if (session is not null)
                await session.DisposeAsync();
        }
    }

    public async Task DisconnectAsync()
    {
        _connecting?.Cancel();
        foreach (var tab in Tabs)
            tab.Cancel();

        var session = Session;
        Session = null;
        if (IsConnected)
            State = ConnectionState.Disconnected;
        Browser.Show([]);
        if (session is not null)
            await session.DisposeAsync();
    }

    public async Task ApplyAsync(ConnectionProfile profile)
    {
        if (!Profile.SameServer(profile))
        {
            await DisconnectAsync();
            foreach (var tab in Tabs.OfType<TableTabViewModel>().ToArray())
                Remove(tab);
        }

        Profile = profile;
        Error = null;
        OnPropertyChanged(string.Empty);
    }

    public async Task<bool> ConfirmDiscardAsync()
    {
        foreach (var tab in Tabs.ToArray())
        {
            if (!await tab.ConfirmCloseAsync())
                return false;
        }

        return true;
    }

    public async Task CloseTabAsync(WorkspaceTabViewModel tab)
    {
        if (await tab.ConfirmCloseAsync())
            Remove(tab);
    }

    public async Task CloseOtherTabsAsync(WorkspaceTabViewModel kept)
    {
        SelectedTab = kept;
        foreach (var tab in Tabs.Where(tab => tab != kept).ToArray())
            await CloseTabAsync(tab);
    }

    public void OpenRelation(RelationNode relation)
    {
        var tab = Tabs.OfType<TableTabViewModel>().FirstOrDefault(tab => tab.Table == relation.Table);
        if (tab is null)
        {
            tab = new TableTabViewModel(this, relation.Table, relation.IsView, _services);
            Tabs.Add(tab);
            _ = tab.RefreshAsync();
        }

        SelectedTab = tab;
    }

    public void OpenInQuery(RelationNode relation) =>
        OpenQuery($"select *\nfrom {relation.Table.ToSql()}\nlimit 100;");

    public async Task CopyNameAsync(RelationNode relation)
    {
        await _services.Clipboard.SetTextAsync(relation.Table.ToString());
        _host.ShowStatus($"Скопировано: {relation.Table}");
    }

    public Task<IReadOnlyList<ColumnRef>> LoadColumnsAsync(TableName table) => Session is { } session
        ? session.LoadColumnsAsync(table, CancellationToken.None)
        : throw new InvalidOperationException("Подключение закрыто.");

    public void ShowStatus(string text)
    {
        if (IsSelected)
            _host.ShowStatus(text);
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();

    partial void OnSelectedTabChanged(WorkspaceTabViewModel? oldValue, WorkspaceTabViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;
        if (newValue is not null)
            newValue.IsSelected = true;
        MarkActiveTable();
    }

    private void ShowSchema(IReadOnlyList<SchemaTreeGroup> groups)
    {
        Browser.Show(groups);
        MarkActiveTable();
    }

    private void MarkActiveTable() => Browser.MarkActive((SelectedTab as TableTabViewModel)?.Table);

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private void NewQuery() => OpenQuery("");

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private async Task RefreshAsync()
    {
        if (Session is not { } session)
            return;

        IsRefreshing = true;
        Error = null;
        try
        {
            ShowSchema(await session.LoadSchemaAsync(CancellationToken.None));
            ShowStatus("Список таблиц обновлён");
        }
        catch (Exception exception)
        {
            Error = DbErrors.Humanize(exception);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task SelectAsync() => _host.SelectAsync(this);

    [RelayCommand]
    private void CancelConnecting() => _connecting?.Cancel();

    [RelayCommand]
    private async Task CloseConnectionAsync()
    {
        await DisconnectAsync();
        _host.ShowStatus($"Отключено: {Name}");
    }

    [RelayCommand]
    private Task EditAsync() => _host.EditAsync(this);

    [RelayCommand]
    private Task DuplicateAsync() => _host.DuplicateAsync(this);

    [RelayCommand]
    private Task RemoveAsync() => _host.RemoveAsync(this);

    private async Task<IDatabaseSession?> OpenSessionAsync(CancellationToken cancellationToken)
    {
        var password = Profile.Password;
        var remember = Profile.SavePassword;
        while (true)
        {
            try
            {
                var session = await _services.OpenSession(Profile, password, cancellationToken);
                KeepPassword(password, remember);
                return session;
            }
            catch (Exception exception) when (DbErrors.RequiresPassword(exception) && !cancellationToken.IsCancellationRequested)
            {
                var problem = string.IsNullOrEmpty(password) ? null : "Пароль не подошёл, попробуйте ещё раз.";
                if (await _services.Dialogs.AskPasswordAsync(Name, problem, remember) is not { } answer)
                    return null;
                (password, remember) = answer;
            }
        }
    }

    private void KeepPassword(string? password, bool remember)
    {
        if (Profile.Password == password && Profile.SavePassword == remember)
            return;

        var store = remember || Profile.SavePassword;
        Profile.Password = password;
        Profile.SavePassword = remember;
        if (store)
            _host.SaveConnections();
    }

    private void OpenQuery(string sql)
    {
        var tab = new QueryTabViewModel(this, ++_queryNumber, sql, _services);
        Tabs.Add(tab);
        SelectedTab = tab;
    }

    private void Remove(WorkspaceTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        tab.Cancel();
        Tabs.RemoveAt(index);
        if (SelectedTab == tab)
            SelectedTab = Tabs.ElementAtOrDefault(Math.Min(index, Tabs.Count - 1));
    }
}
