namespace Demo.Shared.Models;

using System;
using System.Collections.Generic;

/// <summary>
/// JSON payload returned by <c>GET /health</c>.
/// Safe to read directly on the HTTP thread because it only inspects thread-safe host properties.
/// </summary>
public sealed record HealthResponseDto(
    string Status,
    string Plugin,
    string Mode,
    string KitVersion,
    bool GameReady,
    int Port,
    string AuthSource,
    string? LogPath,
    string? AppDataPath);

/// <summary>
/// JSON payload returned by <c>GET /api/v1/session</c>.
/// Executed strictly on the game thread via <c>RunOnGameThreadAsync</c>.
/// </summary>
public sealed record SessionResponseDto(
    bool Ok,
    string Mode,
    bool HasClientSession,
    bool HasServerSession,
    long GameTick,
    int GameThreadId,
    string GameThreadName,
    int ActiveSnapshotCount);

/// <summary>
/// Describes a single tuneable game definition property exposed by <c>GET /api/v1/definitions</c>.
/// </summary>
public sealed record DefinitionItemDto(
    string DefinitionId,
    string DisplayName,
    string PropertyName,
    string Description,
    double CurrentValue,
    double VanillaValue,
    bool IsModified);

/// <summary>
/// JSON payload returned by <c>GET /api/v1/definitions</c>.
/// </summary>
public sealed record DefinitionsListResponseDto(
    bool Ok,
    string Mode,
    int ActiveSnapshotCount,
    IReadOnlyList<DefinitionItemDto> Definitions);

/// <summary>
/// JSON request body sent to <c>POST /api/v1/definitions/mutate</c>.
/// </summary>
public sealed record MutateDefinitionRequestDto(
    string DefinitionId,
    string PropertyName,
    double NewValue);

/// <summary>
/// JSON response returned by <c>POST /api/v1/definitions/mutate</c>.
/// </summary>
public sealed record MutateDefinitionResponseDto(
    bool Ok,
    string? Error,
    int ActiveSnapshotCount,
    DefinitionItemDto? UpdatedDefinition);

/// <summary>
/// JSON response returned by <c>POST /api/v1/definitions/restore</c>.
/// Reports how many fields <c>VanillaDefinitionSnapshotStore.RestoreAll()</c> rolled back to vanilla baselines.
/// </summary>
public sealed record RestoreDefinitionsResponseDto(
    bool Ok,
    int RestoredFieldCount,
    int RemainingSnapshotCount,
    IReadOnlyList<string> FailedRestores);

/// <summary>
/// Captures a complete HTTP/1.1 request/response exchange so the Console and WPF UIs
/// can show beginners exactly what traveled across <c>127.0.0.1</c>.
/// </summary>
public sealed record HttpExchangeLogEntry(
    DateTimeOffset TimestampLocal,
    string Method,
    string Url,
    string RequestSummary,
    int StatusCode,
    string ReasonPhrase,
    double ElapsedMilliseconds,
    string PrettyResponseBody)
{
    /// <summary>
    /// Short one-line summary suitable for list views (e.g., <c>[10:42:01] GET /health -> 200 OK (1.4 ms)</c>).
    /// </summary>
    public string SummaryLine =>
        $"[{TimestampLocal:HH:mm:ss}] {Method} {ExtractPath(Url)} -> {StatusCode} {ReasonPhrase} ({ElapsedMilliseconds:F1} ms)";

    private static string ExtractPath(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.PathAndQuery;
        }

        return url;
    }
}

/// <summary>
/// Public snapshot of an entry in <c>%LocalAppData%\SE2-ProtoBridge\plugins.json</c>
/// returned by <see cref="CoLaunch.IMultiPluginCoLaunchService"/>.
/// </summary>
public sealed record RegisteredPluginDto(
    string PluginId,
    string AppName,
    string DllPath,
    int? DefaultPort,
    bool Enabled,
    DateTimeOffset UpdatedUtc,
    bool DllExists);

/// <summary>
/// Result of probing local build outputs for a valid, non-placeholder <c>Demo.Se2Plugin.dll</c>.
/// </summary>
public sealed record PluginDiscoveryResult(
    string? DllPath,
    bool FoundPlaceholderOnly,
    string? PlaceholderDllPath,
    string Message);

/// <summary>
/// Preview of the resolved multi-plugin <c>-plugins:</c> launch argument for Space Engineers 2.
/// </summary>
public sealed record CoLaunchPlanDto(
    string PrimaryPluginDllPath,
    IReadOnlyList<string> ResolvedPluginDllPaths,
    string PluginsArgument);

/// <summary>
/// Result of attempting to launch <c>SpaceEngineers2.exe</c> with all enabled registered plugins
/// and a one-shot <c>bridge-session.json</c> + environment-variable Bearer token.
/// </summary>
public sealed record CoLaunchResultDto(
    bool Started,
    string? BearerToken,
    string? Se2ExecutablePath,
    string? Arguments,
    IReadOnlyList<string> IncludedPluginDllPaths,
    string? ErrorMessage);
