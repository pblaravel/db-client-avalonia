using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using BDClientPB.Infrastructure;
using BDClientPB.ViewModels;

namespace BDClientPB.Views;

public partial class MainWindow : Window
{
    private bool _isExitConfirmed;

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Shortcuts.Search.Matches(e))
            e.Handled = FocusSearch();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_isExitConfirmed || DataContext is not MainWindowViewModel viewModel)
            return;

        e.Cancel = true;
        if (!await viewModel.ConfirmExitAsync())
            return;

        _isExitConfirmed = true;
        await viewModel.DisposeAsync();
        Close();
    }

    private bool FocusSearch() => this.GetVisualDescendants()
        .OfType<TextBox>()
        .LastOrDefault(box => box.Classes.Contains("search") && box.IsEffectivelyVisible)
        ?.Focus() == true;
}
