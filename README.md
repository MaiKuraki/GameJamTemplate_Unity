# GameJamTemplate_Unity

English | [简体中文](README.SCH.md)

This repository provides a gameplay-free framework for Game Jam and mid-size to large commercial projects. It composes the CycloneGames packages from [UnityStarter](https://github.com/MaiKuraki/UnityStarter) into a complete game flow.

It is also a short usage guide for [UnityStarter](https://github.com/MaiKuraki/UnityStarter). The wiring here shows how the CycloneGames packages are used. Several of them are in production use in mid-size and large commercial games in mainland China.

| | |
| --- | --- |
| Unity | ![Unity2022.3](https://img.shields.io/badge/2022.3%20LTS-black?logo=unity), ![Unity6000.0](https://img.shields.io/badge/6000.0%20LTS-black?logo=unity), ![Unity6000.3](https://img.shields.io/badge/6000.3%20LTS-black?logo=unity), ![Unity6000.7](https://img.shields.io/badge/6000.7%20LTS-black?logo=unity) |
| Entry scene | `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity` |
| License | MIT. See [§7](#7-license) |

Paths beginning with `Assets/` are relative to the Unity project root `GameJam/`. `DataTable/` and `Tools/` live at the repository root.

## Preview

![Preview](Documents~/Preview.gif)

## Contents

- [GameJamTemplate_Unity](#gamejamtemplate_unity)
  - [Preview](#preview)
  - [Contents](#contents)
  - [1. Getting started](#1-getting-started)
  - [2. Startup flow](#2-startup-flow)
  - [3. UnityStarter capabilities](#3-unitystarter-capabilities)
  - [4. Assemblies and hot updates](#4-assemblies-and-hot-updates)
  - [5. Building](#5-building)
  - [6. Key source files](#6-key-source-files)
  - [7. License](#7-license)

## 1. Getting started

1. Open `GameJam/` with any supported LTS editor, open `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity` and enter Play Mode. When switching between Unity LTS versions, verify that the Unity packages in `Packages/manifest.json` match the versions shipped with that editor.
2. For local package checks during a short Game Jam cycle, prefer `Local_ReleasePreview.asset` with **Run Saved Recipe / Local Validation > Local Release Preview**. It runs the complete saved recipe, including Luban validation, Addressables content, and the Player. Use the `Development` build only when you specifically need `BuildOptions.Development`, debugger attachment, or profiler connection; it is not the default substitute for Release-style package checks.

## 2. Startup flow

```mermaid
flowchart LR
    A["Scene_Launch (AOT)"] --> B["Scene_Initial<br/>GameBootstrap + GameInstance"]
    B --> C["Scene_Splash"]
    C --> D["Scene_Title"]
    D --> E["Scene_Gameplay"]
    E --> F["Cutscene + additive sub-scenes"]
    E --> G["World startup + HUD"]
    F --> H["Yarn dialogue"]
    G --> H
```

`Scene_Launch` is the AOT entry scene. Navigathena provides scene management and game flow. This scene is separate from the hot-update design. Commercial projects often integrate company SDKs after startup, such as authentication, payment, analytics or publisher analytics SDKs. Those integrations are not necessarily hot-updatable and differ between companies, so complex flow design stays out of the launch scene.

`Scene_Initial` is the standard initialization scene and is entered once. `AssetResolver` is the bootstrapper. Its prefab is a pluggable service composition: modules such as `Cheat` and `Debug` can be removed from a release build by editing the prefab and deleting `_CHEAT`. `GameBootstrap.EnsureFoundationAsync` initializes and validates the foundation.

`SceneEntryPointGameplay` owns composition and teardown. It opens the cutscene, additively loads lighting and prototype sub-scenes, starts the `World`, opens windows, then hands the flow to dialogue.

## 3. UnityStarter capabilities

The full package list is in `Packages/manifest.json`. The table lists the capability areas exercised here.

| Capability | Stack | Script |
| --- | --- | --- |
| Asset management | `CycloneGames.AssetManagement` (Addressables backend) | `AssetPackageBootstrap.cs`, `GameJamAssetRuntimeLabels.cs` |
| Config tables | `CycloneGames.DataTable` (Luban backend) | `Services/Config/`, `DataTable/` |
| Unreal-style gameplay flow | `CycloneGames.GameplayFramework` | `GameInstance.cs`, `Gameplay/` |
| Localization | Unity Localization `1.5.14` | `Services/Localization/` |
| Device detection and input prompts | `CycloneGames.InputSystem` (local single player; automatic keyboard, mouse and gamepad switching) | `Input/`, `UI/Input/` |
| UI framework | `CycloneGames.UIFramework` (basic usage without MVP support) | `UI/Window/`, `UI/Common/` |
| Localized dialogue | YarnSpinner | `UIWindowDialogue.cs`, `YarnSpinner/` |
| Skippable cutscene video | Unity VideoPlayer | `UIWindowFullScreenMovie.cs`, `Services/Media/` |
| HP bars and HUD | Project-local implementation | `AdvancedProgressBar.cs`, `UIWindowBattleInfo.cs` |
| Settings, logging, debug, fonts | UnityStarter packages: `settings`, `persistence`, `logging`, `cheat`, `fontassets` | `Services/Settings/`, `_CHEAT/` |

## 4. Assemblies and hot updates

| Assembly | Location | Job |
| --- | --- | --- |
| `GameJam.AOT` | `BuiltIn/Scripts/` | Asset package bootstrap and first scene push |
| `GameJam.HotUpdate` | `LiveContent/Scripts/` | Services, UI, scenes, gameplay, generated config |
| `GameJam.Cheat.Runtime` | `_CHEAT/Scripts/` | Debug panels; the active build profile controls inclusion in builds |
| `Build.Pipeline.Editor` | `Assets/Build/Editor/BuildPipeline/` | Build graph, validation, result evidence |

`BuiltIn` and `LiveContent` are already split for hot updates. `Assets/Build/Editor/BuildPipeline/Integrations/` contains optional adapters for HybridCLR, YooAsset and Obfuz. The `hot-update` step is off in the default GameJam profiles and can be enabled after a hot-update provider is configured.

## 5. Building

Build profiles are stored below `Assets/GameJam/Editor/Build/Profiles/`:

| Profile | Use |
| --- | --- |
| `Release_Player.asset` | Clean source; validate Luban data, build Addressables content, then build the Player |
| `Development_Player.asset` | Same graph for local development; a dirty workspace is allowed for Development builds |
| `Focused_Content.asset` | Validate Luban data and build Addressables content without a Player |
| `Local_ReleasePreview.asset` | Interactive full-recipe build for a dirty or non-version-controlled workspace |

For short Game Jam iteration, use `Local_ReleasePreview.asset` to test the complete Addressables-plus-Player flow. `Development_Player.asset` is intended for debugger, logging, and profiling work: Development builds enable `BuildOptions.Development`, `AllowDebugging`, and `ConnectWithProfiler`, so their behavior and output are not the Release packaging path.

`Release_Player.asset` validates Luban data, builds Addressables content and then builds the Player. The build invokes the Luban pipeline's `check` step and rejects a hash mismatch. The `asset-content` step uses `Assets/GameJam/Editor/Build/BuildStep_Addressables.asset`; the DataTable step uses `Assets/GameJam/Editor/Build/BuildStep_DataTableValidation.asset`. The `player` step produces the Player.

Run the selected profile from its Inspector or `Build/Pipeline/Run Selected Recipe`. A direct batch build uses:

```powershell
& "<UnityEditorPath>" `
  -batchmode `
  -nographics `
  -projectPath "<RepositoryPath>/GameJam" `
  -buildTarget StandaloneWindows64 `
  -executeMethod Build.Pipeline.Editor.BuildEntryPoints.RunCommandLine `
  -pipelineProfile "Assets/GameJam/Editor/Build/Profiles/Release_Player.asset" `
  -pipelineScriptingBackend IL2CPP `
  -logFile "<RepositoryPath>/artifacts/unity-editor.log"
```

`RunCommandLine` exits Unity after the build. Do not add `-quit`. Batch builds require a clean source workspace regardless of the selected profile.

For a direct local full build when version-controlled files are modified or version-control metadata is unavailable, select `Local_ReleasePreview.asset` and run **Run Saved Recipe / Local Validation > Local Release Preview**. The pipeline uses a separate local-preview version identity. The result is not distributable Release evidence and cannot be used as a release baseline.

Local Release Preview executes every enabled invocation in the saved profile and expands their `Required` dependencies. Step membership is controlled by the profile, not by hardcoded step types. The current GameJam profile therefore runs DataTable validation, Addressables content, and the Player.

The source-cleanliness policy is the only difference for local workspace state. Local Release Preview accepts a dirty or non-version-controlled workspace. CI uses Batch Mode and still requires verified-clean source, so the same strict release gate remains in place.

Built content is not committed. Full recipes, CI guidance and recovery are in [Assets/Build/README.md](GameJam/Assets/Build/README.md); the offline table pipeline is in [DataTable/README.md](DataTable/README.md).

## 6. Key source files

Follow one launch in source order.

1. `BuiltIn/Scripts/Scene/SceneEntryPointLaunch.cs`. The AOT responsibility in one method.
2. `LiveContent/Scripts/Shared/GameBootstrap.cs`. Idempotent foundation startup.
3. `LiveContent/Scripts/GameInstance.cs`. Service order, adapters, disposal.
4. `LiveContent/Scripts/Scene/SceneEntryPointGameplay.cs`. Video, sub-scenes, World, windows and dialogue in one lifecycle.
5. `LiveContent/Scripts/AssetManagement/GameJamAssetRuntimeLabels.cs`. Releasing assets by domain.
6. `LiveContent/Scripts/Gameplay/`. The possession hook joining World to HUD.

## 7. License

Source code is MIT, Copyright (c) 2026 CycloneMagnum, see [LICENSE](LICENSE). The sample video is Big Buck Bunny by the Blender Foundation, CC BY 3.0, not covered by MIT; see `Assets/StreamingAssets/Videos/BigBuckBunny/CREDITS.md`. Kenney Input Prompts is CC0; see `Assets/GameJam/LiveContent/Art/Textures/kenney_input_prompts/License.txt`. Other packages resolved by the manifest include UniTask, R3, LitMotion, Navigathena, YarnSpinner, Luban, UIEffect, TextMeshPro, VYaml and VitalRouter.
