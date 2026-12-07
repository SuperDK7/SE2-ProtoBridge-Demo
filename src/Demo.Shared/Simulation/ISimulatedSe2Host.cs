namespace Demo.Shared.Simulation;

using System;

/// <summary>
/// Controls the built-in Simulated Space Engineers 2 Bridge Host so the Console and WPF demo apps
/// can start, stop, and trigger simulated world-unload events through clean Dependency Injection.
/// </summary>
public interface ISimulatedSe2Host : IDisposable
{
    /// <summary>True while the loopback bridge server and simulated 60 Hz game thread are running.</summary>
    bool IsRunning { get; }

    /// <summary>Actual TCP port bound on <c>127.0.0.1</c> (0 when stopped).</summary>
    int BoundPort { get; }

    /// <summary>Describes which of the 4 authentication tiers resolved the active session (e.g., <c>SessionTokenFile</c> or <c>HandoffFile</c>).</summary>
    string AuthSourceName { get; }

    /// <summary>Starts the simulated 60 Hz SE2 runtime and <c>127.0.0.1</c> loopback bridge server.</summary>
    /// <param name="port">Loopback port to bind on <c>127.0.0.1</c> (defaults to <see cref="DemoBridgeSettings.DefaultPort"/>).</param>
    /// <returns><see langword="true"/> if the server started and bound successfully.</returns>
    bool Start(int port = DemoBridgeSettings.DefaultPort);

    /// <summary>Restores any mutated snapshots, cleans up the owned <c>bridge.token</c> file, and stops the server.</summary>
    void Stop();

    /// <summary>
    /// Fires a simulated <c>BeforeDefinitionSetPopped</c> lifecycle event on the game thread,
    /// demonstrating how a real SE2 plugin automatically restores all vanilla definitions when unloading a world.
    /// </summary>
    void SimulateWorldUnload();
}
