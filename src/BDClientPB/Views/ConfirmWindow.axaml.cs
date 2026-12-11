using Avalonia.Controls;
using Avalonia.Input;

namespace BDClientPB.Views;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow()
    {
        InitializeComponent();
    }

    public void Configure(string title, string message, string confirmText, bool danger)
    {
        TitleBlock.Text = title;
        MessageBlock.Text = message;
        OkButton.Content = confirmText;
        OkButton.Classes.Remove("danger");
        OkButton.Classes.Remove("primary");
        OkButton.Classes.Add(danger ? "danger" : "primary");
    }

    private void OnOk(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close(true);

    private void OnCancel(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close(false);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
            return;
        }

        base.OnKeyDown(e);
    }
}
