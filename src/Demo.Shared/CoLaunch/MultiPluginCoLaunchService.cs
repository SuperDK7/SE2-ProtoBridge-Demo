namespace Demo.Shared.CoLaunch;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Win32;
using Demo.Shared.Models;
using SE2ProtoBridgeCore;

/// <summary>
/// Default <see cref="IMultiPluginCoLaunchService"/> backed by <c>SE2-ProtoBridge-Core</c>'s
/// <see cref="IBridgePluginRegistry"/> and <see cref="BridgeTokenStore"/>.
/// </summary>
public sealed class MultiPluginCoLaunchService : IMultiPluginCoLaunchService
{
    private const string LivePluginNamespace = "Demo.Se2Plugin";
    private const string LivePluginTypeName = "LiveSe2DemoPlugin";
    private const string PlaceholderTypeName = "Se2NotInstalledPlaceholder";

    private readonly IBridgePluginRegistry _registry;

    public MultiPluginCoLaunchService()
        : this(DefaultBridgePluginRegistry.Instance)
    {
    }

    internal MultiPluginCoLaunchService(IBridgePluginRegistry registry)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    /// <inheritdoc />
    public string RegistryFilePath => BridgePluginRegistry.ResolveRegistryFilePath();

    /// <inheritdoc />
    public PluginDiscoveryResult DiscoverDemoPluginDll(string? preferredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            return InspectCandidatePath(preferredPath.Trim(), isExplicitPath: true);
        }

        string? placeholderPath = null;
        var candidates = EnumerateCandidatePluginPaths();

        string? bestValidPath = null;
        var bestWriteUtc = DateTime.MinValue;

        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            var inspection = InspectCandidatePath(candidate, isExplicitPath: false);
            if (inspection.DllPath is not null)
            {
                var writeUtc = File.GetLastWriteTimeUtc(inspection.DllPath);
                if (bestValidPath is null || writeUtc > bestWriteUtc)
                {
                    bestValidPath = inspection.DllPath;
                    bestWriteUtc = writeUtc;
                }
            }
            else if (inspection.FoundPlaceholderOnly && placeholderPath is null)
            {
                placeholderPath = inspection.PlaceholderDllPath;
            }
        }

        if (bestValidPath is not null)
        {
            return new PluginDiscoveryResult(
                DllPath: bestValidPath,
                FoundPlaceholderOnly: false,
                PlaceholderDllPath: null,
                Message: $"Found live plugin DLL at '{bestValidPath}'.");
        }

        if (placeholderPath is not null)
        {
            return new PluginDiscoveryResult(
                DllPath: null,
                FoundPlaceholderOnly: true,
                PlaceholderDllPath: placeholderPath,
                Message: $"Found '{placeholderPath}', but it was compiled in placeholder mode (SE2_NOT_INSTALLED). Rebuild Demo.Se2Plugin with Space Engineers 2 installed (or -p:SE2InstallDir=...).");
        }

        return new PluginDiscoveryResult(
            DllPath: null,
            FoundPlaceholderOnly: false,
            PlaceholderDllPath: null,
            Message: "Demo.Se2Plugin.dll was not found next to the app or in local src\\Demo.Se2Plugin\\bin\\{Release|Debug}\\net9.0 outputs. Build Demo.Se2Plugin or provide its path.");
    }

    /// <inheritdoc />
    public string? DiscoverSe2Executable(string? preferredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            return TryValidateLocalExePath(preferredPath.Trim(), out var validatedExe)
                ? validatedExe
                : null;
        }

        foreach (var candidate in EnumerateCandidateSe2ExePaths())
        {
            if (TryValidateLocalExePath(candidate, out var validatedCandidate))
            {
                return validatedCandidate;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public bool IsSpaceEngineers2ProcessRunning()
    {
        var processes = Process.GetProcessesByName("SpaceEngineers2");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<RegisteredPluginDto> GetRegisteredPlugins()
    {
        var entries = _registry.GetRegisteredPlugins();
        if (entries.Count == 0)
        {
            return [];
        }

        var result = new List<RegisteredPluginDto>(entries.Count);
        foreach (var entry in entries)
        {
            result.Add(ToDto(entry));
        }

        return result;
    }

    /// <inheritdoc />
    public RegisteredPluginDto RegisterDemoPlugin(string dllPath, bool enabled = true)
    {
        var normalized = BridgePluginRegistry.ValidateAndNormalizeDllPath(dllPath, nameof(dllPath));
        if (!File.Exists(normalized))
        {
            throw new FileNotFoundException($"Plugin DLL was not found at '{normalized}'.", normalized);
        }

        var inspection = InspectCandidatePath(normalized, isExplicitPath: true);
        if (inspection.DllPath is null)
        {
            throw new InvalidOperationException(inspection.Message);
        }

        var registered = _registry.RegisterOrUpdatePlugin(
            pluginId: DemoBridgeSettings.PluginId,
            appName: DemoBridgeSettings.AppName,
            dllPath: normalized,
            defaultPort: DemoBridgeSettings.DefaultPort,
            enabled: enabled);

        return ToDto(registered);
    }

    /// <inheritdoc />
    public bool SetPluginEnabled(string pluginId, bool enabled) =>
        _registry.SetPluginEnabled(pluginId, enabled);

    /// <inheritdoc />
    public bool UnregisterPlugin(string pluginId) =>
        _registry.UnregisterPlugin(pluginId);

    /// <inheritdoc />
    public CoLaunchPlanDto BuildLaunchPlan(string primaryPluginDllPath)
    {
        var normalizedPrimary = BridgePluginRegistry.ValidateAndNormalizeDllPath(
            primaryPluginDllPath,
            nameof(primaryPluginDllPath));

        var resolved = _registry.ResolveLaunchPluginDllPaths(
            primaryPluginDllPath: normalizedPrimary,
            primaryPort: DemoBridgeSettings.DefaultPort);

        var argument = BridgePluginRegistry.FormatSe2PluginsArgument(resolved);
        return new CoLaunchPlanDto(
            PrimaryPluginDllPath: normalizedPrimary,
            ResolvedPluginDllPaths: resolved,
            PluginsArgument: argument);
    }

    /// <inheritdoc />
    public CoLaunchResultDto LaunchSpaceEngineers2(string primaryPluginDllPath, string se2ExePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(se2ExePath);

        string normalizedDll;
        try
        {
            normalizedDll = BridgePluginRegistry.ValidateAndNormalizeDllPath(
                primaryPluginDllPath,
                nameof(primaryPluginDllPath));
        }
        catch (ArgumentException ex)
        {
            return new CoLaunchResultDto(false, null, null, null, [], ex.Message);
        }

        if (!TryValidateLocalExePath(se2ExePath.Trim(), out var fullExePath))
        {
            return new CoLaunchResultDto(
                false,
                null,
                null,
                null,
                [],
                $"SpaceEngineers2.exe path must be an existing rooted local '.exe' path (got '{se2ExePath}').");
        }

        var inspection = InspectCandidatePath(normalizedDll, isExplicitPath: true);
        if (inspection.DllPath is null)
        {
            return new CoLaunchResultDto(false, null, fullExePath, null, [], inspection.Message);
        }

        // Ensure Demo.Se2Plugin is registered and enabled when explicitly co-launching SE2.
        _ = _registry.RegisterOrUpdatePlugin(
            pluginId: DemoBridgeSettings.PluginId,
            appName: DemoBridgeSettings.AppName,
            dllPath: normalizedDll,
            defaultPort: DemoBridgeSettings.DefaultPort,
            enabled: true);

        var options = DemoBridgeSettings.CreateCoreOptions(DemoBridgeSettings.DefaultPort);
        var token = BridgeTokenStore.GenerateRandomToken();
        BridgeTokenStore.WriteLaunchHandoff(options, DemoBridgeSettings.DefaultPort, token);

        IReadOnlyList<string> pluginDlls;
        string pluginsArgument;
        try
        {
            pluginDlls = _registry.ResolveLaunchPluginDllPaths(
                primaryPluginDllPath: normalizedDll,
                primaryPort: DemoBridgeSettings.DefaultPort);
            pluginsArgument = BridgePluginRegistry.FormatSe2PluginsArgument(pluginDlls);
        }
        catch (Exception ex)
        {
            BridgeTokenStore.DeleteLaunchHandoff(options);
            return new CoLaunchResultDto(false, null, fullExePath, null, [], ex.Message);
        }

        var psi = new ProcessStartInfo
        {
            FileName = fullExePath,
            Arguments = pluginsArgument,
            WorkingDirectory = Path.GetDirectoryName(fullExePath) ?? string.Empty,
            UseShellExecute = false
        };
        psi.Environment[options.PortEnvironmentVariable] =
            DemoBridgeSettings.DefaultPort.ToString(CultureInfo.InvariantCulture);
        psi.Environment[options.TokenEnvironmentVariable] = token;

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                BridgeTokenStore.DeleteLaunchHandoff(options);
                return new CoLaunchResultDto(
                    false,
                    null,
                    fullExePath,
                    pluginsArgument,
                    pluginDlls,
                    "Process.Start returned null without starting SpaceEngineers2.exe.");
            }
        }
        catch (Exception ex)
        {
            BridgeTokenStore.DeleteLaunchHandoff(options);
            return new CoLaunchResultDto(false, null, fullExePath, pluginsArgument, pluginDlls, ex.Message);
        }

        return new CoLaunchResultDto(
            Started: true,
            BearerToken: token,
            Se2ExecutablePath: fullExePath,
            Arguments: pluginsArgument,
            IncludedPluginDllPaths: pluginDlls,
            ErrorMessage: null);
    }

    /// <inheritdoc />
    public string GetAlreadyRunningRestartNotice() =>
        $"Space Engineers 2 is already running without {DemoBridgeSettings.AppName}'s bridge plugin loaded. " +
        $"Restart Space Engineers 2 once (from {DemoBridgeSettings.AppName} or any companion app) to co-load all registered bridge plugins.";

    private static bool TryValidateLocalExePath(string rawPath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath) ||
            rawPath.StartsWith(@"\\", StringComparison.Ordinal) ||
            rawPath.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            if (!Path.IsPathFullyQualified(rawPath))
            {
                return false;
            }

            var candidate = Path.GetFullPath(rawPath);
            if (!candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static RegisteredPluginDto ToDto(BridgeRegisteredPlugin plugin) =>
        new(
            PluginId: plugin.PluginId,
            AppName: plugin.AppName,
            DllPath: plugin.DllPath,
            DefaultPort: plugin.DefaultPort,
            Enabled: plugin.Enabled,
            UpdatedUtc: plugin.UpdatedUtc,
            DllExists: plugin.DllExists);

    private static PluginDiscoveryResult InspectCandidatePath(string rawPath, bool isExplicitPath)
    {
        string normalized;
        try
        {
            normalized = BridgePluginRegistry.ValidateAndNormalizeDllPath(rawPath, nameof(rawPath));
        }
        catch (ArgumentException ex)
        {
            return new PluginDiscoveryResult(null, false, null, ex.Message);
        }

        if (!File.Exists(normalized))
        {
            return new PluginDiscoveryResult(null, false, null, $"Plugin DLL does not exist at '{normalized}'.");
        }

        var fileName = Path.GetFileName(normalized);
        var isDemoDllName = string.Equals(fileName, DemoBridgeSettings.PluginDllFileName, StringComparison.OrdinalIgnoreCase);

        try
        {
            using var stream = new FileStream(normalized, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var peReader = new PEReader(stream);
            if (!peReader.HasMetadata)
            {
                return new PluginDiscoveryResult(null, false, null, $"'{normalized}' is not a managed .NET assembly.");
            }

            var metadata = peReader.GetMetadataReader();
            var hasLivePlugin = false;
            var hasPlaceholder = false;

            foreach (var handle in metadata.TypeDefinitions)
            {
                var typeDef = metadata.GetTypeDefinition(handle);
                var ns = metadata.GetString(typeDef.Namespace);
                var name = metadata.GetString(typeDef.Name);

                if (string.Equals(ns, LivePluginNamespace, StringComparison.Ordinal) &&
                    string.Equals(name, LivePluginTypeName, StringComparison.Ordinal))
                {
                    hasLivePlugin = true;
                    break;
                }

                if (string.Equals(ns, LivePluginNamespace, StringComparison.Ordinal) &&
                    string.Equals(name, PlaceholderTypeName, StringComparison.Ordinal))
                {
                    hasPlaceholder = true;
                }
            }

            if (hasLivePlugin)
            {
                return new PluginDiscoveryResult(normalized, false, null, $"Found live plugin DLL at '{normalized}'.");
            }

            if (hasPlaceholder)
            {
                return new PluginDiscoveryResult(
                    null,
                    FoundPlaceholderOnly: true,
                    PlaceholderDllPath: normalized,
                    Message: $"'{normalized}' is a placeholder build (SE2_NOT_INSTALLED). Rebuild Demo.Se2Plugin against Space Engineers 2 before registering.");
            }

            if (isExplicitPath && !isDemoDllName)
            {
                return new PluginDiscoveryResult(normalized, false, null, $"Validated managed plugin DLL at '{normalized}'.");
            }

            return new PluginDiscoveryResult(
                null,
                false,
                null,
                $"'{normalized}' does not contain {LivePluginNamespace}.{LivePluginTypeName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return new PluginDiscoveryResult(null, false, null, $"Unable to inspect '{normalized}': {ex.Message}");
        }
    }

    private static IEnumerable<string> EnumerateCandidatePluginPaths()
    {
        var baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            yield return Path.Combine(baseDir, DemoBridgeSettings.PluginDllFileName);

            var current = new DirectoryInfo(baseDir);
            for (var depth = 0; depth < 7 && current is not null; depth++, current = current.Parent)
            {
                yield return Path.Combine(
                    current.FullName,
                    "src",
                    "Demo.Se2Plugin",
                    "bin",
                    "Release",
                    "net9.0",
                    DemoBridgeSettings.PluginDllFileName);

                yield return Path.Combine(
                    current.FullName,
                    "src",
                    "Demo.Se2Plugin",
                    "bin",
                    "Debug",
                    "net9.0",
                    DemoBridgeSettings.PluginDllFileName);
            }
        }
    }

    private static IEnumerable<string> EnumerateCandidateSe2ExePaths()
    {
        var envInstallDir = Environment.GetEnvironmentVariable("SE2InstallDir")
                            ?? Environment.GetEnvironmentVariable("SE2_INSTALL_DIR");
        if (!string.IsNullOrWhiteSpace(envInstallDir))
        {
            yield return Path.Combine(envInstallDir.Trim(), "Game2", "SpaceEngineers2.exe");
        }

        if (OperatingSystem.IsWindows())
        {
            string? steamPath = null;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                steamPath = key?.GetValue("SteamPath") as string;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Ignore restricted registry environments.
            }

            if (!string.IsNullOrWhiteSpace(steamPath))
            {
                yield return Path.Combine(
                    steamPath.Trim(),
                    "steamapps",
                    "common",
                    "SpaceEngineers2",
                    "Game2",
                    "SpaceEngineers2.exe");
            }
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            yield return Path.Combine(
                programFilesX86,
                "Steam",
                "steamapps",
                "common",
                "SpaceEngineers2",
                "Game2",
                "SpaceEngineers2.exe");
        }
    }
}
