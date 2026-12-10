namespace Demo.Shared.CoLaunch;

using System.Collections.Generic;
using Demo.Shared.Models;

/// <summary>
/// Manages shared multi-plugin registration (<c>%LocalAppData%\SE2-ProtoBridge\plugins.json</c>),
/// local <c>Demo.Se2Plugin.dll</c> discovery, and Space Engineers 2 co-launch with all enabled peer plugins.
/// </summary>
public interface IMultiPluginCoLaunchService
{
    /// <summary>Full path to the shared user-only DACL-protected <c>plugins.json</c> manifest.</summary>
    string RegistryFilePath { get; }

    /// <summary>
    /// Probes local build outputs (or an explicit <paramref name="preferredPath"/>) for a valid,
    /// non-placeholder <c>Demo.Se2Plugin.dll</c>.
    /// </summary>
    PluginDiscoveryResult DiscoverDemoPluginDll(string? preferredPath = null);

    /// <summary>
    /// Attempts to locate <c>SpaceEngineers2.exe</c> from an explicit path, environment variables,
    /// Steam registry configuration, or the default Steam install folder.
    /// </summary>
    string? DiscoverSe2Executable(string? preferredPath = null);

    /// <summary>Returns <see langword="true"/> if a <c>SpaceEngineers2</c> process is currently running.</summary>
    bool IsSpaceEngineers2ProcessRunning();

    /// <summary>Lists all valid registered plugins in <c>plugins.json</c> with live <c>DllExists</c> status.</summary>
    IReadOnlyList<RegisteredPluginDto> GetRegisteredPlugins();

    /// <summary>
    /// Registers or updates <c>Demo.Se2Plugin.dll</c> in the shared co-launch manifest.
    /// Rejects placeholder builds compiled without Space Engineers 2 installed.
    /// </summary>
    RegisteredPluginDto RegisterDemoPlugin(string dllPath, bool enabled = true);

    /// <summary>Enables or disables an existing registered plugin entry by <paramref name="pluginId"/>.</summary>
    bool SetPluginEnabled(string pluginId, bool enabled);

    /// <summary>Removes an existing registered plugin entry by <paramref name="pluginId"/>.</summary>
    bool UnregisterPlugin(string pluginId);

    /// <summary>
    /// Resolves the ordered list of enabled, existing plugin DLLs (with <paramref name="primaryPluginDllPath"/> first)
    /// and formats the <c>-plugins:&lt;dll1&gt;;&lt;dll2&gt;</c> Space Engineers 2 CLI argument.
    /// </summary>
    CoLaunchPlanDto BuildLaunchPlan(string primaryPluginDllPath);

    /// <summary>
    /// Registers <paramref name="primaryPluginDllPath"/>, writes a one-shot <c>bridge-session.json</c> handoff,
    /// sets <c>SE2_PROTOBRIDGE_DEMO_PORT</c>/<c>SE2_PROTOBRIDGE_DEMO_TOKEN</c> on the child process environment,
    /// and starts <c>SpaceEngineers2.exe</c> with all enabled, non-colliding co-launch plugins.
    /// </summary>
    CoLaunchResultDto LaunchSpaceEngineers2(string primaryPluginDllPath, string se2ExePath);

    /// <summary>
    /// Returns the user-facing one-time restart prompt required by <c>CONSUMING.md</c> §7.5
    /// when Space Engineers 2 is already running without <c>Demo.Se2Plugin</c> loaded.
    /// </summary>
    string GetAlreadyRunningRestartNotice();
}
