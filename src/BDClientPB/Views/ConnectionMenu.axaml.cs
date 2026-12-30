using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace BDClientPB.Views;

public partial class ConnectionMenu : MenuFlyout
{
    public ConnectionMenu()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
