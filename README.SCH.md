# GameJamTemplate_Unity

简体中文 | [English](README.md)

本项目的设计目的是为 GameJam 或中大型商业项目提供一个不包含玩法的完整框架。它是由 [UnityStarter](https://github.com/MaiKuraki/UnityStarter) 中 CycloneGames 系列包组合而成的完整游戏流程。

反之，它也是一份 [UnityStarter](https://github.com/MaiKuraki/UnityStarter)  的简单使用指南，你可以通过它学习 [UnityStarter](https://github.com/MaiKuraki/UnityStarter) 项目中 CycloneGames 相关包的更多用法，其中的部分包已经在中国大陆的中大型商业游戏中验证使用过。

|          |                                                                        |
| -------- | ---------------------------------------------------------------------- |
| Unity    | Unity 2022.3 LTS, Unity 6000.0 LTS, Unity 6000.3 LTS, Unity 6000.7 LTS |
| 入口场景 | `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity`                     |
| 许可证   | MIT，仅覆盖源码，见[第 7 节](#7-许可证)                                |

以 `Assets/` 开头的路径以 Unity 项目根 `GameJam/` 为基准。`DataTable/` 和 `Tools/` 在仓库根下。

## 预览

![Preview](Documents~/Preview.gif)

## 目录

- [GameJamTemplate\_Unity](#gamejamtemplate_unity)
  - [预览](#预览)
  - [目录](#目录)
  - [1. 快速开始](#1-快速开始)
  - [2. 启动流程](#2-启动流程)
  - [3. UnityStarter 特性展示](#3-unitystarter-特性展示)
  - [4. 程序集与热更新](#4-程序集与热更新)
  - [5. 构建](#5-构建)
  - [6. 关键类文件](#6-关键类文件)
  - [7. 许可证](#7-许可证)

## 1. 快速开始

1. 用受支持的任一 LTS 编辑器打开 `GameJam/`，再打开 `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity`，进 Play Mode。换到更新的 LTS 时，先把 `Packages/manifest.json` 里的 Unity 官方包升到该编辑器配套的版本号。
2. 出 Player 包跑菜单 `Build/Pipeline/Run Selected Recipe/Release`，开发版用 `Development`。`BuildData.asset` 的依赖图会按序校验 Luban 产物、构建 Addressables 内容、再出 Player。不用另外去 Addressables 窗口手动构建，也不用单独跑 `check`。

生成的 DataTable 代码、`.bytes` 和生成回执都已提交。只有改了 schema 或工作簿才需要重新生成，那一步要 .NET SDK 8.0+ 和同级 `unity_starter` 检出，因为 `DataTable/Luban/build_config.ini` 里的 `codegen_project` 指到那里。

导入干净的标志是 `GameJam.AOT` 与 `GameJam.HotUpdate` 无编译错误，Play Mode 能走到标题界面，玩法场景播放开场视频、打开 HUD 与 BattleInfo，并运行 `Dialogue_Test` 对话节点。

## 2. 启动流程

```mermaid
flowchart LR
    A["Scene_Launch (AOT)"] --> B["Scene_Initial<br/>GameBootstrap + GameInstance"]
    B --> C["Scene_Splash"]
    C --> D["Scene_Title"]
    D --> E["Scene_Gameplay"]
    E --> F["过场视频 + 附加子场景"]
    E --> G["World 启动 + HUD"]
    F --> H["Yarn 对话"]
    G --> H
```

`Scene_Launch` 是 AOT 的入口场景，由 Navigathena 作为场景管理方案以及游戏流程方案，与 HotUpdate 设计分离。在常见的商业项目中，启动场景后可能需要接入公司的 SDK，包括登录、支付、统计或版权放的统计SDK等，这部分不一定是可以热更新的且每个公司的 SDK 内容可能有所不同，本仓库作者认为不应该将复杂的流程设计在 Launch 场景。

`Scene_Initial` 作为项目的标准流程初始化场景，全项目应仅进入一次，启动器为 `AssetResolver`, 其 Prefab 设计为可插拔设计，可以灵活的编辑所需的服务组合（比如 `Cheat`、`Debug` 等模块可以在正式版中通过修改 Prefab 以及移除 `_CHEAT` 目录干净移除）,由 `GameBootstrap.EnsureFoundationAsync` 进行初始化和校验。

`SceneEntryPointGameplay` 同时管装配和拆解。它打开过场，附加加载光照和原型子场景，启动 `World`，开窗口，再把流程交给对话。

## 3. UnityStarter 特性展示

完整包清单在 `Packages/manifest.json`。下表是本仓库实际跑到的能力域。

| 特性                   | 技术栈                                                                                  | Script                                                     |
| ---------------------- | --------------------------------------------------------------------------------------- | ---------------------------------------------------------- |
| 资源管理               | CycloneGames.AssetManagement (Addressables 方案)                                        | `AssetPackageBootstrap.cs`、`GameJamAssetRuntimeLabels.cs` |
| 配置表                 | CycloneGames.DataTable （Luban 方案）                                                   | `Services/Config/`、`DataTable/`                           |
| 类 Unreal 玩法流程     | CycloneGames.GameplayFramework                                                          | `GameInstance.cs`、`Gameplay/`                             |
| 本地化                 | Unity Localization `1.5.14`                                                             | `Services/Localization/`                                   |
| 设备识别与输入提示     | CycloneGames.InputSystem (默认本地单玩家，键鼠、手柄自动切换)                           | `Input/`、`UI/Input/`                                      |
| UI 框架                | CycloneGames.UIFramework （未开启 MVP 支持的简单用法）                                  | `UI/Window/`、`UI/Common/`                                 |
| 本地化对话             | YarnSpinner                                                                             | `UIWindowDialogue.cs`、`YarnSpinner/`                      |
| 可跳过过场视频         | Unity VideoPlayer                                                                       | `UIWindowFullScreenMovie.cs`、`Services/Media/`            |
| 血条与 HUD             | 项目内简单实现                                                                          | `AdvancedProgressBar.cs`、`UIWindowBattleInfo.cs`          |
| 设置、日志、调试、字体 | UnityStarter 下的多个包组合 `settings`、`persistence`、`logging`、`cheat`、`fontassets` | `Services/Settings/`、`_CHEAT/`                            |

## 4. 程序集与热更新

| 程序集                  | 位置                                 | 职责                                                    |
| ----------------------- | ------------------------------------ | ------------------------------------------------------- |
| `GameJam.AOT`           | `BuiltIn/Scripts/`                   | 资源包启动与首个场景推入                                |
| `GameJam.HotUpdate`     | `LiveContent/Scripts/`               | 服务、UI、场景、玩法、生成配置                          |
| `GameJam.Cheat.Runtime` | `_CHEAT/Scripts/`                    | 调试面板，在 `BuildData.asset` 中配置是否包含进构建版本 |
| `Build.Pipeline.Editor` | `Assets/Build/Editor/BuildPipeline/` | 构建图、校验、结果证据                                  |

`BuiltIn` 与 `LiveContent` 已经按热更新分层，`Assets/Build/Editor/BuildPipeline/Integrations/` 包含可选的 HybridCLR、YooAsset、Obfuz 的适配器，`BuildData.asset` 的 `hot-update` Step 默认关闭，可以根据需求选择是否开启。

## 5. 构建

`Assets/GameJam/Editor/Build/BuildData.asset` 是项目构建流程配置，默认配置包含验证 Luban 数据、自动构建 Addressables 包、构建游戏包。构建时会自动调 Luban 管线的 `check` Step，哈希对不上直接拒绝构建。`asset-content` Step 按 `AddressablesBuildConfig.asset` 调 `AddressableAssetSettings.BuildPlayerContent`。最后 `player` Step 出 Player。`BuildData.asset` Inspector 按钮、Editor 菜单和 batch mode 的 CI 都走同一套 BuildData 流程。

构建产物未提交。完整 recipe、CI 说明与恢复见 [Assets/Build/README.SCH.md](GameJam/Assets/Build/README.SCH.md)，离线表格管线见 [DataTable/README.SCH.md](DataTable/README.SCH.md)。

## 6. 关键类文件

按一次启动的源码顺序读。

1. `BuiltIn/Scripts/Scene/SceneEntryPointLaunch.cs`。AOT 的全部职责都在这一个方法里。
2. `LiveContent/Scripts/Shared/GameBootstrap.cs`。幂等的底座启动。
3. `LiveContent/Scripts/GameInstance.cs`。服务顺序、适配器、释放。
4. `LiveContent/Scripts/Scene/SceneEntryPointGameplay.cs`。视频、子场景、World、窗口、对话在一个生命周期里装配。
5. `LiveContent/Scripts/AssetManagement/GameJamAssetRuntimeLabels.cs`。按域释放资源。
6. `LiveContent/Scripts/Gameplay/`。把 World 接到 HUD 的占有钩子。

## 7. 许可证

源码采用 MIT，Copyright (c) 2026 CycloneMagnum，见 [LICENSE](LICENSE)。示例视频是 Blender Foundation 的 Big Buck Bunny，CC BY 3.0，不在 MIT 范围内，说明见 `Assets/StreamingAssets/Videos/BigBuckBunny/CREDITS.md`。Kenney Input Prompts 是 CC0，许可文本在 `Assets/GameJam/LiveContent/Art/Textures/kenney_input_prompts/License.txt`。manifest 解析的其它包包括 UniTask、R3、LitMotion、Navigathena、YarnSpinner、Luban、UIEffect、TextMeshPro、VYaml、VitalRouter。
