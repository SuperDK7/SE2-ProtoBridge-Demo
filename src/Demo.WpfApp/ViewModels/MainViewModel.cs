namespace Demo.WpfApp.ViewModels;

using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Demo.Shared;
using Demo.Shared.Client;
using Demo.Shared.CoLaunch;
using Demo.Shared.Models;
using Demo.Shared.Simulation;
using Demo.WpfApp.Mvvm;

/// <summary>
/// Primary MVVM ViewModel for the WPF Desktop Companion Demo.
/// </summary>
/// <remarks>
/// Notice the clean Separation of Concerns (SOLID + DI):
/// <list type="bullet">
///   <item>Zero references to <c>Window</c>, <c>MessageBox</c>, or WPF visual controls.</item>
///   <item>Receives <see cref="ISimulatedSe2Host"/>, <see cref="IBridgeCompanionClient"/>, and a UI-thread marshaling delegate through constructor injection (<c>App.xaml.cs</c>).</item>
///   <item>Works identically against both the built-in Simulated SE2 Host and a live <c>SpaceEngineers2.exe</c> running <c>Demo.Se2Plugin.dll</c>.</item>
/// </list>
/// </remarks>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxWireLogEntries = 100;

    private readonly ISimulatedSe2Host _simulatedHost;
    private readonly IBridgeCompanionClient _client;
    private readonly IMultiPluginCoLaunchService _coLaunchService;
    private readonly Action<Action> _runOnUiThread;

    private bool _isSimulatedMode = true;
    private int _targetPort = DemoBridgeSettings.DefaultPort;
    private string _tokenPreviewText = "Not loaded yet";
    private string _statusBannerText = "Initializing simulated Space Engineers 2 host...";
    private string _activePluginText = "—";
    private string _authTierText = "—";
    private string _gameThreadText = "—";
    private string _activeSnapshotsText = "0";
    private DefinitionRowViewModel? _selectedDefinition;
    private string _newValueInputText = string.Empty;
    private HttpExchangeLogEntry? _selectedWireLog;

    public MainViewModel(
        ISimulatedSe2Host simulatedHost,
        IBridgeCompanionClient client,
        IMultiPluginCoLaunchService coLaunchService,
        Action<Action> runOnUiThread)
    {
        _simulatedHost = simulatedHost ?? throw new ArgumentNullException(nameof(simulatedHost));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _coLaunchService = coLaunchService ?? throw new ArgumentNullException(nameof(coLaunchService));
        _runOnUiThread = runOnUiThread ?? throw new ArgumentNullException(nameof(runOnUiThread));

        _client.ExchangeLogged += OnClientExchangeLogged;

        ToggleSimulatedHostCommand = new RelayCommand(
            execute: ToggleSimulatedHost,
            canExecute: () => IsSimulatedMode);

        RefreshTokenCommand = new RelayCommand(RefreshTokenFromDisk);
        WriteLaunchHandoffCommand = new RelayCommand(WriteLaunchHandoff);
        RefreshDashboardCommand = new AsyncRelayCommand(RefreshAllAsync, onException: HandleUnexpectedError);
        ApplyMutationCommand = new AsyncRelayCommand(
            executeAsync: ApplySelectedMutationAsync,
            canExecute: () => SelectedDefinition is not null,
            onException: HandleUnexpectedError);
        RestoreAllCommand = new AsyncRelayCommand(RestoreAllDefinitionsAsync, onException: HandleUnexpectedError);
        SimulateWorldUnloadCommand = new AsyncRelayCommand(
            executeAsync: TriggerSimulatedWorldUnloadAsync,
            canExecute: () => IsSimulatedMode && _simulatedHost.IsRunning,
            onException: HandleUnexpectedError);
        TestUnauthenticated401Command = new AsyncRelayCommand(RunUnauthenticatedProbeAsync, onException: HandleUnexpectedError);
        TestBrowserOrigin403Command = new AsyncRelayCommand(RunBrowserOriginProbeAsync, onException: HandleUnexpectedError);
        ClearWireLogCommand = new RelayCommand(() =>
        {
            WireLogs.Clear();
            SelectedWireLog = null;
        });
    }

    public string CoreKitVersion { get; } = DemoBridgeSettings.CoreKitVersion;

    public string AppDataFolderPath { get; } = DemoBridgeSettings.ResolveAppDataDirectory();

    public ObservableCollection<DefinitionRowViewModel> Definitions { get; } = [];

    public ObservableCollection<HttpExchangeLogEntry> WireLogs { get; } = [];

    public RelayCommand ToggleSimulatedHostCommand { get; }

    public RelayCommand RefreshTokenCommand { get; }

    public RelayCommand WriteLaunchHandoffCommand { get; }

    public AsyncRelayCommand RefreshDashboardCommand { get; }

    public AsyncRelayCommand ApplyMutationCommand { get; }

    public AsyncRelayCommand RestoreAllCommand { get; }

    public AsyncRelayCommand SimulateWorldUnloadCommand { get; }

    public AsyncRelayCommand TestUnauthenticated401Command { get; }

    public AsyncRelayCommand TestBrowserOrigin403Command { get; }

    public RelayCommand ClearWireLogCommand { get; }

    /// <summary>
    /// When <see langword="true"/>, connects to the built-in 60 Hz Simulated SE2 Host (no game required).
    /// When <see langword="false"/>, connects to a live Space Engineers 2 session running <c>Demo.Se2Plugin</c>.
    /// </summary>
    public bool IsSimulatedMode
    {
        get => _isSimulatedMode;
        set
        {
            if (SetProperty(ref _isSimulatedMode, value))
            {
                OnPropertyChanged(nameof(IsLiveSe2Mode));
                _ = SwitchModeAsync(value);
            }
        }
    }

    public bool IsLiveSe2Mode
    {
        get => !_isSimulatedMode;
        set => IsSimulatedMode = !value;
    }

    public int TargetPort
    {
        get => _targetPort;
        set
        {
            if (value is >= 1 and <= 65535 && SetProperty(ref _targetPort, value))
            {
                _client.Port = value;
            }
        }
    }

    public string TokenPreviewText
    {
        get => _tokenPreviewText;
        private set => SetProperty(ref _tokenPreviewText, value);
    }

    public string StatusBannerText
    {
        get => _statusBannerText;
        private set => SetProperty(ref _statusBannerText, value);
    }

    public string SimulatedHostStateText =>
        !IsSimulatedMode
            ? "Disabled (Live SE2 Mode active)"
            : _simulatedHost.IsRunning
                ? $"Running on 127.0.0.1:{_simulatedHost.BoundPort}"
                : "Stopped";

    public string ToggleSimHostButtonText =>
        _simulatedHost.IsRunning ? "Stop Simulated Host" : "Start Simulated Host";

    public string ActivePluginText
    {
        get => _activePluginText;
        private set => SetProperty(ref _activePluginText, value);
    }

    public string AuthTierText
    {
        get => _authTierText;
        private set => SetProperty(ref _authTierText, value);
    }

    public string GameThreadText
    {
        get => _gameThreadText;
        private set => SetProperty(ref _gameThreadText, value);
    }

    public string ActiveSnapshotsText
    {
        get => _activeSnapshotsText;
        private set => SetProperty(ref _activeSnapshotsText, value);
    }

    public DefinitionRowViewModel? SelectedDefinition
    {
        get => _selectedDefinition;
        set
        {
            if (SetProperty(ref _selectedDefinition, value))
            {
                if (value is not null)
                {
                    NewValueInputText = value.CurrentValue.ToString("G6", CultureInfo.InvariantCulture);
                }

                OnPropertyChanged(nameof(SelectedDefinitionHeader));
                ApplyMutationCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string SelectedDefinitionHeader =>
        SelectedDefinition is null
            ? "Select any row above to edit & snapshot its property value"
            : $"{SelectedDefinition.DisplayName} -> {SelectedDefinition.PropertyName} (Vanilla: {SelectedDefinition.VanillaValue:G6})";

    public string NewValueInputText
    {
        get => _newValueInputText;
        set => SetProperty(ref _newValueInputText, value);
    }

    public HttpExchangeLogEntry? SelectedWireLog
    {
        get => _selectedWireLog;
        set
        {
            if (SetProperty(ref _selectedWireLog, value))
            {
                OnPropertyChanged(nameof(SelectedWireDetails));
            }
        }
    }

    public string SelectedWireDetails =>
        SelectedWireLog is null
            ? "Click any HTTP request on the left to inspect its headers and JSON response."
            : $"Request : {SelectedWireLog.Method} {SelectedWireLog.Url}\n" +
              $"Headers : {SelectedWireLog.RequestSummary}\n" +
              $"Status  : HTTP {SelectedWireLog.StatusCode} {SelectedWireLog.ReasonPhrase} ({SelectedWireLog.ElapsedMilliseconds:F2} ms)\n\n" +
              $"{SelectedWireLog.PrettyResponseBody}";

    /// <summary>
    /// Starts the built-in Simulated SE2 Host on application launch so beginners immediately see a live, working bridge.
    /// </summary>
    public async Task InitializeAsync()
    {
        StartSimulatedHostInternal();
        await RefreshAllAsync();
    }

    public void Dispose() => _client.ExchangeLogged -= OnClientExchangeLogged;

    private async Task SwitchModeAsync(bool useSimulated)
    {
        if (useSimulated)
        {
            StartSimulatedHostInternal();
            await RefreshAllAsync();
        }
        else
        {
            // Stop the local simulator so port 58510 and bridge.token belong solely to SpaceEngineers2.exe!
            _simulatedHost.Stop();
            NotifySimulatedHostPropertiesChanged();

            TargetPort = DemoBridgeSettings.DefaultPort;
            _client.BearerToken = null;
            RefreshTokenFromDisk();

            TryRegisterDemoPluginForCoLaunch();

            StatusBannerText =
                $"Switched to Live Space Engineers 2 mode (127.0.0.1:{TargetPort}). Launch SE2 with Demo.Se2Plugin.dll and click 'Refresh Status & Definitions'.";
            await RefreshAllAsync();
        }

        ToggleSimulatedHostCommand.NotifyCanExecuteChanged();
        SimulateWorldUnloadCommand.NotifyCanExecuteChanged();
    }

    private void ToggleSimulatedHost()
    {
        if (!IsSimulatedMode)
        {
            return;
        }

        if (_simulatedHost.IsRunning)
        {
            _simulatedHost.Stop();
            NotifySimulatedHostPropertiesChanged();
            StatusBannerText = "Simulated SE2 Host stopped and owned bridge.token deleted.";
        }
        else
        {
            StartSimulatedHostInternal();
            _ = RefreshAllAsync();
        }
    }

    private void StartSimulatedHostInternal()
    {
        var started = _simulatedHost.Start(DemoBridgeSettings.DefaultPort) || _simulatedHost.Start(port: 0);
        if (started)
        {
            TargetPort = _simulatedHost.BoundPort;
            RefreshTokenFromDisk();
            StatusBannerText =
                $"Simulated 60 Hz SE2 Host running on http://127.0.0.1:{TargetPort} (Auth Tier: {_simulatedHost.AuthSourceName}).";
        }
        else
        {
            StatusBannerText = "Could not start Simulated SE2 Host.";
        }

        NotifySimulatedHostPropertiesChanged();
    }

    private void RefreshTokenFromDisk()
    {
        var token = _client.TryRefreshTokenFromDisk();
        if (!string.IsNullOrWhiteSpace(token))
        {
            TokenPreviewText = $"Loaded from bridge.token ({token[..12]}...)";
            StatusBannerText = $"Loaded 256-bit Bearer token from {DemoBridgeSettings.ResolveSessionTokenFilePath()}";
        }
        else if (!string.IsNullOrWhiteSpace(_client.BearerToken))
        {
            TokenPreviewText = $"Using in-memory handoff token ({_client.BearerToken[..12]}...)";
        }
        else
        {
            TokenPreviewText = "No bridge.token found on disk";
        }
    }

    private void WriteLaunchHandoff()
    {
        var (token, path) = DemoBridgeSettings.WriteSteamRelaunchHandoff(TargetPort);
        _client.BearerToken = token;
        TokenPreviewText = $"Handoff written ({token[..12]}...)";

        if (IsSimulatedMode && _simulatedHost.IsRunning)
        {
            // Restart the simulated host immediately so beginners can watch AuthSource switch to 'HandoffFile'!
            _simulatedHost.Stop();
            _ = _simulatedHost.Start(TargetPort);
            TargetPort = _simulatedHost.BoundPort;
            NotifySimulatedHostPropertiesChanged();
            StatusBannerText = $"Wrote bridge-session.json and restarted Simulated Host -> claimed one-shot HandoffFile auth!";
            _ = RefreshAllAsync();
        }
        else
        {
            StatusBannerText = $"Wrote one-shot launch handoff to '{path}'. Start Space Engineers 2 within 180 seconds to claim it!";
        }
    }

    private async Task RefreshAllAsync()
    {
        var health = await _client.GetHealthAsync();
        if (health is null)
        {
            ActivePluginText = "Unreachable";
            AuthTierText = "—";
            GameThreadText = "—";
            if (IsSimulatedMode)
            {
                StatusBannerText = "Bridge unreachable. Make sure the Simulated Host is running and the Bearer token is loaded.";
            }
            else if (_client.LastExchange?.StatusCode == 0 && _coLaunchService.IsSpaceEngineers2ProcessRunning())
            {
                StatusBannerText = _coLaunchService.GetAlreadyRunningRestartNotice();
            }
            else
            {
                StatusBannerText =
                    $"No response on 127.0.0.1:{TargetPort}. Ensure Space Engineers 2 is running with Demo.Se2Plugin.dll, then click 'Read bridge.token'.";
            }

            return;
        }

        ActivePluginText = $"{health.Plugin} ({health.Mode}, v{health.KitVersion})";
        AuthTierText = $"{health.AuthSource} (127.0.0.1:{health.Port})";

        var session = await _client.GetSessionAsync();
        if (session is not null)
        {
            GameThreadText = $"{session.GameThreadName} (#{session.GameThreadId}) | Tick {session.GameTick}";
            ActiveSnapshotsText = session.ActiveSnapshotCount.ToString(CultureInfo.InvariantCulture);
        }

        var defs = await _client.GetDefinitionsAsync();
        if (defs is not null)
        {
            ActiveSnapshotsText = defs.ActiveSnapshotCount.ToString(CultureInfo.InvariantCulture);
            SyncDefinitionsCollection(defs);
        }
    }

    private async Task ApplySelectedMutationAsync()
    {
        if (SelectedDefinition is null)
        {
            return;
        }

        if (!double.TryParse(NewValueInputText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var newValue) ||
            double.IsNaN(newValue) || double.IsInfinity(newValue))
        {
            StatusBannerText = "Please enter a valid finite number (e.g. 2400 or 0.005).";
            return;
        }

        var response = await _client.MutateDefinitionAsync(new MutateDefinitionRequestDto(
            SelectedDefinition.DefinitionId,
            SelectedDefinition.PropertyName,
            newValue));

        if (response is { Ok: true })
        {
            StatusBannerText =
                $"Mutated {SelectedDefinition.DefinitionId}.{SelectedDefinition.PropertyName} -> {newValue:G6} (Vanilla baseline safely snapshotted!).";
            await RefreshAllAsync();
        }
        else
        {
            StatusBannerText = $"Mutation failed: {response?.Error ?? "Check HTTP wire log below."}";
        }
    }

    private async Task RestoreAllDefinitionsAsync()
    {
        var result = await _client.RestoreDefinitionsAsync();
        if (result is not null)
        {
            StatusBannerText =
                $"RestoreAll() rolled back {result.RestoredFieldCount} snapshotted property value(s) to vanilla baselines.";
            await RefreshAllAsync();
        }
    }

    private async Task TriggerSimulatedWorldUnloadAsync()
    {
        if (!IsSimulatedMode || !_simulatedHost.IsRunning)
        {
            return;
        }

        _simulatedHost.SimulateWorldUnload();
        await Task.Delay(50);
        StatusBannerText = "Simulated BeforeDefinitionSetPopped (world unload) fired on game thread -> all snapshots automatically restored!";
        await RefreshAllAsync();
    }

    private async Task RunUnauthenticatedProbeAsync()
    {
        var entry = await _client.SendUnauthenticatedProbeAsync();
        StatusBannerText =
            $"Security Probe (Missing Bearer Token): Server responded HTTP {entry.StatusCode} {entry.ReasonPhrase} (Expected: 401 Unauthorized).";
    }

    private async Task RunBrowserOriginProbeAsync()
    {
        var entry = await _client.SendBrowserOriginProbeAsync();
        StatusBannerText =
            $"Security Probe (Browser Origin Header): Server responded HTTP {entry.StatusCode} {entry.ReasonPhrase} (Expected: 403 Forbidden).";
    }

    private void SyncDefinitionsCollection(DefinitionsListResponseDto dto)
    {
        var previouslySelectedKey = SelectedDefinition is null
            ? (string?)null
            : $"{SelectedDefinition.DefinitionId}.{SelectedDefinition.PropertyName}";

        if (Definitions.Count == dto.Definitions.Count)
        {
            for (var i = 0; i < dto.Definitions.Count; i++)
            {
                Definitions[i].UpdateFrom(dto.Definitions[i]);
            }
        }
        else
        {
            Definitions.Clear();
            foreach (var item in dto.Definitions)
            {
                Definitions.Add(new DefinitionRowViewModel(item));
            }
        }

        if (previouslySelectedKey is not null)
        {
            foreach (var row in Definitions)
            {
                if ($"{row.DefinitionId}.{row.PropertyName}" == previouslySelectedKey)
                {
                    SelectedDefinition = row;
                    break;
                }
            }
        }
        else if (Definitions.Count > 0 && SelectedDefinition is null)
        {
            SelectedDefinition = Definitions[0];
        }

        OnPropertyChanged(nameof(SelectedDefinitionHeader));
    }

    private void OnClientExchangeLogged(object? sender, HttpExchangeLogEntry entry)
    {
        _runOnUiThread(() =>
        {
            WireLogs.Insert(0, entry);
            while (WireLogs.Count > MaxWireLogEntries)
            {
                WireLogs.RemoveAt(WireLogs.Count - 1);
            }

            SelectedWireLog = entry;
        });
    }

    private void TryRegisterDemoPluginForCoLaunch()
    {
        var discovery = _coLaunchService.DiscoverDemoPluginDll();
        if (discovery.DllPath is null)
        {
            return;
        }

        try
        {
            _ = _coLaunchService.RegisterDemoPlugin(discovery.DllPath, enabled: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            StatusBannerText = $"Could not register Demo.Se2Plugin.dll in co-launch registry: {ex.Message}";
        }
    }

    private void NotifySimulatedHostPropertiesChanged()
    {
        OnPropertyChanged(nameof(SimulatedHostStateText));
        OnPropertyChanged(nameof(ToggleSimHostButtonText));
        SimulateWorldUnloadCommand.NotifyCanExecuteChanged();
    }

    private void HandleUnexpectedError(Exception ex) =>
        StatusBannerText = $"Error: {ex.Message}";
}
