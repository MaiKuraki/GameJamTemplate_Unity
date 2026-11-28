# GameJamTemplate_Unity

English | [简体中文](README.SCH.md)

This repository provides a gameplay-free framework for Game Jam and mid-size to large commercial projects. It composes the CycloneGames packages from [UnityStarter](https://github.com/MaiKuraki/UnityStarter) into a complete game flow.

It is also a short usage guide for [UnityStarter](https://github.com/MaiKuraki/UnityStarter). The wiring here shows how the CycloneGames packages are used. Several of them are in production use in mid-size and large commercial games in mainland China.

| | |
| --- | --- |
| Unity | Unity 2022.3 LTS, Unity 6000.0 LTS, Unity 6000.3 LTS, Unity 6000.7 LTS |
| Entry scene | `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity` |
| License | MIT for source code. See [§7](#7-license) |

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

1. Open `GameJam/` with any supported LTS editor, open `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity` and enter Play Mode. When moving to a newer LTS line, first update the Unity packages in `Packages/manifest.json` to the versions shipped with that editor.
2. To build a Player, run `Build/Pipeline/Run Selected Recipe/Release`, or `Development` for a development build. The `BuildData.asset` graph validates Luban output, builds Addressables content, then produces the Player in that order. No separate Addressables build and no manual `check` step are needed.

Generated DataTable code, `.bytes` files and the generation receipt are committed. Regeneration is needed only when schemas or workbooks change. It requires .NET SDK 8.0+ and a sibling `unity_starter` checkout, because `codegen_project` in `DataTable/Luban/build_config.ini` points there.

A clean import compiles `GameJam.AOT` and `GameJam.HotUpdate` without errors. Play Mode reaches the title screen; the gameplay scene plays the intro video, opens HUD and BattleInfo, and runs the `Dialogue_Test` Yarn node.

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

`Scene_Launch` is the AOT entry scene. Navigathena provides scene management and game flow. This scene is separate from the hot-update design. Commercial projects often integrate company SDKs after startup, such as authentication, payment or analytics. Those integrations are not necessarily hot-updatable and differ between companies, so complex flow design stays out of the launch scene.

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
| `GameJam.Cheat.Runtime` | `_CHEAT/Scripts/` | Debug panels; `BuildData.asset` controls inclusion in builds |
| `Build.Pipeline.Editor` | `Assets/Build/Editor/BuildPipeline/` | Build graph, validation, result evidence |

`BuiltIn` and `LiveContent` are already split for hot updates. `Assets/Build/Editor/BuildPipeline/Integrations/` contains optional adapters for HybridCLR, YooAsset and Obfuz. The `hot-update` step in `BuildData.asset` is off by default and can be enabled as needed.

## 5. Building

`Assets/GameJam/Editor/Build/BuildData.asset` is the build configuration. The default graph validates Luban data, builds Addressables content and builds the Player. The build invokes the Luban pipeline's `check` step and rejects the build when a hash does not match. The `asset-content` step calls `AddressableAssetSettings.BuildPlayerContent` with `AddressablesBuildConfig.asset`. The `player` step produces the Player. The `BuildData.asset` Inspector button, Editor menu commands and batch-mode CI all resolve into the same BuildData pipeline.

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
