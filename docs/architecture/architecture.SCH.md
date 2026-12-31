# 运行时、资源、场景与 UI 架构

简体中文 | [English](architecture.md)


本文说明项目的程序集划分、启动与停机时序、场景与资源生命周期、UI 会话规则以及日常开发扩展方法。构建参数与打包命令见 [README.SCH.md](../../README.SCH.md) 和 [构建管线手册](../../GameJam/Assets/Build/README.SCH.md)。

## 1. 程序集与分层

项目运行时代码分为 AOT 层和 HotUpdate 层，引导逻辑放在 AOT，业务与服务组合放在 HotUpdate。两层之间通过 `GameJam.Bridge` 命名空间中的接口契约交互。

- `GameJam.AOT`（`Assets/GameJam/BuiltIn/Scripts/`）：包含引导 MonoBehaviour `GameBootstrap`、配置资产 `GameBootstrapConfig`、资源宿主 `GameAssetPackageHost`、资源作用域 `GameAssetScope`、常驻基础根宿主 `GameFoundationHost`，以及 `SceneFlow` 需要的各端口实现（场景租约映射、生命周期绑定桥、转场 Presenter 桥、内存回收和日志诊断）。`GameJam.AOT` 不引用 `GameJam.HotUpdate`，也不引用 UIFramework。
- `GameJam.HotUpdate`（`Assets/GameJam/LiveContent/Scripts/`）：包含入口 `GameJamApplicationEntry`、应用 `GameApplication`、纯 C# 组合根 `GameRuntime`、业务导航 `GameFlowService`、场景生命周期、转场 Presenter、UI 会话 `GameUIService` 和业务窗口代码。

程序集依赖方向固定为 `GameJam.HotUpdate -> GameJam.AOT`。`GameJam.AOT` 通过 `IHotUpdateAssemblyLoader` 按程序集名和类型名实例化入口对象，因此不需要在编译期引用 HotUpdate 程序集。这个加载器接口也是接入 HybridCLR 或远程代码包的位置（见 [11.5 配置热更新加载器](#115-配置热更新加载器)）。

`[RuntimeInitializeOnLoadMethod]` 只允许写在 AOT 程序集（`GameJam.AOT`）中（例如 `GameBootstrap` 重置静态 `Instance`）。Unity 在打包阶段只为编译进 Player 的 AOT 程序集生成原生初始化回调表，而 HybridCLR 热更新程序集在启动完成后才通过 `Assembly.Load` 动态加载，上面的该特性方法不会被自动调用。热更新程序集的静态状态必须由自身生命周期显式重置：例如 `UIWindowInputFocus.Clear()` 由 `GameUIService` 在创建和释放时调用，`GameRuntimeBridge` 依靠 `Attach` 覆盖赋值和停机 `Detach` 清理。

`GameRuntime` 是纯 C# 组合根，在构造函数中接收 `IGameRuntimeEnvironment`，在 `InitializeAsync` 中按固定顺序创建并持有各服务实例。窗口和场景生命周期通过注入的 `IGameContext` 读取这些服务。如果需要接入外部 DI 容器，可以实现自定义的 `IGameApplication` 入口类型，或者在自定义 `IUIWindowBinder` 中处理服务注入，不需要修改 AOT 层。

## 2. 核心对象的所有权与释放

每个运行时对象只有一个明确的创建者，创建者负责它的生命周期和最终释放：

- 资源模块与默认资源包：私有 `AddressablesModule`、`DefaultPackage` 和缓存保留调度器 `AssetCacheRetentionScheduler` 由 `GameAssetPackageHost` 创建并持有。停机时先停止调度器，再执行 `package.DestroyAsync()` 销毁剩余资源句柄和流式场景句柄，最后执行 `module.DestroyAsync()`。
- 常驻场景：`CycloneGames.PersistentScene` 由 `PersistentSceneProvider` 通过 `EnsureAsync` 创建并绑定 `SceneRootHost`，只在应用停机时通过 `ReleaseAsync` 释放。业务场景切换不会卸载它。
- 常驻场景内的根对象：包括 `GameBootstrap` 自身、`[GameplayClock]` 时钟宿主、各基础根实例、`[SceneTransitions]` 转场宿主和 `[LightingService]` 光照宿主，都通过 `SceneRootHost.TryRegister` 迁入常驻场景。销毁前先调用 `RootHost.TryUnregister` 解绑，再由各自的实例句柄或 `Object.Destroy` 销毁。
- 当前流式主场景租约：由 `SceneFlow` 持有。每次切换在提交阶段由 `SceneFlow` 卸载旧租约；应用停机末尾由 `package.DestroyAsync` 兜底释放剩余场景句柄。
- 子场景租约：由所属 `StreamingSceneLifecycleBase` 内部的租约列表持有，在父场景卸载前按逆序卸载。
- 场景级 UI 与资源作用域：每次流式场景激活时，由 `StreamingSceneLifecycleBase` 创建独立的 `UIScope` 和 `AssetScope`，在场景退出清理阶段统一关闭和释放。
- 窗口对象及其配置、Prefab 租约：由 `UIService` 的各窗口会话持有。调用 `CloseAsync` 关闭窗口时释放；停机时由 `GameUIService.ShutdownAsync` 关闭全部窗口并释放会话。
- 转场覆盖层实例：由 `GameSceneTransitionPresenter` 的私有 `GameAssetScope` 持有。释放顺序为先释放该作用域销毁两个遮罩实例，再销毁 `[SceneTransitions]` 根对象。

## 3. 启动流程

启动从 `Scene_Launch` 中的 `GameBootstrap.Awake` 开始（`autoBootstrap` 默认为 `true`）。`GameBootstrap` 的状态机按 `Idle -> InitializingAssets -> BuildingSceneFlow -> InitializingApplication -> RunningLaunchFlow -> Ready` 顺序推进；任何阶段异常会进入 `Failed` 并记录 `LastError`。外部代码可以等待 `GameBootstrap.ReadyTask` 或在 `IsReady` 为 `true` 后开始业务逻辑。

1. 资源初始化：`GameAssetPackageHost.InitializeAsync` 创建私有 `AddressablesModule` 并调用 `InitializeAsync(AssetCacheTuning.Automatic)`，随后创建并初始化默认包 `DefaultPackage`，最后启动缓存保留调度器（默认每 30 秒检查一次闲置资源，闲置超过 180 秒的资源被释放）。
2. 组装 `SceneFlow` 端口：
   - 创建 `GameSceneCatalog`，仅根据 `GameBootstrapConfig.sceneRoutes` 构建场景目录（单数据源，不在运行时合并 C# 硬编码路由；空表、重复 ID、空 ID、空 `SceneRef` 和无效子场景引用会在启动时报错）；
   - 创建 `GameSceneLeaseProvider`（内部委托 `AssetManagementSceneLeaseProvider`，把逻辑 Scene ID 映射为资源地址和标签，场景始终以 Additive 模式加载并在加载完成后激活）；
   - 创建 `PersistentSceneProvider`（模式为 `RuntimeEmpty`）和 `SceneRootHost`；
   - 创建 `SceneLifecycleBinder`（为每个 Scene ID 维护一个委托槽位，重复绑定到同一槽位时替换内部引用，停机时清空引用而不注销槽位本身）；
   - 创建 `DelegatingSceneTransitionPresenter`（在 `ShowAsync` 时记录本次使用的 Presenter，保证随后的 `HideAsync` 或 `RecoverAsync` 调用同一个实例）；
   - 创建 `GameSceneMemoryReclaim` 和写入 `LogRuntime.Writer` 的 `LoggingSceneFlowDiagnostics`。
3. 创建常驻场景：`await _persistentProvider.EnsureAsync(cancellationToken)` 创建 `CycloneGames.PersistentScene` 并把 `SceneRootHost` 绑定到该场景。随后 `RootHost.TryRegister(gameObject)` 把 `GameBootstrap` 根对象从 `Scene_Launch` 迁入常驻场景。此步骤保持 `Scene_Launch` 为当前 Active Scene。
4. 解析并初始化 HotUpdate 应用：通过 `IHotUpdateAssemblyLoader.LoadAsync` 加载入口程序集，实例化 `GameBootstrapConfig` 中指定的入口类型（默认 `GameJam.HotUpdate.Entry.GameJamApplicationEntry`，实现 `IGameApplication`），然后调用 `app.InitializeAsync(environment, cancellationToken)`。内部创建 `GameRuntime` 并按以下顺序初始化服务：
   1. `GameplayTimeService` 与 `GameplayClock`，同时创建时钟驱动宿主 `[GameplayClock]` 并经 `RootHost` 放入常驻场景；
   2. `DeviceSettingsService`（初始化并读取设置文件）与 `GraphicsSettingService`（应用画质、分辨率和帧率设置）；
   3. `GameConfigService.InitializeGlobalAsync`（加载全局 Luban 表）与 `LocalizationService`（初始化并恢复语言）；
   4. `InputManager`（读取 `StreamingAssets/Settings/input_config.yaml` 并执行 `JoinSinglePlayer(0)`）与 `GameJamPromptIconProvider`；
   5. 应用级资源作用域 `AppAssets`，通过 `await LightingService.CreateAsync(...)` 创建全局光照服务，并调用 `GameRuntimeBridge.Attach(this)` 挂载上下文桥；
   6. `GameFoundationHost.InitializeAsync`：按拓扑顺序实例化 `FoundationEntries` 并全部注册进常驻场景（见 [9.1 常驻基础根](#91-常驻基础根)）；
   7. 创建 `GameUIService`（绑定 `UIRoot`、窗口资源 Provider、`UINavigationService` 和上下文 Binder），创建 `NotificationService`、获取 `VideoPlayer`（`UnityVideoProvider`）并创建应用级 `Timeline`；
   8. 创建 `GameFlowService` 与 `GameSceneTransitionPresenter`，预实例化 Simple 和 GridWipe 两个转场遮罩并保持隐藏，然后通过 `PresenterBinder.Bind` 绑定转场 Presenter；
   9. 通过 `RegisterSceneLifecycle` 注册生命周期：为 `LaunchStages` 中每个 Splash 阶段的场景 ID 注册 `SplashSceneLifecycle`，并为 `TitleSceneID` 和 `GameplaySceneID` 注册 `TitleSceneLifecycle` 与 `GameplaySceneLifecycle`；
   10. 依次调用 `IGameRuntimeExtension.Configure(IGameContext)` 执行外部扩展，设置 `_initialized = true`。
5. 运行启动阶段：`app.RunAsync` 通过 `GameApplication.CreateLaunchStages` 把 `GameBootstrapConfig.launchStages` 数组按顺序映射为 `ILaunchStage` 列表，交给 `GameLaunchPipeline` 串行执行（跳过 `IsEnabled` 为 `false` 的阶段）。默认配置为两步：`Splash`（场景 ID `splash`）和 `SwitchScene`（场景 ID `title`，样式 `Simple`）。数组为空、某项 Scene ID 为空或类型未知时启动报错。
   - `Splash` 类型的条目映射为 `SplashLaunchStage(sceneID, isEnabled)`；`SwitchScene` 类型的条目映射为 `SceneSwitchLaunchStage(sceneID, transitionStyle, isEnabled)`。启动顺序和启用开关完全由 `launchStages` 列表统一表达。
   - `SplashLaunchStage` 先调用 `IGameFlow.SwitchToAsync(sceneID, SceneTransitionStyle.None)` 切到该阶段指定的 Splash 场景。这次切换返回 `Succeeded` 后，`GameFlowService` 立即调用一次性的 `ReleaseBootstrapSceneAsync()` 卸载 `Scene_Launch`。
   - 场景切换完成、`SceneFlow` 回到空闲状态后，`SplashLaunchStage` 调用 `SplashSceneLifecycle.PresentAsync` 驱动 Splash 展示计时（`SplashDurationSeconds` 默认 3 秒，使用 `Time.unscaledDeltaTime`，是否允许确认输入跳过由 `SplashSkippable` 控制）。注意这一步在生命周期回调之外执行，避免在 `Commit` 状态下重入切换。
   - `SceneSwitchLaunchStage` 调用 `GameFlowService.SwitchToAsync(sceneID, transitionStyle)` 切换到指定场景。返回非 `Succeeded` 时抛出异常进入启动失败清理；全部阶段执行完毕后 `GameBootstrap` 进入 `Ready` 状态。
   - 最后执行 Title 切换，`TitleSceneLifecycle.OnInitializeAsync` 在遮罩下打开 `UIWindowTitle`，随后流程揭开遮罩。
6. 完成启动：所有启动阶段执行完且 `LifetimeToken` 未取消时，`GameBootstrap` 状态置为 `Ready`，`ReadyTask` 完成。此后业务通过 `IGameFlow` 自由导航。

### 3.1 Active Scene 规则与切换前处理

Unity 的 `SceneManager.SetActiveScene` 在传入的场景已经是 Active Scene 时返回 `false`。`SceneFlow` 在每次切换的提交阶段第 1 步都会激活常驻场景，并在失败恢复 `RecoverAsync` 中同样执行激活动作。如果常驻场景已经是 Active Scene，激活动作会返回 `false` 并导致 `ActiveSceneSwitchFailed`。

为此，`GameFlowService` 在每次调用 `SceneFlow.SwitchToAsync` 前执行 `EnsureActiveSceneNotPersistent`：

1. 当前 Active Scene 不是常驻场景时，不做任何处理。
2. 当前 Active Scene 是常驻场景，且存在其他已加载场景时，把第一个可切换的已加载场景设为 Active。
3. 当前 Active Scene 是常驻场景，且没有其他已加载场景时（例如一次提交失败后只剩常驻场景），临时创建空场景 `GameJam.ActiveSceneHandoff` 并设为 Active。切换结束的 `finally` 块中立即卸载该临时场景。

同理，Unity 不允许 `UnloadSceneAsync` 卸载会话中最后一个已加载场景。停机释放常驻场景前也会检查这一条件（见 [10. 停机流程](#10-停机流程)）。

## 4. 场景切换与生命周期契约

### 4.1 业务导航接口 IGameFlow

业务代码通过 `IGameContext.Flow`（实现类 `GameFlowService`）访问以下成员：

- `bool IsTransitioning`：当前是否有切换正在进行。
- `string CurrentSceneID`：当前已激活的流式主场景 Scene ID（处于提交失败恢复后可能为空字符串）。
- `bool IsShuttingDown`：是否已进入停机阶段。
- `SceneTransitionResult LastResult`：最近一次切换的结果。
- `event Action<SceneTransitionResult> TransitionFailed`：切换以 `Failed` 或 `ConcurrentTransition` 结束时触发。
- `UniTask<SceneTransitionResult> SwitchToAsync(string sceneID, SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`：切换到指定流式主场景。非 `Default` 的 `transitionStyle` 会作为单次覆盖在本次切换中生效。
- `UniTask<bool> StartGameAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`：切换到 `config.GameplaySceneID`，返回是否成功。
- `UniTask<bool> ReturnToTitleAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`：切换到 `config.TitleSceneID`。
- `UniTask RequestQuitAsync(CancellationToken cancellationToken = default)`：从游戏内发起退出。先通过 `UniTask.Yield(PlayerLoopTiming.Update)` 让出一帧，脱离当前的输入或按钮回调栈后再调用 `ShutdownAsync`，最后退出 Play 模式（Editor）或执行 `Application.Quit()`（Player）。不要在输入 action 回调里同步销毁 `InputManager`，Input System 不允许在回调执行期间释放 `InputActionState`。

业务代码只通过 `IGameFlow` 切换流式主场景，不直接调用 `SceneFlow` 或 `SceneManager.LoadScene`。

### 4.2 SceneFlow 切换顺序

`SceneFlow.SwitchToAsync` 接收请求后立即开始执行。`PreCommit` 阶段可被取消；进入 `Commit` 后外部取消令牌不再中止本次切换（只记录请求，切换自身完成后按内部规则处理）。同一时刻只允许一个切换运行：切换未完成时再次调用返回 `ConcurrentTransition`；目标 Scene ID 等于当前场景 ID 时返回 `StreamingSceneAlreadyActive`（`SceneFlow` 不支持同一流式场景原地重载）。

`Commit` 阶段的固定执行顺序为：

1. 激活常驻场景。
2. 调用旧场景生命周期的 `OnExitAsync`。
3. 卸载旧流式主场景租约。
4. 调用旧场景生命周期的 `OnFinalizeAsync`。
5. 执行 `ISceneMemoryReclaim.ExecuteAsync` 内存回收。
6. 通过 `ISceneLeaseProvider` 以 Additive 加载目标场景租约（Provider 侧执行激活）。
7. 激活目标流式主场景。
8. 调用目标场景生命周期的 `OnInitializeAsync`（附带进度上报通道 `ISceneTransitionProgressSink`）。
9. 等待一帧完整渲染后调用转场 Presenter 的 `HideAsync` 揭开遮罩。
10. 调用目标场景生命周期的 `OnEnterAsync`。

### 4.3 生命周期注册与默认回退

注册场景生命周期统一调用 `IGameContext.RegisterSceneLifecycle(string sceneID, ISceneLifecycle lifecycle)`：

- 该方法会同时写入运行时生命周期字典（供 `GetLifecycle<T>(sceneID)` 查询）、更新 `LifecycleBinder` 中对应 Scene ID 的槽位引用，并把实例加入停机解绑列表 `_boundLifecycles`。
- 如果该 Scene ID 已有不同实例的绑定，会先解绑旧实例、从停机列表移除旧实例并对旧实例做幂等清理，再绑定新实例。重复传入同一个实例引用时直接返回。
- 扩展模块（如 `IGameRuntimeExtension`）不要直接调用 `context.LifecycleBinder.BindSceneLifecycle`，因为那样会绕过 `_lifecycles` 和 `_boundLifecycles` 记录，导致 `GetLifecycle` 查不到该实例，且停机时不会解绑或清理它。

当 `GameFlowService.SwitchToAsync` 准备切换到一个目标场景时，会先调用 `EnsureLifecycleForRoute(sceneID)`：如果该 ID 在 `GameSceneCatalog` 中存在、`IsEnabled` 为 `true`、不是子场景路由，且当前还没有绑定任何生命周期实例，则自动创建并绑定一个 `DefaultSceneLifecycle`。这允许只在 `GameBootstrapConfig` 中配置路由就能切换新场景。

### 4.4 StreamingSceneLifecycleBase 各阶段行为

项目自带的 `SplashSceneLifecycle`、`TitleSceneLifecycle`、`GameplaySceneLifecycle` 以及 `DefaultSceneLifecycle` 都继承自 `StreamingSceneLifecycleBase`。基类把 `ISceneLifecycle` 的四个接口方法映射为可重写的场景钩子：

- `OnInitializeAsync`（在遮罩下执行，目标场景已是 Active）：
  1. 创建本次激活的 `SceneLifetimeToken`（链接应用 `LifetimeToken`，场景退出时取消）、`UIScope`（`ScopeID` 为 `SceneID`）和场景资源作用域 `AssetScope`（bucket 为 `"Scene." + SceneID`）。
  2. 按路由 `subSceneIDs` 顺序通过 `Context.SceneLeases.LoadAsync` 加载各子场景租约并保存到内部列表。加载子场景不修改 Active Scene，进度按 `0.05` 到 `0.4` 上报。
  3. 通过 `AssetScope.LoadAsync` 预加载路由 `preloadLocations` 中列出的资源地址，预加载完成后上报进度 `0.5`。
  4. 调用 `ApplySceneLightingAsync(SceneLifetimeToken)`：在 `OnInitializeSceneAsync` 之前、转场遮罩下按先子场景后主场景（`OwnerScene`）的顺序查找第一个 `SceneLightingContext`。若存在且 `PresetRef.IsValid` 为 `true`，调用 `Context.Lighting.SetScenePresetAsync(lightingContext.PresetRef, this, lightingContext.BlendDurationSeconds, cancellationToken)` 应用光照预设。
  5. 调用子类钩子 `OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)`，传入的令牌为 `SceneLifetimeToken`。场景主窗口在这里通过 `UIScope.OpenAsync` 打开，场景玩法对象（如 `World`）在这里启动。完成后上报进度 `1.0`。
  6. 上述任一步抛出异常时，捕获块会先执行 `CleanupCoreAsync()` 清理已加载的部分资源，然后原样重新抛出异常交给 `SceneFlow` 进入恢复流程。
- `OnEnterAsync`（遮罩揭开后执行）：调用子类钩子 `OnEnterSceneAsync(lease, SceneLifetimeToken)`。
- `OnExitAsync`（主场景卸载前执行）：调用 `CleanupCoreAsync()`。
- `OnFinalizeAsync`（主场景卸载后执行，也在初始化中途失败的恢复路径中执行）：再次调用 `CleanupCoreAsync()`。该方法按阶段做幂等保护，重复调用无副作用。

### 4.5 场景清理的六个阶段

`CleanupCoreAsync` 按以下 6 个阶段顺序执行。每个阶段用独立的布尔标记保证只执行一次；每个阶段的异常会被单独捕获并记录日志，不会中断后续阶段。释放字段和集合时采用“先取出引用并置空，再执行释放”的方式，防止并发或重入导致对同一租约二次卸载：

1. 取消 `SceneLifetimeToken` 并调用子类钩子 `OnExitSceneAsync(OwnerScene, CancellationToken.None)`。这里只放非窗口业务清理（以及需要立即停止解码和音频的媒体窗口）。例如 `GameplaySceneLifecycle` 在这一步唤醒对话等待并标记退出、调用 `GameplayTime.ResetAll()` 恢复 `timeScale`、关闭开场电影以停止播放、停止 Yarn 对话并停止 `World`，场景菜单和 HUD 等窗口全部由第 3 阶段的 `UIScope` 统一关闭。`TitleSceneLifecycle` 因为窗口全部由 `UIScope` 管理，没有重写 `OnExitSceneAsync`。
2. 调用 `Context.Lighting.ClearScenePresetAsync(this, 0f, CancellationToken.None)` 请求清除场景预设。`LightingService` 内部核对 owner 引用：仅当当前场景预设仍归该生命周期实例所有时才清除并过渡到有效光照；owner 不匹配时直接返回 `UniTask.CompletedTask`。
3. 先从 `GameUIService` 解绑当前默认场景作用域（解绑后该场景尚未加载完成的迟到窗口会在完成时被 `GameUIService` 主动关闭），再对 `UIScope` 执行 `CloseAllAsync` 并 `Dispose`。`CloseAllAsync` 先对当前归属列表做快照并清空记录，再按打开逆序以 `Cascade` 关闭窗口及其子窗口；`Dispose` 重复执行关闭是幂等的。
4. 按逆序卸载所有已加载的子场景租约（含灯光 SubScene）。
5. 调用 `AssetScope.Dispose()`，释放本场景预加载的资源句柄并清理该 bucket 下的闲置缓存。
6. 调用子类钩子 `OnSceneCleanupCompleted()`。例如 `GameplaySceneLifecycle` 在这里把 `_worldHost` 置空，并把 `_worldStarted`、`_moviePlaybackStarted` 置为 `false`；光照预设已在第 2 阶段请求清除。

`OnExitSceneSync()` 和 `DisposeResourcesSync()` 用于停机阶段的非异步兜底清理。

### 4.6 场景内对象查找

在一个流式场景中查找组件时，使用 `SceneObjectQuery.FindInScene<T>(scene, includeInactive)` 或 `SceneObjectQuery.FindInSubScenes<T>(subSceneLeases)`。它们只在指定场景（或指定子场景列表）的根对象树中执行 `GetComponentsInChildren`。业务代码不使用全局 `FindAnyObjectByType` 定位场景宿主对象，避免在切换过程中误拿到未卸载旧场景或常驻场景里的同名实例。场景内若存在多余的 `AudioListener`，生命周期会将其禁用，避免与常驻主相机的 `AudioListener` 同时存在。

### 4.7 光照管理与 LightingPreset

项目使用 URP，`SceneFlow` 在每次切换提交时把常驻场景 `CycloneGames.PersistentScene` 设为 Active Scene。`RenderSettings`（天空盒、环境光、雾、默认反射、`RenderSettings.sun`）只读取 Active Scene 的值，因此由 `LightingService` 统一写入；各业务场景 Lighting 面板中的环境参数不会直接驱动运行时画面。

`Light` 组件在任意已加载且激活的场景中都能照明。局部点光、聚光、探针和局部 `Volume` 可直接放在 SubScene 中，随场景租约加载和卸载。全局方向光由 `LightingService` 的方向光池提供，SubScene 中不要另放方向光（会与池内灯光叠加并绕过档位上限）。`LightingService` 只修改池内 `Light` 组件，不修改场景对象上的 `Light`。

组件职责：

- `LightingPreset`（非密封 `ScriptableObject`，命名空间 `GameJam.Rendering`）：纯数据资产，不引用场景对象，可在多个场景和覆盖项之间共享。字段包含 `directionalLights` 方向光列表（每项含 `label, enabled, color, intensity, eulerAngles, shadows, shadowStrength, useColorTemperature, colorTemperature, renderingLayerMask`）、`skyboxMaterial`、环境光字段（`ambientMode` 及颜色、`ambientIntensity`，后者只对 `Skybox` 模式生效）、反射字段（`defaultReflectionMode`、`reflectionIntensity`）、雾字段（`fogEnabled, fogColor, fogMode, fogDensity, fogStartDistance, fogEndDistance`）和 Volume 字段（`volumeProfile, volumeWeight, volumePriority`）。虚方法 `CreateValues()` 用于生成运行时快照。
- `LightingPresetValues`（非密封 class）：可变快照，`Lights` 为扁平 `DirectionalLightParams[]` 值类型数组，有效条数记录在 `LightCount`。`PopulateFromPreset`、`CaptureFromLive`、`LerpFrom`、`ApplyTo` 全部原地修改字段和数组。旋转用四元数 Slerp，插值系数由服务传入 SmoothStep 后的 `t * t * (3 - 2 * t)`。灯的开关按有效强度过渡（关闭视为强度 0），两个不同的 `VolumeProfile` 按权重交叉淡入淡出；材质和枚举引用在 `t = 0.5` 切换。
- `LightingPerformanceLimits`（`readonly struct`）与 `LightingApplyContext`：上限结构含 `MaxEnabledDirectionalLights`、`ForceDisableShadows`、`ApplyVolumeProfile`、`AllowDynamicGIUpdate` 四个只读字段，按值传递且不装箱。上限只在 `ApplyTo` 写入时生效，不修改预设资产也不重新加载资源。`MaxEnabledDirectionalLights` 作为预算只扣在开启的灯上；预算耗尽或关闭的池槽位仅在 `light.enabled` 为 `true` 时写 `false`，并跳过其余属性写入。`LightingApplyContext` 持有复用的 `Light[] Pool`、`PoolCount`、全局 `Volume` 和 `Limits`，`EnsurePoolCapacity` 只在容量不足时对数组倍增扩容。
- `LightingPerformanceSettings`（`ScriptableObject`）：把 `QualitySettings` 档位索引映射到内联 `LightingTierProfile`（`tierName, maxEnabledDirectionalLights, shadowPolicy, applyVolumeProfile, allowDynamicGIUpdate`），另配 `fallbackProfile` 处理未映射索引。`LightingService` 启动时按固定地址 `DefaultAssetLocation`（`Assets/GameJam/LiveContent/Config/Lighting/LightingPerformanceSettings.asset`）通过其 `GameAssetScope` 加载一次。加载失败会记录警告，改用 `CreateFallbackInstance()` 的内置默认映射，该自建实例在服务 `Dispose` 时销毁。资产移动或重命名导致固定地址不可用时同样回退到内置默认映射。
- `LightingService`（实现 `ILightingService`）：由 `GameRuntime.InitializeAsync` 通过 `await LightingService.CreateAsync(AssetPackage, _environment.RootHost, _graphicsSettingService, ct)` 创建。根对象 `[LightingService]` 经 `SceneRootHost.TryRegister` 迁入常驻场景（失败时退回 `DontDestroyOnLoad`）。方向光池初始 4 盏且只增不减，创建时挂载 URP `GetUniversalAdditionalLightData()`。全局 `Volume` 设置 `isGlobal = true`，只写 `sharedProfile`，不调用会克隆 `VolumeProfile` 的 `profile` getter。预设快照按 Addressables `location` 缓存在 `_presetCache`（`StringComparer.Ordinal`，平均 O(1) 查表），资源句柄由专属 `GameAssetScope`（bucket 为 `"Lighting"`）持有至服务销毁。
- `SceneLightingContext`（MonoBehaviour）：放在灯光 SubScene（或主场景）根对象上的标记组件，只序列化 `preset`（`AssetRef<LightingPreset>`）和 `blendDurationSeconds`，没有任何 MonoBehaviour 生命周期方法。`StreamingSceneLifecycleBase` 在 `ApplySceneLightingAsync` 中按 `subSceneIDs` 加载顺序先查子场景、再查主场景，取第一个匹配组件；`ClearScenePresetAsync` 在清理阶段第 2 步以 `this` 为 owner 调用。同一组挂载子场景中只能放一个 `SceneLightingContext`，否则生效结果取决于子场景顺序。

默认画质档位映射：

- `0 Performant`（`Low (Performant)`）：最多 1 盏方向光，`ForceDisableShadows`，`applyVolumeProfile = false`，`allowDynamicGIUpdate = false`。`Performant_PipelineAsset.asset` 中 `mainLightRenderingMode` 为 `Disabled`（URP `GetMainLightIndex` 返回 `-1`，无主光通道），附加光为 `PerVertex` 且 `maxAdditionalLightsCount = 4`，主光与附加光阴影均关闭。预设方向光经逐顶点附加光照明。
- `1 Balanced`（`Medium (Balanced)`）：最多 2 盏方向光（1 主光 + 1 附加光），`UsePreset`，`applyVolumeProfile = true`，`allowDynamicGIUpdate = true`。`Balanced_PipelineAsset.asset` 主光为 `PerPixel`（支持阴影、分辨率 1024、不支持软阴影，因此按硬阴影渲染），附加光为 `PerPixel` 且 `maxAdditionalLightsCount = 1`。
- `2 High Fidelity`（`High (High Fidelity)`）：最多 3 盏方向光（1 主光 + 2 附加光），`UsePreset`，`applyVolumeProfile = true`，`allowDynamicGIUpdate = true`。`High Fidelity_PipelineAsset.asset` 主光为 `PerPixel`（阴影分辨率 2048、支持软阴影），附加光为 `PerPixel` 且 `maxAdditionalLightsCount = 2`。未在 `qualityBindings` 中映射的画质索引使用 `fallbackProfile`（默认 `High Fallback`：最多 3 盏灯，`UsePreset`，Volume 与环境光更新开启）。

URP 对每个对象只计算预算内的附加光。超出该预算的灯仍参与剔除和 `VisibleLight` 数组组装，但不参与该物体着色，因此上限应与 `1 + maxAdditionalLightsCount`（主光非 `PerPixel` 时按 `maxAdditionalLightsCount`）对齐。`LightingPerformanceSettingsEditor` 通过 `QualitySettings.GetRenderPipelineAssetAt` 读取各绑定对应画质档的 URP 资产，显示有效容量并在 `Max Directional Lights` 超出时给出警告，同时提示重复 `qualityLevel`、未映射档位和资产不在默认加载路径的问题。

内置预设资产（位于 `Assets/GameJam/LiveContent/Config/Lighting/`）：

- `Preset_Daylight.asset`：1 盏主方向光 `Key Light`（强度 `1`、欧拉角 `(50, -30, 0)`、`Soft` 阴影、`shadowStrength` 为 `0.85`），天空盒 `Skybox_Daylight.mat`，`Skybox` 环境光（强度 `1`），反射模式 `Skybox`，雾关闭，`volumeProfile` 指向 `Assets/DefaultVolumeProfile.asset`（各组件参数均为中性默认值）。
- `Preset_NightMoon.asset`：2 盏方向光（`Moon Key` 强度 `0.45`、色温 `9500K`、`Soft` 阴影；`Moon Rim Fill` 强度 `0.2`、关阴影），天空盒 `Skybox_NightMoon.mat`（低曝光深蓝程序天空、关闭太阳盘），`Trilight` 环境光（颜色固定，不依赖天空盒曝光），蓝色指数平方雾（密度 `0.015`）。

两个预设的天空盒都引用项目内材质而不是 Unity 内置共享的 `Default-Skybox`。`Skybox_Daylight.mat` 与 `Skybox_NightMoon.mat` 可独立编辑参数，也不会因共用同一材质导致切换预设时天空不变。在 `Balanced` 档位中 `Preset_NightMoon` 的第 2 盏灯可以生效；切到 `Performant` 后预算限制为 1 盏，只保留 `Moon Key`。

内存与线程策略：

- 快照复用：每个已加载的 Addressables 位置对应一个缓存项 `PresetCacheEntry`，含 `Values`（调用 `preset.CreateValues()` 创建一次）和 `Scratch`、`LiveStart`（调用 `Values.CreateCompatibleInstance()` 各创建一次）。三个实例的运行时类型一致，子类自定义数组也随之分配三份并长期复用。过渡开始时执行一次 `LiveStart.CaptureFromLive(_applyContext)`，过渡中每帧执行 `Scratch.LerpFrom(entry.LiveStart, entry.Values, smooth)` 和 `Scratch.ApplyTo(_applyContext)`，不改写 `Values` 本身。
- GC 分配边界：在数组已完成预热扩容且子类按契约原地写入的前提下，基类实现中稳态和逐帧插值的托管堆分配为 0，过渡热路径不使用 LINQ、Lambda 闭包、字符串拼接或装箱。覆盖栈条目 `OverrideEntry` 存入 `Stack<OverrideEntry>` 回收池复用，只在首次达到更高并发覆盖数时新建实例。每次启动非零时长过渡会创建 1 个链接的 `CancellationTokenSource` 并在 `finally` 中 `Dispose`；新 `location` 首次加载会创建 Addressables 资源句柄（句柄随后缓存在 `GameAssetScope` 中，不重复加载）；`EnsureLightCapacity` 与 `EnsurePoolCapacity` 只在超过现有数组长度时调用 `Array.Resize`。
- 线程归属：快照采集、插值和写入全部在主线程执行，不使用锁、Worker 线程或 Job System。`RenderSettings`、`Light`、`Volume` 属性和 `DynamicGI.UpdateEnvironment()` 都是只能主线程访问的 Unity API。资源的异步加载交给 Addressables 句柄执行，主线程帧循环只对已缓存快照做计算与写入。
- 遍历与原生写入：方向光参数以值类型内联存储在 `Lights` 一维数组中，数组长度只增不减。`ApplyTo` 按 `i < min(PoolCount, Pool.Length)` 顺序遍历（时间复杂度 O(`PoolCount`)），关闭或超预算槽位在首次属性判断后退出。开启的灯直接写入 `color`、`intensity`、`transform.rotation`、`shadowStrength`；`enabled`、`shadows`、`useColorTemperature`、`renderingLayerMask` 和 Volume 的 `sharedProfile`、`priority`、`weight` 只在值变化时写入。

画质联动与运行规则：

- 画质变更检测：服务订阅 `IGraphicsSettingService.OnSettingsApplied`，并运行每 0.5 秒一次的 `UniTask.Delay(500, true, ...)` 检查（使用不缩放时间）。轮询比较 `QualitySettings.GetQualityLevel()` 的整数结果，用于覆盖 `GraphicsSettingService.SetQualityLevel` 不触发 `OnSettingsApplied` 的情况。只有档位索引或计算出的 `LightingPerformanceLimits` 发生变化时，服务才更新 `_applyContext.Limits` 并重应用当前 `_activeValues` 快照。该操作不重置过渡计时 `elapsed`，也不重新加载 Addressables 资源。
- 主动刷新与状态查询：调用 `ILightingService.RefreshPerformanceTier()` 可立即按当前 `QualitySettings` 档位检查并应用上限。只读属性 `ActiveTierName` 返回当前档位名称（`LightingTierProfile.TierName`），`CurrentLimits` 返回当前生效的 `LightingPerformanceLimits` 值结构，可用于设置界面或调试显示。
- 环境光照更新：`DynamicGI.UpdateEnvironment()` 用于刷新天空盒对应的环境环境光探针数据，不是烘焙光照贴图。服务只在初始化、立即应用（`duration <= 0.0001f`）、过渡完成或 `Skybox` 材质引用变化时调用它，逐帧插值中不重复调用。当 `allowDynamicGIUpdate = false` 时跳过调用；若期间天空盒发生变化则记录 `_environmentDirty`，切回允许环境更新的档位后补调一次。
- 生效优先级与覆盖栈：当前生效目标按优先级取覆盖栈栈顶、当前场景预设、启动基线 `_baselineEntry`。`_baselineEntry` 在服务初始化时用 `CaptureFromLive` 采集当时的 `RenderSettings`（池灯全部处于关闭状态），并将 `SunReference` 记录为当时的 `RenderSettings.sun`。`PushOverrideAsync(overrideID, presetRef, duration, ct)` 先移除同名 key 的旧项，再把新预设压入栈顶；`RemoveOverrideAsync(overrideID, duration, ct)` 移除所有同名 key。过渡计时使用 `Time.unscaledDeltaTime`，`timeScale = 0` 时照常推进。
- 过渡取消与取代：过渡使用链接调用方 `cancellationToken` 与服务 `_lifetimeCts.Token` 的 `CancellationTokenSource`。捕获过滤条件为 `!callerToken.IsCancellationRequested || _disposed`：旧过渡被新请求取代或服务销毁导致取消时，异常在内部捕获，该方法正常返回，由最新生效目标接管光照。只有调用方自己传入的令牌被取消（且服务未销毁）时，`OperationCanceledException` 才抛给调用方。
- 停机释放：`LightingService.Dispose()` 在 `GameRuntime.DisposeOwnedObjectsSync` 中也会被调用。执行顺序为取消事件订阅与 `_lifetimeCts`、按 `Unrestricted` 上限把 `_baselineEntry.Values` 写回 `RenderSettings` 和池灯、从 `RootHost` 解绑并销毁 `[LightingService]` 根对象、`GameAssetScope.Dispose()` 释放全部预设和设置句柄；若启动时自建了回退用的 `LightingPerformanceSettings` 实例则一并销毁。
- 接口访问路径：`ILightingService` 通过 `IGameContext.Lighting` 暴露。场景生命周期内使用 `Context.Lighting`；继承 `GameJamUIWindow` 的窗口内使用 `GameContext.Lighting`；其他持有 `IGameContext` 的对象直接读 `.Lighting`；无法注入上下文的场景 MonoBehaviour 使用 `GameRuntimeBridge.TryGet(out IGameContext context)` 后读取 `context.Lighting`。

子类扩展契约：

1. `LightingPreset` 子类：声明 `[SerializeField]` 私有字段并提供公开只读属性，重写 `CreateValues()` 返回子类快照实例并调用 `values.PopulateFromPreset(this)`。不要在场景 MonoBehaviour 中自行修改 `RenderSettings`。
2. `LightingPresetValues` 子类：重写 `CreateCompatibleInstance()` 返回同类型实例；重写 `PopulateFromPreset`（调用 `base` 后从预设属性拷入自定义字段）；重写 `CaptureFromLive`（调用 `base` 后读取可观测状态，无法从全局状态读回的自定义字段重置为默认值，保证过渡回基线时结果确定）；重写 `LerpFrom`（调用 `base` 后把自定义字段插值结果写入 `this`）；重写 `ApplyTo`（调用 `base` 后应用自定义字段）。自定义数组在构造或倍增扩容辅助方法中分配，禁止每帧 `new`。
3. Inspector 扩展：`LightingPresetEditor` 声明了 `[CustomEditor(typeof(LightingPreset), true)]` 且非密封，`LightingPreset` 及其子类默认可直接使用它（其中 `CreatePreviewValues` 默认调用 `preset.CreateValues()`，多态快照会自动用于 Scene 视图预览）。子类需要编辑新增序列化字段时，新建带 `[CustomEditor(typeof(YourPreset), true)]` 的 `LightingPresetEditor` 子类，重写 `CacheProperties()`（先调 `base`，再用 `serializedObject.FindProperty` 缓存字段）和 `DrawExtraSections()`（先调 `base`，再用 `EditorGUILayout.PropertyField` 绘制），或按模块重写 `DrawDirectionalLightsSection`、`DrawSkyAndAmbientSection`、`DrawFogSection`、`DrawVolumeSection` 等虚方法。

下面示例为预设增加环境光倍率字段。预设资产本身不被改写，倍率只在写入 `RenderSettings` 时叠加：

```csharp

using UnityEngine;
using GameJam.Rendering;

[CreateAssetMenu(fileName = "LightingPreset_Overcast", menuName = "GameJam/Lighting/Custom/Overcast Preset")]
public sealed class OvercastLightingPreset : LightingPreset
{
    [SerializeField, Range(0.5f, 2f)] private float ambientBoost = 1.15f;

    public float AmbientBoost => ambientBoost;

    public override LightingPresetValues CreateValues()
    {
        var values = new OvercastLightingPresetValues();
        values.PopulateFromPreset(this);
        return values;
    }
}

public sealed class OvercastLightingPresetValues : LightingPresetValues
{
    public float AmbientBoost = 1f;

    public override LightingPresetValues CreateCompatibleInstance()
    {
        return new OvercastLightingPresetValues();
    }

    public override void PopulateFromPreset(LightingPreset preset)
    {
        base.PopulateFromPreset(preset);
        var custom = preset as OvercastLightingPreset;
        AmbientBoost = custom != null ? custom.AmbientBoost : 1f;
    }

    public override void CaptureFromLive(LightingApplyContext ctx)
    {
        base.CaptureFromLive(ctx);
        AmbientBoost = 1f;
    }

    public override void LerpFrom(LightingPresetValues start, LightingPresetValues target, float t)
    {
        base.LerpFrom(start, target, t);
        t = Mathf.Clamp01(t);
        float a = ((OvercastLightingPresetValues)start).AmbientBoost;
        float b = ((OvercastLightingPresetValues)target).AmbientBoost;
        AmbientBoost = Mathf.Lerp(a, b, t);
    }

    public override void ApplyTo(LightingApplyContext ctx)
    {
        base.ApplyTo(ctx);
        RenderSettings.ambientIntensity = AmbientIntensity * AmbientBoost;
    }
}

```

示例中 `LerpFrom` 的 `start` 与 `target` 分别是服务同一缓存项里的 `LiveStart` 与 `Values`；由服务构造规则可知它们与 `Values` 同为 `OvercastLightingPresetValues` 实例，因此向下转型安全。基线快照本身属于基类 `LightingPresetValues`，过渡回基线时执行的是基类 `LerpFrom`，不会进入子类的转型逻辑。

新增与调整光照的操作步骤：

1. 新建预设资产：在 `Assets/GameJam/LiveContent/Config/Lighting/` 下使用菜单 `Create > GameJam > Lighting > Lighting Preset` 创建 `LightingPreset`。该目录属于 Addressables `GameJam` 分组的文件夹条目，资产路径即运行时地址，移动或重命名文件时地址由 Addressables 同步更新。天空盒和环境光在 `Sky, Ambient & Reflections` 分节配置，建议在本目录内新建独立的 `Skybox/Procedural` 材质，不直接修改内置 `Default-Skybox`。
2. 编辑方向光列表：在 `Directional Lights` 分节点击 `+ Add Light` 添加方向光，每盏灯在独立卡片中配置 `Label`、`Enabled`、`Color`、`Intensity`、`Rotation`、`Shadows`（非 `None` 时显示 `Shadow Strength`）、`Use Color Temperature`（开启时显示 `Color Temperature (K)`）和 `Rendering Layer Mask`（位掩码，`1` 表示第 0 层，默认 `1`；`0` 表示不影响任何层）。卡片顶部的 `Up`、`Down`、`Remove` 调整顺序或删除，`Single Key Light` 重置为单盏默认主光（支持 Undo）。池槽位顺序由列表顺序决定：在档位预算内第一盏启用的灯写入 `RenderSettings.sun`，作为 URP 主光；其余启用的灯作为附加方向光。
3. 在 Scene 视图预览：点击 Inspector 工具栏的 `Preview`，服务外的预览光池与全局 `Volume` 会按当前预设生效。预览使用 `LightingPerformanceLimits.Unrestricted`（不按画质档位削减灯数），但仍受当前 Editor 画质档绑定的 URP 管线资产限制（例如 `Performant` 管线主光模式为 `Disabled` 时，主光通道仍不生效）。修改字段后预览实时更新，也可点 `Refresh` 手动重应用；点击 `Stop & Restore` 或关闭 Inspector 会销毁预览对象并还原进入预览前的 `RenderSettings`。
4. 绑定到场景 SubScene：在灯光 SubScene（内置为 `gameplay.lighting` 对应的 `Scene_Gameplay_Light.unity`）根对象上添加 `SceneLightingContext`，在 `Lighting Preset` 对象框中选择预设资产。Inspector 会自动把 `m_GUID` 和 `m_Location` 同步为 Addressables 地址（通过 `FindAssetEntry(guid, true)` 查询，包含文件夹隐式地址），并在只读的 `Runtime Address` 行显示。`Lighting Blend Duration` 对应 `blendDurationSeconds`（秒，最小 `0`），控制进入场景时在遮罩下插值到预设的时长；`0` 表示立即生效。不要另填地址文本，留空 `Lighting Preset` 时 `ApplySceneLightingAsync` 直接跳过。
5. 挂载子场景：打开 `GameBootstrapConfig.asset`，在 `Scene Flow` 下找到父场景路由（如 `gameplay`）的 `SubScene IDs` 列表。每行是只包含启用且 `Is SubScene = true` 路由的下拉框，右侧 `-` 按钮移除该行；点击 `SubScene IDs` 右侧的 `+ Add` 按钮会自动追加下一个未挂载的可用子场景路由。当前默认 `gameplay` 的 `SubScene IDs` 依次为 `gameplay.terrain`（地形场景）、`gameplay.proto`（功能测试场景）、`gameplay.lighting`（光照场景）。挂载列表中的子场景路由必须保持 `Is Enabled` 勾选，否则校验器会报 `missing or disabled` 错误；要临时停用挂载应从列表移除该 ID，而不是取消勾选 `Is Enabled`。
6. 调整画质档位上限：编辑 `Assets/GameJam/LiveContent/Config/Lighting/LightingPerformanceSettings.asset`。在 `Quality Level Bindings` 中用 `Quality Level` 下拉框选择 `QualitySettings` 档位索引并设置 `Max Directional Lights`、`Shadow Policy`（`UsePreset` 或 `ForceDisableShadows`）、`Apply Volume Profile` 和 `Allow DynamicGI Update`；`Fallback Profile` 用于未绑定的画质索引。点击 `Reset To Project Defaults` 可恢复项目默认的三档 1/2/3 映射（支持 `Ctrl+Z` 撤销）。用 `Create > GameJam > Lighting > Lighting Performance Settings` 在其他目录新建的同名资产不会被自动加载。
7. 不使用灯光 SubScene 的场景：在该场景的生命周期代码中持有 `AssetRef<LightingPreset>`，在 `OnInitializeSceneAsync` 中调用 `await Context.Lighting.SetScenePresetAsync(presetRef, this, duration, cancellationToken)`。`owner` 参数固定传入生命周期实例 `this`，基类在清理阶段第 2 步会用同一个 `this` 自动清除；重复手动调用 `ClearScenePresetAsync(this, ...)` 也是幂等的。

运行时临时覆盖与原型场景光照测试：

洞窟、室内、天气或剧情演出需要临时改变光照时，使用覆盖栈接口 `PushOverrideAsync` 与 `RemoveOverrideAsync`，不需要改动场景里的 `SceneLightingContext`。预设引用 `presetRef` 可由业务配置的 `[SerializeField] AssetRef<LightingPreset>` 字段传入，也可在调用处用 `new AssetRef<LightingPreset>(location)` 构造（`location` 为预设资产的 Addressables 地址）。示例中的 `context` 为生命周期或窗口持有的 `IGameContext`：

```csharp

using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Rendering;
using GameJam.Runtime;

public static class LightingOverrideExample
{
    private const string CaveKey = "cave";

    public static UniTask EnterCaveAsync(
        IGameContext context, AssetRef<LightingPreset> presetRef, CancellationToken ct)
    {
        return context.Lighting.PushOverrideAsync(CaveKey, presetRef, 0.8f, ct);
    }

    public static UniTask ExitCaveAsync(IGameContext context, CancellationToken ct)
    {
        return context.Lighting.RemoveOverrideAsync(CaveKey, 0.8f, ct);
    }
}

```

不同系统使用不同的 `overrideID` 常量（例如 `"weather"`、`"cutscene"`），避免互相覆盖；同一系统重复用同一个 key 压栈只会更新栈顶。若用示例中的 `"cave"` key 传入夜景或自定义洞穴预设进行过渡测试，确认 `LightingPerformanceSettings` 对应档位允许预算内的灯数生效。

`gameplay.proto` 是挂在 `gameplay` 下的测试子场景，进入 `gameplay` 时已经共享 `gameplay.lighting` 提供的全局光照，因此 Proto 场景里不需要放方向光。在 Proto 中测试功能时：测试局部照明可直接放置点光或聚光（注意 `Balanced` 档 URP 每物体附加光上限为 1）；测试不同预设可在 Editor 打开预设 Inspector 点 `Preview`，或在运行时代码中用专属 key 调用 `PushOverrideAsync`，测试结束时调用 `RemoveOverrideAsync` 恢复当前场景光照。
## 5. 转场遮罩

`GameSceneTransitionPresenter` 实现 `ISceneTransitionPresenter` 接口，负责转场遮罩的显示、揭开、进度展示和输入锁定：

- 初始化阶段通过 `GameAssetScope` 实例化 `simpleTransitionPrefab` 和 `gridWipeTransitionPrefab` 两个 Prefab，挂在常驻场景的 `[SceneTransitions]` 根节点下，实例名整理为 `Transition_Simple` 和 `GridWipeTransition`，初始化后两者均设为未激活状态。
- 转场样式由 `SceneTransitionStyle` 枚举指定，包含 `Default`、`None`、`Simple`、`GridWipe` 四种取值。`Default` 由 `GameSceneTransitionPresenter` 按路由的 `transitionStyle` 解析（路由未指定时默认回退为 `Simple`）；调用 `SwitchToAsync` 或 `StartGameAsync` 时传入非 `Default` 的样式可以覆盖该次切换的遮罩样式。`None` 表示不显示遮罩，仅清理上一次可能残留的遮罩状态。
- `ShowAsync` 先重置目标样式的视觉状态并激活对应实例，随后在开始遮盖动画之前就设置 `_coverShown = true` 并获取 `BlockInputScope` 锁定玩家输入。这样在遮盖动画执行中发生取消或异常时，清理逻辑能够立即找到并释放输入锁。
- `HideAsync` 和 `RecoverAsync` 都进入同一个内部揭开流程，揭开动画使用 `CancellationToken.None` 播放以避免被外部取消令牌打断在半透明状态。揭开动画自身的异常会被捕获并记录警告，不会影响一次已经完成的场景切换结果。`finally` 块中固定执行 `ForceClearCoverVisuals()` 复位透明度或遮罩进度、停用两个遮罩 GameObject 并释放输入锁。
- `ReportProgress` 只在遮罩显示期间更新对应 Presenter 的进度条和百分比文本。

遮罩排序契约：UIFramework 的所有 Layer 和窗口都设置 `overrideSorting = false`、`sortingOrder = 0`，窗口之间的前后顺序由 `UIRoot` 的层级结构决定（包括全屏视频窗口 `FullScreenMovie`）。因此转场遮罩必须是 `sortingOrder > 0` 的根 Canvas 才能盖在业务 UI 之上。Simple 和 GridWipe 互斥使用，由 Presenter 统一写入 `GameBootstrapConfig.transitionSortingOrder`（默认 `9000`），两个 Prefab 的 `m_SortingOrder` 也设为相同值用于编辑态预览。

合法取值范围是 `0 < transitionSortingOrder < 10000`：

- 下限 `> 0` 保证遮罩高于全部业务窗口和视频窗口。
- 上限 `< 10000` 保证遮罩低于调试面板（`IngameDebugConsole` 为 `10000`，`DebugSheetCanvas` 为 `10001`），以便在转场或加载卡住时仍能调出调试日志面板。

## 6. 失败处理与恢复

`IGameFlow.SwitchToAsync` 返回 `SceneFlow` 的原始 `SceneTransitionResult`，不做排队或吞掉错误码：

- 返回 `ConcurrentTransition` 表示已有切换正在执行或目标与当前场景相同。`UIWindowTitle`、`UIWindowInGameMenu`、`UIWindowGameOver` 等按钮内部有防重入标记，在切换失败时会恢复按钮可交互状态。
- 返回 `Failed`（提交阶段失败）时，`SceneFlow` 已经卸载失败的目标场景、激活常驻场景并调用 `RecoverAsync` 恢复遮罩，`CurrentStreamingSceneID` 被清空。
- 如果发生上述无 StreamingScene 残留的失败，且本次调用允许自动恢复（`allowFallbackToTitle` 默认为 `true`）、目标不是 Title、应用未在停机，`GameFlowService` 会自动以 `Simple` 遮罩发起一次到 `TitleSceneID` 的恢复切换。内部递归调用会把 `allowFallbackToTitle` 设为 `false`，确保 Title 自身加载失败时不会陷入无限重试。
- 自动恢复后返回给原调用方的 `SceneTransitionResult` 仍是第一次失败的结果对象，方便调用方记录错误原因。

## 7. 资源流程与内存回收

### 7.1 资源作用域 GameAssetScope

`GameAssetScope`（接口 `IGameAssetScope`）用于管理一组共享生命周期的一组资源：

- `LoadAsync<T>(...)` 通过 `AssetBucketScope` 携带本作用域的 bucket、tag 和 owner 标签加载资源，返回 `IAssetHandle<T>` 并记录在列表中。调用方使用句柄的 `.Asset` 值，不需要再单独 `Dispose` 该句柄，句柄由作用域统一释放。
- `InstantiateAsync(...)` 加载 Prefab 并调用 `IAssetPackage.InstantiateAsync` 获得 `IInstantiateHandle`（由资源 Provider 的实例句柄负责同时销毁实例 GameObject 并释放 Provider 引用），句柄同样记录在列表中。
- `Dispose()` 幂等执行三步：先按逆序 `Dispose` 所有 `IInstantiateHandle` 销毁实例，再按逆序 `Dispose` 所有 `IAssetHandle` 释放资源引用，最后调用 `Bucket.ClearHierarchy()` 只清理本 bucket 前缀下引用计数为 0 的闲置缓存，不影响其他正在使用中的句柄。

使用场景：

- 流式场景的资源预加载和场景内动态加载使用生命周期自带的 `AssetScope`（`StreamingSceneLifecycleBase.AssetScope`），场景退出时自动释放。
- 跨场景常驻的应用级资源使用 `IGameContext.AppAssets`。
- 业务模块自己的资源包使用 `IGameContext.CreateAssetScope(bucket, tag, owner)` 创建独立作用域并在模块关闭时释放。

### 7.2 窗口资源与配置路径

窗口资源由 `UIService` 配合 `AssetManagementUIWindowAssetProvider` 和 `GameUIConfigurationPathBuilder` 加载：

- 窗口的 `UIWindowConfiguration` 中 Prefab 引用使用 `AssetReference`（Addressables）模式。
- 默认情况下，窗口配置资产按约定路径 `Assets/GameJam/LiveContent/Prefabs/UI/Window/{windowID}_Config.asset` 查找，其中 `{windowID}` 与 `UIWindowName` 中的字符串一致（如 `UIWindowTitle`、`UIWindowHUD`）。
- 如果配置文件放在其他目录，在 `GameBootstrapConfig.uiWindowLocationOverrides` 中添加一项，填写 `windowID` 和配置资产地址 `configurationLocation`。窗口对应的 Prefab 本身需要加入 Addressables。
- 窗口关闭后，其 Prefab 和配置句柄被释放。闲置的 AssetBundle 或资源缓存由缓存保留调度器按时间策略清理，或在下一次场景切换的闲置清理中释放。

### 7.3 场景切换时的内存回收

`GameSceneMemoryReclaim` 在每次流式场景切换的 `SceneFlow` 回收阶段执行：

- 每次切换都调用 `TrimIdleCache(AssetCacheRetentionPolicy.EvictAllIdle)`，清理所有引用计数为 0 的闲置资源句柄。
- 每累计切换 `GameBootstrapConfig.reclaimUnusedAssetsEveryTransitions` 次（默认 8 次），或者外部显式调用 `RequestReclaim()` 后，执行一次 `Resources.UnloadUnusedAssets` 释放底层未引用资产。避免每次切换都运行耗时的全量未用资源扫描。

## 8. UI 流程与窗口规则

### 8.1 IGameUIService 与作用域

`GameUIService` 实现 `IGameUIService` 接口（`GameContext.UI` 属性）。窗口归属由 `UIScope` 管理，每个窗口同一时刻最多归属一个 `GameUIScope`。`GameUIService` 内部维护 `windowID -> 所属作用域` 映射表，`CloseAsync` 和 `NavigateBackAsync` 关闭窗口时同步清除归属记录：

- `OpenAsync(string windowID, object context = null, string openerID = null, CancellationToken cancellationToken = default)`：打开窗口。如果窗口已完成打开且未开始关闭（`IUIService.TryGetWindow` 只返回已完成提交的窗口），直接复用现有实例、恢复可见性；若它是 `GameJamUIWindow`，还会调用一次 `OnReuseWithContext(context)`。复用不改变窗口原有的作用域归属。若同名窗口仍在异步加载中，请求进入底层 `IUIService.OpenAsync`：仅当 `openerID` 与 `context` 引用和在途请求一致时合并等待，否则底层抛出 `InvalidOperationException`。
- `CloseAsync(string windowID, ChildClosePolicy childPolicy = ChildClosePolicy.Cascade, CancellationToken cancellationToken = default)`：关闭窗口，默认以 `ChildClosePolicy.Cascade` 连带关闭子孙窗口（需要保留子窗口转挂时显式传 `Reparent` 或 `Detach`），并在 `finally` 中清理该窗口的作用域归属记录。`IGameUIService`、`IGameUIScope` 和 `GameJamUIWindow.CloseSelfAsync` 的默认关闭策略均为 `Cascade`，避免面板关闭时把它上面弹出的确认框留在屏幕上。
- `TryGetWindow(string windowID, out UIWindow window)`：查询当前已完成打开的窗口实例。
- `NavigateBackAsync(CancellationToken cancellationToken = default)`：处理返回操作。候选窗口必须处于 `Open` 状态、请求可见，且 `SupportsBack` 不为 `false`。查找顺序为：`UIWindowInputFocus` 栈顶的候选窗口 -> 当前导航栈中的候选窗口 -> 按 UI 层级顺序找到的最上层候选窗口。目标窗口实现 `IGameBackHandler` 时先调用 `HandleBack()`，返回 `true` 表示已自行处理（例如确认框执行取消回调）；否则调用 `GameUIService.CloseAsync` 以 `Cascade` 关闭。
- `OpenConfirmationAsync(ConfirmationRequest request, string windowID = null, CancellationToken cancellationToken = default)`：打开两步确认框。`ConfirmationRequest` 构造函数为 `new ConfirmationRequest(string contentLocalizationKey, Action onConfirm, Action onCancel = null)`，第一个参数是本地化文本键。该方法只把 `request` 作为 `context` 传给一次 `OpenAsync`。确认框首次打开时在 `OnOpening` 中从 `OpenInfo` 读取请求；窗口已打开时复用则由 `OnReuseWithContext` 调用 `SetRequest` 更新文案和回调。
- `CreateScope(string scopeID)`：创建一个非场景的普通 `IGameUIScope`，适合按功能模块成批管理弹窗。通过 `scope.OpenAsync` 新打开的窗口只归属该 `scope`，不会同时记入当前场景作用域。调用 `scope.CloseAllAsync()` 或 `scope.Dispose()` 时按打开逆序以 `Cascade` 关闭这些窗口；已经打开的窗口经 `scope.OpenAsync` 复用时不会被 `scope` 收养。`scope.Dispose()` 先把 `IsDisposed` 置为 `true` 并解除与服务的关联，再发起关闭，重复调用无副作用。

作用域类型与 `CloseOnSceneExit` 的对应规则：

- 场景 `UIScope`：`StreamingSceneLifecycleBase` 在场景初始化时通过 `CreateScope(SceneID)` 创建，再经 `internal` 的 `AttachSceneScope` 附加为 `GameUIService` 的当前场景作用域。通过场景 `UIScope.OpenAsync` 打开的窗口归属该 `UIScope`；在场景激活期间通过 `GameContext.UI.OpenAsync`、`OpenChildAsync` 或 `OpenConfirmationAsync` 打开的窗口，默认也归入当前场景作用域。离开场景时由 `UIScope` 统一关闭，生命周期类不需要维护窗口名单，也不要重写 `OnExitSceneAsync` 去关窗口列表。
- 跨场景窗口：声明 `CloseOnSceneExit => false`（重写 `GameJamUIWindow.CloseOnSceneExit` 虚属性，或在直接继承 `UIWindow` 的窗口上实现 `IGameWindowPolicy`）的窗口不进入任何场景作用域。即使通过场景 `UIScope.OpenAsync` 打开，它也不会随场景退出关闭。它只被显式 `CloseAsync`、非场景的功能模块 `UIScope` 或停机流程关闭。
- 迟到窗口与取消保护：打开开始时记录候选作用域。若加载完成时所属场景作用域已解绑（场景退出）或已销毁，服务会主动关闭该窗口并返回 `null`。若调用方的 `cancellationToken` 在加载期间取消，服务先调用底层 `CloseAsync(..., CancellationToken.None)` 关闭底层会话再抛出 `OperationCanceledException`，避免底层窗口在调用方收到取消后仍在后台完成打开。
- 禁用 `isSceneBound`：所有打开请求固定以 `sceneBoundOverride: false` 传给底层 `IUIService`，业务接口不暴露该参数。`SceneFlow` 在转场提交时先把常驻场景设为 Active Scene，若开启 UIFramework 基于 `activeSceneChanged` 的 `IsSceneBound` 自动关窗，底层会早于 `UIScope` 清理关闭或取消窗口。

窗口基类 `GameJamUIWindow` 还提供了两个便捷方法供窗口内部调用：`OpenChildAsync(windowID, context, ct)`（自动把当前窗口作为子窗口的 `openerID` 传入，建立父子导航关系）和 `CloseSelfAsync(childPolicy, ct)`（关闭当前窗口自身）。两者都是 `protected` 方法。

### 8.2 上下文注入时机

`GameWindowContextBinder` 实现 `IUIWindowBinder` 接口，在窗口绑定阶段被调用：

- 调用时机在 `UIWindow.InitializeRuntime` 之后、`OnStartOpen` 和 `OnOpening` 之前。
- Binder 对实现了 `IGameWindowInitializer` 的窗口调用 `Initialize(context, new WindowOpenInfo(window.WindowId, bindingContext.OpenerId, bindingContext.OpenContext, bindingContext.LifetimeToken))`，然后返回 `null`（包允许 Binder 返回 `null` 以不持有额外绑定对象）。
- 因为注入发生在 `Awake` 之后，窗口依赖 `GameContext` 的逻辑不能放在 `Awake` 或 `Start` 中，必须放在 `OnOpening`（或 `OnOpened`）里执行。

### 8.3 窗口编写规范

- 普通业务窗口继承 `GameJamUIWindow`，可直接使用 `GameContext`、`OpenInfo`、`OpenChildAsync` 和 `CloseSelfAsync`。基类会自动管理窗口输入上下文租约：窗口显示时压入输入上下文，隐藏或开始关闭时立即释放。基类同时实现了 `IGameWindowPolicy`（默认 `CloseOnSceneExit => true`、`SupportsBack => true`）和 `OnReuseWithContext` 虚方法。特殊窗口（如需要自定义初始化的 `UIWindowDialogue`、`UIWindowHUD`）直接继承 `UIWindow` 并实现 `IGameWindowInitializer` 接收上下文；直接继承 `UIWindow` 的窗口如需声明不响应返回键，像 `UIWindowHUD` 和 `UIWindowBattleInfo` 一样实现 `IGameWindowPolicy` 并令 `SupportsBack` 返回 `false` 即可。
- 一次性按钮绑定或菜单组件初始化放在 `OnOpening` 中用布尔字段（如 `_viewInitialized`）做一次守卫；每次打开都要重置的状态放在 `OnOpening` 或 `OnOpened` 中。
- 窗口显隐使用 `SetVisible(bool)`，关闭使用 `CloseSelfAsync` 或 `GameContext.UI.CloseAsync`，不要直接调用 `gameObject.SetActive` 绕过窗口生命周期。
- 窗口内嵌的子控件（页面、Item 视图）调用 `GameWindowContextResolver.Resolve(this)` 获取上下文：它会优先沿父级查找已注入 `GameContext` 的窗口，必要时回退到已挂载的 `GameRuntimeBridge`。
- 确认框通过 `OpenConfirmationAsync` 打开。`UIWindowTwoStepConfirmation` 首次打开时从 `OpenInfo.Context` 读取 `ConfirmationRequest`；窗口尚未关闭时再次调用 `OpenConfirmationAsync`，会通过 `OnReuseWithContext` 替换为新请求并重置 `_handled` 标记。确认、取消和返回操作通过 `_handled` 保证只执行一次，先调用 `CloseSelfAsync` 关闭确认框再执行回调。
- 窗口不要调用 `UnblockInput()` 去解除其他模块持有的输入锁计数（例如转场遮罩持有的 `BlockInputScope`）。输入锁必须由申请它的对象通过 `Dispose` 对应作用域来对称释放。
- 由 Unity 或 GameplayFramework 实例化、无法通过构造函数接收 `IGameContext` 的 MonoBehaviour（如 `GameJamPlayerController`、`GameJamPawn`、`YarnSpinnerInputAdapter`、`PromptIconWarmer`、`GameJamEventSystem`）通过 `GameRuntimeBridge.TryGet` 读取上下文。`GameRuntimeBridge` 在 `GameRuntime` 停机释放服务之前解除挂载。

## 9. 调试工具、日志与常驻基础根

### 9.1 常驻基础根

`GameBootstrapConfig.foundationEntries`（类型 `GameFoundationEntry[]`）声明所有需要在应用启动时创建的常驻根 Prefab。`GameFoundationHost` 在 `InitializeAsync` 中对它们做以下处理：

- 先检查每个条目的激活条件：`IsEnabled` 为 `true`，并且当 `RequiresCheat` 为 `true` 时 `CheatRuntimeGate.IsEnabled` 为 `true`，且 `entryID` 非空。未激活的条目会被直接忽略，不会进入拓扑排序。
- 对激活的条目按 `dependsOnIDs`（用逗号或分号分隔多个依赖 ID）做拓扑排序并检测循环依赖。
- 实例化时依次检查依赖 ID 是否已经出现在成功实例化的活跃集合中：
  - 依赖未满足且 `Required` 为 `true` 时，抛出异常使初始化失败。
  - 依赖未满足且 `Required` 为 `false` 时，跳过该条目并记录一条 Warning，不把它加入活跃集合（依赖它的后续可选条目也会因此跳过）。
  - 实例化或迁入常驻场景失败且 `Required` 为 `false` 时，同样记录 Warning 并继续处理后续条目，不阻塞游戏启动。
- 成功实例化的根对象会清理名称中的 `(Clone)` 后缀，并调用 `RootHost.TryRegister` 迁入常驻场景。停机时由 `GameFoundationHost.Dispose` 从 `RootHost` 解绑并通过实例句柄统一销毁。

默认配置的基础根条目如下：

- 常驻必需项（`Required = true`）：`eventsystem`（EventSystem Prefab）、`gamejam_cameramanager`（主相机 Prefab）、`uiframework`（依赖主相机，UI 根 Prefab）、`videoplayer`（视频播放器 Prefab）。
- 可选启动项（`Required = false`）：`startupwarmup`（启动预热 Prefab）。
- 调试工具项（默认 `IsEnabled = true`、`Required = false`、`RequiresCheat = true`）：`fpscounter`（FPS 计数器）、`ingamedebugconsole`（依赖 `eventsystem`）、`debugsheetcanvas`（依赖 `eventsystem`）、`debugsheetmanager`（依赖 `debugsheetcanvas` 和 `ingamedebugconsole`）。它们的 Prefab 位于 `Assets/GameJam/_CHEAT/Prefabs/`。

### 9.2 Cheat 开关与 BuildProfile

`CheatRuntimeGate.IsEnabled` 是运行时判断 `RequiresCheat` 条目的唯一开关，读取脚本宏 `ENABLE_CHEAT`：

- 在 Editor 中：取决于 `ProjectSettings` 的 Scripting Define Symbols。Standalone 和 Android 默认已经配置了 `ENABLE_CHEAT`，因此在 Editor 里点击 Play 默认会创建全部 4 个调试对象。
- 在打包时：由构建流水线按 `BuildProfile` 的 `CheatBuildMode` 字段控制。该枚举有三个取值：`Disabled`（不注入宏，不创建）、`DevelopmentBuilds`（只在 Development 构建中注入宏）、`Enabled`（所有该 Profile 的构建都注入宏）。构建过程在一个事务作用域内修改脚本宏，构建结束后恢复 `ProjectSettings` 原本的值。命令行参数 `--cheat` 和 `--no-cheat` 可以单次覆盖 Profile 的设置。

`GameJam.Cheat.Runtime` 程序集没有配置 `defineConstraints` 条件编译，它在所有构建中都会正常编译，但只有在 `ENABLE_CHEAT` 存在时它的 Prefab 才会被实例化。这样做的好处是关闭 Cheat 时 Prefab 上的脚本引用仍然有效，不会因为程序集未编译而产生缺失脚本组件，Addressables 组也不需要临时移除条目。

`debugsheetmanager` 对应 Prefab 上挂载的 `DebugSheetManager` 把 DebugSheet 首页组织为两个分组入口，而不是把工具按钮直接平铺在首页：

- `System`：打开 `GameJamSystemDebugPage`，下设 `Display`（包含 `Screen` 与 `Quality Settings`）、`System Info` 和 `Application`。
- `Diagnostics`：打开 `GameJamDiagnosticsDebugPage`。各诊断工具通过 `IGameJamDebugEntryContributor` 向该页贡献入口，不再硬编码在根页面上：
  - `In-Game Console`：打开 `IngameDebugConsoleDebugPage` 的页面链接，绑定 foundation 加载的 `DebugLogManager`（若 `DebugLogManager` 不存在则显示提示按钮）。
  - `FPS Counter`：开关控件（Switch），通过 `FpsCounterBridge` 直接读写运行中 `FPSCounter` 组件的可见性。`FPSCounter` Prefab 默认初始为隐藏，因此开关初始为关，且外部修改可见性后重开页面不会出现状态不同步。
  - `Proxima Remote Debug`：仅在安装了 Proxima 包（`ProximaBridge.IsAvailable`）时贡献。
  - `Cheat Ping`：发布一次测试用 Cheat 命令。
  - `Reload Debug Sheet`：刷新所有已打开调试页显示的数据。

如需永久关闭某个调试 Prefab，在 `GameBootstrapConfig.foundationEntries` 中取消勾选对应条目的 `Is Enabled` 即可。

### 9.3 调试日志面板与日志桥接

业务代码写日志使用 `CycloneGames.Logging` 的 `LogChannel`（项目内通用门面为 `GameJamLog.Channel`）。日志后端由 `CycloneGames.Logging.Unity` 在 `BeforeSceneLoad` 阶段自动初始化，业务代码不需要手动调用 `LoggingBootstrap.Initialize()`。

在游戏内查看日志有两种方式：点击屏幕上的 IngameDebugConsole 悬浮入口，或者在 DebugSheet 中依次进入 `Diagnostics` → `In-Game Console` 打开日志页面。两者底层都读取同一个 `DebugLogManager` 实例的数据。

在 Editor 下由 `IngameDebugConsoleLogBridgeSink` 把日志镜像进该实例：

- 原因：`CycloneGames.Logging.Unity` 在 Editor 下会把带源码位置的日志通过内部 `EditorConsoleWriter` 直接写入 Unity 编辑器 Console（以支持双击跳转源文件行号），这条路径不会调用 `Debug.Log`，因此不会触发 `Application.logMessageReceivedThreaded`。而 `IngameDebugConsole` 只订阅这个系统事件，收不到被内部桥截走的日志。
- 工作方式：`DebugSheetManager` 在 Editor 启动时把一个 `ILogSink` 镜像注册到启动引导拥有的 `LogPipeline`。只有当内部 Editor Writer 可用，且日志源路径能解析到项目根目录或已注册包根目录下的真实文件（行号大于 0）时，Sink 才镜像该条日志。格式化后的字符串副本进入有容量上限（2048 条，溢出丢最旧）的队列，在主线程通过 UniTask（`PlayerLoopTiming.Update`，每帧最多 256 条）调用该 `DebugLogManager` 实例的 `ReceivedLog`。
- 不重复的原因：镜像日志直接推给 `ReceivedLog`，不再调用 `Debug.Log`，Unity 编辑器 Console 里的日志保持 1 份且双击跳转正常。走回退分支的日志（路径为空、行号非正数、文件不存在或不在允许目录、内部 Writer 不可用）会被镜像 Sink 跳过，只经由包内部的 `Debug.LogFormat` 和 `Application.logMessageReceivedThreaded` 到达面板 1 次。镜像条目带有项目相对路径的 `(at path:line)` 堆栈文本，在 Editor 中右键点击即可打开对应脚本。退出 Play 或停机时 `DebugSheetManager.OnDestroy` 会从管道移除并以幂等方式释放该 Sink。
- Player 包中不编译也不挂载该 Sink：Player 包中日志本来就走 `Debug.LogFormat` 标准流，`IngameDebugConsole` 直接就能收到。

## 10. 停机流程

停机通过 `GameBootstrap.ShutdownAsync()` 执行，整个方法使用 `_shutdownLock` 保证串行执行且可重入调用（已开始或已完成后直接返回）。游戏内主动退出走 `RequestQuitAsync`，它会先让出一帧脱离输入回调再调用 `ShutdownAsync`（因为窗口无默认过渡动画时整条停机链可能同步跑完，在按键回调里直接销毁 `InputManager` 会触发 Input System 断言）；而原生退出事件 `OnApplicationQuitting` 直接调用 `ShutdownAsync` 并让出控制给引擎，不等待额外帧。`ShutdownAsync` 内部步骤如下：

1. 取消应用令牌：取消 AOT 和 HotUpdate 的 `LifetimeToken`，调用 `_flowService.MarkShuttingDown()` 拒绝新的切换请求并清空待处理的样式覆盖；通过 `PresenterBinder.Unbind` 解绑转场 Presenter；按绑定时的实例引用调用 `UnbindSceneLifecycle` 解绑所有生命周期槽位，阻止 `SceneFlow` 后续回调进入业务对象。
2. 清理活动场景业务资源：对运行时的各场景生命周期调用 `ShutdownLifecycleAsync()`（执行 `CleanupCoreAsync`），停止 World、关闭场景窗口、卸载残留子场景并复位 `timeScale` 和全局光照。保留 `SceneFlow` 当前主场景租约对象交给后续资源包销毁阶段释放，不直接修改 `SceneFlow` 内部字段。
3. 关闭 UI 会话并解绑桥：调用 `GameUIService.ShutdownAsync`（内部执行 `UIService.ShutdownAsync(Immediate)` 与 `Dispose`），清空引用后调用 `GameRuntimeBridge.Detach`。
4. 逆序释放各服务：通知服务、提示图标缓存、`MovieTimeline`（停止并释放）、`InputManager`、全局配置表（Reset）、画质服务、设置服务（先保存设置再释放）；先解绑并销毁 `GameplayClock` 驱动脚本与宿主对象再释放 `GameplayTime`（防止时间服务释放后仍被时钟回调访问）；销毁转场遮罩作用域；释放 `GameFoundationHost`（销毁所有常驻基础根）；释放应用级资源作用域 `AppAssets`。
5. 销毁资源包与模块：回到 AOT 执行 `GameAssetPackageHost.DisposeAsync`，先停缓存调度器，再 `package.DestroyAsync()`（释放所有剩余的场景租约句柄和资源句柄），最后 `module.DestroyAsync()`。
6. 释放常驻场景：检查当前已加载场景数量，如果只有常驻场景一个（或不超过 1 个），先调用 `SceneManager.CreateScene("GameJam.ShutdownHost")` 创建一个不含任何 GameObject 的空场景。然后调用 `PersistentSceneProvider.ReleaseAsync` 正常卸载常驻场景并解绑 `SceneRootHost`。在非退出式停机完成后，会话中只保留这个空的宿主场景；在退出流程中紧接着就会退出 Play 模式或调用 `Application.Quit()`。
7. 状态收尾：`GameBootstrap` 状态置为 `GameBootState.Shutdown`。

如果脚本在编辑器停止 Play 时被直接销毁而未执行完 `ShutdownAsync`，`OnDestroy` 会走非阻塞的同步兜底路径（`GameRuntime.Dispose` 与 `GameAssetPackageHost.Dispose`），与异步锁互不等待，避免在退出时死锁。

## 11. 开发教程

### 11.1 新增一个业务场景

如果新场景只需要按配置加载子场景和预加载资源，不需要专门写生命周期类，按下面步骤操作：

1. 在 `Assets/GameJam/LiveContent/Scenes/` 下创建或放置你的 `.unity` 场景文件，并确保它已加入 Addressables（加入覆盖该目录的分组或单独添加条目）。
2. 在 Project 窗口选中 `Assets/GameJam/BuiltIn/Config/GameBootstrapConfig.asset`。它使用自定义 Inspector（`GameJam/Assets/GameJam/Editor/InspectorDrawer/GameBootstrapConfigEditor.cs`，基于 UIFramework 的 `InspectorUiUtility` 绘制），按模块折叠并实时显示校验徽标（`VALID`、`N WARN` 或 `N ERROR`）。最快的方式是在 `Scene Flow` -> `Scene Routes` 顶部的 `Quick Add Scene` 框里直接拖入（或选择）`.unity` 场景资产，一步生成完整路由并自动展开；也可以点击 `+ Add Route` 手动新增。
3. 填写或核对路由卡片字段：
   - `Scene`：包自带的 `SceneRef` 选择器。选中 `SceneAsset` 后会自动调用包的 `AssetRefLocationResolverRegistry` 把下方 `Runtime Location` 填好，不会留空。`Runtime Location` 仍可手动改写成自定义地址。
   - `Scene ID`：逻辑标识，例如 `"level1"`（项目中引用的字符串尽量在 `GameSceneIDs.cs` 中定义常量后使用）。若为空，选好场景时会自动按文件名生成建议值（如 `Scene_Level1` 生成 `level1`，重名自动加数字后缀）；已有值时也可点右侧 `Suggest` 按钮按场景文件名重新生成。
   - `Is Enabled` 保持勾选，`Is SubScene` 保持不勾选。
   - `Transition Style`：切换进入该场景时使用的遮罩（`Simple`、`GridWipe` 或 `None`）。子场景卡片摘要会显示 `used by:` 哪些主场景引用了它。
   - 展开卡片内的 `Load Labels & Preload`：`Bucket`、`Tag`、`Owner` 留空即走默认标签（底部一行 `Effective Labels` 集中显示实际生效值）；`SubScene IDs` 每行都是下拉框，只能从启用的子场景路由里选，点右侧 `+ Add` 自动填入下一个未挂载的子场景路由，不需要手输 ID；`Preload Locations` 为选填的预加载地址列表。
   - 卡片上的报错或警告会直接指出问题（例如重复 `Scene ID`、两个路由引用同一个 `.unity` 文件、`Runtime Location` 路径与所选场景不一致或指向不存在文件、子场景未勾选 `Is SubScene` 等）。
4. 在业务代码中发起切换：

```csharp
using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Runtime;

public static class LevelNavigationExample
{
    public static async UniTask<bool> EnterLevelAsync(IGameContext context, CancellationToken token)
    {
        SceneTransitionResult result = await context.Flow.SwitchToAsync(
            "level1", SceneTransitionStyle.Simple, token);
        return result.Status == SceneTransitionStatus.Succeeded;
    }
}
```

如果新场景需要打开专属 UI、创建 Gameplay World 或在离开时做特殊清理，按下面步骤编写自定义生命周期：

1. 在 `LiveContent/Scripts/Scene/Lifecycles/` 下新建一个纯 C# 类继承 `StreamingSceneLifecycleBase`。基类构造函数接收 `(GameRuntime runtime, string sceneID)`，重写的钩子使用基类提供的 `UIScope`、`AssetScope` 和 `SceneLifetimeToken`：

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.SceneManagement.Runtime;
using GameJam.Runtime;
using GameJam.UI;

namespace GameJam.Scene.Lifecycles
{
    public sealed class Level1SceneLifecycle : StreamingSceneLifecycleBase
    {
        public Level1SceneLifecycle(GameRuntime runtime, string sceneID)
            : base(runtime, sceneID)
        {
        }

        protected override async UniTask OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            // Runs under the transition cover. SceneLifetimeToken is cancelled when leaving this scene.
            await UIScope.OpenAsync(UIWindowName.HUD, cancellationToken: cancellationToken);
        }

        protected override UniTask OnExitSceneAsync(
            global::UnityEngine.SceneManagement.Scene scene,
            CancellationToken cancellationToken)
        {
            // Runs before this StreamingScene unloads. UIScope is closed automatically after this hook.
            return UniTask.CompletedTask;
        }
    }
}
```

2. 把该生命周期注册到目标 Scene ID。有两种注册位置可选：

   - 替换内置场景（例如把 Gameplay 换成你自己的实现）：修改 `GameRuntime.RegisterBuiltInSceneLifecycles` 中的构造行，把 `GameplaySceneID` 对应的实例换成 `new Level1SceneLifecycle(this, _bootstrapConfig.GameplaySceneID)`，其余绑定和停机清理代码已经自动处理。
   - 给新增 Scene ID（如 `"level1"`）添加生命周期而不改内置注册方法：编写一个 `IGameRuntimeExtension` 并在 `GameApplication` 子类中提供它。

```csharp
using System.Collections.Generic;
using GameJam.Runtime;

namespace GameJam.Runtime.Extensions
{
    public sealed class LevelLifecycleExtension : IGameRuntimeExtension
    {
        public void Configure(IGameContext context)
        {
            if (context is GameRuntime runtime)
            {
                context.RegisterSceneLifecycle("level1", new Level1SceneLifecycle(runtime, "level1"));
            }
        }
    }

    public sealed class MyGameApplication : GameApplication
    {
        protected override IReadOnlyList<IGameRuntimeExtension> GetExtensions()
        {
            return new IGameRuntimeExtension[] { new LevelLifecycleExtension() };
        }
    }
}
```

   使用 `GameApplication` 子类时，在 `GameBootstrapConfig` 中把 `Hot Update Entry Type Name` 改为 `MyGameApplication` 的完整类名（含命名空间，例如 `GameJam.Runtime.Extensions.MyGameApplication`）。

编写生命周期时注意：

- 绝对不要在 `OnInitializeSceneAsync`、`OnEnterSceneAsync` 或 `OnExitSceneAsync` 里调用 `context.Flow.SwitchToAsync` 切换场景。此时 `SceneFlow` 仍处于 `Commit` 状态，重入调用会被拒绝为 `ConcurrentTransition`。如果要在场景展示一段时间后自动跳转，仿照 `SplashSceneLifecycle.PresentAsync` 的方式在启动阶段（`ILaunchStage`）或外部调用方中驱动。
- 所有异步任务（加载、计时、对话链）都传入钩子提供的 `cancellationToken`（即 `SceneLifetimeToken`），这样离开场景时未完成的任务会自动取消，不会在返回 Title 后继续执行。

### 11.2 新增一个 UI 窗口

推荐使用 `CycloneGames.UIFramework` 自带的窗口创建向导 `UIWindowCreator` 生成窗口脚本、Prefab 和配置资产，不需要手动创建配置文件或把脚本拖到 Prefab 上。该工具会先写入脚本并导入 Unity 编译，再从模板生成 Prefab、生成 `UIWindowConfiguration` 资产并把编译后的窗口组件绑定到 Prefab 上；若首次绑定发生在脚本编译完成前，它会自动登记为待办任务并在编译完成后补齐绑定。

操作步骤如下：

1. 打开菜单 `Tools/CycloneGames/UI Framework/Window Creator`，弹出窗口创建器窗口。
2. 在 Identity（基本信息）区域填写：
   - `Name`：窗口的名称，必须是合法的 C# 标识符（例如 `UIWindowMyFeature`）。生成出来的脚本类名、Prefab 名、`WindowId` 都会使用这个字符串。本项目约定 `WindowId` 与 `Name` 保持一致。
   - `Namespace`：命名空间，建议填写 `GameJam.UI.Window`（或你所在的业务命名空间）。
3. 在 Output Paths（输出路径）区域拖入或选择三个 Project 文件夹（向导会在创建前预览所有目标文件路径，且不会覆盖已存在的同名文件）：
   - `Script Folder`：例如 `Assets/GameJam/LiveContent/Scripts/UI/Window`。
   - `Prefab Folder`：例如 `Assets/GameJam/LiveContent/Prefabs/UI/Window`。
   - `Configuration Folder`：建议与 Prefab Folder 相同，即 `Assets/GameJam/LiveContent/Prefabs/UI/Window`。这样配置文件会生成为 `{Name}_Config.asset`，与项目的默认查找路径直接吻合。
4. 在 Runtime Configuration（运行时配置）区域设置：
   - `Layer`：选择窗口所属层级的 `UILayerConfiguration` 资产（例如把菜单选到 Menu 层、全屏遮罩视频选到 FullScreenMovieOverlay 层；可参考同类型现有窗口配置文件上的 `Layer` 字段）。
   - `Prefab Source`：选择 `AssetReference`。注意保持默认的 `PrefabReference`（直接对象引用）在本项目中无法使用，因为项目的 `AssetManagementUIWindowAssetProvider` 只按 `Location` 字符串地址通过 Addressables 加载窗口 Prefab，只有 `AssetReference` 或 `PathLocation` 会提供 `Location`。
   - 模板 Prefab（`Template Prefab`）保持默认的 `Use Package Default` 即可；右侧按钮 `Use Minimal` 会切换为无预设子节点的最小模板，按需选择。
5. 关于 MVP Structure（`MVP Structure`）：GameJam 开发中保持不勾选（关闭状态）。勾选后工具会额外生成 `I{Name}View.cs` 接口和 `{Name}Presenter.cs` 表现器文件，增加文件数量与接线步骤；不勾选时只生成一个窗口类。
6. 检查预览（Outputs 预览区）确认没有文件冲突提示后，点击底部的 `Create {Name}` 按钮（例如 `Create UIWindowMyFeature`）。向导完成后会自动选中并高亮生成的 Prefab。
7. 确认 Addressables 与配置路径能找到生成物：
   - 把生成的 `{Name}.prefab` 加入 Addressables（如果放在 `LiveContent/Prefabs/UI/Window/` 且该目录已被分组覆盖则无需手动添加，可在 Window 的 Addressables 窗口或分组资产中确认）。
   - 如果第 3 步的 `Configuration Folder` 放在了默认目录 `Assets/GameJam/LiveContent/Prefabs/UI/Window/` 下，那么生成的配置文件名就是 `{Name}_Config.asset`，而窗口 ID 正好是 `Name`，两者直接匹配 `GameUIConfigurationPathBuilder` 的默认规则，不需要任何额外配置。
   - 如果配置文件放在了其他路径，在 `GameBootstrapConfig` 的 `UI Window Location Overrides` 数组中添加一项，`windowID` 填你的窗口名称（即窗口 ID），`configurationLocation` 填该 `{Name}_Config.asset` 的资产路径。

生成后的脚本和编写业务逻辑：

向导生成的脚本默认继承包基类 `UIWindow`，内容如下形式：

```csharp
using CycloneGames.UIFramework.Runtime;

namespace GameJam.UI.Window
{
    public sealed class UIWindowMyFeature : UIWindow
    {
        protected override void OnOpened()
        {
            base.OnOpened();
        }
    }
}
```

要在脚本里方便地使用项目的 `GameContext`（服务访问、父子窗口导航、关闭自身等），建议把基类从 `UIWindow` 改为项目自带的 `GameJamUIWindow`（命名空间 `GameJam.UI`，Prefab 上挂的组件引用会自动更新为脚本新类型，无需重新拖脚本）：

```csharp
using Cysharp.Threading.Tasks;
using GameJam.UI;

namespace GameJam.UI.Window
{
    public sealed class UIWindowMyFeature : GameJamUIWindow
    {
        private bool _viewInitialized;

        protected override void OnOpening()
        {
            base.OnOpening();
            if (!_viewInitialized)
            {
                // Bind serialized button references once here.
                _viewInitialized = true;
            }

            // Initialize or refresh UI from GameContext here (injected before OnOpening).
        }

        public void CloseByButton()
        {
            CloseSelfAsync().Forget();
        }
    }
}
```

如果不想改基类、继续使用原生 `UIWindow`，也可以在代码中通过 `GameWindowContextResolver.Resolve(this)` 获取 `IGameContext` 上下文。

打开新窗口的常用方式：

- 随场景关闭的主窗口或菜单：在生命周期的 `OnInitializeSceneAsync` 中调用 `await UIScope.OpenAsync("UIWindowMyFeature", cancellationToken: cancellationToken)`。默认 `CloseOnSceneExit` 为 `true`，场景离开时由 `UIScope` 自动关闭。若希望该窗口跨场景保留，在窗口类中重写 `public override bool CloseOnSceneExit => false;` 即可。
- 从另一个窗口打开子菜单：在父窗口代码中调用 `await OpenChildAsync("UIWindowMyFeature")`，自动以当前窗口的 `WindowId` 作为 `openerID` 建立父子关系。父窗口以默认的 `Cascade` 策略关闭时会连带关闭该子窗口。
- 非场景的功能模块弹窗组：用 `IGameUIScope featureScope = GameContext.UI.CreateScope("FeatureName")` 创建独立作用域，通过 `await featureScope.OpenAsync("UIWindowMyFeature")` 打开，功能结束时调用 `await featureScope.CloseAllAsync()` 并 `featureScope.Dispose()`。仅在没有场景作用域激活时调用 `GameContext.UI.OpenAsync`，窗口才默认不归属任何作用域。
- 两步确认框：调用 `await GameContext.UI.OpenConfirmationAsync(new ConfirmationRequest("localization.key", onConfirm: () => { }))`（第一个参数为本地化键）。确认框再次打开或复用时都只需调用这一个接口传入新请求。

建议把窗口 ID 字符串作为常量添加进 `UIWindowName.cs`（如 `public const string MyFeature = "UIWindowMyFeature";`），业务代码引用常量而不散落字符串字面量。

### 11.3 添加常驻基础对象

需要跨场景一直存在的服务 MonoBehaviour（如全局音频管理器、全局对象池宿主）适合注册为常驻基础根：

1. 把该 MonoBehaviour 做成 Prefab 并加入 Addressables。
2. 打开 `GameBootstrapConfig.asset`，展开 `Foundation Roots` 模块，点击 `+ Add Entry` 新增一项并展开卡片配置：
   - `Entry ID`：唯一字符串 ID（例如 `"audio_manager"`），供依赖它的其他条目在 `Depends On IDs` 中引用。
   - `Prefab`：选择刚创建的 Prefab 资产引用，确认下方 `Runtime Location` 非空。
   - `Depends On IDs`：它必须在哪些基础根之后再创建（例如需要 EventSystem 时填 `"eventsystem"`，多个依赖用英文逗号分隔；也可点击右侧 `Pick` 从现有条目下拉追加）。留空表示无依赖。Inspector 会按当前 Editor 的 `ENABLE_CHEAT` 状态检测活跃条目的重复 ID、循环依赖和依赖缺失，并按 `Required` 区分显示错误还是警告。
   - `Is Enabled`：是否启用该条目（默认勾选）。
   - `Required`：勾选时若依赖缺失或加载失败会终止启动并报错；不勾选时遇到失败只记录警告并跳过该条目（后续依赖它的可选条目也会跳过）。对非核心可选工具建议不勾选。
   - `Requires Cheat`：勾选后该条目只在 `ENABLE_CHEAT` 宏开启时创建。给普通业务常驻服务使用时保持不勾选。

### 11.4 配置启动阶段、转场与场景角色

在 `GameBootstrapConfig.asset` 自定义 Inspector 的 `Scene Flow` 和 `Transition Presentation` 模块中可以直接调整以下启动与转场参数：

- `Launch Stages`（位于 `Scene Flow`）：启动阶段列表，上方会绘制节点流向预览图（`Start` -> 各阶段卡片 -> `Ready`，禁用阶段灰显为 `(off)`）。每项配置 `Stage Kind`（`Splash` 或 `SwitchScene`）、`Scene ID`（可点 `Pick` 从启用的主场景路由中选择）、`SwitchScene` 阶段的 `Transition Style` 和 `Is Enabled`。用 `+ Add Splash`、`+ Add Switch` 追加阶段，`Move Up` / `Move Down` 调顺序，`Reset Default` 恢复默认两阶段。开发时想直接进 Gameplay，取消勾选 Splash 阶段并把 Switch 阶段的 `Scene ID` 选为 `gameplay` 即可。
- `Title Scene ID` 与 `Gameplay Scene ID`（位于 `Core Navigation Roles` 下）：运行时导航角色（`ReturnToTitleAsync` 和切换失败自动回退用 `Title`，`StartGameAsync` 用 `Gameplay`），不参与启动阶段顺序。
- `Duration (Seconds)` 与 `Skippable`（位于 `Splash Presentation` 下）：`SplashLaunchStage` 的展示时长（秒，默认 3）与是否允许确认输入跳过。只有启动列表里存在启用的 `Splash` 阶段时才会生效。
- `Scene Routes`（位于 `Scene Flow` 内的同名折叠列表）：唯一的场景目录数据源，列出全部主场景与 `Is SubScene` 子场景路由，运行时不做任何隐藏合并。子场景卡片摘要会显示 `used by:` 哪些主场景引用了它，方便核对父子归属。
- `Simple Enter Duration` / `Simple Exit Duration`（位于 `Transition Presentation`）：Simple 遮罩淡入和淡出时长（秒，默认均为 `0.25`）。
- `GridWipe Enter Duration` / `GridWipe Exit Duration`（位于 `Transition Presentation`）：GridWipe 铺满全屏和揭开的时间（秒，默认均为 `0.5`）。
- `GridWipe Loading Delay`（位于 `Transition Presentation`）：GridWipe 全黑后的展示延迟（秒，默认 `1`）。
- `Transition Sorting Order`（位于 `Transition Presentation`）：两个转场遮罩共用的 Canvas 排序值（默认 `9000`，建议满足 `0 < 值 < 10000`）。越界时 Inspector 显示警告和实际层叠区间，点击旁边的 `Reset` 可一键恢复 `9000`。

单次调用想临时指定转场样式时，直接给 `IGameFlow` 的方法传第二个参数：

```csharp
// Start gameplay with a GridWipe cover for this transition only
bool started = await context.Flow.StartGameAsync(SceneTransitionStyle.GridWipe, token);

// Switch without any transition cover
var result = await context.Flow.SwitchToAsync("level1", SceneTransitionStyle.None, token);
```

### 11.5 配置热更新加载器

默认情况下入口程序集随工程一起编译，使用 `DefaultHotUpdateAssemblyLoader` 即可。当项目使用 HybridCLR 解释执行热更 DLL 时，按下面步骤接入：

1. 编写一个继承 `MonoBehaviour` 并实现 `IHotUpdateAssemblyLoader` 的加载器组件。`LoadAsync` 返回加载完成的 `Assembly`（`System.Reflection.Assembly`）：

```csharp
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameJam.Bridge;
using UnityEngine;

public sealed class HybridClrAssemblyLoader : MonoBehaviour, IHotUpdateAssemblyLoader
{
    public UniTask<Assembly> LoadAsync(string assemblyName, CancellationToken cancellationToken)
    {
        byte[] bytes = ReadHotUpdateBytes(assemblyName);
        Assembly assembly = Assembly.Load(bytes);
        return UniTask.FromResult(assembly);
    }

    private byte[] ReadHotUpdateBytes(string assemblyName)
    {
        string path = System.IO.Path.Combine(
            Application.persistentDataPath, "HotUpdate", assemblyName + ".dll.bytes");
        return System.IO.File.ReadAllBytes(path);
    }
}
```

2. 把该组件挂到一个常驻对象上（或挂在 `Scene_Launch` 的场景对象上，由你在引导流程前保存引用），在 `Scene_Launch` 的 `GameBootstrap` Inspector 中把该组件拖到 `Hot Update Assembly Loader Override`（字段类型为 `MonoBehaviour`）字段上。`GameBootstrap` 在解析入口前会检查该组件是否实现了 `IHotUpdateAssemblyLoader`，实现则优先使用它。
3. 如需启用打包流水线中的 `hot-update` 步骤，在对应的 Build Profile `recipeInvocations` 中勾选启用 `hot-update` 节点，并按构建管线手册配置 HotUpdate Provider。默认 GameJam Profile 中该步骤是关闭的。

### 11.6 其他扩展点

- 自定义应用组合或启动阶段顺序：继承 `GameApplication` 并重写 `CreateLaunchStages(GameBootstrapConfig config)` 返回自己的 `ILaunchStage` 列表（可复用 `SceneSwitchLaunchStage`、`SplashLaunchStage` 或实现自定义 `ILaunchStage`），然后在 `GameBootstrapConfig` 中把 `Hot Update Entry Type Name` 改成该子类的全名。也可以直接实现 `IGameApplication` 接口接管整个 HotUpdate 应用生命周期。
- 追加服务或模块：实现 `IGameRuntimeExtension` 并通过 `GameApplication.GetExtensions()` 提供实例。在 `Configure(IGameContext context)` 中可以创建自己的服务对象、调用 `context.RegisterSceneLifecycle` 注册场景生命周期，或注册额外的 UI 绑定逻辑。
- 自定义转场视觉：编写自己的 `ISceneTransitionPresenter` 实现并在 `GameRuntime` 中通过 `PresenterBinder.Bind` 绑定（停机前对应调用 `Unbind`）；或在现有 `GameSceneTransitionPresenter` 中增加新的 `SceneTransitionStyle` 分支并复用现有 Prefab 配置结构。
- 自定义资源后端：`GameAssetPackageHost` 负责创建 `IAssetModule` 和 `IAssetPackage`；场景加载地址映射在 `GameSceneLeaseProvider`（实现 `ISceneLeaseProvider`）中解析。替换底层资源加载 Provider 时修改这两处的组装即可，`SceneFlow` 和 UI 会话代码不需要改动。
