namespace Demo.Shared.Client;

using System;
using System.Threading;
using System.Threading.Tasks;
using Demo.Shared.Models;

/// <summary>
/// HTTP/1.1 loopback companion client that talks to either the built-in <see cref="Simulation.ISimulatedSe2Host"/>
/// or a live Space Engineers 2 session running <c>Demo.Se2Plugin</c> on <c>127.0.0.1</c>.
/// </summary>
public interface IBridgeCompanionClient : IDisposable
{
    /// <summary>Raised after every HTTP request/response exchange so UIs can render a live wire inspector.</summary>
    event EventHandler<HttpExchangeLogEntry>? ExchangeLogged;

    /// <summary>Target loopback TCP port on <c>127.0.0.1</c> (defaults to <see cref="DemoBridgeSettings.DefaultPort"/>).</summary>
    int Port { get; set; }

    /// <summary>Bearer token attached as <c>Authorization: Bearer &lt;token&gt;</c> on normal requests.</summary>
    string? BearerToken { get; set; }

    /// <summary>Most recent HTTP exchange recorded by this client, if any.</summary>
    HttpExchangeLogEntry? LastExchange { get; }

    /// <summary>
    /// Reads <c>%LocalAppData%\SE2 ProtoBridge Demo\bridge.token</c> if present and updates <see cref="BearerToken"/>.
    /// </summary>
    string? TryRefreshTokenFromDisk();

    /// <summary>Calls <c>GET /health</c>.</summary>
    Task<HealthResponseDto?> GetHealthAsync(CancellationToken ct = default);

    /// <summary>Calls <c>GET /api/v1/session</c> (executed on the game thread).</summary>
    Task<SessionResponseDto?> GetSessionAsync(CancellationToken ct = default);

    /// <summary>Calls <c>GET /api/v1/definitions</c> (executed on the game thread).</summary>
    Task<DefinitionsListResponseDto?> GetDefinitionsAsync(CancellationToken ct = default);

    /// <summary>Calls <c>POST /api/v1/definitions/mutate</c> to snapshot and update a definition property.</summary>
    Task<MutateDefinitionResponseDto?> MutateDefinitionAsync(MutateDefinitionRequestDto request, CancellationToken ct = default);

    /// <summary>Calls <c>POST /api/v1/definitions/restore</c> to roll back all snapshotted definitions to vanilla.</summary>
    Task<RestoreDefinitionsResponseDto?> RestoreDefinitionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Intentionally sends <c>GET /health</c> <b>without</b> an <c>Authorization</c> header
    /// to demonstrate <c>SE2-ProtoBridge-Core</c>'s fail-closed <c>401 Unauthorized</c> enforcement.
    /// </summary>
    Task<HttpExchangeLogEntry> SendUnauthenticatedProbeAsync(CancellationToken ct = default);

    /// <summary>
    /// Intentionally sends <c>GET /health</c> with a browser <c>Origin: https://malicious-site.example</c> header
    /// to demonstrate <c>SE2-ProtoBridge-Core</c>'s <c>403 Forbidden</c> cross-site browser protection.
    /// </summary>
    Task<HttpExchangeLogEntry> SendBrowserOriginProbeAsync(CancellationToken ct = default);
}
