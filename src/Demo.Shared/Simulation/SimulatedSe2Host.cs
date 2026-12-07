namespace Demo.Shared.Simulation;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Demo.Shared.Models;
using SE2ProtoBridgeCore;

/// <summary>
/// In-process Simulated Space Engineers 2 Host powered by <c>SE2-ProtoBridge-Core</c>'s real
/// <see cref="BridgeHostCore"/>, <see cref="BridgeLoopbackServer"/>, <see cref="BridgeTokenStore"/>,
/// and <see cref="VanillaDefinitionSnapshotStore"/>.
/// </summary>
/// <remarks>
/// Notice how closely this mirrors <c>Demo.Se2Plugin</c>! Both expose the exact same HTTP routes:
/// <list type="bullet">
///   <item><c>GET  /health</c></item>
///   <item><c>GET  /api/v1/session</c></item>
///   <item><c>GET  /api/v1/definitions</c></item>
///   <item><c>POST /api/v1/definitions/mutate</c></item>
///   <item><c>POST /api/v1/definitions/restore</c></item>
/// </list>
/// </remarks>
public sealed class SimulatedSe2Host : ISimulatedSe2Host
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly Lock _lifecycleLock = new();
    private readonly VanillaDefinitionSnapshotStore _snapshots = new();
    private readonly SimulatedThrusterDefinition _thruster = new();
    private readonly SimulatedWeaponDefinition _weapon = new();

    private SimulatedSe2Runtime? _runtime;
    private BridgeHostCore? _host;
    private BridgeCoreOptions? _activeOptions;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsRunning => _host?.IsStarted == true;

    /// <inheritdoc />
    public int BoundPort => _host?.BoundPort ?? 0;

    /// <inheritdoc />
    public string AuthSourceName => _host is { IsStarted: true } active ? active.AuthSource.ToString() : "Stopped";

    /// <inheritdoc />
    public bool Start(int port = DemoBridgeSettings.DefaultPort)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lifecycleLock)
        {
            if (_host is { IsStarted: true })
            {
                return true;
            }

            StopCore();

            // BridgeCoreOptions.Validate() requires DefaultPort in 1..65535; when a caller passes 0
            // ("pick any free OS loopback port"), resolve an available 127.0.0.1 port first.
            var effectivePort = port > 0 ? port : FindAvailableLoopbackPort();
            var options = DemoBridgeSettings.CreateCoreOptions(effectivePort);
            var runtime = new SimulatedSe2Runtime();

            // IMPORTANT (SE2-ProtoBridge-Core v2 rule):
            // Construct BridgeHostCore and assign _host FIRST, then call Start() so any immediate callback
            // or fast HTTP request never observes a null _host field!
            var host = new BridgeHostCore(
                options: options,
                routeHandler: HandleRouteAsync,
                lifecycle: runtime,
                dispatcher: runtime,
                onGameReadyOnGameThread: () =>
                    BridgeDiagnosticsLogger.Info("SimulatedSe2Host", "Simulated SE2 game thread ready."),
                onDefinitionSetPushed: () =>
                    BridgeDiagnosticsLogger.Info("SimulatedSe2Host", "Simulated DefinitionSetPushed observed."),
                onBeforeDefinitionSetPopped: () =>
                {
                    var result = _snapshots.RestoreAll();
                    BridgeDiagnosticsLogger.Info(
                        "SimulatedSe2Host",
                        $"World unload restored {result.RestoredFields} snapshotted property value(s).");
                },
                onApplicationExiting: () => _ = _snapshots.RestoreAll());

            _activeOptions = options;
            _runtime = runtime;
            _host = host;

            if (!host.Start())
            {
                StopCore();
                return false;
            }

            return true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (_lifecycleLock)
        {
            StopCore();
        }
    }

    /// <inheritdoc />
    public void SimulateWorldUnload()
    {
        SimulatedSe2Runtime? runtime;
        lock (_lifecycleLock)
        {
            runtime = _runtime;
        }

        runtime?.SimulateWorldUnloadAndReload();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopCore();
        }
    }

    private void StopCore()
    {
        _ = _snapshots.RestoreAll();

        var host = _host;
        var runtime = _runtime;
        _host = null;
        _runtime = null;
        _activeOptions = null;

        host?.Dispose();
        runtime?.Dispose();
    }

    private static int FindAvailableLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    /// <summary>
    /// Handles authenticated HTTP/1.1 requests arriving on <c>127.0.0.1</c>.
    /// By the time this method runs, <c>BridgeLoopbackServer</c> has already:
    /// <list type="number">
    ///   <item>Verified the <c>Host</c> header is strictly loopback and no browser <c>Origin</c> header is present (<c>403</c>).</item>
    ///   <item>Validated the <c>Authorization: Bearer &lt;token&gt;</c> header in constant time (<c>401</c>).</item>
    ///   <item>Verified <c>Content-Type: application/json</c> on <c>POST</c> requests (<c>415</c>) and enforced body size limits (<c>413</c>).</item>
    /// </list>
    /// </summary>
    private Task<BridgeHttpResponse> HandleRouteAsync(BridgeHttpRequest request, CancellationToken ct)
    {
        var host = _host;
        var runtime = _runtime;
        if (host is null || runtime is null)
        {
            return Task.FromResult(BridgeHttpResponse.ServiceUnavailable("Simulated host is stopping."));
        }

        // Route 1: GET /health — Lightweight status check (safe directly on the HTTP socket thread).
        if (request is { Method: "GET", Path: "/health" })
        {
            var dto = new HealthResponseDto(
                Status: "ok",
                Plugin: "SimulatedSe2Host",
                Mode: "Simulated",
                KitVersion: BridgeCoreInfo.Version,
                GameReady: host.IsGameReady,
                Port: host.BoundPort,
                AuthSource: host.AuthSource.ToString(),
                LogPath: BridgeDiagnosticsLogger.CurrentLogPath,
                AppDataPath: _activeOptions?.ResolveAppDataDirectory());

            return Task.FromResult(BridgeHttpResponse.Json(200, "OK", dto, JsonOptions));
        }

        // Route 2: GET /api/v1/session — Marshaled onto the 60 Hz game thread via RunOnGameThreadAsync!
        if (request is { Method: "GET", Path: "/api/v1/session" })
        {
            return host.RunOnGameThreadAsync(
                work: () =>
                {
                    var dto = new SessionResponseDto(
                        Ok: true,
                        Mode: "Simulated",
                        HasClientSession: true,
                        HasServerSession: true,
                        GameTick: runtime.CurrentTick,
                        GameThreadId: Environment.CurrentManagedThreadId,
                        GameThreadName: Thread.CurrentThread.Name ?? "Simulated-SE2-GameThread",
                        ActiveSnapshotCount: _snapshots.Count);

                    return BridgeHttpResponse.Json(200, "OK", dto, JsonOptions);
                },
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 3: GET /api/v1/definitions — Reads live & snapshotted vanilla values on the game thread.
        if (request is { Method: "GET", Path: "/api/v1/definitions" })
        {
            return host.RunOnGameThreadAsync(
                work: () =>
                {
                    var payload = new DefinitionsListResponseDto(
                        Ok: true,
                        Mode: "Simulated",
                        ActiveSnapshotCount: _snapshots.Count,
                        Definitions: BuildDefinitionItems());

                    return BridgeHttpResponse.Json(200, "OK", payload, JsonOptions);
                },
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 4: POST /api/v1/definitions/mutate — Snapshots the original value (once) and writes the new value!
        if (request is { Method: "POST", Path: "/api/v1/definitions/mutate" })
        {
            MutateDefinitionRequestDto? body;
            try
            {
                body = JsonSerializer.Deserialize<MutateDefinitionRequestDto>(request.Body, JsonOptions);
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

            return host.RunOnGameThreadAsync(
                work: () => ApplyMutationOnGameThread(body),
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        // Route 5: POST /api/v1/definitions/restore — Restores every modified property back to its vanilla baseline.
        if (request is { Method: "POST", Path: "/api/v1/definitions/restore" })
        {
            return host.RunOnGameThreadAsync(
                work: () =>
                {
                    var restore = _snapshots.RestoreAll();
                    var dto = new RestoreDefinitionsResponseDto(
                        Ok: restore.FailedRestores.Count == 0,
                        RestoredFieldCount: restore.RestoredFields,
                        RemainingSnapshotCount: _snapshots.Count,
                        FailedRestores: restore.FailedRestores);

                    return BridgeHttpResponse.Json(200, "OK", dto, JsonOptions);
                },
                onError: BridgeHttpResponse.ServiceUnavailable,
                ct: ct);
        }

        return Task.FromResult(BridgeHttpResponse.NotFound($"No demo route matches '{request.Method} {request.Path}'."));
    }

    private BridgeHttpResponse ApplyMutationOnGameThread(MutateDefinitionRequestDto request)
    {
        var target = ResolveTargetObject(request.DefinitionId);
        if (target is null)
        {
            return BridgeHttpResponse.BadRequest($"Unknown definitionId '{request.DefinitionId}'.");
        }

        if (!IsAllowedProperty(target, request.PropertyName))
        {
            return BridgeHttpResponse.BadRequest(
                $"Property '{request.PropertyName}' is not an editable demo property on '{request.DefinitionId}'.");
        }

        try
        {
            // SnapshotAndSet captures the original vanilla value the FIRST time a property is touched,
            // then updates the property (even when the setter is 'private set' on a base class!).
            var floatValue = Convert.ToSingle(request.NewValue, CultureInfo.InvariantCulture);
            _snapshots.SnapshotAndSet(target, request.PropertyName, floatValue);
        }
        catch (Exception ex)
        {
            return BridgeHttpResponse.BadRequest($"Failed to mutate '{request.PropertyName}': {ex.Message}");
        }

        DefinitionItemDto? updated = null;
        foreach (var item in BuildDefinitionItems())
        {
            if (string.Equals(item.DefinitionId, request.DefinitionId, StringComparison.Ordinal) &&
                string.Equals(item.PropertyName, request.PropertyName, StringComparison.Ordinal))
            {
                updated = item;
                break;
            }
        }

        var response = new MutateDefinitionResponseDto(
            Ok: true,
            Error: null,
            ActiveSnapshotCount: _snapshots.Count,
            UpdatedDefinition: updated);

        return BridgeHttpResponse.Json(200, "OK", response, JsonOptions);
    }

    private SimulatedDefinitionBase? ResolveTargetObject(string definitionId)
    {
        if (string.Equals(definitionId, _thruster.Id, StringComparison.Ordinal))
        {
            return _thruster;
        }

        if (string.Equals(definitionId, _weapon.Id, StringComparison.Ordinal))
        {
            return _weapon;
        }

        return null;
    }

    private bool IsAllowedProperty(SimulatedDefinitionBase target, string propertyName)
    {
        if (ReferenceEquals(target, _thruster))
        {
            return propertyName is nameof(SimulatedThrusterDefinition.MaxThrustKilonewtons)
                or nameof(SimulatedThrusterDefinition.FuelConsumptionMultiplier)
                or nameof(SimulatedDefinitionBase.MassKg);
        }

        if (ReferenceEquals(target, _weapon))
        {
            return propertyName is nameof(SimulatedWeaponDefinition.MaxAngleDeviation)
                or nameof(SimulatedWeaponDefinition.RateOfFireRpm)
                or nameof(SimulatedDefinitionBase.MassKg);
        }

        return false;
    }

    private List<DefinitionItemDto> BuildDefinitionItems() =>
    [
        CreateItem(
            _thruster,
            nameof(SimulatedThrusterDefinition.MaxThrustKilonewtons),
            "Forward thrust in kN (private setter on derived class)",
            _thruster.MaxThrustKilonewtons),
        CreateItem(
            _thruster,
            nameof(SimulatedThrusterDefinition.FuelConsumptionMultiplier),
            "Hydrogen burn rate multiplier (public setter)",
            _thruster.FuelConsumptionMultiplier),
        CreateItem(
            _thruster,
            nameof(SimulatedDefinitionBase.MassKg),
            "Block dry mass in kg (private setter on abstract base class!)",
            _thruster.MassKg),
        CreateItem(
            _weapon,
            nameof(SimulatedWeaponDefinition.MaxAngleDeviation),
            "Projectile spread angle in radians (lower = tighter grouping)",
            _weapon.MaxAngleDeviation),
        CreateItem(
            _weapon,
            nameof(SimulatedWeaponDefinition.RateOfFireRpm),
            "Cyclic rate of fire in rounds per minute",
            _weapon.RateOfFireRpm)
    ];

    private DefinitionItemDto CreateItem(
        SimulatedDefinitionBase target,
        string propertyName,
        string description,
        float currentValue)
    {
        var hasSnapshot = _snapshots.TryGetOriginalValue<float>(target, propertyName, out var originalFloat);
        var vanilla = hasSnapshot ? originalFloat : currentValue;

        return new DefinitionItemDto(
            DefinitionId: target.Id,
            DisplayName: target.DisplayName,
            PropertyName: propertyName,
            Description: description,
            CurrentValue: Math.Round(currentValue, 5),
            VanillaValue: Math.Round(vanilla, 5),
            IsModified: hasSnapshot);
    }
}
