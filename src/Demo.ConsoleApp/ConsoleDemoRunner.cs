namespace Demo.ConsoleApp;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Demo.Shared;
using Demo.Shared.Client;
using Demo.Shared.CoLaunch;
using Demo.Shared.Models;
using Demo.Shared.Simulation;

/// <summary>
/// Drives both the step-by-step automated tutorial and the interactive Console menu.
/// Works identically against the built-in <see cref="ISimulatedSe2Host"/> or a live
/// Space Engineers 2 instance running <c>Demo.Se2Plugin</c>.
/// </summary>
internal sealed class ConsoleDemoRunner
{
    private readonly ISimulatedSe2Host _simulatedHost;
    private readonly IBridgeCompanionClient _client;
    private readonly IMultiPluginCoLaunchService _coLaunchService;
    private bool _useLiveSe2Mode;
    private string? _customPluginDllPath;
    private string? _customSe2ExePath;

    public ConsoleDemoRunner(
        ISimulatedSe2Host simulatedHost,
        IBridgeCompanionClient client,
        IMultiPluginCoLaunchService coLaunchService)
    {
        _simulatedHost = simulatedHost ?? throw new ArgumentNullException(nameof(simulatedHost));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _coLaunchService = coLaunchService ?? throw new ArgumentNullException(nameof(coLaunchService));

        // Subscribe to every HTTP request/response exchange so beginners can watch the wire traffic live!
        _client.ExchangeLogged += OnExchangeLogged;
    }

    /// <summary>
    /// Runs a self-contained, heavily narrated 7-step walkthrough using the built-in Simulated SE2 Host.
    /// Requires zero Space Engineers 2 installation.
    /// </summary>
    public async Task RunGuidedWalkthroughAsync()
    {
        PrintBanner();
        WriteStepHeader(1, "Starting the Built-In Simulated Space Engineers 2 Host (60 Hz Game Thread)");

        // Port 0 tells the OS to pick any free loopback port automatically so the walkthrough never hits a port conflict.
        if (!_simulatedHost.Start(port: 0))
        {
            WriteColored(ConsoleColor.Red, "Failed to start Simulated SE2 Host.");
            return;
        }

        _client.Port = _simulatedHost.BoundPort;
        Console.WriteLine($"  Simulated Host bound to : http://127.0.0.1:{_simulatedHost.BoundPort}");
        Console.WriteLine($"  Resolved Auth Tier      : {_simulatedHost.AuthSourceName}");
        Console.WriteLine($"  AppData Token File      : {DemoBridgeSettings.ResolveSessionTokenFilePath()}");

        WriteStepHeader(2, "Discovering the Windows-ACL-Protected Bearer Token (bridge.token)");
        var token = _client.TryRefreshTokenFromDisk();
        Console.WriteLine(token is not null
            ? $"  Discovered 256-bit Bearer token ({token[..12]}...)."
            : "  No bridge.token found on disk.");

        WriteStepHeader(3, "Checking Bridge Health & Game-Thread Session State");
        var health = await _client.GetHealthAsync().ConfigureAwait(false);
        var session = await _client.GetSessionAsync().ConfigureAwait(false);
        if (health is not null && session is not null)
        {
            Console.WriteLine($"  Health  -> Plugin={health.Plugin}, Mode={health.Mode}, Kit=v{health.KitVersion}, GameReady={health.GameReady}");
            Console.WriteLine($"  Session -> Thread='{session.GameThreadName}' (ID #{session.GameThreadId}), Tick={session.GameTick}, Snapshots={session.ActiveSnapshotCount}");
        }

        WriteStepHeader(4, "Inspecting Initial Vanilla Definitions");
        await PrintDefinitionsTableAsync().ConfigureAwait(false);

        WriteStepHeader(5, "Mutating Definitions with Automatic Vanilla Snapshotting (SnapshotAndSet)");
        Console.WriteLine("  Boosting thruster MaxThrustKilonewtons (1800 -> 2450 kN) and reducing base-class MassKg (1450 -> 1200 kg)...");
        _ = await _client.MutateDefinitionAsync(new MutateDefinitionRequestDto(
            "LargeGrid_HydrogenThruster",
            "MaxThrustKilonewtons",
            2450.0)).ConfigureAwait(false);

        _ = await _client.MutateDefinitionAsync(new MutateDefinitionRequestDto(
            "LargeGrid_HydrogenThruster",
            "MassKg",
            1200.0)).ConfigureAwait(false);

        await PrintDefinitionsTableAsync().ConfigureAwait(false);

        WriteStepHeader(6, "Proving Fail-Closed Loopback Security (401 & 403 Guardrails)");
        Console.WriteLine("  Probe A: Request WITHOUT Bearer token -> Server must reject with 401 Unauthorized:");
        var unauthProbe = await _client.SendUnauthenticatedProbeAsync().ConfigureAwait(false);
        Console.WriteLine($"    Result: HTTP {unauthProbe.StatusCode} {unauthProbe.ReasonPhrase}");

        Console.WriteLine("  Probe B: Request WITH browser 'Origin: https://malicious-site.example' -> Server must reject with 403 Forbidden:");
        var originProbe = await _client.SendBrowserOriginProbeAsync().ConfigureAwait(false);
        Console.WriteLine($"    Result: HTTP {originProbe.StatusCode} {originProbe.ReasonPhrase}");

        WriteStepHeader(7, "Restoring All Modified Definitions Back to Vanilla Baselines (RestoreAll)");
        var restore = await _client.RestoreDefinitionsAsync().ConfigureAwait(false);
        if (restore is not null)
        {
            Console.WriteLine($"  Restored {restore.RestoredFieldCount} property value(s); remaining active snapshots: {restore.RemainingSnapshotCount}.");
        }

        await PrintDefinitionsTableAsync().ConfigureAwait(false);

        _simulatedHost.Stop();
        Console.WriteLine();
        WriteColored(ConsoleColor.Green, "Walkthrough complete! Simulated host stopped and bridge.token cleaned up.");
    }

    /// <summary>
    /// Interactive beginner menu supporting both Simulated Mode and Live Space Engineers 2 Mode.
    /// </summary>
    public async Task RunInteractiveMenuAsync()
    {
        PrintBanner();

        // Start in Simulated Mode automatically so beginners can explore immediately!
        StartSimulatedHostForMenu();

        while (true)
        {
            Console.WriteLine();
            WriteColored(ConsoleColor.Cyan, "======================================================================");
            var modeDescription = _useLiveSe2Mode
                ? $"LIVE SPACE ENGINEERS 2 (http://127.0.0.1:{_client.Port})"
                : $"SIMULATED SE2 HOST ({(_simulatedHost.IsRunning ? $"Running on 127.0.0.1:{_simulatedHost.BoundPort}" : "Stopped")})";
            Console.WriteLine($" Active Mode : {modeDescription}");
            Console.WriteLine($" Token Ready : {(!string.IsNullOrWhiteSpace(_client.BearerToken) ? "Yes (Bearer loaded)" : "No (Press 3 to refresh)")}");
            WriteColored(ConsoleColor.Cyan, "======================================================================");
            Console.WriteLine(" [1] Run Full Guided 7-Step Walkthrough");
            Console.WriteLine(" [2] Switch Mode (Toggle Simulated SE2 Host <-> Live Space Engineers 2)");
            Console.WriteLine(" [3] Refresh Bearer Token from Disk (or Write Steam Launch Handoff)");
            Console.WriteLine(" [4] GET /health & GET /api/v1/session");
            Console.WriteLine(" [5] GET /api/v1/definitions (View Current vs. Vanilla Values)");
            Console.WriteLine(" [6] POST /api/v1/definitions/mutate (Snapshot & Edit a Property)");
            Console.WriteLine(" [7] POST /api/v1/definitions/restore (Roll Back All to Vanilla)");
            Console.WriteLine(" [8] Simulate SE2 World Unload (BeforeDefinitionSetPopped Auto-Restore)");
            Console.WriteLine(" [9] Run Security Guardrail Probes (Expect 401 & 403)");
            Console.WriteLine(" [10] Multi-Plugin Co-Launch Registry & Launch SE2 (plugins.json)");
            Console.WriteLine(" [0] Exit");
            Console.Write("Select an option: ");

            var input = Console.ReadLine()?.Trim();
            Console.WriteLine();

            switch (input)
            {
                case "1":
                    _useLiveSe2Mode = false;
                    await RunGuidedWalkthroughAsync().ConfigureAwait(false);
                    StartSimulatedHostForMenu();
                    break;

                case "2":
                    await ToggleModeAsync().ConfigureAwait(false);
                    break;

                case "3":
                    HandleTokenMenu();
                    break;

                case "4":
                    await InspectHealthAndSessionAsync().ConfigureAwait(false);
                    break;

                case "5":
                    await PrintDefinitionsTableAsync().ConfigureAwait(false);
                    break;

                case "6":
                    await PromptAndMutateAsync().ConfigureAwait(false);
                    break;

                case "7":
                    var restored = await _client.RestoreDefinitionsAsync().ConfigureAwait(false);
                    if (restored is not null)
                    {
                        WriteColored(
                            ConsoleColor.Green,
                            $"Restored {restored.RestoredFieldCount} field(s). Active snapshots remaining: {restored.RemainingSnapshotCount}.");
                    }

                    break;

                case "8":
                    if (_useLiveSe2Mode)
                    {
                        WriteColored(ConsoleColor.Yellow, "In Live SE2 mode, exit to the main menu in Space Engineers 2 to trigger a real BeforeDefinitionSetPopped event!");
                    }
                    else
                    {
                        _simulatedHost.SimulateWorldUnload();
                        await Task.Delay(50).ConfigureAwait(false);
                        WriteColored(ConsoleColor.Green, "Simulated world unload triggered! Let's verify all values returned to vanilla:");
                        await PrintDefinitionsTableAsync().ConfigureAwait(false);
                    }

                    break;

                case "9":
                    Console.WriteLine("Sending unauthenticated probe (no Bearer token)...");
                    _ = await _client.SendUnauthenticatedProbeAsync().ConfigureAwait(false);
                    Console.WriteLine("Sending cross-origin browser probe (Origin: https://malicious-site.example)...");
                    _ = await _client.SendBrowserOriginProbeAsync().ConfigureAwait(false);
                    break;

                case "10":
                    await RunCoLaunchMenuAsync().ConfigureAwait(false);
                    break;

                case "0":
                case "q":
                case "Q":
                    _simulatedHost.Stop();
                    return;

                default:
                    WriteColored(ConsoleColor.Yellow, "Please enter a number from 0 to 10.");
                    break;
            }
        }
    }

    private void StartSimulatedHostForMenu()
    {
        if (_simulatedHost.Start(DemoBridgeSettings.DefaultPort) || _simulatedHost.Start(port: 0))
        {
            _client.Port = _simulatedHost.BoundPort;
            _ = _client.TryRefreshTokenFromDisk();
        }
    }

    private async Task ToggleModeAsync()
    {
        if (!_useLiveSe2Mode)
        {
            // Stop the local simulator first so port 58510 and bridge.token aren't occupied by the simulator.
            _simulatedHost.Stop();
            _useLiveSe2Mode = true;
            _client.Port = DemoBridgeSettings.DefaultPort;
            _client.BearerToken = null;
            _ = _client.TryRefreshTokenFromDisk();

            TryAutoRegisterDemoPluginOnLiveSwitch();

            WriteColored(
                ConsoleColor.Green,
                $"Switched to LIVE SPACE ENGINEERS 2 mode on 127.0.0.1:{_client.Port}.");

            var health = await _client.GetHealthAsync().ConfigureAwait(false);
            if (health is null &&
                _client.LastExchange?.StatusCode == 0 &&
                _coLaunchService.IsSpaceEngineers2ProcessRunning())
            {
                WriteColored(ConsoleColor.Yellow, _coLaunchService.GetAlreadyRunningRestartNotice());
            }
            else if (health is not null)
            {
                Console.WriteLine($"  Connected -> {health.Plugin} ({health.Mode}, v{health.KitVersion}), Auth={health.AuthSource}");
            }
        }
        else
        {
            _useLiveSe2Mode = false;
            StartSimulatedHostForMenu();
            WriteColored(
                ConsoleColor.Green,
                $"Switched to SIMULATED SE2 HOST mode on 127.0.0.1:{_client.Port}.");
        }
    }

    private void TryAutoRegisterDemoPluginOnLiveSwitch()
    {
        var discovery = _coLaunchService.DiscoverDemoPluginDll(_customPluginDllPath);
        if (discovery.DllPath is null)
        {
            WriteColored(ConsoleColor.Yellow, $"  [Co-Launch] {discovery.Message}");
            return;
        }

        try
        {
            var registered = _coLaunchService.RegisterDemoPlugin(discovery.DllPath, enabled: true);
            Console.WriteLine($"  [Co-Launch] Registered '{registered.PluginId}' -> {registered.DllPath}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            WriteColored(ConsoleColor.Yellow, $"  [Co-Launch] Could not register Demo.Se2Plugin.dll: {ex.Message}");
        }
    }

    private void HandleTokenMenu()
    {
        Console.WriteLine(" [A] Read active bridge.token from %LocalAppData%");
        Console.WriteLine(" [B] Write a one-shot bridge-session.json launch handoff (before launching SE2)");
        Console.Write("Choose [A/B]: ");
        var sub = Console.ReadLine()?.Trim();

        if (string.Equals(sub, "B", StringComparison.OrdinalIgnoreCase))
        {
            var (token, path) = DemoBridgeSettings.WriteSteamRelaunchHandoff(_client.Port);
            _client.BearerToken = token;
            WriteColored(ConsoleColor.Green, $"Wrote protected launch handoff to: {path}");
            Console.WriteLine("Now launch Space Engineers 2 (or restart Simulated Host) within 180 seconds to claim it!");
        }
        else
        {
            var found = _client.TryRefreshTokenFromDisk();
            if (found is not null)
            {
                WriteColored(ConsoleColor.Green, $"Loaded Bearer token from {DemoBridgeSettings.ResolveSessionTokenFilePath()}");
            }
            else
            {
                WriteColored(ConsoleColor.Yellow, $"No bridge.token found at {DemoBridgeSettings.ResolveSessionTokenFilePath()}. Is SE2 (or the Simulated Host) running?");
            }
        }
    }

    private async Task InspectHealthAndSessionAsync()
    {
        var health = await _client.GetHealthAsync().ConfigureAwait(false);
        if (health is null)
        {
            if (_useLiveSe2Mode &&
                _client.LastExchange?.StatusCode == 0 &&
                _coLaunchService.IsSpaceEngineers2ProcessRunning())
            {
                WriteColored(ConsoleColor.Yellow, _coLaunchService.GetAlreadyRunningRestartNotice());
            }
            else
            {
                WriteColored(ConsoleColor.Red, "Could not reach bridge /health. Check that the host is running and your Bearer token is loaded.");
            }

            return;
        }

        var session = await _client.GetSessionAsync().ConfigureAwait(false);

        Console.WriteLine($"  Plugin / Mode : {health.Plugin} ({health.Mode}) — Core Kit v{health.KitVersion}");
        Console.WriteLine($"  Auth Tier     : {health.AuthSource} on 127.0.0.1:{health.Port}");
        Console.WriteLine($"  Game Ready    : {health.GameReady}");
        Console.WriteLine($"  Log File      : {health.LogPath}");

        if (session is not null)
        {
            Console.WriteLine($"  Game Thread   : {session.GameThreadName} (ManagedThreadId={session.GameThreadId}, Tick={session.GameTick})");
            Console.WriteLine($"  SE2 Sessions  : Client={session.HasClientSession}, Server={session.HasServerSession}");
            Console.WriteLine($"  Snapshots     : {session.ActiveSnapshotCount} modified property baseline(s) stored");
        }
    }

    private async Task PrintDefinitionsTableAsync()
    {
        var list = await _client.GetDefinitionsAsync().ConfigureAwait(false);
        if (list is null)
        {
            WriteColored(ConsoleColor.Red, "Failed to retrieve definitions.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"  {"#",-3} {"DefinitionId",-28} {"Property",-27} {"Current",10} {"Vanilla",10} {"State",-10}");
        Console.WriteLine($"  {new string('-', 92)}");

        for (var i = 0; i < list.Definitions.Count; i++)
        {
            var d = list.Definitions[i];
            var state = d.IsModified ? "MODIFIED*" : "Vanilla";
            var prev = Console.ForegroundColor;
            if (d.IsModified)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
            }

            Console.WriteLine(
                $"  {i + 1,-3} {d.DefinitionId,-28} {d.PropertyName,-27} {d.CurrentValue,10:G6} {d.VanillaValue,10:G6} {state,-10}");
            Console.ForegroundColor = prev;
        }
    }

    private async Task PromptAndMutateAsync()
    {
        var list = await _client.GetDefinitionsAsync().ConfigureAwait(false);
        if (list is null || list.Definitions.Count == 0)
        {
            return;
        }

        await PrintDefinitionsTableAsync().ConfigureAwait(false);
        Console.Write($"Enter row number to modify (1-{list.Definitions.Count}): ");
        if (!int.TryParse(Console.ReadLine()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ||
            index < 1 || index > list.Definitions.Count)
        {
            WriteColored(ConsoleColor.Yellow, "Invalid row selection.");
            return;
        }

        var chosen = list.Definitions[index - 1];
        Console.Write($"Enter new numeric value for {chosen.DefinitionId}.{chosen.PropertyName} (current {chosen.CurrentValue}): ");
        if (!double.TryParse(Console.ReadLine()?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var newValue))
        {
            WriteColored(ConsoleColor.Yellow, "Invalid numeric value.");
            return;
        }

        var result = await _client.MutateDefinitionAsync(
            new MutateDefinitionRequestDto(chosen.DefinitionId, chosen.PropertyName, newValue)).ConfigureAwait(false);

        if (result is { Ok: true, UpdatedDefinition: { } updated })
        {
            WriteColored(
                ConsoleColor.Green,
                $"Updated {updated.PropertyName}: Current={updated.CurrentValue}, Vanilla Snapshot={updated.VanillaValue} (Total snapshots: {result.ActiveSnapshotCount}).");
        }
    }

    private async Task RunCoLaunchMenuAsync()
    {
        while (true)
        {
            var discovery = _coLaunchService.DiscoverDemoPluginDll(_customPluginDllPath);
            var exePath = _coLaunchService.DiscoverSe2Executable(_customSe2ExePath);
            var plugins = _coLaunchService.GetRegisteredPlugins();

            Console.WriteLine();
            WriteColored(ConsoleColor.Cyan, "--- Multi-Plugin Co-Launch Registry (SE2-ProtoBridge-Core v2.1+) ---");
            Console.WriteLine($"  Registry File     : {_coLaunchService.RegistryFilePath}");
            Console.WriteLine($"  Demo.Se2Plugin    : {discovery.DllPath ?? discovery.Message}");
            Console.WriteLine($"  SpaceEngineers2   : {exePath ?? "Not found (set custom path or SE2InstallDir)"}");
            Console.WriteLine($"  SE2 Running Now   : {(_coLaunchService.IsSpaceEngineers2ProcessRunning() ? "Yes" : "No")}");
            PrintRegisteredPluginsTable(plugins);

            Console.WriteLine("  [A] Register / Update Demo.Se2Plugin.dll in plugins.json");
            Console.WriteLine("  [B] Enable / Disable a Registered Plugin");
            Console.WriteLine("  [C] Unregister a Plugin");
            Console.WriteLine("  [D] Preview Resolved '-plugins:' Launch Argument");
            Console.WriteLine("  [E] Launch SpaceEngineers2.exe (Co-Launch All Enabled Plugins + Handoff)");
            Console.WriteLine("  [F] Set Custom Demo.Se2Plugin.dll / SpaceEngineers2.exe Path");
            Console.WriteLine("  [0] Back to Main Menu");
            Console.Write("Select co-launch option: ");

            var choice = Console.ReadLine()?.Trim();
            Console.WriteLine();

            switch (choice?.ToUpperInvariant())
            {
                case "0":
                    return;

                case "A":
                    RegisterDemoPluginInteractive(discovery);
                    break;

                case "B":
                    ToggleRegisteredPluginInteractive(plugins);
                    break;

                case "C":
                    UnregisterPluginInteractive(plugins);
                    break;

                case "D":
                    PreviewLaunchPlanInteractive(discovery);
                    break;

                case "E":
                    await LaunchSe2InteractiveAsync(discovery, exePath).ConfigureAwait(false);
                    break;

                case "F":
                    ConfigureCustomPathsInteractive();
                    break;

                default:
                    WriteColored(ConsoleColor.Yellow, "Please choose A-F or 0.");
                    break;
            }
        }
    }

    private void RegisterDemoPluginInteractive(PluginDiscoveryResult discovery)
    {
        var pathToRegister = discovery.DllPath;
        if (pathToRegister is null)
        {
            Console.Write("Enter full path to non-placeholder Demo.Se2Plugin.dll (or blank to cancel): ");
            var entered = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(entered))
            {
                return;
            }

            pathToRegister = entered;
        }

        try
        {
            var registered = _coLaunchService.RegisterDemoPlugin(pathToRegister, enabled: true);
            _customPluginDllPath = registered.DllPath;
            WriteColored(ConsoleColor.Green, $"Registered '{registered.PluginId}' (port {registered.DefaultPort}) -> {registered.DllPath}");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            WriteColored(ConsoleColor.Red, $"Registration failed: {ex.Message}");
        }
    }

    private void ToggleRegisteredPluginInteractive(IReadOnlyList<RegisteredPluginDto> plugins)
    {
        if (plugins.Count == 0)
        {
            WriteColored(ConsoleColor.Yellow, "No plugins are currently registered in plugins.json.");
            return;
        }

        Console.Write($"Enter row # (1-{plugins.Count}) to toggle Enabled/Disabled: ");
        if (!int.TryParse(Console.ReadLine()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var row) ||
            row < 1 || row > plugins.Count)
        {
            WriteColored(ConsoleColor.Yellow, "Invalid row selection.");
            return;
        }

        var selected = plugins[row - 1];
        var nextEnabled = !selected.Enabled;
        if (_coLaunchService.SetPluginEnabled(selected.PluginId, nextEnabled))
        {
            WriteColored(ConsoleColor.Green, $"'{selected.PluginId}' is now {(nextEnabled ? "Enabled" : "Disabled")}.");
        }
        else
        {
            WriteColored(ConsoleColor.Yellow, $"Could not find '{selected.PluginId}' in plugins.json.");
        }
    }

    private void UnregisterPluginInteractive(IReadOnlyList<RegisteredPluginDto> plugins)
    {
        if (plugins.Count == 0)
        {
            WriteColored(ConsoleColor.Yellow, "No plugins are currently registered in plugins.json.");
            return;
        }

        Console.Write($"Enter row # (1-{plugins.Count}) to unregister: ");
        if (!int.TryParse(Console.ReadLine()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var row) ||
            row < 1 || row > plugins.Count)
        {
            WriteColored(ConsoleColor.Yellow, "Invalid row selection.");
            return;
        }

        var selected = plugins[row - 1];
        if (_coLaunchService.UnregisterPlugin(selected.PluginId))
        {
            WriteColored(ConsoleColor.Green, $"Removed '{selected.PluginId}' from plugins.json.");
        }
        else
        {
            WriteColored(ConsoleColor.Yellow, $"Could not find '{selected.PluginId}' in plugins.json.");
        }
    }

    private void PreviewLaunchPlanInteractive(PluginDiscoveryResult discovery)
    {
        if (discovery.DllPath is null)
        {
            WriteColored(ConsoleColor.Yellow, discovery.Message);
            return;
        }

        var plan = _coLaunchService.BuildLaunchPlan(discovery.DllPath);
        Console.WriteLine($"  Resolved CLI Switch : {plan.PluginsArgument}");
        Console.WriteLine($"  Plugin Count        : {plan.ResolvedPluginDllPaths.Count}");
        for (var i = 0; i < plan.ResolvedPluginDllPaths.Count; i++)
        {
            Console.WriteLine($"    [{i + 1}] {plan.ResolvedPluginDllPaths[i]}");
        }
    }

    private async Task LaunchSe2InteractiveAsync(PluginDiscoveryResult discovery, string? discoveredExePath)
    {
        if (_coLaunchService.IsSpaceEngineers2ProcessRunning())
        {
            WriteColored(ConsoleColor.Yellow, "SpaceEngineers2.exe is already running. Close SE2 first before co-launching.");
            return;
        }

        var dllPath = discovery.DllPath;
        if (dllPath is null)
        {
            WriteColored(ConsoleColor.Yellow, discovery.Message);
            return;
        }

        var exePath = discoveredExePath;
        if (exePath is null)
        {
            Console.Write("Enter full path to SpaceEngineers2.exe (or blank to cancel): ");
            var entered = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(entered))
            {
                return;
            }

            exePath = entered;
        }

        // Stop the simulated host before launching live SE2 so port 58510 is free.
        _simulatedHost.Stop();
        _useLiveSe2Mode = true;
        _client.Port = DemoBridgeSettings.DefaultPort;

        var result = _coLaunchService.LaunchSpaceEngineers2(dllPath, exePath);
        if (!result.Started)
        {
            WriteColored(ConsoleColor.Red, $"Failed to launch Space Engineers 2: {result.ErrorMessage}");
            return;
        }

        _customPluginDllPath = dllPath;
        _customSe2ExePath = result.Se2ExecutablePath;
        _client.BearerToken = result.BearerToken;

        WriteColored(ConsoleColor.Green, $"Launched Space Engineers 2 with {result.IncludedPluginDllPaths.Count} plugin(s)!");
        Console.WriteLine($"  Arguments : {result.Arguments}");
        Console.WriteLine("  Auth      : Primary plugin uses Env -> bridge-session.json handoff; co-launched peers use Tier-4 bridge.token.");

        await Task.Delay(250).ConfigureAwait(false);
    }

    private void ConfigureCustomPathsInteractive()
    {
        Console.Write($"Custom Demo.Se2Plugin.dll path (current: {_customPluginDllPath ?? "auto"}, blank to keep): ");
        var dllInput = Console.ReadLine()?.Trim();
        if (!string.IsNullOrWhiteSpace(dllInput))
        {
            _customPluginDllPath = dllInput;
        }

        Console.Write($"Custom SpaceEngineers2.exe path (current: {_customSe2ExePath ?? "auto"}, blank to keep): ");
        var exeInput = Console.ReadLine()?.Trim();
        if (!string.IsNullOrWhiteSpace(exeInput))
        {
            _customSe2ExePath = exeInput;
        }
    }

    private static void PrintRegisteredPluginsTable(IReadOnlyList<RegisteredPluginDto> plugins)
    {
        Console.WriteLine();
        if (plugins.Count == 0)
        {
            Console.WriteLine("  (No plugins registered in plugins.json yet.)");
            Console.WriteLine();
            return;
        }

        Console.WriteLine($"  {"#",-3} {"PluginId",-24} {"Port",-6} {"Enabled",-8} {"Exists",-7} {"AppName"}");
        Console.WriteLine($"  {new string('-', 76)}");
        for (var i = 0; i < plugins.Count; i++)
        {
            var p = plugins[i];
            var portText = p.DefaultPort?.ToString(CultureInfo.InvariantCulture) ?? "—";
            Console.WriteLine($"  {i + 1,-3} {p.PluginId,-24} {portText,-6} {p.Enabled,-8} {p.DllExists,-7} {p.AppName}");
            Console.WriteLine($"      {p.DllPath}");
        }

        Console.WriteLine();
    }

    private static void OnExchangeLogged(object? sender, HttpExchangeLogEntry entry)
    {
        var color = entry.StatusCode switch
        {
            >= 200 and < 300 => ConsoleColor.DarkGray,
            401 or 403 => ConsoleColor.Magenta,
            _ => ConsoleColor.Red
        };

        WriteColored(color, $"  [HTTP Wire] {entry.SummaryLine}");
    }

    private static void PrintBanner()
    {
        Console.WriteLine();
        WriteColored(ConsoleColor.Cyan, "╔══════════════════════════════════════════════════════════════════════╗");
        WriteColored(ConsoleColor.Cyan, "║        SE2-ProtoBridge-Core — Beginner Console Companion Demo        ║");
        WriteColored(ConsoleColor.Cyan, "╚══════════════════════════════════════════════════════════════════════╝");
        Console.WriteLine($"  Core Submodule Version : v{DemoBridgeSettings.CoreKitVersion}");
        Console.WriteLine($"  AppData Folder         : {DemoBridgeSettings.ResolveAppDataDirectory()}");
    }

    private static void WriteStepHeader(int step, string title)
    {
        Console.WriteLine();
        WriteColored(ConsoleColor.Cyan, $"--- Step {step}: {title} ---");
    }

    private static void WriteColored(ConsoleColor color, string message)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(message);
        Console.ForegroundColor = previous;
    }
}
