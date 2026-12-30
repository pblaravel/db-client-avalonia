using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;

namespace BDClientPB.ViewModels.Dialogs;

public sealed record SslOption(SslChoice Value, string Label);

public sealed partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly Guid _id;

    public ConnectionEditorViewModel(ConnectionProfile draft, bool isNew)
    {
        _id = draft.Id;
        Title = isNew ? "Новое подключение" : "Изменить подключение";
        SaveText = isNew ? "Сохранить и подключиться" : "Сохранить";
        Name = draft.Name;
        Host = draft.Host;
        Port = draft.Port;
        Database = draft.Database;
        Username = draft.Username;
        Password = draft.Password;
        IsPasswordSaved = draft.SavePassword;
        Color = draft.Color;
        Ssl = SslOptions.First(option => option.Value == draft.Ssl);
    }

    public static IReadOnlyList<SslOption> SslOptions { get; } =
    [
        new(SslChoice.Disable, "Без шифрования"),
        new(SslChoice.Allow, "Шифровать, если сервер требует"),
        new(SslChoice.Prefer, "Шифровать, если сервер умеет"),
        new(SslChoice.Require, "Только с шифрованием"),
        new(SslChoice.VerifyCA, "Только с шифрованием, проверять сертификат"),
        new(SslChoice.VerifyFull, "Только с шифрованием, проверять сертификат и хост"),
    ];

    public static IReadOnlyList<string> Colors => ConnectionColors.Palette;

    public string Title { get; }
    public string SaveText { get; }

    [ObservableProperty]
    public partial string? Name { get; set; }

    [ObservableProperty]
    public partial string? Host { get; set; }

    [ObservableProperty]
    public partial int? Port { get; set; }

    [ObservableProperty]
    public partial string? Database { get; set; }

    [ObservableProperty]
    public partial string? Username { get; set; }

    [ObservableProperty]
    public partial string? Password { get; set; }

    [ObservableProperty]
    public partial bool IsPasswordSaved { get; set; }

    [ObservableProperty]
    public partial SslOption Ssl { get; set; }

    [ObservableProperty]
    public partial string Color { get; set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool IsSuccess { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordChar))]
    public partial bool IsPasswordShown { get; set; }

    public char PasswordChar => IsPasswordShown ? '\0' : '•';

    public ConnectionProfile? Build()
    {
        var database = Database?.Trim() ?? "";
        var profile = new ConnectionProfile
        {
            Id = _id,
            Name = string.IsNullOrWhiteSpace(Name) ? database : Name.Trim(),
            Host = Host?.Trim() ?? "",
            Port = Port ?? 0,
            Database = database,
            Username = Username?.Trim() ?? "",
            Password = string.IsNullOrEmpty(Password) ? null : Password,
            SavePassword = IsPasswordSaved,
            Ssl = Ssl.Value,
            Color = Color,
        };
        var errors = ConnectionProfileValidator.Validate(profile);
        if (errors.Count == 0)
            return profile;

        ShowMessage(string.Join("\n", errors.Distinct()), isSuccess: false);
        return null;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task TestAsync(CancellationToken cancellationToken)
    {
        if (Build() is not { } profile)
            return;

        ShowMessage(null, isSuccess: false);
        try
        {
            await using var session = await PostgresSession.OpenAsync(profile, profile.Password, cancellationToken);
            ShowMessage($"Соединение установлено: {session.ServerVersion}", isSuccess: true);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ShowMessage(DbErrors.Humanize(exception), isSuccess: false);
        }
    }

    private void ShowMessage(string? message, bool isSuccess)
    {
        Message = message;
        IsSuccess = isSuccess;
    }
}
