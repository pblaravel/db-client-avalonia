using Avalonia.Controls;
using Avalonia.Input;
using BDClientPB.Core.Connections;
using BDClientPB.ViewModels;

namespace BDClientPB.Views;

public partial class ConnectionEditorWindow : Window
{
    public ConnectionEditorWindow()
    {
        InitializeComponent();
    }

    private void OnSave(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not ConnectionEditorViewModel viewModel)
            return;
        if (!viewModel.TryBuild(out var profile, out _))
            return;
        Close(profile);
    }

    private void OnCancel(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close(null);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(null);
            return;
        }

        base.OnKeyDown(e);
    }
}
