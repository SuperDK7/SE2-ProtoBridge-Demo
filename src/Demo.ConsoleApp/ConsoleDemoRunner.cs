namespace Demo.ConsoleApp;

using System;
using System.Globalization;
using System.Threading.Tasks;
using Demo.Shared;
using Demo.Shared.Client;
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
    private bool _useLiveSe2Mode;

    public ConsoleDemoRunner(ISimulatedSe2Host simulatedHost, IBridgeCompanionClient client)
    {
        _simulatedHost = simulatedHost ?? throw new ArgumentNullException(nameof(simulatedHost));
        _client = client ?? throw new ArgumentNullException(nameof(client));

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
                    ToggleMode();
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

                case "0":
                case "q":
                case "Q":
                    _simulatedHost.Stop();
                    return;

                default:
                    WriteColored(ConsoleColor.Yellow, "Please enter a number from 0 to 9.");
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

    private void ToggleMode()
    {
        if (!_useLiveSe2Mode)
        {
            // Stop the local simulator first so port 58510 and bridge.token aren't occupied by the simulator.
            _simulatedHost.Stop();
            _useLiveSe2Mode = true;
            _client.Port = DemoBridgeSettings.DefaultPort;
            _client.BearerToken = null;
            _ = _client.TryRefreshTokenFromDisk();
            WriteColored(
                ConsoleColor.Green,
                $"Switched to LIVE SPACE ENGINEERS 2 mode on 127.0.0.1:{_client.Port}. Make sure SE2 is running with Demo.Se2Plugin.dll!");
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
        var session = await _client.GetSessionAsync().ConfigureAwait(false);

        if (health is null)
        {
            WriteColored(ConsoleColor.Red, "Could not reach bridge /health. Check that the host is running and your Bearer token is loaded.");
            return;
        }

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
