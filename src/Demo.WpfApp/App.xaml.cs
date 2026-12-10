namespace Demo.WpfApp;

using System;
using System.Windows;
using Demo.Shared.Client;
using Demo.Shared.CoLaunch;
using Demo.Shared.Simulation;
using Demo.WpfApp.ViewModels;
using Demo.WpfApp.Views;

/// <summary>
/// Application entry point and Dependency Injection Composition Root.
/// </summary>
/// <remarks>
/// Notice how <c>StartupUri</c> is intentionally removed from <c>App.xaml</c> so we can wire up
/// services (<see cref="ISimulatedSe2Host"/>, <see cref="IBridgeCompanionClient"/>, and <see cref="IMultiPluginCoLaunchService"/>)
/// and inject them into <see cref="MainViewModel"/> cleanly without relying on any external DI container NuGet package.
/// </remarks>
public sealed partial class App : Application, IDisposable
{
    private SimulatedSe2Host? _simulatedHost;
    private BridgeCompanionClient? _companionClient;
    private MultiPluginCoLaunchService? _coLaunchService;
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 1. Construct core services.
        _simulatedHost = new SimulatedSe2Host();
        _companionClient = new BridgeCompanionClient();
        _coLaunchService = new MultiPluginCoLaunchService();

        // 2. Construct MainViewModel with explicit constructor Dependency Injection.
        _mainViewModel = new MainViewModel(
            simulatedHost: _simulatedHost,
            client: _companionClient,
            coLaunchService: _coLaunchService,
            runOnUiThread: action =>
            {
                if (Dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    _ = Dispatcher.BeginInvoke(action);
                }
            });

        // 3. Create the View, assign DataContext, and show the window.
        var window = new MainWindow
        {
            DataContext = _mainViewModel
        };
        MainWindow = window;
        window.Show();

        // 4. Boot the built-in simulated SE2 host and load initial telemetry + definitions.
        await _mainViewModel.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        // Cleanly restore snapshots, delete bridge.token, and release sockets on exit.
        _mainViewModel?.Dispose();
        _companionClient?.Dispose();
        _simulatedHost?.Dispose();
        _mainViewModel = null;
        _companionClient = null;
        _simulatedHost = null;
    }
}
