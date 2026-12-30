using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;
using BDClientPB.Services;
using BDClientPB.ViewModels.Dialogs;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

public sealed class ConnectionViewModelTests : IDisposable
{
    private readonly Workbench _bench = new("shop", "analytics");

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Switching_databases_keeps_both_sessions_and_their_tabs()
    {
        var users = await _bench.OpenTableAsync();
        var analytics = _bench.Main.Connections[1];
        await _bench.Main.SelectAsync(analytics);
        Assert.Same(analytics, _bench.Main.SelectedConnection);
        Assert.Empty(analytics.Tabs);

        await _bench.Main.SelectAsync(_bench.Connection);
        Assert.Same(users, _bench.Connection.SelectedTab);
        Assert.True(analytics.IsConnected);
        Assert.Equal(1, _bench.Database.OpenSessions);
        Assert.Equal(1, _bench.DatabaseOf("analytics").OpenSessions);
    }

    [Fact]
    public async Task Tables_open_after_reconnecting()
    {
        _bench.Database.AddUsers(2);
        var tab = await _bench.OpenTableAsync();
        await _bench.Connection.CloseConnectionCommand.ExecuteAsync(null);
        Assert.Equal(0, _bench.Database.OpenSessions);
        Assert.False(_bench.Connection.ShowsTabs);

        await _bench.Connection.SelectCommand.ExecuteAsync(null);
        _bench.Node("orders").OpenCommand.Execute(null);
        await tab.RefreshAsync();

        Assert.True(_bench.Connection.ShowsTabs);
        Assert.Null(_bench.Connection.SelectedTab!.Error);
        Assert.Equal(2, tab.Grid.Rows.Count);
    }

    [Fact]
    public async Task Password_is_asked_until_it_fits_and_is_kept_only_on_request()
    {
        _bench.CheckPassword = password => password switch
        {
            null => new Npgsql.NpgsqlException("No password has been provided but the backend requires one (in SASL/SCRAM-SHA-256)"),
            "secret" => null,
            _ => FakeDatabase.Error("28P01", "password authentication failed"),
        };
        _bench.Dialogs.Passwords.Enqueue(new PasswordAnswer("wrong", false));
        _bench.Dialogs.Passwords.Enqueue(new PasswordAnswer("secret", false));

        await _bench.Main.SelectAsync(_bench.Connection);

        Assert.True(_bench.Connection.IsConnected);
        Assert.Equal([null, "wrong", "secret"], _bench.TriedPasswords);
        Assert.Equal([null, "Пароль не подошёл, попробуйте ещё раз."], _bench.Dialogs.PasswordProblems);
        Assert.DoesNotContain("secret", File.ReadAllText(_bench.StorePath));

        await _bench.Connection.CloseConnectionCommand.ExecuteAsync(null);
        await _bench.Main.SelectAsync(_bench.Connection);
        Assert.Equal("secret", _bench.TriedPasswords[^1]);

        _bench.Dialogs.Passwords.Enqueue(new PasswordAnswer("secret", true));
        await _bench.Main.SelectAsync(_bench.Main.Connections[1]);
        Assert.Equal([null, "secret"], _bench.Store.Load().Select(profile => profile.Password));
    }

    [Fact]
    public async Task Cancelled_password_leaves_the_connection_closed_without_an_error()
    {
        _bench.CheckPassword = _ => FakeDatabase.Error("28P01", "password authentication failed");
        _bench.Dialogs.Passwords.Enqueue(null);

        await _bench.Main.SelectAsync(_bench.Connection);

        Assert.True(_bench.Connection.IsDisconnected);
        Assert.Null(_bench.Connection.Error);
    }

    [Fact]
    public async Task Failed_connection_shows_the_reason_releases_the_session_and_can_be_retried()
    {
        _bench.Database.Failure = FakeDatabase.Error("42501", "permission denied");
        await _bench.Main.SelectAsync(_bench.Connection);

        Assert.True(_bench.Connection.IsDisconnected);
        Assert.StartsWith("Недостаточно прав", _bench.Connection.Error);
        Assert.Equal(0, _bench.Database.OpenSessions);

        await _bench.Main.SelectAsync(_bench.Connection);
        Assert.True(_bench.Connection.IsConnected);
        Assert.Null(_bench.Connection.Error);
    }

    [Fact]
    public async Task Renaming_keeps_the_session_and_changing_the_server_reconnects()
    {
        var tab = await _bench.OpenTableAsync();
        _bench.Dialogs.Edits.Enqueue(draft =>
        {
            draft.Name = "Магазин";
            return draft;
        });
        await _bench.Connection.EditCommand.ExecuteAsync(null);
        Assert.Equal("Магазин", _bench.Connection.Name);
        Assert.Same(tab, _bench.Connection.SelectedTab);
        Assert.Single(_bench.TriedPasswords);

        _bench.Dialogs.Edits.Enqueue(draft =>
        {
            draft.Database = "archive";
            return draft;
        });
        await _bench.Connection.EditCommand.ExecuteAsync(null);
        Assert.True(_bench.Connection.IsConnected);
        Assert.Empty(_bench.Connection.Tabs);
        Assert.Equal(0, _bench.Database.OpenSessions);
        Assert.Equal(1, _bench.DatabaseOf("archive").OpenSessions);
        Assert.Equal(["archive", "analytics"], _bench.Store.Load().Select(profile => profile.Database));
    }

    [Fact]
    public async Task New_connection_is_saved_selected_and_opened()
    {
        _bench.Dialogs.Edits.Enqueue(draft =>
        {
            draft.Name = draft.Database = "warehouse";
            return draft;
        });
        await _bench.Main.AddConnectionCommand.ExecuteAsync(null);

        Assert.Equal("warehouse", _bench.Main.SelectedConnection!.Name);
        Assert.True(_bench.Main.SelectedConnection.IsConnected);
        Assert.Equal(3, _bench.Store.Load().Count);
    }

    [Fact]
    public async Task Copy_of_a_connection_gets_its_own_identity()
    {
        _bench.Dialogs.Edits.Enqueue(draft => draft);
        await _bench.Connection.DuplicateCommand.ExecuteAsync(null);

        var profiles = _bench.Store.Load();
        Assert.Equal("shop (копия)", profiles[^1].Name);
        Assert.Equal(3, profiles.Select(profile => profile.Id).Distinct().Count());
    }

    [Fact]
    public async Task Connection_is_removed_only_after_confirmation()
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        _bench.Dialogs.Confirmations.Enqueue(false);
        await _bench.Connection.RemoveCommand.ExecuteAsync(null);
        Assert.Equal(2, _bench.Main.Connections.Count);

        _bench.Dialogs.Confirmations.Enqueue(true);
        await _bench.Connection.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("analytics", _bench.Main.SelectedConnection!.Name);
        Assert.Equal(0, _bench.Database.OpenSessions);
        Assert.Single(_bench.Store.Load());
    }

    [Fact]
    public void Damaged_file_is_reported_and_not_overwritten()
    {
        File.WriteAllText(_bench.StorePath, "{ это не json");
        var main = _bench.CreateMain();
        main.Initialize();

        Assert.False(main.HasConnections);
        Assert.Contains("connections.json.damaged-", main.StatusText);
        Assert.Equal("{ это не json", File.ReadAllText(_bench.StorePath));
    }

    [Fact]
    public async Task Status_line_never_describes_another_connection()
    {
        await _bench.OpenTableAsync();
        await _bench.Connection.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Список таблиц обновлён", _bench.Main.StatusText);

        await _bench.Main.SelectAsync(_bench.Main.Connections[1]);
        Assert.Equal("", _bench.Main.StatusText);

        await _bench.Connection.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("", _bench.Main.StatusText);
    }

    [Fact]
    public async Task Failed_save_is_not_reported_as_a_success()
    {
        File.Delete(_bench.StorePath);
        Directory.CreateDirectory(_bench.StorePath);

        _bench.Dialogs.Edits.Enqueue(profile => profile);
        await _bench.Main.AddConnectionCommand.ExecuteAsync(null);
        Assert.StartsWith("Не удалось сохранить подключения.", _bench.Main.StatusText);

        _bench.Dialogs.Edits.Enqueue(profile => profile);
        await _bench.Connection.EditCommand.ExecuteAsync(null);
        Assert.StartsWith("Не удалось сохранить подключения.", _bench.Main.StatusText);
        Assert.Equal(3, _bench.Main.Connections.Count);
    }

    [Fact]
    public void Editor_never_turns_password_saving_on_by_itself()
    {
        var profile = new ConnectionProfile { Name = "shop", Password = "typed-once", SavePassword = false };
        var editor = new ConnectionEditorViewModel(profile, isNew: false);

        Assert.False(editor.IsPasswordSaved);
        Assert.False(editor.Build()!.SavePassword);
        Assert.Equal("typed-once", editor.Build()!.Password);
    }

    [Fact]
    public void Editor_uses_the_database_as_a_name_and_explains_missing_fields()
    {
        var editor = new ConnectionEditorViewModel(new ConnectionProfile(), isNew: true) { Name = " ", Database = "shop" };
        Assert.Equal("shop", editor.Build()!.Name);

        editor.Host = "";
        editor.Port = null;
        Assert.Null(editor.Build());
        Assert.Equal("Укажите хост.\nПорт должен быть от 1 до 65535.", editor.Message);
    }

    [Fact]
    public async Task Closing_other_tabs_keeps_the_chosen_one()
    {
        var users = await _bench.OpenTableAsync();
        _bench.Node("orders").OpenCommand.Execute(null);
        _bench.Main.NewQueryCommand.Execute(null);
        Assert.IsType<QueryTabViewModel>(_bench.Connection.SelectedTab);

        await users.CloseOthersCommand.ExecuteAsync(null);
        Assert.Equal([users], _bench.Connection.Tabs);
        Assert.Same(users, _bench.Connection.SelectedTab);

        await _bench.Main.CloseTabCommand.ExecuteAsync(null);
        Assert.True(_bench.Connection.ShowsHint);
    }
}
