using Avalonia.Controls;
using Avalonia.Interactivity;
using BDClientPB.ViewModels.Dialogs;

namespace BDClientPB.Views.Dialogs;

public partial class ConnectionEditorWindow : Window
{
    public ConnectionEditorWindow()
    {
        InitializeComponent();
        Opened += (_, _) => NameBox.Focus();
        Closed += (_, _) => (DataContext as ConnectionEditorViewModel)?.TestCancelCommand.Execute(null);
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if ((DataContext as ConnectionEditorViewModel)?.Build() is { } profile)
            Close(profile);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
