using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Sql;
using BDClientPB.ViewModels;
using BDClientPB.Views;

namespace BDClientPB.Services;

public interface IDialogService
{
    Task<ConnectionProfile?> EditConnectionAsync(ConnectionProfile draft, bool isNew);
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false);
    Task<string?> AskPasswordAsync(string connectionName);
    Task<IReadOnlyList<InsertAssignment>?> AskInsertAsync(string relation, IReadOnlyList<ColumnRef> columns);
    Task<bool> SaveTextFileAsync(string suggestedFileName, string content);
}

public interface IClipboardService
{
    Task SetTextAsync(string text);
}

public sealed class AvaloniaDialogService : IDialogService, IClipboardService
{
    private readonly Window _owner;

    public AvaloniaDialogService(Window owner)
    {
        _owner = owner;
    }

    public async Task<ConnectionProfile?> EditConnectionAsync(ConnectionProfile draft, bool isNew)
    {
        var window = new ConnectionEditorWindow
        {
            DataContext = new ConnectionEditorViewModel(draft, isNew),
        };
        return await window.ShowDialog<ConnectionProfile?>(_owner);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        var window = new ConfirmWindow();
        window.Configure(title, message, confirmText, danger);
        return await window.ShowDialog<bool>(_owner);
    }

    public async Task<IReadOnlyList<InsertAssignment>?> AskInsertAsync(string relation, IReadOnlyList<ColumnRef> columns)
    {
        var window = new InsertRowWindow
        {
            DataContext = new InsertRowViewModel(relation, columns),
        };
        return await window.ShowDialog<IReadOnlyList<InsertAssignment>?>(_owner);
    }

    public async Task<string?> AskPasswordAsync(string connectionName)
    {
        var window = new PasswordWindow();
        window.Configure(connectionName);
        return await window.ShowDialog<string?>(_owner);
    }

    public async Task SetTextAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(_owner)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    public async Task<bool> SaveTextFileAsync(string suggestedFileName, string content)
    {
        var storage = TopLevel.GetTopLevel(_owner)?.StorageProvider;
        if (storage is null)
            return false;

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт CSV",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "csv",
            FileTypeChoices =
            [
                new FilePickerFileType("CSV") { Patterns = ["*.csv"] },
            ],
        });
        if (file is null)
            return false;

        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteAsync(content);
        return true;
    }
}
