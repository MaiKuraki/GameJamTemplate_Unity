# GameJamTemplate_Unity

[简体中文](README.SCH.md) | English

GameJamTemplate_Unity is a gameplay-free Unity foundation for Game Jams and commercial projects. It wires together the CycloneGames packages from [UnityStarter](https://github.com/MaiKuraki/UnityStarter) into a complete flow covering bootstrap, scene switching, asset loading, UI sessions, and local builds. It also serves as a reference project for how the CycloneGames packages fit together. Several of these packages are used in commercial games in mainland China.

Supported Unity versions: ![Unity2022.3](https://img.shields.io/badge/2022.3%20LTS-black?logo=unity) ![Unity6000.0](https://img.shields.io/badge/6000.0%20LTS-black?logo=unity) ![Unity6000.3](https://img.shields.io/badge/6000.3%20LTS-black?logo=unity) ![Unity6000.7](https://img.shields.io/badge/6000.7%20LTS-black?logo=unity)

Paths starting with `Assets/` are relative to the Unity project folder `GameJam/`. `DataTable/` and `Tools/` sit at the repository root.

## Preview

![Preview](Documents~/Preview.gif)

## Contents

- [1. Requirements and Quick Start](#1-requirements-and-quick-start)
- [2. Runtime Flow Overview](#2-runtime-flow-overview)
- [3. Assemblies](#3-assemblies)
- [4. Built-in Capabilities](#4-built-in-capabilities)
- [5. Local Builds and Profiles](#5-local-builds-and-profiles)
- [6. Common Development Tasks](#6-common-development-tasks)
- [7. Documentation and Source Map](#7-documentation-and-source-map)
- [8. License](#8-license)

## 1. Requirements and Quick Start

The project currently uses Unity `2022.3.62f3`. When switching between Unity 2022.3 LTS and Unity 6 LTS releases, check that the Unity packages in `Packages/manifest.json` match the versions shipped with that editor.

1. Add `GameJam/` as a project in Unity Hub and open it with the target editor version.
2. Double-click `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity` in the Project window.
3. Press Play. The default startup sequence shows the Splash screen and then opens the Title screen.

Startup stage list (`Launch Stages`), scene routes, Splash duration, and transition settings live in `Assets/GameJam/BuiltIn/Config/GameBootstrapConfig.asset`. You can view a launch pipeline preview and edit them in the custom Inspector without changing bootstrap code.

To verify a full local build that includes Addressables bundles and a Player, select `Assets/GameJam/Editor/Build/Profiles/Local_ReleasePreview.asset` and click `Local Release Preview` under Local Validation in its Inspector. This runs Luban table validation, Addressables content build, and Player build, and allows uncommitted changes in the working tree.

## 2. Runtime Flow Overview

Runtime is split into three layers: AOT bootstrap, HotUpdate services, and scene-owned gameplay and UI. All scene switches are executed by `SceneFlow` from `CycloneGames.SceneManagement`, and the HotUpdate composition root `GameRuntime` exposes its services to scenes and windows through `IGameContext`.

### Runtime Structure

- Persistent scene `CycloneGames.PersistentScene`: an empty scene that stays loaded for the whole session. It hosts shared objects such as the main camera, EventSystem, UI root, gameplay clock host, and transition overlays, and is released only during shutdown.
- Bootstrap component `GameBootstrap`: lives in `Scene_Launch` and initializes the asset package and `SceneFlow` infrastructure, creates the persistent scene, and starts the HotUpdate entry. `Scene_Launch` is unloaded once the first business scene is active.
- Composition root `GameRuntime` (`IGameContext`): owns long-lived services such as time, input, settings, config tables, localization, the UI session, and media playback. It is created once at startup.
- Streaming scenes and lifecycles: the active business scene (Title, Gameplay, etc.) has an `ISceneLifecycle` class that manages its setup and teardown. At most one streaming scene is active at a time.

### Startup Sequence

1. `GameBootstrap` initializes the Addressables module and the default asset package `DefaultPackage`.
2. It creates the `RuntimeEmpty` persistent scene, binds `SceneRootHost`, and moves the `GameBootstrap` GameObject into it.
3. It loads and instantiates the HotUpdate entry (`GameJamApplicationEntry` by default), initializes all `GameRuntime` services, creates foundation roots, the UI session, and transition overlays, and binds scene lifecycles.
4. It switches to Splash (no transition cover by default). This is the first streaming scene; `Scene_Launch` is unloaded as soon as this switch succeeds.
5. After Splash finishes (3 seconds by default), it switches to Title: the title window is opened under the transition cover, and the cover is lifted once the scene is ready.

Launch order is defined by the `Launch Stages` list in `GameBootstrapConfig` (default `Splash` -> `Switch: title`). To jump straight to Gameplay during development, uncheck the Splash stage's `Is Enabled` or set the Switch stage's `Scene ID` to `gameplay`.

### Scene Switching Rules

Business code requests navigation through `IGameContext.Flow` (`IGameFlow`) instead of calling Unity scene APIs directly:

```csharp
// Enter Gameplay from a button or gameplay script
bool entered = await context.Flow.StartGameAsync(cancellationToken: token);

// Return to Title or switch to another scene ID
await context.Flow.ReturnToTitleAsync(cancellationToken: token);
await context.Flow.SwitchToAsync("level1", SceneTransitionStyle.GridWipe, token);
```

- Three transition styles are supported: `Simple` (fade), `GridWipe` (grid wipe), and `None` (no cover). By default the route's style is used, and passing a style argument overrides it for one call.
- Lifecycle hooks have fixed timing. `OnInitializeSceneAsync` runs under the cover: load SubScenes and preloads, open the scene's main windows, and start the World here. `OnEnterSceneAsync` runs after the cover is lifted. `OnExitSceneAsync` runs before the scene unloads.
- Never call `SwitchToAsync` inside an `ISceneLifecycle` callback. The flow is still committing at that point and rejects re-entry with `ConcurrentTransition`. Timed automatic navigation must be triggered from outside lifecycle callbacks.
- Routes without a custom lifecycle use `DefaultSceneLifecycle`, which loads SubScenes and preloads and cleans them up automatically, so configuration-only scenes need no lifecycle class.

### Asset and UI Ownership

- Load scene-scoped assets through the lifecycle's `AssetScope`. Handles are released automatically when the scene exits.
- Windows newly opened while a scene is active (through lifecycle `UIScope.OpenAsync` or external `GameContext.UI.OpenAsync`) join that scene's `UIScope` by default. On exit, the scope closes them with `Cascade` along with their child popups. Override `CloseOnSceneExit => false` to keep a cross-scene window out of scene scopes. Windows already open before the scene started are never adopted by a new scope, so lifecycles never declare window lists.
- Windows read services from `GameContext` starting in `OnOpening`. Parent-child navigation, Back handling, and confirmation dialogs are managed by `GameUIService`, so window code does not call low-level scene APIs.
- Transition overlays share `GameBootstrapConfig.transitionSortingOrder` (default `9000`). This places them above the business UI root (`0`) and below debug consoles (`10000`), keeping debug logs accessible during a stalled transition.

## 3. Assemblies

The project keeps a basic assembly split reserved for hot update: the AOT layer (`GameJam.AOT`, under `BuiltIn/Scripts/`) holds bootstrap, asset package setup, and scene flow infrastructure; the HotUpdate layer (`GameJam.HotUpdate`, under `LiveContent/Scripts/`) holds scene lifecycles, UI, services, and gameplay code. At startup, AOT instantiates the HotUpdate entry using the configured assembly and type names without referencing HotUpdate code itself.

A typical Game Jam does not use hot update. Write code directly under `LiveContent/Scripts/` and leave the `hot-update` step disabled in build profiles. Debug panel code lives separately under `_CHEAT/Scripts/` (`GameJam.Cheat.Runtime`) so it stays out of the main gameplay assembly.

## 4. Built-in Capabilities

The table below lists each feature module, its technology stack, and a short description. See `GameJam/Packages/manifest.json` for the full dependency list.

| Module | Technology Stack | Description |
| --- | --- | --- |
| Scene flow | `CycloneGames.SceneManagement` | Switches streaming scenes through the `SceneFlow` state machine, with AssetManagement handling scene leases. Code in `BuiltIn/Scripts/SceneFlow/` and `LiveContent/Scripts/Scene/`. |
| Asset management | `CycloneGames.AssetManagement` (Addressables) | Loads assets, owns instantiate and asset handles, and manages cache cleanup. Code in `BuiltIn/Scripts/AssetManagement/`. |
| Config tables | `CycloneGames.DataTable` (Luban) | Loads and queries configuration tables at runtime, with Luban data generation offline. See the [Config README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Config/README.md). |
| Gameplay framework | `CycloneGames.GameplayFramework` | Provides World, Actor, PlayerController, and GameMode structures, connected in `GameplaySceneLifecycle` and `Gameplay/`. |
| Input and prompt icons | `CycloneGames.InputSystem` | Local single-player input with automatic keyboard/mouse and gamepad prompt switching. Code in `Input/` and `UI/Input/`. |
| UI framework | `CycloneGames.UIFramework` | Layer-based window system wrapped with `UINavigationService` and context injection in this project. Code in `LiveContent/Scripts/UI/`. |
| Localization and dialogue | Unity Localization `1.5.14`, YarnSpinner | Localizes text and assets and runs Yarn-based dialogue (`UIWindowDialogue`). |
| Video playback | Unity `VideoPlayer` | Plays the intro movie and skippable cutscenes, with Editor pause and resume support (`UIWindowFullScreenMovie`, `Services/Media/`). |
| Time and platform settings | Project services and `CycloneGames.Settings` | Gameplay time scale and pause clock, persistent device settings, and graphics application. See the [Time README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Time/README.md) and [Platform README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Platform/README.md). |
| Logging and fonts | `CycloneGames.Logging`, TextMeshPro / `fontassets` | Pipeline-based logging (bridged to in-game debug panels) and font asset management. |
| Debug tools | IngameDebugConsole, UnityDebugSheet, FPSCounter, `CycloneGames.Cheat` | In-game console, debug sheet menu, and cheat commands. Assets live under `_CHEAT/` and are gated by `ENABLE_CHEAT` and Build Profiles. |
| HUD helpers | Project-local components | Health bar `AdvancedProgressBar.cs` and battle info window `UIWindowBattleInfo.cs`. |

## 5. Local Builds and Profiles

The project keeps two Build Profile assets in `Assets/GameJam/Editor/Build/Profiles/`:

- `Release_Player.asset`: CI and release build configuration. Runs Luban data validation, Addressables content build, and Player build in order. Requires a clean source workspace.
- `Local_ReleasePreview.asset`: Local preview build configuration. Runs the same full pipeline but allows uncommitted changes or non-version-controlled folders and uses a dedicated local preview version identity. Its output is for local testing only and is not a release baseline.

Ways to run a build:

1. Local preview: Select `Local_ReleasePreview.asset` and click `Local Release Preview` under Local Validation in its Inspector.
2. Menu for release build: Select `Release_Player.asset` and use `Build/Pipeline/Run Selected Recipe/Release`. Use `Build/Pipeline/Print Selected Profile` to inspect the current selection.
3. CI or batch command line:

```powershell
& "<UnityEditorPath>" `
  -batchmode `
  -nographics `
  -projectPath "<RepositoryPath>/GameJam" `
  -buildTarget StandaloneWindows64 `
  -executeMethod Build.Pipeline.Editor.BuildEntryPoints.RunCommandLine `
  -pipelineProfile "Assets/GameJam/Editor/Build/Profiles/Release_Player.asset" `
  -pipelineScriptingBackend IL2CPP `
  -logFile "<RepositoryPath>/GameJam/Logs/unity-build.log"
```

`RunCommandLine` exits Unity when it finishes, so do not pass `-quit` on the command line. Batch builds require a clean, committed source workspace.

Both profiles execute their `recipeInvocations` in dependency order: `data-table-validation` (Luban `check` and hash check, configured by `BuildStep_DataTableValidation.asset`), `asset-content` (Addressables content build, configured by `BuildStep_Addressables.asset`), and `player` (builds the Player). Result manifests and logs are written to `GameJam/.buildpipeline/`. If a build fails, check the `failure` field in the newest JSON under `.buildpipeline/results/` for the failing step and exception stack trace.

For step toggles, `CheatBuildMode` (whether debug panels are enabled in player builds), CI integration, and workspace recovery, see the [Build Pipeline Manual](GameJam/Assets/Build/README.md). For the Luban table pipeline, see [DataTable README](DataTable/README.md).

## 6. Common Development Tasks

Step-by-step instructions and code examples are in the development tutorials section of the [architecture document](docs/architecture/architecture.md).

- Add a scene: Put the `.unity` file in an Addressables-covered folder such as `LiveContent/Scenes/`, then add an entry to `Scene Routes` in `GameBootstrapConfig.asset` with a logical Scene ID. Routes without a custom lifecycle use `DefaultSceneLifecycle` automatically. For custom scene setup, subclass `StreamingSceneLifecycleBase` and register it with `IGameContext.RegisterSceneLifecycle`.
- Add a UI window: Use the `UIWindowCreator` wizard from UIFramework (menu `Tools/CycloneGames/UI Framework/Window Creator`) instead of creating the script, prefab, and configuration asset by hand. Enter a `Name`, choose the `Script Folder`, `Prefab Folder`, and `Configuration Folder`, select a `Layer`, set `Prefab Source` to `AssetReference`, and leave `MVP Structure` off. Click the `Create` button. The tool writes the `.cs` script, builds the prefab from the template, creates `{Name}_Config.asset`, and binds the script onto the prefab automatically. Make sure the generated prefab is in an Addressables group. If the configuration asset was not placed in `Assets/GameJam/LiveContent/Prefabs/UI/Window/` with the name `{WindowID}_Config.asset` (where `WindowID` equals your `Name`), add an entry for it in `GameBootstrapConfig.uiWindowLocationOverrides` so `GameUIService` can locate it. To use `GameContext` directly in code, change the generated class base from `UIWindow` to `GameJamUIWindow` and write your initialization in `OnOpening`.
- Toggle debug panels: In the Editor, panels are created when the `ENABLE_CHEAT` scripting symbol is present in `ProjectSettings` (enabled on Standalone by default). For player builds, select the Profile asset and change the `Cheat Build Mode` field in its Inspector: `Disabled` turns panels off (the default in `Release_Player.asset`) and `Enabled` turns panels on (the default in `Local_ReleasePreview.asset`). The `DevelopmentBuilds` option only enables panels when Unity's Development Build option is checked, which is normally not needed with these two profiles. Command-line flags `--cheat` or `--no-cheat` override the setting for a single build.
- Read logs: Business code writes through `LogChannel` from `CycloneGames.Logging` (project facade `GameJamLog.Channel`). In the Editor, logs appear in the Unity Console with file and line links and in the in-game IngameDebugConsole / DebugSheet log pages.

## 7. Documentation and Source Map

Reference documentation:

- [Runtime, Asset, Scene, and UI Architecture](docs/architecture/architecture.md): Lifecycle contracts, sequences, resource and UI rules, and development tutorials.
- [Build Pipeline Manual](GameJam/Assets/Build/README.md) and [Luban Pipeline Guide](DataTable/README.md).

Key files in boot order:

1. `BuiltIn/Scripts/Bootstrap/GameBootstrap.cs` and `BuiltIn/Config/GameBootstrapConfig.asset`: AOT bootstrap component and global configuration (scene routes with `SceneRef`, foundation entries with `AssetRef`, transition prefabs, startup options, memory reclaim policy).
2. `BuiltIn/Scripts/AssetManagement/GameAssetPackageHost.cs` and `GameAssetScope.cs`: Asset module and package lifetime, plus scoped ownership of asset and instance handles.
3. `BuiltIn/Scripts/SceneFlow/` and `BuiltIn/Scripts/Bridge/GameBridgeContracts.cs`: `SceneFlow` infrastructure composition, logical Scene ID mapping, lifecycle and presenter bridges, and cross-assembly contracts.
4. `LiveContent/Scripts/Runtime/GameApplication.cs` and `GameRuntime.cs`: HotUpdate entry, launch stage pipeline, service initialization order, module extensions, and shutdown order.
5. `LiveContent/Scripts/Scene/GameFlowService.cs` and `LiveContent/Scripts/Scene/Lifecycles/`: The `IGameFlow` navigation facade, active scene handling, failure recovery to Title, and built-in scene lifecycles.
6. `LiveContent/Scripts/UI/Flow/GameUIService.cs` and `LiveContent/Scripts/UI/Input/GameJamUIWindow.cs`: UI session wrapper, scopes, window base class, Back navigation, and confirmation dialogs.
7. `LiveContent/Scripts/Scene/Transition/GameSceneTransitionPresenter.cs`: Simple and GridWipe overlays and input locking.

## 8. License

Source code is licensed under the MIT License, Copyright (c) 2026 CycloneMagnum. See [LICENSE](LICENSE).

The sample video Big Buck Bunny is by the Blender Foundation and is licensed under CC BY 3.0. It is not covered by MIT; see `Assets/StreamingAssets/Videos/BigBuckBunny/CREDITS.md`. Kenney Input Prompts is CC0; see `Assets/GameJam/LiveContent/Art/Textures/kenney_input_prompts/License.txt`. Other third-party packages resolved by `manifest.json` include UniTask, R3, LitMotion, YarnSpinner, Luban, UIEffect, TextMeshPro, VYaml, and VitalRouter, each under its own license.
