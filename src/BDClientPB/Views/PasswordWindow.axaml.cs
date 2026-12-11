using Avalonia.Controls;
using Avalonia.Input;

namespace BDClientPB.Views;

public partial class PasswordWindow : Window
{
    public PasswordWindow()
    {
        InitializeComponent();
        PasswordBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Close(PasswordBox.Text ?? "");
            }
        };
    }

    public void Configure(string connectionName)
    {
        TitleBlock.Text = $"Пароль для «{connectionName}»";
    }

    private void OnOk(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close(PasswordBox.Text ?? "");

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
