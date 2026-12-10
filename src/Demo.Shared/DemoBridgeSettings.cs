namespace Demo.Shared;

using System;
using SE2ProtoBridgeCore;

/// <summary>
/// Central configuration shared between the desktop companion apps (Console + WPF),
/// the built-in Simulated SE2 Host, and the Live Space Engineers 2 plugin (<c>Demo.Se2Plugin</c>).
/// </summary>
/// <remarks>
/// Keeping the <see cref="AppDataFolderName"/>, <see cref="EnvPrefix"/>, and <see cref="DefaultPort"/>
/// identical across both sides is how a desktop companion tool automatically locates the plugin's
/// DACL-protected <c>bridge.token</c> file inside <c>%LocalAppData%\SE2 ProtoBridge Demo\</c>.
/// </remarks>
public static class DemoBridgeSettings
{
    /// <summary>
    /// Subfolder created under <c>%LocalAppData%</c> to hold <c>bridge.token</c>,
    /// <c>bridge-session.json</c> (one-shot Steam relaunch handoff), and rolling diagnostic logs.
    /// </summary>
    public const string AppDataFolderName = "SE2 ProtoBridge Demo";

    /// <summary>
    /// Environment variable prefix recognized by <c>SE2-ProtoBridge-Core</c>:
    /// <list type="bullet">
    ///   <item><c>SE2_PROTOBRIDGE_DEMO_PORT</c></item>
    ///   <item><c>SE2_PROTOBRIDGE_DEMO_TOKEN</c></item>
    ///   <item><c>SE2_PROTOBRIDGE_DEMO_ALLOW_UNAUTHENTICATED</c></item>
    /// </list>
    /// </remarks>
    public const string EnvPrefix = "SE2_PROTOBRIDGE_DEMO";

    /// <summary>
    /// Default loopback TCP port on <c>127.0.0.1</c> used by both the Simulated Host and <c>Demo.Se2Plugin</c>.
    /// </summary>
    public const int DefaultPort = 58510;

    /// <summary>
    /// Stable plugin identifier used inside the shared <c>%LocalAppData%\SE2-ProtoBridge\plugins.json</c> co-launch registry.
    /// </summary>
    public const string PluginId = "Demo.Se2Plugin";

    /// <summary>
    /// Human-readable companion name stored in <c>%LocalAppData%\SE2-ProtoBridge\plugins.json</c>.
    /// </summary>
    public const string AppName = "SE2 ProtoBridge Demo";

    /// <summary>
    /// Expected compiled SE2 plugin DLL file name.
    /// </summary>
    public const string PluginDllFileName = "Demo.Se2Plugin.dll";

    /// <summary>
    /// Version string compiled in from the <c>SE2-ProtoBridge-Core</c> GitHub submodule.
    /// </summary>
    public static string CoreKitVersion => BridgeCoreInfo.Version;

    /// <summary>
    /// Resolves the shared multi-plugin co-launch manifest path (<c>%LocalAppData%\SE2-ProtoBridge\plugins.json</c>).
    /// </summary>
    public static string ResolvePluginRegistryFilePath() => BridgePluginRegistry.ResolveRegistryFilePath();

    /// <summary>
    /// Resolves the full <c>%LocalAppData%\SE2 ProtoBridge Demo</c> folder path on disk.
    /// </summary>
    public static string ResolveAppDataDirectory() => CreateCoreOptions().ResolveAppDataDirectory();

    /// <summary>
    /// Resolves the full path to the plugin-owned <c>bridge.token</c> file on disk.
    /// </summary>
    public static string ResolveSessionTokenFilePath() => CreateCoreOptions().ResolveSessionTokenFilePath();

    /// <summary>
    /// Resolves the full path to the one-shot <c>bridge-session.json</c> launch handoff file on disk.
    /// </summary>
    public static string ResolveLaunchHandoffFilePath() => CreateCoreOptions().ResolveLaunchHandoffFilePath();

    /// <summary>
    /// Attempts to read the active Bearer token from <c>%LocalAppData%\SE2 ProtoBridge Demo\bridge.token</c>.
    /// Returns <see langword="null"/> if neither the Simulated Host nor Space Engineers 2 is currently running
    /// (or if the host was started via an environment variable / handoff token instead of <c>bridge.token</c>).
    /// </summary>
    public static string? TryDiscoverSessionToken() =>
        BridgeTokenStore.TryReadSessionToken(CreateCoreOptions());

    /// <summary>
    /// Generates a cryptographically strong 256-bit hex Bearer token and writes a short-lived,
    /// Windows-ACL-protected <c>bridge-session.json</c> launch handoff file.
    /// </summary>
    /// <remarks>
    /// Real companion launchers call this right before starting <c>SpaceEngineers2.exe</c>. When Steam
    /// restarts the game via <c>SteamAPI_RestartAppIfNecessary</c>, environment variables can be lost,
    /// so the relaunched SE2 process claims and deletes <c>bridge-session.json</c> one time to stay authenticated!
    /// </remarks>
    /// <param name="port">The loopback port the host should bind to.</param>
    /// <returns>The generated Bearer token and the full file path written.</returns>
    public static (string BearerToken, string HandoffFilePath) WriteSteamRelaunchHandoff(int port = DefaultPort)
    {
        var token = BridgeTokenStore.GenerateRandomToken();
        var path = BridgeTokenStore.WriteLaunchHandoff(CreateCoreOptions(port), port, token);
        return (token, path);
    }

    /// <summary>
    /// Builds the internal <see cref="BridgeCoreOptions"/> record expected by <c>SE2-ProtoBridge-Core</c>.
    /// </summary>
    internal static BridgeCoreOptions CreateCoreOptions(int port = DefaultPort) => new()
    {
        AppDataFolderName = AppDataFolderName,
        EnvPrefix = EnvPrefix,
        DefaultPort = port,
        LogFileName = "demo-bridge.log"
    };
}
