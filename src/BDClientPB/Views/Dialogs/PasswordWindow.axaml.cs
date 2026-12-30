using Avalonia.Controls;
using Avalonia.Interactivity;
using BDClientPB.ViewModels.Dialogs;

namespace BDClientPB.Views.Dialogs;

public partial class PasswordWindow : Window
{
    public PasswordWindow()
    {
        InitializeComponent();
        Opened += (_, _) => PasswordBox.Focus();
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => Close((DataContext as PasswordPromptViewModel)?.Answer);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
