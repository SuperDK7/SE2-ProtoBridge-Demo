namespace Demo.Se2Plugin;

#if SE2_NOT_INSTALLED

/// <summary>
/// Placeholder compiled only on machines that do not have Steam Space Engineers 2 installed locally.
/// Once Space Engineers 2 is installed (or <c>SE2InstallDir</c> points to your Steam library folder),
/// rebuilding compiles the real <c>LiveSe2DemoPlugin : IPlugin</c> below.
/// </summary>
internal static class Se2NotInstalledPlaceholder
{
}

#else

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Keen.VRage.Core.Plugins;
using SE2ProtoBridgeCore;

/// <summary>
/// Live Space Engineers 2 <see cref="IPlugin"/> demonstrating how to embed <c>SE2-ProtoBridge-Core</c>
/// into a single self-contained <c>Demo.Se2Plugin.dll</c> with zero extra runtime DLLs and zero Keen DLL leakage.
/// </summary>
/// <remarks>
/// Exposes the exact same 5 loopback JSON endpoints on <c>127.0.0.1:58510</c> as the desktop Simulated Host,
/// allowing <c>Demo.WpfApp</c> and <c>Demo.ConsoleApp</c> to switch seamlessly between Simulated Mode and Live SE2!
/// </remarks>
public sealed class LiveSe2DemoPlugin : IPlugin, IDisposable
{
    private static readonly BridgeCoreOptions Options = new()
    {
        AppDataFolderName = "SE2 ProtoBridge Demo",
        EnvPrefix = "SE2_PROTOBRIDGE_DEMO",
        DefaultPort = 58510,
        LogFileName = "demo-bridge.log"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    // Timed game-thread heartbeat interval (MUST always be strictly positive — never TimeSpan.Zero!).
    private static readonly TimeSpan HeartbeatDelay = TimeSpan.FromMilliseconds(500);

    private readonly Se2PluginLifecycleHost _host;
    private readonly VanillaDefinitionSnapshotStore _snapshots = new();

    // Safe in-memory demo tuning profiles hosted inside the plugin so beginners can test live
    // SnapshotAndSet() + RestoreAll() inside SpaceEngineers2.exe even at the main menu before loading a save.
    // (In your own plugin, pass any real Keen Definition instance from DefinitionManager to _snapshots.SnapshotAndSet!)
    private readonly LiveThrusterTuningProfile _thruster = new();
    private readonly LiveWeaponTuningProfile _weapon = new();

    private long _heartbeatTicks;
    private volatile bool _disposed;

    public LiveSe2DemoPlugin()
    {
        // Step 1: Construct the host and assign _host BEFORE calling Start().
        // Why? Start() may immediately accept a loopback HTTP call or fire a late-load ready callback.
        _host = new Se2PluginLifecycleHost(
            options: Options,
            routeHandler: HandleRouteAsync,
            onGameReadyOnGameThread: OnGameReady,
            onDefinitionSetPushed: OnDefinitionSetPushed,
            onBeforeDefinitionSetPopped: OnBeforeDefinitionSetPopped,
            onApplicationExiting: OnApplicationExiting);

        // Step 2: Start the bridge. During SE2's early bootstrapper pass, Start() safely returns false and stays inert.
        _ = _host.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _ = _snapshots.RestoreAll();
        _host.Dispose();
    }

    /// <summary>
    /// Runs once on <c>VRageCore.UpdateQueue</c> as soon as Space Engineers 2 finishes engine initialization.
    /// </summary>
    private void OnGameReady()
    {
        var scene = Se2SceneDiscoveryHelpers.TryResolveGameCoreScene();
        var hasServer = Se2SceneDiscoveryHelpers.TryGetActiveServerSession(scene) is not null;
        BridgeDiagnosticsLogger.Info("Demo.Se2Plugin", $"SE2 ready on game thread (hasServerSession={hasServer}).");

        // Kick off a safe 500 ms game-thread heartbeat counter.
        ScheduleNextHeartbeat();
    }

    private void HeartbeatTickOnGameThread()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _heartbeatTicks);
        ScheduleNextHeartbeat();
    }

    private void ScheduleNextHeartbeat()
    {
        if (!_disposed)
        {
            // Golden rule: ALWAYS pass a positive TimeSpan to TryEnqueueOnGameThreadDelayed!
            _ = Se2PluginLifecycleHost.TryEnqueueOnGameThreadDelayed(HeartbeatTickOnGameThread, HeartbeatDelay);
        }
    }

    private void OnDefinitionSetPushed() =>
        BridgeDiagnosticsLogger.Info("Demo.Se2Plugin", "DefinitionSetPushed observed in live SE2.");

    /// <summary>
    /// Runs right before SE2 unloads definitions (e.g. exiting a world) so mutated baselines are cleanly restored.
    /// </summary>
    private void OnBeforeDefinitionSetPopped()
    {
        var result = _snapshots.RestoreAll();
        BridgeDiagnosticsLogger.Info(
            "Demo.Se2Plugin",
            $"Restored {result.RestoredFields} snapshotted property value(s) before definition set pop.");
    }

    private void OnApplicationExiting()
    {
        _disposed = true;
        _ = _snapshots.RestoreAll();
    }

    private Task<BridgeHttpResponse> HandleRouteAsync(BridgeHttpRequest request, CancellationToken ct)
    {
        // Route 1: GET /health — Fast readiness & auth check on the HTTP thread.
        if (request is { Method: "GET", Path: "/health" })
        {
            return Task.FromResult(BridgeHttpResponse.Json(
                200,
                "OK",
                new
                {
                    status = "ok",
                    plugin = "Demo.Se2Plugin",
                    mode = "LiveSe2",
                    kitVersion = BridgeCoreInfo.Version,
                    gameReady = _host.IsGameReady,
                    port = _host.BoundPort,
                    authSource = _host.AuthSource.ToString(),
                    logPath = BridgeDiagnosticsLogger.CurrentLogPath,
                    appDataPath = Se2PluginLifecycleHost.TryGetAppDataPath() ?? Options.ResolveAppDataDirectory()
                },
                JsonOptions));
        }

        // Route 2: GET /api/v1/session — Dispatched onto VRageCore.UpdateQueue!
        if (request is { Method: "GET", Path: "/api/v1/session" })
        {
            return _host.RunOnGameThreadAsync(
                work: () =>
                {
                    var scene = Se2SceneDiscoveryHelpers.TryResolveGameCoreScene();
                    var clientSession = Se2SceneDiscoveryHelpers.TryGetActiveClientSession(scene);
                    var serverSession = Se2SceneDiscoveryHelpers.TryGetActiveServerSession(scene);

                    return BridgeHttpResponse.Json(
                        200,
                        "OK",
                        new
                        {
                            ok = true,
                            mode = "LiveSe2",
                            hasClientSession = clientSession is not null,
                            hasServerSession = serverSession is not null,
                            gameTick = Interlocked.Read(ref _heartbeatTicks),
                            gameThreadId = Environment.CurrentManagedThreadId,
                            gameThreadName = Thread.CurrentThread.Name ?? "VRageCore.UpdateQueue",
                            activeSnapshotCount = _snapshots.Count
                        },
                        JsonOptions);
                },
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 3: GET /api/v1/definitions — Dispatched onto VRageCore.UpdateQueue.
        if (request is { Method: "GET", Path: "/api/v1/definitions" })
        {
            return _host.RunOnGameThreadAsync(
                work: () => BridgeHttpResponse.Json(
                    200,
                    "OK",
                    new
                    {
                        ok = true,
                        mode = "LiveSe2",
                        activeSnapshotCount = _snapshots.Count,
                        definitions = BuildDefinitionItems()
                    },
                    JsonOptions),
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 4: POST /api/v1/definitions/mutate — Snapshots original baseline once and applies new value.
        if (request is { Method: "POST", Path: "/api/v1/definitions/mutate" })
        {
            MutateRequest? body;
            try
            {
                body = JsonSerializer.Deserialize<MutateRequest>(request.Body, JsonOptions);
            }
            catch (JsonException ex)
            {
                return Task.FromResult(BridgeHttpResponse.BadRequest($"Invalid JSON payload: {ex.Message}"));
            }

            if (body is null ||
                string.IsNullOrWhiteSpace(body.DefinitionId) ||
                string.IsNullOrWhiteSpace(body.PropertyName) ||
                double.IsNaN(body.NewValue) ||
                double.IsInfinity(body.NewValue))
            {
                return Task.FromResult(BridgeHttpResponse.BadRequest(
                    "Request must provide a valid definitionId, propertyName, and finite numeric newValue."));
            }

            return _host.RunOnGameThreadAsync(
                work: () => ApplyMutationOnGameThread(body),
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 5: POST /api/v1/definitions/restore — Restores all snapshotted values back to vanilla.
        if (request is { Method: "POST", Path: "/api/v1/definitions/restore" })
        {
            return _host.RunOnGameThreadAsync(
                work: () =>
                {
                    var restore = _snapshots.RestoreAll();
                    return BridgeHttpResponse.Json(
                        200,
                        "OK",
                        new
                        {
                            ok = restore.FailedRestores.Count == 0,
                            restoredFieldCount = restore.RestoredFields,
                            remainingSnapshotCount = _snapshots.Count,
                            failedRestores = restore.FailedRestores
                        },
                        JsonOptions);
                },
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        return Task.FromResult(BridgeHttpResponse.NotFound($"No demo route matches '{request.Method} {request.Path}'."));
    }

    private BridgeHttpResponse ApplyMutationOnGameThread(MutateRequest request)
    {
        LiveTuningProfileBase? target = request.DefinitionId switch
        {
            "LargeGrid_HydrogenThruster" => _thruster,
            "SmallGrid_Autocannon" => _weapon,
            _ => null
        };

        if (target is null)
        {
            return BridgeHttpResponse.BadRequest($"Unknown definitionId '{request.DefinitionId}'.");
        }

        var allowed = ReferenceEquals(target, _thruster)
            ? request.PropertyName is nameof(LiveThrusterTuningProfile.MaxThrustKilonewtons)
                or nameof(LiveThrusterTuningProfile.FuelConsumptionMultiplier)
                or nameof(LiveTuningProfileBase.MassKg)
            : request.PropertyName is nameof(LiveWeaponTuningProfile.MaxAngleDeviation)
                or nameof(LiveWeaponTuningProfile.RateOfFireRpm)
                or nameof(LiveTuningProfileBase.MassKg);

        if (!allowed)
        {
            return BridgeHttpResponse.BadRequest(
                $"Property '{request.PropertyName}' is not an editable demo property on '{request.DefinitionId}'.");
        }

        try
        {
            var floatValue = Convert.ToSingle(request.NewValue, CultureInfo.InvariantCulture);
            _snapshots.SnapshotAndSet(target, request.PropertyName, floatValue);
        }
        catch (Exception ex)
        {
            return BridgeHttpResponse.BadRequest($"Failed to mutate '{request.PropertyName}': {ex.Message}");
        }

        DefinitionWireItem? updated = null;
        foreach (var item in BuildDefinitionItems())
        {
            if (string.Equals(item.DefinitionId, request.DefinitionId, StringComparison.Ordinal) &&
                string.Equals(item.PropertyName, request.PropertyName, StringComparison.Ordinal))
            {
                updated = item;
                break;
            }
        }

        return BridgeHttpResponse.Json(
            200,
            "OK",
            new
            {
                ok = true,
                error = (string?)null,
                activeSnapshotCount = _snapshots.Count,
                updatedDefinition = updated
            },
            JsonOptions);
    }

    private List<DefinitionWireItem> BuildDefinitionItems() =>
    [
        CreateItem(_thruster, nameof(LiveThrusterTuningProfile.MaxThrustKilonewtons), "Forward thrust in kN (live SE2 plugin profile)", _thruster.MaxThrustKilonewtons),
        CreateItem(_thruster, nameof(LiveThrusterTuningProfile.FuelConsumptionMultiplier), "Hydrogen burn rate multiplier", _thruster.FuelConsumptionMultiplier),
        CreateItem(_thruster, nameof(LiveTuningProfileBase.MassKg), "Block dry mass in kg (base-class private setter)", _thruster.MassKg),
        CreateItem(_weapon, nameof(LiveWeaponTuningProfile.MaxAngleDeviation), "Projectile spread angle in radians", _weapon.MaxAngleDeviation),
        CreateItem(_weapon, nameof(LiveWeaponTuningProfile.RateOfFireRpm), "Cyclic rate of fire in rounds per minute", _weapon.RateOfFireRpm)
    ];

    private DefinitionWireItem CreateItem(LiveTuningProfileBase target, string propertyName, string description, float current)
    {
        var hasSnapshot = _snapshots.TryGetOriginalValue<float>(target, propertyName, out var orig);
        var vanilla = hasSnapshot ? orig : current;

        return new DefinitionWireItem(
            target.Id,
            target.DisplayName,
            propertyName,
            description,
            Math.Round(current, 5),
            Math.Round(vanilla, 5),
            hasSnapshot);
    }

    private sealed record MutateRequest(string DefinitionId, string PropertyName, double NewValue);

    private sealed record DefinitionWireItem(
        string DefinitionId,
        string DisplayName,
        string PropertyName,
        string Description,
        double CurrentValue,
        double VanillaValue,
        bool IsModified);

    private abstract class LiveTuningProfileBase(string id, string displayName, float massKg)
    {
        public string Id { get; } = id;

        public string DisplayName { get; } = displayName;

        public float MassKg { get; private set; } = massKg;
    }

    private sealed class LiveThrusterTuningProfile()
        : LiveTuningProfileBase("LargeGrid_HydrogenThruster", "Large Hydrogen Thruster", 1450.0f)
    {
        public float MaxThrustKilonewtons { get; private set; } = 1800.0f;

        public float FuelConsumptionMultiplier { get; set; } = 1.0f;
    }

    private sealed class LiveWeaponTuningProfile()
        : LiveTuningProfileBase("SmallGrid_Autocannon", "Ship Autocannon", 320.0f)
    {
        public float MaxAngleDeviation { get; private set; } = 0.015f;

        public float RateOfFireRpm { get; private set; } = 450.0f;
    }
}

#endif
