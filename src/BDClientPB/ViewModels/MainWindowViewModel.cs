using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Connections;
using BDClientPB.Services;

namespace BDClientPB.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IConnectionHost, IAsyncDisposable
{
    private readonly ConnectionStore _store;
    private readonly AppServices _services;

    public MainWindowViewModel(ConnectionStore store, AppServices services)
    {
        _store = store;
        _services = services;
        Connections.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasConnections));
    }

    public ObservableCollection<ConnectionViewModel> Connections { get; } = [];

    [ObservableProperty]
    public partial ConnectionViewModel? SelectedConnection { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    public bool HasConnections => Connections.Count > 0;
    public bool HasUnsavedChanges => Connections.Any(connection => connection.HasUnsavedChanges);

    public void Initialize()
    {
        try
        {
            foreach (var profile in _store.Load())
                Connections.Add(Create(profile));
            SelectedConnection = Connections.FirstOrDefault();
        }
        catch (Exception exception)
        {
            ShowStatus("Не удалось прочитать подключения. " + exception.Message);
        }
    }

    public async Task SelectAsync(ConnectionViewModel connection)
    {
        SelectedConnection = connection;
        await connection.ConnectAsync();
    }

    public async Task EditAsync(ConnectionViewModel connection)
    {
        if (await _services.Dialogs.EditConnectionAsync(connection.Profile.Clone(), isNew: false) is not { } profile)
            return;

        var movesToAnotherServer = !connection.Profile.SameServer(profile);
        if (movesToAnotherServer && !await connection.ConfirmDiscardAsync())
            return;

        var reconnect = connection.IsConnected && movesToAnotherServer;
        await connection.ApplyAsync(profile);
        SaveConnections($"Подключение «{connection.Name}» сохранено");
        if (reconnect)
            await connection.ConnectAsync();
    }

    public async Task DuplicateAsync(ConnectionViewModel connection)
    {
        var draft = connection.Profile.Clone();
        draft.Id = Guid.NewGuid();
        draft.Name = connection.Name + " (копия)";
        draft.Color = ConnectionColors.ForIndex(Connections.Count);
        await AddAsync(draft);
    }

    public async Task RemoveAsync(ConnectionViewModel connection)
    {
        var confirmed = await _services.Dialogs.ConfirmAsync(
            "Удалить подключение?",
            $"«{connection.Name}» исчезнет из списка. Сама база на сервере не изменится.",
            "Удалить",
            danger: true);
        if (!confirmed)
            return;

        await connection.DisconnectAsync();
        var index = Connections.IndexOf(connection);
        Connections.Remove(connection);
        if (SelectedConnection == connection)
            SelectedConnection = Connections.ElementAtOrDefault(Math.Min(index, Connections.Count - 1));
        SaveConnections($"Подключение «{connection.Name}» удалено");
    }

    public void SaveConnections(string? doneText = null)
    {
        try
        {
            _store.Save(Connections.Select(connection => connection.Profile));
            if (doneText is not null)
                ShowStatus(doneText);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowStatus("Не удалось сохранить подключения. " + exception.Message);
        }
    }

    public void ShowStatus(string text) => StatusText = text;

    public Task<bool> ConfirmExitAsync() => HasUnsavedChanges
        ? _services.Dialogs.ConfirmAsync("Закрыть программу?", "Есть несохранённые изменения в строках. Они пропадут.", "Закрыть", danger: true)
        : Task.FromResult(true);

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in Connections)
            await connection.DisposeAsync();
    }

    partial void OnSelectedConnectionChanged(ConnectionViewModel? oldValue, ConnectionViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;
        if (newValue is not null)
            newValue.IsSelected = true;
        StatusText = "";
    }

    [RelayCommand]
    private Task AddConnectionAsync() => AddAsync(new ConnectionProfile
    {
        Color = ConnectionColors.ForIndex(Connections.Count),
    });

    [RelayCommand]
    private void NewQuery() => SelectedConnection?.NewQueryCommand.Execute(null);

    [RelayCommand]
    private Task CloseTabAsync() => SelectedConnection is { ShowsTabs: true, SelectedTab: { } tab } connection
        ? connection.CloseTabAsync(tab)
        : Task.CompletedTask;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (SelectedConnection is not { IsConnected: true } connection)
            return;

        if (connection.SelectedTab is { } tab)
            await tab.RefreshAsync();
        else
            await connection.RefreshCommand.ExecuteAsync(null);
    }

    private async Task AddAsync(ConnectionProfile draft)
    {
        if (await _services.Dialogs.EditConnectionAsync(draft, isNew: true) is not { } profile)
            return;

        var connection = Create(profile);
        Connections.Add(connection);
        SelectedConnection = connection;
        SaveConnections();
        await connection.ConnectAsync();
    }

    private ConnectionViewModel Create(ConnectionProfile profile) => new(profile, this, _services);
}
