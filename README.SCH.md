# GameJamTemplate_Unity

简体中文 | [English](README.md)

本项目的设计目的是为 GameJam 或中大型商业项目提供一个不包含玩法的完整框架。它是由 [UnityStarter](https://github.com/MaiKuraki/UnityStarter) 中 CycloneGames 系列包组合而成的完整游戏流程。

反之，它也是一份 [UnityStarter](https://github.com/MaiKuraki/UnityStarter)  的简单使用指南，你可以通过它学习 [UnityStarter](https://github.com/MaiKuraki/UnityStarter) 项目中 CycloneGames 相关包的更多用法，其中的部分包已经在中国大陆的中大型商业游戏中验证使用过。

|          |                                                                        |
| -------- | ---------------------------------------------------------------------- |
| Unity    | ![Unity2022.3](https://img.shields.io/badge/2022.3%20LTS-black?logo=unity), ![Unity6000.0](https://img.shields.io/badge/6000.0%20LTS-black?logo=unity), ![Unity6000.3](https://img.shields.io/badge/6000.3%20LTS-black?logo=unity), ![Unity6000.7](https://img.shields.io/badge/6000.7%20LTS-black?logo=unity) |
| 入口场景 | `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity`                     |
| 许可证   | MIT，见[第 7 节](#7-许可证)                                |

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

1. 用受支持的任一 LTS 编辑器打开 `GameJam/`，再打开 `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity`，进 Play Mode。换不同版本的 Unity LTS 时，请确认 `Packages/manifest.json` 里的 Unity 官方包升到该编辑器配套的版本号。
2. Game Jam 短期开发中的本地打包检查，优先使用 `Local_ReleasePreview.asset`，执行 **Run Saved Recipe / Local Validation > Local Release Preview**。它会执行完整的已保存 Recipe，包括 Luban 校验、Addressables 内容和 Player。只有需要 `BuildOptions.Development`、附加调试器或连接 Profiler 时才使用 Development 构建；它不适合作为 Release 打包验证的默认方式。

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

`Scene_Launch` 是 AOT 的入口场景，由 Navigathena 作为场景管理方案以及游戏流程方案，与 HotUpdate 设计分离。在常见的商业项目中，启动场景后可能需要接入公司的 SDK，包括登录、支付、统计或版权方的统计SDK等，这部分不一定是可以热更新的且每个公司的 SDK 内容可能有所不同，本仓库作者认为不应该将复杂的流程设计在 Launch 场景。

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
| `GameJam.Cheat.Runtime` | `_CHEAT/Scripts/`                    | 调试面板，由当前 Build Profile 决定是否包含进构建版本 |
| `Build.Pipeline.Editor` | `Assets/Build/Editor/BuildPipeline/` | 构建图、校验、结果证据                                  |

`BuiltIn` 与 `LiveContent` 已经按热更新分层，`Assets/Build/Editor/BuildPipeline/Integrations/` 包含可选的 HybridCLR、YooAsset、Obfuz 适配器。默认 GameJam Profile 的 `hot-update` Step 处于关闭状态；配置 HotUpdate Provider 后可以开启。

## 5. 构建

Build Profile 位于 `Assets/GameJam/Editor/Build/Profiles/`：

| Profile | 用途 |
| --- | --- |
| `Release_Player.asset` | 干净源码；校验 Luban 数据、构建 Addressables 内容，再构建 Player |
| `Development_Player.asset` | 本地开发使用同一构建图；Development 构建允许 Dirty Workspace |
| `Focused_Content.asset` | 校验 Luban 数据并构建 Addressables 内容，不构建 Player |
| `Local_ReleasePreview.asset` | 在 Dirty Workspace 或非版本控制环境中执行完整 Recipe |

Game Jam 短期迭代建议用 `Local_ReleasePreview.asset` 验证完整的 Addressables 加 Player 流程。`Development_Player.asset` 用于调试器、日志和 Profiler 场景；Development 构建会启用 `BuildOptions.Development`、`AllowDebugging` 和 `ConnectWithProfiler`，其行为和产物不能替代 Release 打包验证。

`Release_Player.asset` 会校验 Luban 数据、构建 Addressables 内容，再构建 Player。构建调用 Luban 管线的 `check` Step，哈希不匹配时直接失败。`asset-content` Step 使用 `Assets/GameJam/Editor/Build/BuildStep_Addressables.asset`，DataTable Step 使用 `Assets/GameJam/Editor/Build/BuildStep_DataTableValidation.asset`，最后由 `player` Step 生成 Player。

可以在 Profile Inspector 或 `Build/Pipeline/Run Selected Recipe` 中执行。Batch 构建命令示例：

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

`RunCommandLine` 会在构建结束后退出 Unity，不要再添加 `-quit`。无论选择哪个 Profile，Batch 构建都要求源码 Workspace 干净。

如果本机存在未提交改动，或项目目录没有可用的版本控制信息，需要直接进行完整 Player 构建，请选择 `Local_ReleasePreview.asset`，执行 **Run Saved Recipe / Local Validation > Local Release Preview**。构建使用独立的 Local Preview 版本标识，产物不能作为可分发 Release 证据或 Release Baseline。

Local Release Preview 会执行 Profile 中所有已启用的构建节点，并展开它们的 `Required` 依赖。Step 组合由 Profile 配置决定，不再由硬编码的 Step 类型限制。因此当前 GameJam Profile 会依次执行 DataTable 校验、Addressables 内容和 Player。

本地 Workspace 状态只由 Source Cleanliness Policy 区分。Local Release Preview 接受 Dirty 或非版本控制环境；CI 使用 Batch Mode，并且仍要求 verified-clean 源码，因此严格发布门禁保持不变。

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
