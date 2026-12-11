using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BDClientPB.Core.Connections;
using BDClientPB.Services;
using BDClientPB.ViewModels;
using BDClientPB.Views;

namespace BDClientPB;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var dialogs = new AvaloniaDialogService(window);
            var viewModel = new MainWindowViewModel(new ConnectionStore(), dialogs);
            window.DataContext = viewModel;
            window.Closed += (_, _) => viewModel.Dispose();
            desktop.MainWindow = window;
            viewModel.Initialize();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
