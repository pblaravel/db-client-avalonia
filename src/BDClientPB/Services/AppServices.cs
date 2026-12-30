using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;

namespace BDClientPB.Services;

public delegate Task<IDatabaseSession> SessionOpener(ConnectionProfile profile, string? password, CancellationToken cancellationToken);

public sealed record AppServices(IDialogService Dialogs, IClipboardService Clipboard, SessionOpener OpenSession);

public interface IDialogService
{
    Task<ConnectionProfile?> EditConnectionAsync(ConnectionProfile draft, bool isNew);

    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false);

    Task<PasswordAnswer?> AskPasswordAsync(string connectionName, string? problem, bool remember);

    Task<bool> SaveCsvAsync(string suggestedFileName, string content);
}

public interface IClipboardService
{
    Task SetTextAsync(string text);
}

public sealed record PasswordAnswer(string Password, bool Remember);
