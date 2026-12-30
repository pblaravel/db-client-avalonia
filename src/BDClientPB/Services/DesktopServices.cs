using System.Text;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using BDClientPB.Core.Connections;
using BDClientPB.ViewModels.Dialogs;
using BDClientPB.Views.Dialogs;

namespace BDClientPB.Services;

public sealed class DesktopServices(Window owner) : IDialogService, IClipboardService
{
    private static readonly FilePickerFileType CsvFile = new("CSV") { Patterns = ["*.csv"], MimeTypes = ["text/csv"] };

    public Task<ConnectionProfile?> EditConnectionAsync(ConnectionProfile draft, bool isNew) =>
        new ConnectionEditorWindow { DataContext = new ConnectionEditorViewModel(draft, isNew) }.ShowDialog<ConnectionProfile?>(owner);

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false) =>
        new ConfirmWindow { DataContext = new Confirmation(title, message, confirmText, danger) }.ShowDialog<bool>(owner);

    public Task<PasswordAnswer?> AskPasswordAsync(string connectionName, string? problem, bool remember) =>
        new PasswordWindow { DataContext = new PasswordPromptViewModel(connectionName, problem, remember) }.ShowDialog<PasswordAnswer?>(owner);

    public Task SetTextAsync(string text) => owner.Clipboard is { } clipboard
        ? clipboard.SetTextAsync(text)
        : throw new InvalidOperationException("Буфер обмена недоступен.");

    public async Task<bool> SaveCsvAsync(string suggestedFileName, string content)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить в CSV",
            SuggestedFileName = string.Join('_', suggestedFileName.Split(Path.GetInvalidFileNameChars())),
            DefaultExtension = "csv",
            FileTypeChoices = [CsvFile],
        });
        if (file is null)
            return false;

        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteAsync(content);
        return true;
    }
}
