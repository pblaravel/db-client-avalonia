using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;
using BDClientPB.Services;
using BDClientPB.ViewModels;
using BDClientPB.ViewModels.Schema;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

internal sealed class Workbench : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("bdclientpb-ui");
    private readonly Dictionary<string, FakeDatabase> _databases = [];

    public Workbench(params string[] databases)
    {
        StorePath = Path.Combine(_directory.FullName, "connections.json");
        Store = new ConnectionStore(StorePath);
        if (databases.Length == 0)
            databases = ["shop"];
        Store.Save(databases.Select(database => new ConnectionProfile { Name = database, Database = database }));
        Main = CreateMain();
        Main.Initialize();
    }

    public string StorePath { get; }
    public ConnectionStore Store { get; }
    public FakeDialogs Dialogs { get; } = new();
    public FakeClipboard Clipboard { get; } = new();
    public List<string?> TriedPasswords { get; } = [];
    public Func<string?, Exception?> CheckPassword { get; set; } = _ => null;
    public MainWindowViewModel Main { get; }
    public ConnectionViewModel Connection => Main.Connections[0];
    public FakeDatabase Database => DatabaseOf("shop");

    public FakeDatabase DatabaseOf(string name) =>
        _databases.TryGetValue(name, out var database) ? database : _databases[name] = new FakeDatabase();

    public MainWindowViewModel CreateMain() => new(Store, new AppServices(Dialogs, Clipboard, OpenAsync));

    public RelationNode Node(string name) => Connection.Browser.Nodes.OfType<RelationNode>().Single(node => node.Name == name);

    public async Task<TableTabViewModel> OpenTableAsync(string name = "users")
    {
        await Main.SelectAsync(Connection);
        Node(name).OpenCommand.Execute(null);
        return (TableTabViewModel)Connection.SelectedTab!;
    }

    public async Task<QueryTabViewModel> OpenQueryAsync(string sql)
    {
        await Main.SelectAsync(Connection);
        Connection.NewQueryCommand.Execute(null);
        var tab = (QueryTabViewModel)Connection.SelectedTab!;
        tab.Sql = sql;
        return tab;
    }

    public void Dispose() => _directory.Delete(recursive: true);

    private Task<IDatabaseSession> OpenAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        TriedPasswords.Add(password);
        return CheckPassword(password) is { } problem
            ? Task.FromException<IDatabaseSession>(problem)
            : Task.FromResult(DatabaseOf(profile.Database).Open());
    }
}

internal sealed class FakeDialogs : IDialogService
{
    public Queue<bool> Confirmations { get; } = [];
    public Queue<PasswordAnswer?> Passwords { get; } = [];
    public Queue<Func<ConnectionProfile, ConnectionProfile?>> Edits { get; } = [];
    public List<string> Questions { get; } = [];
    public List<string?> PasswordProblems { get; } = [];
    public string? SavedCsv { get; private set; }
    public Exception? SaveFailure { get; set; }

    public Task<ConnectionProfile?> EditConnectionAsync(ConnectionProfile draft, bool isNew) => Task.FromResult(Edits.Dequeue()(draft));

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        Questions.Add($"{title} {message}");
        return Task.FromResult(Confirmations.Dequeue());
    }

    public Task<PasswordAnswer?> AskPasswordAsync(string connectionName, string? problem, bool remember)
    {
        PasswordProblems.Add(problem);
        return Task.FromResult(Passwords.Dequeue());
    }

    public Task<bool> SaveCsvAsync(string suggestedFileName, string content)
    {
        if (SaveFailure is { } failure)
            return Task.FromException<bool>(failure);
        SavedCsv = content;
        return Task.FromResult(true);
    }
}

internal sealed class FakeClipboard : IClipboardService
{
    public string? Text { get; private set; }

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}
