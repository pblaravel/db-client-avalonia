using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;

namespace BDClientPB.ViewModels;

public sealed record SslOption(SslChoice Value, string Label)
{
    public override string ToString() => Label;

    public static IReadOnlyList<SslOption> All { get; } =
    [
        new(SslChoice.Disable, "Disable — без SSL"),
        new(SslChoice.Allow, "Allow — если сервер не против"),
        new(SslChoice.Prefer, "Prefer — предпочитать SSL"),
        new(SslChoice.Require, "Require — только SSL"),
        new(SslChoice.VerifyCA, "VerifyCA — проверять CA"),
        new(SslChoice.VerifyFull, "VerifyFull — проверять хост"),
    ];
}

public partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly ConnectionProfile _draft;

    public ConnectionEditorViewModel(ConnectionProfile draft, bool isNew)
    {
        _draft = draft;
        IsNew = isNew;
        Title = isNew ? "Новое подключение" : "Изменить подключение";
        Name = draft.Name;
        Host = draft.Host;
        Port = draft.Port;
        Database = draft.Database;
        Username = draft.Username;
        Password = draft.Password ?? "";
        SavePassword = draft.SavePassword || !string.IsNullOrEmpty(draft.Password);
        SelectedSsl = SslOption.All.First(option => option.Value == draft.Ssl);
    }

    public bool IsNew { get; }
    public string Title { get; }
    public IReadOnlyList<SslOption> SslOptions { get; } = SslOption.All;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _host = "localhost";
    [ObservableProperty] private int _port = 5432;
    [ObservableProperty] private string _database = "postgres";
    [ObservableProperty] private string _username = "postgres";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private bool _savePassword;
    [ObservableProperty] private bool _revealPassword;
    [ObservableProperty] private SslOption? _selectedSsl;
    [ObservableProperty] private bool _isTesting;
    [ObservableProperty] private string? _testMessage;
    [ObservableProperty] private bool _testSucceeded;

    public char PasswordChar => RevealPassword ? '\0' : '•';

    partial void OnRevealPasswordChanged(bool value) => OnPropertyChanged(nameof(PasswordChar));

    partial void OnIsTestingChanged(bool value) => TestCommand.NotifyCanExecuteChanged();

    public bool TryBuild(out ConnectionProfile profile, out string? error)
    {
        profile = new ConnectionProfile
        {
            Id = _draft.Id == Guid.Empty ? Guid.NewGuid() : _draft.Id,
            Name = Name.Trim(),
            Host = Host.Trim(),
            Port = Port,
            Database = Database.Trim(),
            Username = Username.Trim(),
            Password = Password,
            SavePassword = SavePassword,
            Ssl = SelectedSsl?.Value ?? SslChoice.Prefer,
            Color = string.IsNullOrWhiteSpace(_draft.Color) ? "#7C6AF2" : _draft.Color,
        };
        var errors = ConnectionProfileValidator.Validate(profile);
        if (errors.Count > 0)
        {
            error = string.Join("\n", errors);
            TestMessage = error;
            TestSucceeded = false;
            return false;
        }

        error = null;
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestAsync()
    {
        if (!TryBuild(out var profile, out _))
            return;

        IsTesting = true;
        TestMessage = "Проверяем соединение…";
        TestSucceeded = false;
        try
        {
            await using var session = await PostgresSession.OpenAsync(profile, profile.Password, CancellationToken.None);
            TestMessage = $"Соединение установлено · {session.ServerVersion} · {session.DatabaseName}";
            TestSucceeded = true;
        }
        catch (Exception exception)
        {
            TestMessage = DbErrors.Humanize(exception);
            TestSucceeded = false;
        }
        finally
        {
            IsTesting = false;
        }
    }

    private bool CanTest() => !IsTesting;
}
