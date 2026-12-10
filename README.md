# SE2-ProtoBridge-Demo

Beginner-friendly, heavily commented **WPF Desktop Companion** and **Console** demo applications showing how to consume [**SE2-ProtoBridge-Core**](https://github.com/SuperDK7/SE2-ProtoBridge-Core) from GitHub to build safe, authenticated `127.0.0.1` loopback companion tools for **Space Engineers 2**.

> **Windows desktop only.**
> - **Zero external NuGet packages** (100% pure .NET BCL + source-only `SE2-ProtoBridge-Core` GitHub submodule).
> - **Zero PowerShell / batch scripts** (all build and output-hygiene checks run natively inside MSBuild `.csproj` / `.targets` files so antivirus tools never flag downloaded scripts).
> - **Runs out of the box even without Space Engineers 2 installed** thanks to a built-in **60 Hz Simulated SE2 Host**, while also supporting **Live Space Engineers 2** via `Demo.Se2Plugin.dll`!

---

## Download & Play (No Compiling Required)

1. Download **`SE2-ProtoBridge-Demo-win-x64.zip`** from [**GitHub Releases**](https://github.com/SuperDK7/SE2-ProtoBridge-Demo/releases).
2. *(Optional)* Verify file integrity against `SHA256SUMS.txt` inside the archive.
3. Extract the `.zip` into any folder — it is self-contained (no `.NET` runtime install, `.pdb` symbols, or `.ps1`/`.bat` scripts):
   - Double-click **`Demo.WpfApp.exe`** to launch the WPF Desktop Companion immediately in **Simulated SE2 Mode** (no game required).
   - Or run **`Demo.ConsoleApp.exe`** (`Demo.ConsoleApp.exe --walkthrough` for the automated 7-step tour, or interactive menu Option `[10]` to register **`Demo.Se2Plugin.dll`** and co-launch Space Engineers 2).
   - Because **`Demo.Se2Plugin.dll`** sits right next to both `.exe` files, switching to **Live Space Engineers 2** mode auto-discovers and registers it in `%LocalAppData%\SE2-ProtoBridge\plugins.json`.

---

## What's Inside This Solution (`SE2ProtoBridgeDemo.sln`)

| Project | Target | Purpose |
|---|---|---|
| **`src/Demo.WpfApp`** | `net10.0-windows` | **Default Visual Studio Startup Project (`F5`)** — Clean, dependency-free **MVVM + DI** WPF desktop companion dashboard. Switch between Simulated SE2 Mode and Live SE2 Mode, inspect auth tiers, mutate & restore definitions, test `401`/`403` security guardrails, and inspect live HTTP/1.1 JSON traffic. |
| **`src/Demo.ConsoleApp`** | `net10.0` | Step-by-step **Guided Walkthrough (`--walkthrough`)** and **Interactive Console Menu** demonstrating every endpoint, security check, and multi-plugin co-launch (`plugins.json` / `SpaceEngineers2.exe`) in linear, easy-to-read C#. |
| **`src/Demo.Shared`** | `net10.0` | Compiles `SE2-ProtoBridge-Core` (`src/Core/*.cs`) in engine-agnostic mode (`SE2ProtoBridgeIncludeSe2Adapters=false`). Provides `SimulatedSe2Host` (dedicated 60 Hz `"Simulated-SE2-GameThread"`), sample definitions (including base-class `private set` properties), `BridgeCompanionClient` (`HttpClient` + `bridge.token` discovery + `401` rotation retry), and `MultiPluginCoLaunchService` (`BridgePluginRegistry` wrapper). |
| **`src/Demo.Se2Plugin`** | `net9.0` | Standalone Space Engineers 2 `IPlugin` exposing the exact same 5 JSON endpoints inside `SpaceEngineers2.exe` (`Se2PluginLifecycleHost`, `VRageCore.UpdateQueue`, `VanillaDefinitionSnapshotStore`). Automatically compiles in placeholder mode if SE2 is not installed on your PC so the solution always builds cleanly! |

---

## 1. Obtaining the Demo & `SE2-ProtoBridge-Core` from GitHub

Because `SE2-ProtoBridge-Core` is a **source-only, zero-DLL-collision kit** (never published to NuGet so multiple SE2 plugins never collide on a shared runtime DLL), this demo obtains it directly from GitHub as a submodule at `external/SE2-ProtoBridge-Core`.

### Recommended: Clone with `--recurse-submodules`

```cmd
git clone --recurse-submodules https://github.com/SuperDK7/SE2-ProtoBridge-Demo.git
cd SE2-ProtoBridge-Demo
```

### Already cloned without `--recurse-submodules`?

If `external/SE2-ProtoBridge-Core` is empty, fetch it at any time with:

```cmd
git submodule update --init --recursive
```

### Downloaded a GitHub `.zip` instead of using Git?

1. Download [**SE2-ProtoBridge-Core (`main.zip`)**](https://github.com/SuperDK7/SE2-ProtoBridge-Core/archive/refs/heads/main.zip) from GitHub.
2. Extract its contents (`build/`, `src/`, `docs/`, etc.) directly into:
   `SE2-ProtoBridge-Demo\external\SE2-ProtoBridge-Core\`

*(If you forget this step and press Build in Visual Studio, `Directory.Build.targets` displays build error `SE2DEMO001` in the Error List with these exact instructions!)*

---

## 2. Building & Running

### Prerequisites
- **Windows 10 / 11**
- **.NET 10 SDK (or newer)** — includes support for building both the `net10.0` desktop apps and the `net9.0` SE2 plugin
- *(Optional)* **Visual Studio 2022 (17.12+) or Visual Studio 2026** with the *.NET desktop development* workload
- *(Optional)* **Steam Space Engineers 2** (only needed when testing **Live Space Engineers 2** mode; **Simulated Mode** works anywhere!)

### Option A — Visual Studio (`F5`)
1. Double-click **`SE2ProtoBridgeDemo.sln`**.
2. **`Demo.WpfApp`** is pre-configured as the first executable project—press **`F5`** to launch the WPF Desktop Companion App!
3. To try the Console App in Visual Studio: right-click **`Demo.ConsoleApp`** in Solution Explorer → **Set as Startup Project** → press **`F5`** (you can switch between the *Interactive Menu* and *Guided Walkthrough* profiles in the debug dropdown).

### Option B — `.NET CLI` (`dotnet` commands)

Build the entire solution in Release mode:

```cmd
dotnet build SE2ProtoBridgeDemo.sln -c Release
```

Launch the **WPF Desktop Companion App**:

```cmd
dotnet run --project src\Demo.WpfApp\Demo.WpfApp.csproj -c Release
```

Run the **Console App (Interactive Menu)**:

```cmd
dotnet run --project src\Demo.ConsoleApp\Demo.ConsoleApp.csproj -c Release
```

Run the **Console App (Automated 7-Step Guided Walkthrough)**:

```cmd
dotnet run --project src\Demo.ConsoleApp\Demo.ConsoleApp.csproj -c Release -- --walkthrough
```

*(If Steam Space Engineers 2 is installed on a non-default drive, pass `-p:SE2InstallDir="D:\SteamLibrary\steamapps\common\SpaceEngineers2"` to `dotnet build` so `Demo.Se2Plugin` compiles against your local game assemblies.)*

---

## 3. Using Live Space Engineers 2 Mode

When Space Engineers 2 is installed on your machine, building `Demo.Se2Plugin` produces a single self-contained plugin DLL at:

```text
src\Demo.Se2Plugin\bin\Release\net9.0\Demo.Se2Plugin.dll
```

*(An MSBuild target `VerifySe2PluginOutputHygiene` automatically verifies that **zero** `VRage*` / `Game2*` / extra DLLs leaked into that output folder.)*

1. Load `Demo.Se2Plugin.dll` into Space Engineers 2 via your plugin loader / launch configuration, or use **Option `[10]` (Multi-Plugin Co-Launch Registry & Launch SE2)** in **`Demo.ConsoleApp`** to register `Demo.Se2Plugin.dll` into `%LocalAppData%\SE2-ProtoBridge\plugins.json` and launch `SpaceEngineers2.exe` with all enabled peer plugins (`-plugins:<dll1>;<dll2>;...`).
2. Open **`Demo.WpfApp`** (or **`Demo.ConsoleApp`**) and switch **Backend Mode** from *Built-In Simulated SE2 Host* to **Live Space Engineers 2 (`Demo.Se2Plugin.dll`)** (which automatically registers a non-placeholder `Demo.Se2Plugin.dll` if present on disk).
3. Click **Read `bridge.token`** (which reads the Windows-ACL-protected `%LocalAppData%\SE2 ProtoBridge Demo\bridge.token` created by the plugin) and click **Refresh Status & Definitions**!
   - Or, before launching SE2, click **Write Steam Handoff (`bridge-session.json`)** to test Tier-2 one-shot Steam relaunch handoff authentication!

---

## 4. Key Concepts Demonstrated in the Code

1. **Source-Only Zero-Collision Consumption** (`src/Demo.Se2Plugin/Demo.Se2Plugin.csproj` & `src/Demo.Shared/Demo.Shared.csproj`):
   Imports `SE2ProtoBridgeCore.props` and `SE2ProtoBridgeCore.targets` from the GitHub submodule so all shared types compile as `internal` directly into your assembly—zero extra runtime DLLs and zero version collisions across SE2 plugins.
2. **Game-Thread Safety (`RunOnGameThreadAsync`)** (`SimulatedSe2Host.cs` & `LiveSe2DemoPlugin.cs`):
   Every route touching game state (`/api/v1/session`, `/api/v1/definitions`, `/mutate`, `/restore`) hops off the HTTP socket thread onto the single game update thread (`VRageCore.UpdateQueue` in SE2, or `"Simulated-SE2-GameThread"` in Simulated Mode).
3. **4-Tier Fail-Closed Loopback Authentication** (`DemoBridgeSettings.cs` & `BridgeCompanionClient.cs`):
   Demonstrates reading `%LocalAppData%\SE2 ProtoBridge Demo\bridge.token` (`SessionTokenFile`), automatic single-retry on `401` after `bridge.token` rotation, writing one-shot `bridge-session.json` (`HandoffFile`), and testing `401 Unauthorized` (missing token) and `403 Forbidden` (browser `Origin` header blocked so malicious websites cannot attack a player's local game).
4. **Multi-Plugin Co-Launch Registry (`BridgePluginRegistry`)** (`MultiPluginCoLaunchService.cs` & `ConsoleDemoRunner.cs`):
   Demonstrates registering a validated non-placeholder `Demo.Se2Plugin.dll` into `%LocalAppData%\SE2-ProtoBridge\plugins.json`, resolving enabled non-port-colliding peer plugins into `-plugins:<dll1>;<dll2>`, launching `SpaceEngineers2.exe` with `Env` + `bridge-session.json` handoff while co-launched peers authenticate via Tier-4 `bridge.token`, and prompting for a one-time SE2 restart if SE2 is already running without the plugin loaded.
5. **Snapshot-Before-Mutate & Automatic Rollback** (`VanillaDefinitionSnapshotStore`):
   Captures original vanilla property values (even `private set` properties declared on abstract base classes!) the first time they are modified, and restores them cleanly on manual reset, world unload (`BeforeDefinitionSetPopped`), or game exit.

---

## License

MIT. Plugins built with `SE2-ProtoBridge-Core` must remain free and must not be uploaded to Steam Workshop / mod.io or monetized without Keen Software House's written agreement (SE2 EULA §9A). Not affiliated with Keen Software House.
