# GameJamTemplate_Unity

简体中文 | [English](README.md)

本项目是基于 Unity 的 Game Jam 与商业游戏基础模板。它组合了 [UnityStarter](https://github.com/MaiKuraki/UnityStarter) 中的 CycloneGames 系列包，提供从启动引导、场景切换、资源加载、UI 会话到本地打包的完整流程，不包含具体玩法内容。项目同时作为 CycloneGames 各包接线方式的参考工程，其中的部分包已在中国大陆的商业项目中投入使用。

支持的 Unity 版本：![Unity2022.3](https://img.shields.io/badge/2022.3%20LTS-black?logo=unity) ![Unity6000.0](https://img.shields.io/badge/6000.0%20LTS-black?logo=unity) ![Unity6000.3](https://img.shields.io/badge/6000.3%20LTS-black?logo=unity) ![Unity6000.7](https://img.shields.io/badge/6000.7%20LTS-black?logo=unity)

下文以 `Assets/` 开头的路径相对于 Unity 工程目录 `GameJam/`。`DataTable/` 和 `Tools/` 位于仓库根目录。

## 预览

![Preview](Documents~/Preview.gif)

## 目录

- [1. 环境要求与快速开始](#1-环境要求与快速开始)
- [2. 运行时流程概览](#2-运行时流程概览)
- [3. 程序集划分](#3-程序集划分)
- [4. 功能模块组成](#4-功能模块组成)
- [5. 本地构建与打包配置](#5-本地构建与打包配置)
- [6. 常用开发任务](#6-常用开发任务)
- [7. 文档与关键源码索引](#7-文档与关键源码索引)
- [8. 许可证](#8-许可证)

## 1. 环境要求与快速开始

当前工程使用 Unity `2022.3.62f3`。在 Unity 2022.3 LTS 或 Unity 6 系列 LTS 之间切换时，确认 `Packages/manifest.json` 中的 Unity 官方包版本与该编辑器自带的版本一致。

1. 在 Unity Hub 中把 `GameJam/` 添加为项目并用对应版本的编辑器打开。
2. 在 Project 窗口双击打开 `Assets/GameJam/BuiltIn/Scenes/Scene_Launch.unity`。
3. 点击编辑器顶部的 Play 进入运行状态。默认流程会依次经过 Splash 展示并进入 Title 界面。

启动阶段列表（Launch Stages）、场景路由、Splash 时长和转场参数都集中在配置资产 `Assets/GameJam/BuiltIn/Config/GameBootstrapConfig.asset` 中，可以在自定义 Inspector 里查看启动管线预览图并直接修改，无需改动引导代码。

本地开发需要验证完整资源包和 Player 流程时，选中 `Assets/GameJam/Editor/Build/Profiles/Local_ReleasePreview.asset`，在 Inspector 的 Local Validation 区域点击 `Local Release Preview` 按钮。该流程包含 Luban 配置表校验、Addressables 内容打包和 Player 构建，并允许工作区存在未提交的改动。只有需要附加调试器或连接 Profiler 时才使用 `Development` 构建选项。

## 2. 运行时流程概览

运行时由 AOT 引导层、HotUpdate 服务层和按场景加载的业务层组成。场景切换统一由 `CycloneGames.SceneManagement` 的 `SceneFlow` 状态机执行，HotUpdate 层的组合根 `GameRuntime` 通过 `IGameContext` 向场景和窗口提供服务。

### 运行时结构

- 常驻场景 `CycloneGames.PersistentScene`：会话期间一直存在的空场景，存放相机、EventSystem、UI 根、时钟宿主和转场遮罩等跨场景共享对象，只在停机时释放。
- 引导组件 `GameBootstrap`：挂在引导场景 `Scene_Launch` 中，负责初始化资源包、创建常驻场景和 `SceneFlow` 基础设施，并实例化 HotUpdate 入口。进入首个业务场景后 `Scene_Launch` 即被卸载。
- 服务组合根 `GameRuntime`（`IGameContext`）：持有时间、输入、设置、配置表、本地化、UI 会话、视频与音频时间线等服务，启动后保持不变。
- 流式主场景与生命周期：当前业务主场景（如 Title、Gameplay）通过 `ISceneLifecycle` 类管理进入和退出，同一时刻只有一个流式主场景处于激活状态。

### 启动时序

1. `GameBootstrap` 初始化 Addressables 模块和默认资源包 `DefaultPackage`。
2. 创建 `RuntimeEmpty` 常驻场景并绑定 `SceneRootHost`，随后把 `GameBootstrap` 根对象迁入常驻场景。
3. 加载并实例化 HotUpdate 入口（默认 `GameJamApplicationEntry`），初始化 `GameRuntime` 的全部服务，按依赖顺序创建常驻基础根对象、UI 会话和转场遮罩，并注册场景生命周期。
4. 切换到 Splash（默认无遮罩直切）。这是首个业务场景，切换成功后立即卸载 `Scene_Launch`。
5. Splash 计时结束（默认 3 秒）后切换到 Title：在遮罩下打开标题窗口并启动场景逻辑，就绪后再揭开遮罩进入交互。

启动顺序由 `GameBootstrapConfig` 的 `Launch Stages` 列表决定（默认 `Splash` -> `Switch: title`）。开发时想跳过开场直接进 Gameplay，取消勾选 Splash 阶段的 `Is Enabled` 或把 Switch 阶段的 `Scene ID` 选为 `gameplay` 即可。

### 场景切换规则

业务代码通过 `IGameContext.Flow`（`IGameFlow` 接口）发起导航，不直接调用 Unity 的场景加载 API：

```csharp
// Enter Gameplay from a button or gameplay script
bool entered = await context.Flow.StartGameAsync(cancellationToken: token);

// Return to Title or switch to another scene ID
await context.Flow.ReturnToTitleAsync(cancellationToken: token);
await context.Flow.SwitchToAsync("level1", SceneTransitionStyle.GridWipe, token);
```

- 切换接口支持 `Simple`（淡入淡出）、`GridWipe`（网格擦除）和 `None`（无遮罩直切）三种转场样式，默认取路由配置的样式，也可在单次调用中指定。
- 场景生命周期按固定时机调用：`OnInitializeSceneAsync` 在遮罩下执行，在这里加载子场景、预加载资源、打开场景主窗口和启动 World；`OnEnterSceneAsync` 在遮罩揭开后执行；`OnExitSceneAsync` 在主场景卸载前执行清理。
- `ISceneLifecycle` 回调期间不允许调用 `SwitchToAsync`，因为此时切换仍处于提交状态，重入会被拒绝为 `ConcurrentTransition`。延时跳转等自动导航必须在生命周期外部触发。
- 没有单独绑定生命周期类的路由会自动使用 `DefaultSceneLifecycle`，按路由配置完成子场景加载、预加载和资源清理，不需要为空场景逻辑写代码。

### 资源与 UI 归属

- 场景内加载的资源通过生命周期的 `AssetScope` 进行，场景退出时自动释放资源句柄，不需要手动逐个记录释放。
- 场景激活期间新打开的窗口（无论从生命周期 `UIScope.OpenAsync` 还是外部脚本 `GameContext.UI.OpenAsync` 调用）默认归入该场景的 `UIScope`，场景离开时由它统一以 `Cascade` 关闭并连带关闭子窗口。跨场景保留的窗口重写 `CloseOnSceneExit => false` 即可不随场景关闭；场景打开前已存在的窗口不会被新作用域收养。因此生命周期里不需要维护窗口名单。
- 窗口在 `OnOpening` 中通过 `GameContext` 访问服务。菜单之间的层级、返回键处理、确认框由 `GameUIService` 统一管理，窗口代码不直接操作场景切换底层接口。
- 转场遮罩的排序值由 `GameBootstrapConfig.transitionSortingOrder` 统一设置（默认 `9000`），高于业务 UI 根（`0`）且低于调试控制台（`10000`），保证转场全黑卡住时依然能调出调试日志面板。

## 3. 程序集划分

项目为热更新预留了基础的程序集分离：AOT 层（`GameJam.AOT`，位于 `BuiltIn/Scripts/`）包含启动引导、资源包初始化和场景流程底层组件；HotUpdate 层（`GameJam.HotUpdate`，位于 `LiveContent/Scripts/`）包含场景生命周期、UI、服务和业务玩法代码。AOT 层启动时按配置的程序集名和入口类名实例化 HotUpdate 入口，自身不引用 HotUpdate 代码。

一般 Game Jam 活动不会涉及热更新流程，日常开发直接在 `LiveContent/Scripts/` 下编写代码即可，打包配置中的 `hot-update` 步骤保持默认关闭。调试面板代码独立放在 `_CHEAT/Scripts/`（程序集 `GameJam.Cheat.Runtime`）下，不与主业务代码混在同一程序集。

## 4. 功能模块组成

下表列出各功能模块的技术选型与用途。完整依赖列表以 `GameJam/Packages/manifest.json` 为准。

| 模块 | 技术选型 | 说明 |
| --- | --- | --- |
| 场景流程 | `CycloneGames.SceneManagement` | 基于 `SceneFlow` 的状态机切换流式主场景，场景租约由 AssetManagement 加载。代码位于 `BuiltIn/Scripts/SceneFlow/` 和 `LiveContent/Scripts/Scene/`。 |
| 资源管理 | `CycloneGames.AssetManagement`（Addressables） | 负责资源加载、实例化句柄与缓存清理。代码位于 `BuiltIn/Scripts/AssetManagement/`。 |
| 配置表 | `CycloneGames.DataTable`（Luban） | 运行时加载和查询配置表，离线生成 Luban 数据。用法见 [配置表 README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Config/README.md)。 |
| 玩法框架 | `CycloneGames.GameplayFramework` | 提供 World、Actor、PlayerController、GameMode 等玩法对象结构，接入于 `GameplaySceneLifecycle` 和 `Gameplay/` 目录。 |
| 输入与提示图标 | `CycloneGames.InputSystem` | 默认本地单玩家输入，支持键鼠与手柄提示图标自动切换。代码位于 `Input/` 和 `UI/Input/`。 |
| UI 框架 | `CycloneGames.UIFramework` | 基于窗口 Layer 的 UI 系统，项目在其上封装了 `UINavigationService` 和上下文注入。代码位于 `LiveContent/Scripts/UI/`。 |
| 本地化与对话 | Unity Localization `1.5.14`、YarnSpinner | 文本与资源配置本地化，以及基于 Yarn 脚本的剧情对话（`UIWindowDialogue`）。 |
| 视频播放 | Unity `VideoPlayer` | 用于开场过场与可跳过视频，支持编辑器暂停恢复（`UIWindowFullScreenMovie`、`Services/Media/`）。 |
| 时间与平台设置 | 项目服务 + `CycloneGames.Settings` | 提供玩法倍率与暂停时钟、设备设置持久化和画质应用，见 [时间 README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Time/README.md) 和 [平台 README](GameJam/Assets/GameJam/LiveContent/Scripts/Services/Platform/README.md)。 |
| 日志与字体 | `CycloneGames.Logging`、TextMeshPro / `fontassets` | 管道式日志记录（带调试面板桥接）与字体资产管理。 |
| 调试工具 | IngameDebugConsole、UnityDebugSheet、FPSCounter、`CycloneGames.Cheat` | 游戏内日志面板、调试菜单与调试命令。资源在 `_CHEAT/` 目录，受 `ENABLE_CHEAT` 宏与 Build Profile 控制。 |
| HUD 组件 | 项目内置实现 | 包含血条 `AdvancedProgressBar.cs` 与战斗信息窗口 `UIWindowBattleInfo.cs`。 |

## 5. 本地构建与打包配置

项目保留了两份 Build Profile 配置资产，位于 `Assets/GameJam/Editor/Build/Profiles/` 下：

- `Release_Player.asset`：CI 与正式发布构建配置。依次执行 Luban 数据校验、Addressables 内容打包和 Player 构建，要求源码工作区干净。
- `Local_ReleasePreview.asset`：本地预览构建配置。执行同样的完整打包流程，但允许工作区存在未提交改动或非版本控制目录，并使用独立的本地预览版本标识。其产物只用于本地测试，不作为正式 Release 发布基线。

执行方式：

1. 本地预览打包：在 Project 窗口选中 `Local_ReleasePreview.asset`，在 Inspector 的 Local Validation 区域点击 `Local Release Preview` 按钮。
2. 在编辑器菜单中执行正式构建：选中 `Release_Player.asset` 后使用菜单 `Build/Pipeline/Run Selected Recipe/Release`。菜单 `Build/Pipeline/Print Selected Profile` 可以查看当前选中的 Profile。
3. 在 CI 或命令行中以批处理执行：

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

`RunCommandLine` 会在构建结束后自行退出 Unity，因此命令行中不要添加 `-quit`。批处理构建要求源码工作区已提交且干净。

两个 Profile 的构建步骤都按 `recipeInvocations` 依赖顺序执行：`data-table-validation`（调用 Luban `check` 并校验数据哈希，配置在 `BuildStep_DataTableValidation.asset`）、`asset-content`（构建 Addressables 内容，配置在 `BuildStep_Addressables.asset`）、`player`（生成 Player 可执行文件）。构建结果清单和日志写入 `GameJam/.buildpipeline/` 目录；若构建失败，查看 `.buildpipeline/results/` 下最新 JSON 中的 `failure` 字段即可看到失败步骤与异常详情。

构建步骤开关、`CheatBuildMode`（调试面板打包开关）、CI 接入和恢复机制的完整说明见 [构建管线手册](GameJam/Assets/Build/README.SCH.md)，Luban 导表流程见 [DataTable 工具说明](DataTable/README.SCH.md)。

## 6. 常用开发任务

详细的步骤与代码示例见 [架构程序文档](docs/architecture/architecture.SCH.md) 的“开发教程”章节。

- 新增一个业务场景：把 `.unity` 文件放入 Addressables 覆盖的目录（如 `LiveContent/Scenes/`），在 `GameBootstrapConfig.asset` 的 `Scene Routes` 中添加一条路由并指定逻辑 Scene ID。未绑定自定义生命周期的路由会自动使用 `DefaultSceneLifecycle`，按路由配置加载子场景和预加载资源。需要自定义界面或世界初始化时，编写 `StreamingSceneLifecycleBase` 子类并通过 `IGameContext.RegisterSceneLifecycle` 注册。
- 新增一个 UI 窗口：推荐使用 UIFramework 自带的窗口创建向导（菜单 `Tools/CycloneGames/UI Framework/Window Creator`）一键生成脚本、Prefab 和配置文件，不用手动拼配置。填写 `Name`、输出文件夹和 `Layer`，把 `Prefab Source` 选为 `AssetReference`，关闭 `MVP Structure` 后点击 `Create` 按钮即可。生成后在脚本里补充业务逻辑（项目内推荐继承 `GameJamUIWindow` 以便直接使用 `GameContext`）。详细步骤见 [11.2 新增一个 UI 窗口](docs/architecture/architecture.SCH.md#112-新增一个-ui-窗口)。
- 开关调试面板：在 Editor 中点击 Play 时是否显示调试面板，由 `ProjectSettings` 的脚本宏 `ENABLE_CHEAT` 决定（Standalone 默认已开启）。打包时打开对应 Profile 资产，在 Inspector 中修改 `Cheat Build Mode` 字段：`Disabled` 表示不启用调试面板（`Release_Player.asset` 默认即此项），`Enabled` 表示启用调试面板（`Local_ReleasePreview.asset` 默认即此项）。`DevelopmentBuilds` 选项仅在构建时勾选 Unity 的 Development Build 选项时才启用，日常使用这两份 Profile 时一般无需选择。命令行可用 `--cheat` 或 `--no-cheat` 做单次覆盖。
- 查看日志：业务代码使用 `CycloneGames.Logging` 的 `LogChannel` 或项目内的 `GameJamLog.Channel`。在 Editor 下日志同时显示在 Unity Console（支持双击跳转源文件行号）和游戏内的 IngameDebugConsole / DebugSheet 日志页中。

## 7. 文档与关键源码索引

参考文档：

- [运行时、资源、场景与 UI 架构](docs/architecture/architecture.SCH.md)：生命周期契约、时序、资源与 UI 规则及完整开发教程。
- [构建管线手册](GameJam/Assets/Build/README.SCH.md) 与 [Luban 导表工具说明](DataTable/README.SCH.md)。

按一次启动的源码阅读顺序排列的关键文件：

1. `BuiltIn/Scripts/Bootstrap/GameBootstrap.cs` 与 `BuiltIn/Config/GameBootstrapConfig.asset`：AOT 引导组件与全局配置（场景路由 `SceneRef`、基础根 `AssetRef`、转场 Prefab、启动参数与内存回收策略）。
2. `BuiltIn/Scripts/AssetManagement/GameAssetPackageHost.cs` 与 `GameAssetScope.cs`：资源模块与默认资源包的生命周期，以及按作用域管理的资源与实例句柄。
3. `BuiltIn/Scripts/SceneFlow/` 与 `BuiltIn/Scripts/Bridge/GameBridgeContracts.cs`：`SceneFlow` 基础设施组装、逻辑 Scene ID 到资源地址的映射、生命周期与 Presenter 桥接、跨程序集接口契约。
4. `LiveContent/Scripts/Runtime/GameApplication.cs` 与 `GameRuntime.cs`：HotUpdate 入口、启动阶段管线、服务初始化顺序、模块扩展点与停机顺序。
5. `LiveContent/Scripts/Scene/GameFlowService.cs` 与 `LiveContent/Scripts/Scene/Lifecycles/`：业务导航接口 `IGameFlow`、Active Scene 保障、失败回落到 Title 的机制以及内置场景生命周期。
6. `LiveContent/Scripts/UI/Flow/GameUIService.cs` 与 `LiveContent/Scripts/UI/Input/GameJamUIWindow.cs`：UI 会话封装、作用域、窗口基类、返回导航与确认框。
7. `LiveContent/Scripts/Scene/Transition/GameSceneTransitionPresenter.cs`：Simple 与 GridWipe 转场覆盖层与输入锁管理。

## 8. 许可证

源代码采用 MIT 许可证，Copyright (c) 2026 CycloneMagnum，见 [LICENSE](LICENSE)。

示例视频 Big Buck Bunny 由 Blender Foundation 制作，采用 CC BY 3.0 许可证，不包含在 MIT 范围内，说明见 `Assets/StreamingAssets/Videos/BigBuckBunny/CREDITS.md`。Kenney Input Prompts 素材采用 CC0 许可证，文本见 `Assets/GameJam/LiveContent/Art/Textures/kenney_input_prompts/License.txt`。`manifest.json` 引入的其他第三方包包括 UniTask、R3、LitMotion、YarnSpinner、Luban、UIEffect、TextMeshPro、VYaml 和 VitalRouter，各自遵循其原有许可证。
