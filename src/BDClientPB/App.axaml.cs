using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;
using BDClientPB.Services;
using BDClientPB.ViewModels;
using BDClientPB.Views;

namespace BDClientPB;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = CreateMainWindow(new ConnectionStore());

        base.OnFrameworkInitializationCompleted();
    }

    public static MainWindow CreateMainWindow(ConnectionStore store)
    {
        var window = new MainWindow();
        var desktop = new DesktopServices(window);
        var viewModel = new MainWindowViewModel(store, new AppServices(desktop, desktop, OpenSessionAsync));
        window.DataContext = viewModel;
        viewModel.Initialize();
        Dispatcher.UIThread.UnhandledException += (_, error) =>
        {
            error.Handled = true;
            viewModel.ShowStatus("Непредвиденная ошибка: " + error.Exception.Message);
        };
        return window;
    }

    private static async Task<IDatabaseSession> OpenSessionAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken) =>
        await PostgresSession.OpenAsync(profile, password, cancellationToken);
}
