using Avalonia.Controls;
using Avalonia.Input;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Views;

public partial class WorkspaceView : UserControl
{
    public WorkspaceView()
    {
        InitializeComponent();
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle && (sender as Control)?.DataContext is WorkspaceTabViewModel tab)
            tab.CloseCommand.Execute(null);
    }
}
