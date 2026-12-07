namespace Demo.Shared.Client;

using System;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Demo.Shared.Models;

/// <summary>
/// Default <see cref="HttpClient"/> implementation of <see cref="IBridgeCompanionClient"/>.
/// </summary>
/// <remarks>
/// Security best practices demonstrated here (matching <c>SE2-ProtoBridge-Core/docs/SECURITY.md</c>):
/// <list type="number">
///   <item>Always connect explicitly to <c>http://127.0.0.1:&lt;port&gt;</c> (IPv4 loopback), never a remote hostname.</item>
///   <item>Attach <c>Authorization: Bearer &lt;token&gt;</c> read from the Windows-ACL-protected <c>bridge.token</c> file or launch handoff.</item>
///   <item>Always send <c>Content-Type: application/json; charset=utf-8</c> on <c>POST</c> bodies (the server rejects other media types with <c>415</c>).</item>
/// </list>
/// </remarks>
public sealed class BridgeCompanionClient : IBridgeCompanionClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly HttpClient _httpClient;
    private int _port = DemoBridgeSettings.DefaultPort;

    public BridgeCompanionClient()
    {
        // SocketsHttpHandler with short pooled lifetime works cleanly across host restarts in the demo.
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromSeconds(15),
            UseCookies = false,
            UseProxy = false
        };

        _httpClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    /// <inheritdoc />
    public event EventHandler<HttpExchangeLogEntry>? ExchangeLogged;

    /// <inheritdoc />
    public int Port
    {
        get => _port;
        set
        {
            if (value is < 1 or > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Port must be between 1 and 65535.");
            }

            _port = value;
        }
    }

    /// <inheritdoc />
    public string? BearerToken { get; set; }

    /// <inheritdoc />
    public string? TryRefreshTokenFromDisk()
    {
        var discovered = DemoBridgeSettings.TryDiscoverSessionToken();
        if (!string.IsNullOrWhiteSpace(discovered))
        {
            BearerToken = discovered;
        }

        return discovered;
    }

    /// <inheritdoc />
    public Task<HealthResponseDto?> GetHealthAsync(CancellationToken ct = default) =>
        SendTypedAsync<HealthResponseDto>(HttpMethod.Get, "/health", requestBody: null, ct);

    /// <inheritdoc />
    public Task<SessionResponseDto?> GetSessionAsync(CancellationToken ct = default) =>
        SendTypedAsync<SessionResponseDto>(HttpMethod.Get, "/api/v1/session", requestBody: null, ct);

    /// <inheritdoc />
    public Task<DefinitionsListResponseDto?> GetDefinitionsAsync(CancellationToken ct = default) =>
        SendTypedAsync<DefinitionsListResponseDto>(HttpMethod.Get, "/api/v1/definitions", requestBody: null, ct);

    /// <inheritdoc />
    public Task<MutateDefinitionResponseDto?> MutateDefinitionAsync(
        MutateDefinitionRequestDto request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendTypedAsync<MutateDefinitionResponseDto>(
            HttpMethod.Post,
            "/api/v1/definitions/mutate",
            requestBody: request,
            ct);
    }

    /// <inheritdoc />
    public Task<RestoreDefinitionsResponseDto?> RestoreDefinitionsAsync(CancellationToken ct = default) =>
        SendTypedAsync<RestoreDefinitionsResponseDto>(
            HttpMethod.Post,
            "/api/v1/definitions/restore",
            requestBody: new { },
            ct);

    /// <inheritdoc />
    public Task<HttpExchangeLogEntry> SendUnauthenticatedProbeAsync(CancellationToken ct = default) =>
        SendRawAsync(
            HttpMethod.Get,
            "/health",
            jsonBody: null,
            includeBearerToken: false,
            extraOriginHeader: null,
            ct);

    /// <inheritdoc />
    public Task<HttpExchangeLogEntry> SendBrowserOriginProbeAsync(CancellationToken ct = default) =>
        SendRawAsync(
            HttpMethod.Get,
            "/health",
            jsonBody: null,
            includeBearerToken: true,
            extraOriginHeader: "https://malicious-site.example",
            ct);

    /// <inheritdoc />
    public void Dispose() => _httpClient.Dispose();

    private async Task<TResponse?> SendTypedAsync<TResponse>(
        HttpMethod method,
        string relativePath,
        object? requestBody,
        CancellationToken ct)
    {
        var jsonBody = requestBody is null
            ? null
            : JsonSerializer.Serialize(requestBody, JsonOptions);

        var entry = await SendRawAsync(
            method,
            relativePath,
            jsonBody,
            includeBearerToken: true,
            extraOriginHeader: null,
            ct).ConfigureAwait(false);

        if (entry.StatusCode is < 200 or >= 300 || string.IsNullOrWhiteSpace(entry.PrettyResponseBody))
        {
            return default;
        }

        return JsonSerializer.Deserialize<TResponse>(entry.PrettyResponseBody, JsonOptions);
    }

    private async Task<HttpExchangeLogEntry> SendRawAsync(
        HttpMethod method,
        string relativePath,
        string? jsonBody,
        bool includeBearerToken,
        string? extraOriginHeader,
        CancellationToken ct)
    {
        // Auto-discover bridge.token on the first normal authenticated request if BearerToken wasn't set yet.
        if (includeBearerToken && string.IsNullOrWhiteSpace(BearerToken))
        {
            _ = TryRefreshTokenFromDisk();
        }

        var url = $"http://127.0.0.1:{Port}{relativePath}";
        using var request = new HttpRequestMessage(method, url);

        var headerSummary = new StringBuilder();
        headerSummary.Append(CultureInfo.InvariantCulture, $"Host: 127.0.0.1:{Port}");

        if (includeBearerToken && !string.IsNullOrWhiteSpace(BearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BearerToken.Trim());
            var preview = BearerToken.Length > 10 ? $"{BearerToken[..10]}..." : "***";
            headerSummary.Append(CultureInfo.InvariantCulture, $" | Authorization: Bearer {preview}");
        }
        else
        {
            headerSummary.Append(" | Authorization: (none)");
        }

        if (!string.IsNullOrWhiteSpace(extraOriginHeader))
        {
            request.Headers.TryAddWithoutValidation("Origin", extraOriginHeader);
            headerSummary.Append(CultureInfo.InvariantCulture, $" | Origin: {extraOriginHeader}");
        }

        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            headerSummary.Append(CultureInfo.InvariantCulture, $" | Body: {jsonBody}");
        }

        var stopwatch = Stopwatch.StartNew();
        HttpExchangeLogEntry logEntry;

        try
        {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            var rawBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            stopwatch.Stop();

            logEntry = new HttpExchangeLogEntry(
                TimestampLocal: DateTimeOffset.Now,
                Method: method.Method,
                Url: url,
                RequestSummary: headerSummary.ToString(),
                StatusCode: (int)response.StatusCode,
                ReasonPhrase: response.ReasonPhrase ?? response.StatusCode.ToString(),
                ElapsedMilliseconds: stopwatch.Elapsed.TotalMilliseconds,
                PrettyResponseBody: PrettifyJson(rawBody));
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            logEntry = new HttpExchangeLogEntry(
                TimestampLocal: DateTimeOffset.Now,
                Method: method.Method,
                Url: url,
                RequestSummary: headerSummary.ToString(),
                StatusCode: 0,
                ReasonPhrase: "Connection Error",
                ElapsedMilliseconds: stopwatch.Elapsed.TotalMilliseconds,
                PrettyResponseBody: $"{{\n  \"connectionError\": \"{EscapeJsonString(ex.Message)}\"\n}}");
        }

        ExchangeLogged?.Invoke(this, logEntry);
        return logEntry;
    }

    private static string PrettifyJson(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return string.Empty;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            return JsonSerializer.Serialize(doc.RootElement, IndentedJsonOptions);
        }
        catch (JsonException)
        {
            return rawBody;
        }
    }

    private static string EscapeJsonString(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
}
