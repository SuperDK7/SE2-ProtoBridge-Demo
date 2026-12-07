namespace Demo.ConsoleApp;

using System;
using System.Threading.Tasks;
using Demo.Shared.Client;
using Demo.Shared.Simulation;

/// <summary>
/// Entry point and Dependency Injection composition root for the Console Companion Demo.
/// </summary>
internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Manual Dependency Injection (zero external NuGet packages):
        // Construct our simulated SE2 host and HTTP companion client, then inject them into ConsoleDemoRunner.
        using ISimulatedSe2Host simulatedHost = new SimulatedSe2Host();
        using IBridgeCompanionClient client = new BridgeCompanionClient();

        var runner = new ConsoleDemoRunner(simulatedHost, client);

        // Passing "--walkthrough" runs the complete 7-step tutorial automatically and exits (great for quick tests).
        if (args.Length > 0 && string.Equals(args[0], "--walkthrough", StringComparison.OrdinalIgnoreCase))
        {
            await runner.RunGuidedWalkthroughAsync().ConfigureAwait(false);
            return 0;
        }

        await runner.RunInteractiveMenuAsync().ConfigureAwait(false);
        return 0;
    }
}
