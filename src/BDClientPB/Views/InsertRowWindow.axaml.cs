using Avalonia.Controls;
using Avalonia.Input;
using BDClientPB.Core.Sql;
using BDClientPB.ViewModels;

namespace BDClientPB.Views;

public partial class InsertRowWindow : Window
{
    public InsertRowWindow()
    {
        InitializeComponent();
    }

    private void OnOk(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not InsertRowViewModel viewModel)
        {
            Close(null);
            return;
        }

        Close(viewModel.Assignments());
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
