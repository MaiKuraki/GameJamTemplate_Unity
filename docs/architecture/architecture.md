# Runtime, Asset, Scene, and UI Architecture

[简体中文](architecture.SCH.md) | English

This document describes the assembly layout, startup and shutdown sequences, scene and asset lifecycles, UI session rules, and everyday development workflows of the project. Build settings and packaging commands are documented in [README.md](../../README.md) and the [Build Pipeline Manual](../../GameJam/Assets/Build/README.md).

## 1. Assemblies and Layers

Runtime code is split into an AOT layer and a HotUpdate layer. Bootstrap logic lives in AOT, while services and business composition live in HotUpdate. The two layers communicate through interface contracts in the `GameJam.Bridge` namespace.

- `GameJam.AOT` (`Assets/GameJam/BuiltIn/Scripts/`): contains the bootstrap MonoBehaviour `GameBootstrap`, `GameBootstrapConfig`, `GameAssetPackageHost`, `GameAssetScope`, `GameFoundationHost`, and the `SceneFlow` port implementations (scene lease provider mapping, lifecycle binder bridge, transition presenter bridge, memory reclaim, and logging diagnostics). `GameJam.AOT` does not reference `GameJam.HotUpdate` or UIFramework.
- `GameJam.HotUpdate` (`Assets/GameJam/LiveContent/Scripts/`): contains the entry class `GameJamApplicationEntry`, `GameApplication`, the plain C# composition root `GameRuntime`, `GameFlowService` for navigation, scene lifecycles, the transition presenter, `GameUIService`, and all business windows and gameplay code.

The assembly dependency direction is fixed: `GameJam.HotUpdate -> GameJam.AOT`. `GameJam.AOT` instantiates the entry type by assembly name and type name through `IHotUpdateAssemblyLoader`, so it never needs a compile-time reference to HotUpdate. This loader interface is also where you plug in HybridCLR or a remote code package (see [11.5 Configuring the Hot Update Loader](#115-configuring-the-hot-update-loader)).

`[RuntimeInitializeOnLoadMethod]` is allowed only in AOT assemblies (`GameJam.AOT`), such as `GameBootstrap` resetting its static `Instance`. During player builds Unity generates the native initialization callback table only for AOT assemblies compiled into the player, whereas HybridCLR hot-update assemblies are loaded later via `Assembly.Load` after startup has already run, so the attribute never invokes methods on them. Hot-update static state must be reset explicitly by its own lifecycle: `GameUIService` calls `UIWindowInputFocus.Clear()` on creation and disposal, and `GameRuntimeBridge` relies on `Attach` overwriting its reference and `Detach` clearing it on shutdown.

`GameRuntime` is a plain C# composition root. It receives `IGameRuntimeEnvironment` in its constructor and creates and owns each service in a fixed order during `InitializeAsync`. Windows and scene lifecycles read services through the injected `IGameContext`. If you want an external DI container, you can supply a custom `IGameApplication` entry type or handle service injection in a custom `IUIWindowBinder` without changing the AOT layer.

## 2. Ownership and Lifetime of Core Objects

Every runtime object has one owner responsible for its lifetime and final release:

- Asset module and default package: the private `AddressablesModule`, `DefaultPackage`, and the `AssetCacheRetentionScheduler` are created and owned by `GameAssetPackageHost`. During shutdown, the scheduler is stopped first, then `package.DestroyAsync()` releases remaining asset handles and scene handles, and finally `module.DestroyAsync()` tears down the module.
- Persistent scene: `CycloneGames.PersistentScene` is created by `PersistentSceneProvider.EnsureAsync` with `SceneRootHost` bound to it. It is released only at shutdown through `ReleaseAsync`. Switching business scenes never unloads it.
- Roots inside the persistent scene: the `GameBootstrap` GameObject itself, the `[GameplayClock]` host, all foundation root instances, and the `[SceneTransitions]` host are registered into the persistent scene via `SceneRootHost.TryRegister`. Before destruction, call `RootHost.TryUnregister` and then destroy them through their instance handles or `Object.Destroy`.
- Active streaming scene lease: owned by `SceneFlow`. Each switch unloads the previous lease during the commit phase; `package.DestroyAsync` releases any remaining scene handles at the end of shutdown.
- SubScene leases: tracked in a list inside the owning `StreamingSceneLifecycleBase` and unloaded in reverse order before the parent streaming scene lease unloads.
- Scene-level UI and asset scopes: each streaming scene activation creates its own `UIScope` and `AssetScope` inside `StreamingSceneLifecycleBase`, closed and disposed during exit cleanup.
- Windows and their configuration/prefab leases: owned by each window session in `UIService`. Closing a window with `CloseAsync` releases them; `GameUIService.ShutdownAsync` closes all windows and disposes the session at shutdown.
- Transition overlay instances: owned by a private `GameAssetScope` inside `GameSceneTransitionPresenter`. Disposing that scope destroys the two overlay instances before the `[SceneTransitions]` root is destroyed.

## 3. Startup Sequence

Startup begins in `GameBootstrap.Awake` in `Scene_Launch` (`autoBootstrap` is `true` by default). Its state machine advances through `Idle -> InitializingAssets -> BuildingSceneFlow -> InitializingApplication -> RunningLaunchFlow -> Ready`. Any exception moves it to `Failed` and stores the message in `LastError`. External code can await `GameBootstrap.ReadyTask` or check `IsReady`.

1. Asset initialization: `GameAssetPackageHost.InitializeAsync` creates a private `AddressablesModule` and calls `InitializeAsync(AssetCacheTuning.Automatic)`, initializes the default package `DefaultPackage`, and starts the cache retention scheduler (by default it checks every 30 seconds and evicts idle resources unused for over 180 seconds).
2. `SceneFlow` port composition:
   - Create `GameSceneCatalog` solely from `GameBootstrapConfig.sceneRoutes` (single source of truth, with no C# default routes merged at runtime; an empty list, duplicate IDs, empty IDs, empty `SceneRef` values, or invalid SubScene references cause startup errors);
   - `GameSceneLeaseProvider` wraps `AssetManagementSceneLeaseProvider` and maps logical Scene IDs to asset locations and labels (scenes load Additive and activate on load).
   - `PersistentSceneProvider` (`RuntimeEmpty` mode) and `SceneRootHost`.
   - `SceneLifecycleBinder` maintains one delegate slot per Scene ID. Rebinding updates the slot's inner reference, and shutdown clears it without unregistering the slot.
   - `DelegatingSceneTransitionPresenter` remembers which presenter ran `ShowAsync` so `HideAsync` and `RecoverAsync` reach the same instance.
   - `GameSceneMemoryReclaim` and `LoggingSceneFlowDiagnostics` writing to `LogRuntime.Writer`.
3. Persistent scene creation: `await _persistentProvider.EnsureAsync(cancellationToken)` creates `CycloneGames.PersistentScene` and attaches `SceneRootHost`. `RootHost.TryRegister(gameObject)` then moves the `GameBootstrap` GameObject from `Scene_Launch` into the persistent scene. `Scene_Launch` remains the Active Scene at this point.
4. HotUpdate application resolution and initialization: `IHotUpdateAssemblyLoader.LoadAsync` loads the assembly, the configured entry type (default `GameJam.HotUpdate.Entry.GameJamApplicationEntry`, implementing `IGameApplication`) is instantiated, and `app.InitializeAsync(environment, cancellationToken)` is called. Internally this creates `GameRuntime` and initializes services in this order:
   1. `GameplayTimeService` and `GameplayClock`, plus the `[GameplayClock]` driver host registered into the persistent scene through `RootHost`.
   2. `DeviceSettingsService` (initialize and load settings file) and `GraphicsSettingService` (apply graphics, resolution, and frame rate settings).
   3. `GameConfigService.InitializeGlobalAsync` (load global Luban tables) and `LocalizationService` (initialize and restore locale).
   4. `InputManager` (loads `StreamingAssets/Settings/input_config.yaml` and calls `JoinSinglePlayer(0)`) and `GameJamPromptIconProvider`.
   5. Application asset scope `AppAssets`, followed by `GameRuntimeBridge.Attach(this)`.
   6. `GameFoundationHost.InitializeAsync`: instantiates `FoundationEntries` in topological dependency order and registers each root into the persistent scene (see [9.1 Foundation Roots](#91-foundation-roots)).
   7. Creates `GameUIService` (binding `UIRoot`, window asset provider, `UINavigationService`, and context binder), `NotificationService`, `VideoPlayer` (`UnityVideoProvider`), and the application `Timeline`.
   8. Creates `GameFlowService` and `GameSceneTransitionPresenter` (pre-instantiating Simple and GridWipe overlays and keeping them hidden), then binds the presenter via `PresenterBinder.Bind`.
   9. Registers lifecycles via `RegisterSceneLifecycle`: a `SplashSceneLifecycle` for each Splash stage's scene ID in `LaunchStages`, plus `TitleSceneLifecycle` and `GameplaySceneLifecycle` for `TitleSceneID` and `GameplaySceneID`.
   10. Calls `IGameRuntimeExtension.Configure(IGameContext)` on each extension in order and sets `_initialized = true`.
5. Run launch stages: `app.RunAsync` calls `GameApplication.CreateLaunchStages` to map `GameBootstrapConfig.launchStages` in order into an `ILaunchStage` list executed sequentially by `GameLaunchPipeline` (stages with `IsEnabled == false` are skipped). The default list has two stages: `Splash` (Scene ID `splash`) and `SwitchScene` (Scene ID `title`, style `Simple`). An empty list, an empty stage Scene ID, or an unknown stage kind fails startup.
   - Entries of kind `Splash` map to `SplashLaunchStage(sceneID, isEnabled)`; entries of kind `SwitchScene` map to `SceneSwitchLaunchStage(sceneID, transitionStyle, isEnabled)`. Stage order and enabled switches are expressed uniformly by the `launchStages` list.
   - `SplashLaunchStage` calls `IGameFlow.SwitchToAsync(sceneID, SceneTransitionStyle.None)` to enter its configured Splash scene. Once this returns `Succeeded`, `GameFlowService` immediately calls the one-time `ReleaseBootstrapSceneAsync()` to unload `Scene_Launch`.
   - After the switch completes and `SceneFlow` returns to idle, `SplashLaunchStage` calls `SplashSceneLifecycle.PresentAsync` to run the Splash timer (`SplashDurationSeconds` defaults to 3 seconds, driven by `Time.unscaledDeltaTime`, skippable controlled by `SplashSkippable`). Running this timer outside lifecycle callbacks avoids re-entering `SceneFlow` while it is in `Commit`.
   - `SceneSwitchLaunchStage` calls `GameFlowService.SwitchToAsync(sceneID, transitionStyle)` to switch to its target scene. A result other than `Succeeded` throws and enters startup failure cleanup. Once all stages finish, `GameBootstrap` enters `Ready`.
   - Finally, Title switches in: `TitleSceneLifecycle.OnInitializeAsync` opens `UIWindowTitle` under the cover, and then the cover lifts.
6. Ready: once all stages finish and `LifetimeToken` is not cancelled, `GameBootstrap` enters `Ready` and `ReadyTask` completes. Business code can then navigate freely through `IGameFlow`.

### 3.1 Active Scene Rules

Unity's `SceneManager.SetActiveScene` returns `false` when the target scene is already the Active Scene. `SceneFlow` activates the persistent scene as step 1 of every commit and also activates it in `RecoverAsync` after a failure. If the persistent scene is already active, that activation returns `false` and causes `ActiveSceneSwitchFailed`.

`GameFlowService` therefore runs `EnsureActiveSceneNotPersistent` before every `SceneFlow.SwitchToAsync` call:

1. If the current Active Scene is not the persistent scene, do nothing.
2. If the persistent scene is active and other loaded scenes exist, set one of the other loaded scenes active.
3. If the persistent scene is active and no other scenes are loaded (for example right after a failed commit), create a temporary empty scene `GameJam.ActiveSceneHandoff` and set it active. A `finally` block unloads it as soon as the switch finishes.

Likewise, Unity does not allow `UnloadSceneAsync` to unload the last loaded scene in a session. Shutdown checks this condition before releasing the persistent scene (see [10. Shutdown Sequence](#10-shutdown-sequence)).

## 4. Scene Switching and Lifecycle Contracts

### 4.1 Navigation Interface IGameFlow

Business code accesses navigation through `IGameContext.Flow` (implemented by `GameFlowService`). Its public surface is:

- `bool IsTransitioning`: true while a transition is running.
- `string CurrentSceneID`: Scene ID of the active streaming scene (can be empty after a failed commit).
- `bool IsShuttingDown`: true once shutdown has begun.
- `SceneTransitionResult LastResult`: result of the most recent transition.
- `event Action<SceneTransitionResult> TransitionFailed`: raised when a transition ends with `Failed` or `ConcurrentTransition`.
- `UniTask<SceneTransitionResult> SwitchToAsync(string sceneID, SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`: switches to a streaming scene. Passing a `transitionStyle` other than `Default` overrides the route style for this call only.
- `UniTask<bool> StartGameAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`: switches to `config.GameplaySceneID` and returns whether it succeeded.
- `UniTask<bool> ReturnToTitleAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)`: switches to `config.TitleSceneID`.
- `UniTask RequestQuitAsync(CancellationToken cancellationToken = default)`: requests quit from inside the game. It first yields one frame with `UniTask.Yield(PlayerLoopTiming.Update)` to leave the current input or button callback stack before calling `ShutdownAsync`, then exits Play mode (Editor) or calls `Application.Quit()` (Player). Do not dispose `InputManager` synchronously inside an action callback: Input System forbids destroying `InputActionState` while a callback is executing.

Switch streaming scenes through `IGameFlow` only, never by calling `SceneFlow` or `SceneManager.LoadScene` from business code.

### 4.2 SceneFlow Transition Order

`SceneFlow.SwitchToAsync` begins executing immediately. The `PreCommit` phase is cancellable. Once the flow enters `Commit`, an external cancellation token no longer aborts the switch itself. Only one switch can run at a time: calling again while busy returns `ConcurrentTransition`, and passing the Scene ID of the scene that is already active returns `StreamingSceneAlreadyActive` (in-place reload of a streaming scene is not supported).

The fixed `Commit` sequence is:

1. Activate the persistent scene.
2. Call the old lifecycle's `OnExitAsync`.
3. Unload the old streaming scene lease.
4. Call the old lifecycle's `OnFinalizeAsync`.
5. Run `ISceneMemoryReclaim.ExecuteAsync`.
6. Load the target scene lease via `ISceneLeaseProvider` (Additive, activated by the provider).
7. Activate the target streaming scene.
8. Call the target lifecycle's `OnInitializeAsync` with an `ISceneTransitionProgressSink` progress channel.
9. Wait one rendered frame and call `HideAsync` on the transition presenter to lift the cover.
10. Call the target lifecycle's `OnEnterAsync`.

### 4.3 Lifecycle Registration and Default Fallback

Always register scene lifecycles with `IGameContext.RegisterSceneLifecycle(string sceneID, ISceneLifecycle lifecycle)`:

- This method updates three things together: the runtime lifecycle dictionary (queried by `GetLifecycle<T>(sceneID)`), the Scene ID slot in `LifecycleBinder`, and the shutdown unbind list `_boundLifecycles`.
- If the Scene ID is already bound to a different instance, the old instance is unbound, removed from the shutdown list, and cleaned up idempotently before the new one is bound. Passing the exact same instance reference again is a no-op.
- Extension modules (such as `IGameRuntimeExtension` implementations) should not call `context.LifecycleBinder.BindSceneLifecycle` directly. Doing so bypasses `_lifecycles` and `_boundLifecycles`, so `GetLifecycle` cannot find the instance and shutdown never unbinds or cleans it up.

Before switching, `GameFlowService.SwitchToAsync` calls `EnsureLifecycleForRoute(sceneID)`. If the ID exists in `GameSceneCatalog`, has `IsEnabled == true`, is not a SubScene route, and has no lifecycle bound yet, a `DefaultSceneLifecycle` is created and bound automatically. This lets you add and switch to new scenes purely from `GameBootstrapConfig` routes.

### 4.4 Stages of StreamingSceneLifecycleBase

`SplashSceneLifecycle`, `TitleSceneLifecycle`, `GameplaySceneLifecycle`, and `DefaultSceneLifecycle` all derive from `StreamingSceneLifecycleBase`. The base class maps the four `ISceneLifecycle` methods to overridable hooks:

- `OnInitializeAsync` (runs under the cover; the target scene is already Active):
  1. Creates `SceneLifetimeToken` (linked to the application `LifetimeToken` and cancelled on exit), `UIScope` (`ScopeID` set to `SceneID`), and `AssetScope` (bucket `"Scene." + SceneID`) for this activation.
  2. Loads SubScene leases in the order listed by the route's `subSceneIDs` via `Context.SceneLeases.LoadAsync` and stores them in an internal list. SubScene loading does not change Active Scene. Progress is reported from `0.05` to `0.4`.
  3. Preloads every address in `preloadLocations` through `AssetScope.LoadAsync` and reports progress `0.5`.
  4. Calls the overridable hook `OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)` with `SceneLifetimeToken` as the token. Open the scene's main windows with `UIScope.OpenAsync` here and start scene gameplay objects such as `World`. Progress `1.0` is reported on return.
  5. If any step throws, the catch block runs `CleanupCoreAsync()` first to release partially loaded resources, then rethrows so `SceneFlow` enters its recovery path.
- `OnEnterAsync` (after the cover lifts): calls `OnEnterSceneAsync(lease, SceneLifetimeToken)`.
- `OnExitAsync` (before the main scene lease unloads): calls `CleanupCoreAsync()`.
- `OnFinalizeAsync` (after the main scene unloads, and also on the recovery path after partial initialization failure): calls `CleanupCoreAsync()` again. Each phase is guarded by an idempotence flag, so repeated calls have no side effects.

### 4.5 Five Cleanup Phases

`CleanupCoreAsync` runs five phases in order. Each phase has its own completion flag and runs once. Exceptions inside one phase are caught and logged without stopping later phases. Fields and lists are handed over and cleared before disposal so concurrent or re-entrant calls cannot unload the same lease twice:

1. Cancel `SceneLifetimeToken` and call `OnExitSceneAsync(OwnerScene, CancellationToken.None)`. Put only non-window gameplay cleanup here (plus media windows that must stop decoding and audio immediately). For example, `GameplaySceneLifecycle` unblocks pending dialogue waits and sets its exit flag, calls `GameplayTime.ResetAll()` to restore `timeScale`, closes the intro movie window to halt playback, stops Yarn dialogue, and stops the `World`. Menus and HUD windows are closed uniformly by `UIScope` in phase 2. `TitleSceneLifecycle` does not override `OnExitSceneAsync` because all of its windows belong to `UIScope`.
2. Detach the scope from `GameUIService` first (after detaching, `GameUIService` closes late windows from this scope as soon as their open finishes), then call `CloseAllAsync` and `Dispose` on `UIScope`. `CloseAllAsync` snapshots the tracked list and clears records up front, then closes windows and their children in reverse open order with `ChildClosePolicy.Cascade`; calling `Dispose` afterwards is idempotent.
3. Unload all loaded SubScene leases in reverse order.
4. Dispose `AssetScope`, releasing preloaded asset handles and clearing idle cache entries under its bucket.
5. Call `OnSceneCleanupCompleted()`. `GameplaySceneLifecycle` calls `LightingManager.ResetToDefaults()` here to reset global `RenderSettings` (skybox, sun, fog, and ambient light) so scene-specific lighting never leaks into later scenes.

`OnExitSceneSync()` and `DisposeResourcesSync()` provide non-async fallback cleanup during shutdown.

### 4.6 Scene-Scoped Object Lookup

To find components inside a streaming scene, use `SceneObjectQuery.FindInScene<T>(scene, includeInactive)` or `SceneObjectQuery.FindInSubScenes<T>(subSceneLeases)`. These run `GetComponentsInChildren` only on the root objects of the specified scene or SubScene list. Avoid global `FindAnyObjectByType` for locating scene hosts, because during transitions it can return an instance from an unloading scene or from the persistent scene. Extra `AudioListener` components in a streaming scene are disabled by the lifecycle to avoid clashing with the persistent main camera's `AudioListener`.

## 5. Transition Overlays

`GameSceneTransitionPresenter` implements `ISceneTransitionPresenter` and manages cover visuals, progress reporting, and input locking:

- During initialization, `simpleTransitionPrefab` and `gridWipeTransitionPrefab` are instantiated through `GameAssetScope` under `[SceneTransitions]` in the persistent scene, named `Transition_Simple` and `GridWipeTransition`, and deactivated.
- Styles are selected by `SceneTransitionStyle`: `Default`, `None`, `Simple`, and `GridWipe`. `Default` resolves to the route's `transitionStyle` (falling back to `Simple` if unset). Passing a non-`Default` style to `SwitchToAsync` or `StartGameAsync` overrides it for that call. `None` skips the cover and only clears any stale overlay state left over from an interrupted transition.
- `ShowAsync` resets the chosen style's visuals and activates its instance, then sets `_coverShown = true` and acquires `BlockInputScope` before starting the cover animation. Setting these flags first guarantees cleanup can release the input lock if cancellation or an exception happens mid-animation.
- `HideAsync` and `RecoverAsync` share the same reveal routine. Reveal animations run with `CancellationToken.None` so they never freeze half-transparent. Reveal exceptions are caught and logged as warnings without failing an otherwise successful switch. The `finally` block always calls `ForceClearCoverVisuals()` to reset alpha or wipe progress, deactivate both overlays, and release the input lock.
- `ReportProgress` updates the progress slider and percentage label only while the cover is visible.

Sorting contract: all UIFramework layers and windows use `overrideSorting = false` and `sortingOrder = 0`, so draw order among business windows (including the `FullScreenMovie` window) is determined by the `UIRoot` hierarchy. Transition covers must use a root Canvas with `sortingOrder > 0` to render above business UI. Simple and GridWipe are mutually exclusive and both receive `GameBootstrapConfig.transitionSortingOrder` (default `9000`) from the presenter. Both prefab assets use the same `m_SortingOrder` value so editor previews match runtime.

The valid range is `0 < transitionSortingOrder < 10000`:

- Lower bound `> 0` keeps overlays above all business and video windows.
- Upper bound `< 10000` keeps overlays below debug panels (`IngameDebugConsole` is `10000` and `DebugSheetCanvas` is `10001`) so debug logs remain accessible during a stalled transition.

## 6. Failure Handling and Recovery

`IGameFlow.SwitchToAsync` returns the original `SceneTransitionResult` from `SceneFlow` without queueing requests or hiding error codes:

- `ConcurrentTransition` means another switch is running or the target equals the current scene. Buttons in `UIWindowTitle`, `UIWindowInGameMenu`, and `UIWindowGameOver` guard against re-entry and re-enable themselves on failure.
- `Failed` during commit means `SceneFlow` has already unloaded the failed target scene, activated the persistent scene, and called `RecoverAsync` to lift the cover. `CurrentStreamingSceneID` is cleared.
- When a failure leaves no streaming scene loaded, and automatic fallback is allowed (`allowFallbackToTitle` defaults to `true`), the target is not Title, and shutdown has not started, `GameFlowService` automatically switches to `TitleSceneID` with a `Simple` cover. That internal call passes `allowFallbackToTitle: false` so a failing Title cannot loop forever.
- The caller still receives the original failed `SceneTransitionResult` from the first call, so business code can log or display the failure reason.

## 7. Asset Flow and Memory Reclaim

### 7.1 Asset Scope GameAssetScope

`GameAssetScope` (`IGameAssetScope`) manages asset and instance handles that share a lifetime:

- `LoadAsync<T>(...)` loads assets through `AssetBucketScope` with the scope's bucket, tag, and owner labels, and records the returned `IAssetHandle<T>`. Callers use `handle.Asset` and do not dispose individual handles themselves.
- `InstantiateAsync(...)` loads a prefab and calls `IAssetPackage.InstantiateAsync` to get an `IInstantiateHandle`. Disposing that handle both destroys the instance GameObject and releases the provider reference. Handles are tracked in a list.
- `Dispose()` is idempotent and runs three steps in order: dispose all `IInstantiateHandle` instances in reverse order to destroy GameObjects, dispose all `IAssetHandle` references in reverse order, and call `Bucket.ClearHierarchy()` to clear only zero-reference idle entries under this scope's bucket prefix without touching handles owned elsewhere.

Typical scopes:

- Scene preloads and scene-loaded assets use the lifecycle's `AssetScope` (`StreamingSceneLifecycleBase.AssetScope`) and are released on scene exit.
- Application-lifetime assets shared across scenes use `IGameContext.AppAssets`.
- Feature modules with their own lifetime can create a named scope with `IGameContext.CreateAssetScope(bucket, tag, owner)` and dispose it when the module closes.

### 7.2 Window Assets and Configuration Paths

`UIService` loads window assets through `AssetManagementUIWindowAssetProvider` and `GameUIConfigurationPathBuilder`:

- `UIWindowConfiguration` references prefabs via `AssetReference` (Addressables). When authoring with the Window Creator, choose `AssetReference` for `Prefab Source`.
- By default, configuration assets are located at `Assets/GameJam/LiveContent/Prefabs/UI/Window/{windowID}_Config.asset`, where `{windowID}` matches the string in `UIWindowName` (for example `UIWindowTitle` or `UIWindowHUD`).
- To store a configuration elsewhere, add an entry to `GameBootstrapConfig.uiWindowLocationOverrides` with `windowID` and the configuration asset path `configurationLocation`. The referenced window prefab itself must also be in an Addressables group.
- Closing a window releases its prefab and configuration handles. Idle asset cache entries are cleaned by the retention scheduler over time or during scene-switch idle cache trims.

### 7.3 Memory Reclaim on Scene Switch

`GameSceneMemoryReclaim` runs during the memory reclaim stage of every streaming scene switch:

- Every switch runs `TrimIdleCache(AssetCacheRetentionPolicy.EvictAllIdle)` to clear handles with a reference count of zero.
- Every `GameBootstrapConfig.reclaimUnusedAssetsEveryTransitions` switches (default `8`), or after an explicit `RequestReclaim()` call, it also runs `Resources.UnloadUnusedAssets`. This avoids running a full unused-asset scan on every transition.

## 8. UI Flow and Window Rules

### 8.1 IGameUIService and Scopes

`GameUIService` implements `IGameUIService` (`GameContext.UI`). Window ownership belongs to `UIScope`: each window has at most one owning `GameUIScope` at a time. `GameUIService` keeps a `windowID -> owning scope` map and removes entries from it on `CloseAsync` and `NavigateBackAsync`:

- `OpenAsync(string windowID, object context = null, string openerID = null, CancellationToken cancellationToken = default)`: opens a window. If the window has finished opening and has not started closing (`IUIService.TryGetWindow` only returns committed windows), it reuses the existing instance and restores visibility. When that instance derives from `GameJamUIWindow`, it also calls `OnReuseWithContext(context)` once. Reuse never changes the window's current scope ownership. If the same window is still loading asynchronously, the request reaches `IUIService.OpenAsync`, which joins the in-flight session only when `openerID` and the `context` reference match, and throws `InvalidOperationException` otherwise.
- `CloseAsync(string windowID, ChildClosePolicy childPolicy = ChildClosePolicy.Cascade, CancellationToken cancellationToken = default)`: closes a window with `ChildClosePolicy.Cascade` by default so descendant popups close with it (pass `Reparent` or `Detach` explicitly when a child must stay open), and clears its scope ownership record in a `finally` block. `IGameUIService`, `IGameUIScope`, and `GameJamUIWindow.CloseSelfAsync` all default to `Cascade` so popups over menus are not left behind.
- `TryGetWindow(string windowID, out UIWindow window)`: looks up a window that has finished opening.
- `NavigateBackAsync(CancellationToken cancellationToken = default)`: handles Back navigation. A candidate must be in the `Open` state, have visibility requested, and not declare `SupportsBack == false`. Search order: top candidate in `UIWindowInputFocus` -> current navigation stack candidate -> topmost candidate by UI hierarchy order. If the target implements `IGameBackHandler`, `HandleBack()` runs first and returning `true` means it handled the request (for example a confirmation dialog running its cancel callback). Otherwise it closes through `GameUIService.CloseAsync` with `Cascade`.
- `OpenConfirmationAsync(ConfirmationRequest request, string windowID = null, CancellationToken cancellationToken = default)`: opens a two-step confirmation dialog. `ConfirmationRequest` is constructed as `new ConfirmationRequest(string contentLocalizationKey, Action onConfirm, Action onCancel = null)`, where the first argument is a localization key. The method passes `request` once as the `context` to `OpenAsync`. On a fresh open the dialog reads it from `OpenInfo` in `OnOpening`; when an open dialog is reused, `OnReuseWithContext` calls `SetRequest` to update its text and callbacks.
- `CreateScope(string scopeID)` creates a plain non-scene `IGameUIScope` (for example to batch popups per feature module). Windows newly opened through `scope.OpenAsync` belong only to that `scope` and are not also recorded in the active scene scope. `scope.CloseAllAsync()` and `scope.Dispose()` close them in reverse open order with `Cascade`. Reusing an already-open window through `scope.OpenAsync` does not adopt it into that `scope`. `scope.Dispose()` sets `IsDisposed` to `true` and detaches from the service before starting close, and repeated calls do nothing.

Scope kinds and `CloseOnSceneExit` rules:

- Scene `UIScope`: created by `StreamingSceneLifecycleBase` via `CreateScope(SceneID)` during initialization and attached as the current scene scope of `GameUIService` through the `internal` `AttachSceneScope` method. Windows opened through a scene `UIScope.OpenAsync` belong to that `UIScope`. Windows opened during scene activation through `GameContext.UI.OpenAsync`, `OpenChildAsync`, or `OpenConfirmationAsync` also join the current scene scope by default. `UIScope` closes them on scene exit, so lifecycles never declare window lists or override `OnExitSceneAsync` just to close windows.
- Cross-scene windows: a window that declares `CloseOnSceneExit => false` (override the `GameJamUIWindow.CloseOnSceneExit` virtual property, or implement `IGameWindowPolicy` on a direct `UIWindow` subclass) never enters a scene scope. Even when opened through a scene `UIScope.OpenAsync`, it is not closed on scene exit. It is closed only by an explicit `CloseAsync`, a non-scene feature `UIScope`, or application shutdown.
- Late opens and cancellation: the candidate scope is captured when the open starts. If that scene scope is detached (scene exited) or disposed before loading completes, the service closes the late window and returns `null`. If the caller's `cancellationToken` is cancelled while loading, the service first calls the underlying `CloseAsync(..., CancellationToken.None)` to close the session and then throws `OperationCanceledException`, so the window cannot finish opening unowned in the background after the caller already received cancellation.
- `isSceneBound` disabled: every open passes `sceneBoundOverride: false` to `IUIService`, and the public interfaces do not expose this switch. `SceneFlow` sets the persistent scene active during transition commit; if UIFramework's `activeSceneChanged`-based `IsSceneBound` behavior were enabled, the underlying service would close or cancel windows before `UIScope` cleanup runs.

The window base class `GameJamUIWindow` also provides two `protected` helpers for use inside window code: `OpenChildAsync(windowID, context, ct)` (passes the current window as the new child's `openerID`) and `CloseSelfAsync(childPolicy, ct)` (closes the current window).

### 8.2 Context Injection Timing

`GameWindowContextBinder` implements `IUIWindowBinder`:

- It runs after `UIWindow.InitializeRuntime` and before `OnStartOpen` and `OnOpening`.
- For windows implementing `IGameWindowInitializer`, it calls `Initialize(context, new WindowOpenInfo(window.WindowId, bindingContext.OpenerId, bindingContext.OpenContext, bindingContext.LifetimeToken))` and returns `null` (UIFramework allows binders to return `null` so no extra binding object is retained).
- Because injection happens after `Awake`, window code that depends on `GameContext` must run in `OnOpening` or `OnOpened`, never in `Awake` or `Start`.

### 8.3 Window Authoring Rules

- Standard windows derive from `GameJamUIWindow` and can use `GameContext`, `OpenInfo`, `OpenChildAsync`, and `CloseSelfAsync` directly. The base class manages window input context leases automatically (pushing when visible, releasing on hide or close start). It also implements `IGameWindowPolicy` (default `CloseOnSceneExit => true`, `SupportsBack => true`) and provides the virtual `OnReuseWithContext` method. Specialized windows (such as `UIWindowDialogue` and `UIWindowHUD`) can derive directly from `UIWindow` and implement `IGameWindowInitializer`. Direct `UIWindow` subclasses that should ignore Back can implement `IGameWindowPolicy` with `SupportsBack` returning `false`, like `UIWindowHUD` and `UIWindowBattleInfo`.
- Put one-time button wiring or component setup in `OnOpening` guarded by a boolean such as `_viewInitialized`. Put state that must refresh every open in `OnOpening` or `OnOpened` without that guard.
- Show or hide a window with `SetVisible(bool)` and close it with `CloseSelfAsync` or `GameContext.UI.CloseAsync`. Do not call `gameObject.SetActive` directly to bypass window lifecycle.
- Embedded sub-views (pages, item widgets) read context with `GameWindowContextResolver.Resolve(this)`. It searches ancestor windows for an injected `GameContext` first and falls back to `GameRuntimeBridge` if none is found.
- Open confirmation dialogs with `OpenConfirmationAsync`. `UIWindowTwoStepConfirmation` reads `ConfirmationRequest` from `OpenInfo.Context` on its first open. Calling `OpenConfirmationAsync` again while the dialog is still open replaces the request through `OnReuseWithContext` and resets the `_handled` flag. Confirm, cancel, and Back are guarded by `_handled` to run at most once, and `CloseSelfAsync` runs before the callback.
- Never call `UnblockInput()` inside a window to release an input lock owned by another module (such as the transition overlay's `BlockInputScope`). Each input lock is released by disposing the scope that acquired it.
- MonoBehaviours instantiated by Unity or GameplayFramework that cannot receive `IGameContext` via constructor (`GameJamPlayerController`, `GameJamPawn`, `YarnSpinnerInputAdapter`, `PromptIconWarmer`, `GameJamEventSystem`) read it through `GameRuntimeBridge.TryGet`. `GameRuntimeBridge` is detached before `GameRuntime` disposes services during shutdown.

## 9. Debug Tools, Logging, and Foundation Roots

### 9.1 Foundation Roots

`GameBootstrapConfig.foundationEntries` (`GameFoundationEntry[]`) declares the persistent root prefabs created at application startup. `GameFoundationHost.InitializeAsync` processes them as follows:

- Entry activation check: `IsEnabled` must be `true`, `entryID` must be non-empty, and if `RequiresCheat` is `true` then `CheatRuntimeGate.IsEnabled` must also be `true`. Inactive entries are skipped before topological sorting.
- Active entries are topologically sorted by `dependsOnIDs` (comma- or semicolon-separated dependency IDs) with cycle detection.
- During instantiation, each dependency ID must already be present in the set of successfully instantiated active entries:
  - Missing dependency with `Required == true`: throws and fails initialization.
  - Missing dependency with `Required == false`: skips the entry with a warning and does not add it to the active set (so later optional entries depending on it also skip).
  - Instantiation or persistent scene registration failure with `Required == false`: logs a warning and continues without blocking startup.
- Successful roots have `(Clone)` stripped from their name and are registered into the persistent scene via `RootHost.TryRegister`. `GameFoundationHost.Dispose` unregisters them and destroys their instances at shutdown.

The default foundation entries are:

- Required (`Required = true`): `eventsystem` (EventSystem prefab), `gamejam_cameramanager` (main camera prefab), `uiframework` (depends on main camera; UI root prefab), and `videoplayer` (video player prefab).
- Optional startup (`Required = false`): `startupwarmup` (startup warm-up prefab).
- Debug tools (default `IsEnabled = true`, `Required = false`, `RequiresCheat = true`): `fpscounter`, `ingamedebugconsole` (depends on `eventsystem`), `debugsheetcanvas` (depends on `eventsystem`), and `debugsheetmanager` (depends on `debugsheetcanvas` and `ingamedebugconsole`). Their prefabs live in `Assets/GameJam/_CHEAT/Prefabs/`.

### 9.2 Cheat Gate and Build Profiles

`CheatRuntimeGate.IsEnabled` is the single runtime gate for `RequiresCheat` entries and reads the `ENABLE_CHEAT` scripting symbol:

- In the Editor: controlled by `ProjectSettings` Scripting Define Symbols. `ENABLE_CHEAT` is configured by default on Standalone and Android, so pressing Play in the Editor creates all four debug objects by default.
- In player builds: controlled by `CheatBuildMode` on the `BuildProfile` asset. Options are `Disabled` (do not define the symbol; do not create panels), `DevelopmentBuilds` (define the symbol only when Unity's Development Build option is enabled for that build), and `Enabled` (define the symbol for all builds from this profile). The build pipeline applies the symbol inside a build transaction scope and restores `ProjectSettings` afterwards. Command-line flags `--cheat` and `--no-cheat` override the profile setting for one build.

`GameJam.Cheat.Runtime` does not use `defineConstraints`, so it compiles in every build. When Cheat is disabled, its prefabs are simply never instantiated. Because the assembly is still compiled, prefabs never end up with missing script components and Addressables entries do not need to be stripped from groups.

The `DebugSheetManager` component on the `debugsheetmanager` prefab registers the DebugSheet home page buttons (FPS visibility toggle, In-Game Console page link, Screen settings page, System Info page, and a test cheat command button). To disable one panel permanently, uncheck `Is Enabled` on its entry in `GameBootstrapConfig.foundationEntries`.

### 9.3 In-Game Log Panels and the Editor Log Bridge

Business code writes logs with `LogChannel` from `CycloneGames.Logging` (the project facade is `GameJamLog.Channel`). The logging backend is initialized automatically by `CycloneGames.Logging.Unity` at `BeforeSceneLoad`; business code should not call `LoggingBootstrap.Initialize()` manually.

To view logs in-game, click the IngameDebugConsole on-screen button or open `In-Game Console Debug` from the DebugSheet home page. Both read from the same `DebugLogManager` instance.

In the Editor, an extra component `IngameDebugConsoleLogBridgeSink` bridges logs into that manager:

- Why it is needed: in the Editor, `CycloneGames.Logging.Unity` writes directly to Unity's internal Console via `EditorConsoleWriter` to support double-click file and line navigation. That path bypasses `Debug.Log` and does not raise `Application.logMessageReceivedThreaded`, which is the only event `IngameDebugConsole` subscribes to.
- How it works: at startup in the Editor, `DebugSheetManager` registers an `ILogSink` implementation onto the current `LogPipeline` through the public `RegisterSink` API. The sink receives only events with a source file path and line number (the ones intercepted by the internal writer), formats them into a bounded queue (maximum 2048 items), and drains them on the main thread in batches to `DebugLogManager.Instance.ReceivedLog`.
- Why there is no duplication: the sink does not call `Debug.Log`, so Unity's Editor Console shows one entry per log with its working hyperlink. Events without source path or line number fall back to the package's standard `Debug.LogFormat` path and are skipped by the sink so they are not delivered twice. `DebugSheetManager.OnDestroy` removes and disposes the sink when leaving Play or shutting down.
- In player builds: this sink is excluded by `#if UNITY_EDITOR`. Player builds already write through `Debug.LogFormat`, so `IngameDebugConsole` receives logs directly.

## 10. Shutdown Sequence

Shutdown runs through `GameBootstrap.ShutdownAsync()`. It serializes execution with `_shutdownLock` and is safe to call repeatedly (returns immediately if already running or completed). In-game quit goes through `RequestQuitAsync`, which yields one frame out of input callbacks before calling `ShutdownAsync` (with no default window transition driver, the whole shutdown chain can otherwise complete synchronously inside a key press callback and destroy `InputManager` mid-dispatch, tripping Input System's guard). The native quit event `OnApplicationQuitting` calls `ShutdownAsync` directly without waiting for extra frames. The steps inside `ShutdownAsync` are:

1. Cancel tokens and detach callbacks: cancel AOT and HotUpdate `LifetimeToken`s, call `_flowService.MarkShuttingDown()` to reject new switches and clear pending style overrides, unbind the transition presenter with `PresenterBinder.Unbind`, and call `UnbindSceneLifecycle` with each bound instance reference so no further `SceneFlow` callbacks reach business objects.
2. Clean up active scene resources: call `ShutdownLifecycleAsync()` (which runs `CleanupCoreAsync`) on each scene lifecycle to stop Worlds, close scene windows, unload remaining SubScenes, and reset `timeScale` and lighting. The current streaming scene lease inside `SceneFlow` is left for package destruction to release rather than mutating `SceneFlow` internals.
3. Close UI session and detach bridge: call `GameUIService.ShutdownAsync` (internally `UIService.ShutdownAsync(Immediate)` plus `Dispose`), clear the reference, and call `GameRuntimeBridge.Detach`.
4. Release services in reverse order: notifications, prompt icon handles, `MovieTimeline` (stop and dispose), `InputManager`, global config tables (reset), graphics settings, and device settings (save before dispose). Unbind and destroy the `GameplayClock` driver and host before disposing `GameplayTime` so clock callbacks never touch a disposed time service. Dispose the transition overlay scope, `GameFoundationHost` (destroys all foundation roots), and `AppAssets`.
5. Destroy package and module: back in AOT, `GameAssetPackageHost.DisposeAsync` stops the cache scheduler, calls `package.DestroyAsync()` to release all remaining scene and asset handles, and then calls `module.DestroyAsync()`.
6. Release persistent scene: check the loaded scene count. If the persistent scene is the only loaded scene (or at most one loaded scene exists), create an empty scene `GameJam.ShutdownHost` with `SceneManager.CreateScene` first. Then call `PersistentSceneProvider.ReleaseAsync` to unload the persistent scene normally and detach `SceneRootHost`. After a non-quitting shutdown, only this empty host scene remains in the session; in a quit flow, Play mode exit or `Application.Quit()` follows immediately.
7. Final state: `GameBootstrap` state becomes `GameBootState.Shutdown`.

If the component is destroyed directly when Play mode stops without running `ShutdownAsync`, `OnDestroy` falls back to non-blocking synchronous disposal (`GameRuntime.Dispose` and `GameAssetPackageHost.Dispose`). It never blocks waiting on the async lock, avoiding deadlocks on exit.

## 11. Development Tutorials

### 11.1 Adding a Business Scene

If the new scene only needs SubScenes and preloaded assets as declared in its route and does not need a dedicated lifecycle class, follow these steps:

1. Create or place the `.unity` file under `Assets/GameJam/LiveContent/Scenes/` and make sure it belongs to an Addressables group (folder entry or explicit entry).
2. Select `Assets/GameJam/BuiltIn/Config/GameBootstrapConfig.asset` in the Project window. It uses a custom Inspector (`GameJam/Assets/GameJam/Editor/InspectorDrawer/GameBootstrapConfigEditor.cs`, drawn with UIFramework's `InspectorUiUtility`) with collapsible modules and live validation badges (`VALID`, `N WARN`, or `N ERROR`). The fastest way is to drop (or pick) a `.unity` scene into `Quick Add Scene` at the top of `Scene Flow` -> `Scene Routes`, which creates and expands a complete route in one step. You can also click `+ Add Route`.
3. Fill in or review the route card fields:
   - `Scene`: the package `SceneRef` picker. Selecting a `SceneAsset` automatically fills `Runtime Location` via the package `AssetRefLocationResolverRegistry` so it is never left empty. `Runtime Location` remains manually editable for custom addresses.
   - `Scene ID`: logical identifier such as `"level1"` (prefer defining a constant in `GameSceneIDs.cs` when referenced from code). If empty when picking a Scene, a suggestion is generated from the filename (for example `Scene_Level1` -> `level1`, with numeric suffixes on duplicates). When non-empty, click `Suggest` to regenerate from the scene filename.
   - Keep `Is Enabled` checked and `Is SubScene` unchecked.
   - `Transition Style`: cover used when switching to this scene (`Simple`, `GridWipe`, or `None`). SubScene card summaries show `used by:` which main scenes reference them.
   - Expand `Load Labels & Preload`: `Bucket`, `Tag`, and `Owner` fall back to defaults when empty (summarized on one `Effective Labels` row). Each `SubScene IDs` row is a dropdown limited to enabled SubScene routes, and `+ Add` appends the next unassigned one so you never type IDs by hand. `Preload Locations` is an optional asset address list.
   - Errors and warnings appear inline on cards (for example duplicate Scene IDs, two routes referencing the same `.unity` file, mismatched or missing `Runtime Location` paths, or SubScene IDs that are not marked `Is SubScene`).
4. Start the switch from business code:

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

If the scene needs to open specific windows, create a Gameplay `World`, or run custom exit logic, write a custom lifecycle:

1. Create a plain C# class in `LiveContent/Scripts/Scene/Lifecycles/` deriving from `StreamingSceneLifecycleBase`. The base constructor takes `(GameRuntime runtime, string sceneID)`. Inside overridden hooks, use `UIScope`, `AssetScope`, and `SceneLifetimeToken` from the base class:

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
            // Runs under the transition cover. SceneLifetimeToken cancels when leaving this scene.
            await UIScope.OpenAsync(UIWindowName.HUD, cancellationToken: cancellationToken);
        }

        protected override UniTask OnExitSceneAsync(
            global::UnityEngine.SceneManagement.Scene scene,
            CancellationToken cancellationToken)
        {
            // Runs before this streaming scene unloads. UIScope closes automatically after this hook.
            return UniTask.CompletedTask;
        }
    }
}
```

2. Register it for your target Scene ID in one of two ways:

   - Replacing a built-in scene's behavior (for example replacing Gameplay): edit the construction line for `GameplaySceneID` in `GameRuntime.RegisterBuiltInSceneLifecycles` to construct `new Level1SceneLifecycle(this, _bootstrapConfig.GameplaySceneID)`. Binding and shutdown cleanup already go through `RegisterSceneLifecycle`.
   - Adding a lifecycle for a new Scene ID (such as `"level1"`) without editing the built-in list: write an `IGameRuntimeExtension` and provide it from a `GameApplication` subclass.

```csharp
using System.Collections.Generic;
using GameJam.Scene.Lifecycles;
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

   When using a `GameApplication` subclass, set `Hot Update Entry Type Name` in `GameBootstrapConfig` to the subclass's full name including namespace (for example `GameJam.Runtime.Extensions.MyGameApplication`).

Keep two rules in mind when writing lifecycles:

- Never call `context.Flow.SwitchToAsync` inside `OnInitializeSceneAsync`, `OnEnterSceneAsync`, or `OnExitSceneAsync`. `SceneFlow` is still in `Commit` during these hooks and rejects re-entry with `ConcurrentTransition`. For delayed automatic handoffs, drive them from a launch stage (`ILaunchStage`) or an external caller, like `SplashSceneLifecycle.PresentAsync` does.
- Pass the hook's `cancellationToken` (which is `SceneLifetimeToken`) into every async task you start (loads, timers, dialogue chains). Leaving the scene then cancels any unfinished work automatically so it never runs after returning to Title.

### 11.2 Adding a UI Window

Use `UIWindowCreator` from `CycloneGames.UIFramework` to generate the window script, prefab, and configuration asset instead of creating them by hand. The tool writes the script first and imports it for compilation, then creates the prefab from a template, creates the `UIWindowConfiguration` asset, and attaches the compiled window component to the prefab. If the first attach attempt runs before script compilation finishes, it schedules a follow-up step that completes the binding once compilation finishes.

Steps in the wizard:

1. Open the menu `Tools/CycloneGames/UI Framework/Window Creator`.
2. In the Identity section:
   - `Name`: the window name, which must be a valid C# identifier (for example `UIWindowMyFeature`). The generated class name, prefab name, and `WindowId` all use this string. This project keeps `WindowId` equal to `Name`.
   - `Namespace`: the script namespace. `GameJam.UI.Window` is a good default (or your feature namespace).
3. In the Output Paths section, drag in or pick three Project folders. The wizard previews every target path before creating anything and never overwrites existing files:
   - `Script Folder`: for example `Assets/GameJam/LiveContent/Scripts/UI/Window`.
   - `Prefab Folder`: for example `Assets/GameJam/LiveContent/Prefabs/UI/Window`.
   - `Configuration Folder`: recommended to be the same as `Prefab Folder`, `Assets/GameJam/LiveContent/Prefabs/UI/Window`. The generated file will be named `{Name}_Config.asset`, which matches the project's default lookup path directly.
4. In the Runtime Configuration section:
   - `Layer`: pick the `UILayerConfiguration` asset for the layer this window belongs to (for example a menu layer or `FullScreenMovieOverlay` for full-screen videos). You can check an existing window of the same kind to see which layer it uses.
   - `Prefab Source`: choose `AssetReference`. Do not leave the default `PrefabReference` here: this project's `AssetManagementUIWindowAssetProvider` loads window prefabs by `Location` address through Addressables, and only `AssetReference` or `PathLocation` supplies a `Location`.
   - `Template Prefab`: leave `Use Package Default`. The `Use Minimal` button next to it switches to a minimal template without preset child nodes if you prefer starting empty.
5. In `MVP Structure`: leave it unchecked for Game Jam development. Checking it also generates an `I{Name}View.cs` interface and a `{Name}Presenter.cs` file; leaving it off generates only one window class.
6. Check the Outputs preview to make sure there are no file conflicts, then click the `Create {Name}` button at the bottom (for example `Create UIWindowMyFeature`). When finished, the wizard selects and pings the generated prefab.
7. Verify Addressables and configuration path lookup so the window can be found:
   - Add the generated `{Name}.prefab` to an Addressables group (if it is inside `LiveContent/Prefabs/UI/Window/` and a folder entry already covers that folder, it is already included; confirm in Addressables Groups or the Asset Inspector).
   - If you put `Configuration Folder` in the default directory `Assets/GameJam/LiveContent/Prefabs/UI/Window/` in step 3, the configuration asset is named `{Name}_Config.asset` and the window ID equals `Name`. That matches `GameUIConfigurationPathBuilder`'s default rule with no extra setup.
   - If the configuration asset is in another folder, add an entry to `UI Window Location Overrides` in `GameBootstrapConfig` with `windowID` set to your window name (the window ID) and `configurationLocation` set to the path of the `{Name}_Config.asset` file.

The generated script and adding behavior:

By default the wizard generates a class deriving from `UIWindow`:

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

To use `GameContext` easily (service access, child window navigation, closing itself), change the base class from `UIWindow` to this project's `GameJamUIWindow` (in namespace `GameJam.UI`). Unity updates the script reference on the prefab component automatically when you change the base class, so you do not need to re-drag the script:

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

If you prefer to keep inheriting `UIWindow`, call `GameWindowContextResolver.Resolve(this)` in code to get the `IGameContext`.

Ways to open the new window:

- Windows closed with a scene: call `await UIScope.OpenAsync("UIWindowMyFeature", cancellationToken: cancellationToken)` in that lifecycle's `OnInitializeSceneAsync`. With the default `CloseOnSceneExit == true`, `UIScope` closes them on scene exit. To keep a window across scene switches, override `public override bool CloseOnSceneExit => false;` on the window class.
- Opened as a child menu from another window: call `await OpenChildAsync("UIWindowMyFeature")` in the parent window code. This passes the parent's `WindowId` as `openerID`, so closing the parent with the default `Cascade` policy closes the child too.
- Non-scene feature popup groups: create a separate scope with `IGameUIScope featureScope = GameContext.UI.CreateScope("FeatureName")`, open with `await featureScope.OpenAsync("UIWindowMyFeature")`, and finish with `await featureScope.CloseAllAsync()` plus `featureScope.Dispose()`. Calling `GameContext.UI.OpenAsync` only leaves a window unscoped by default when no scene scope is active.
- Confirmation dialog: call `await GameContext.UI.OpenConfirmationAsync(new ConfirmationRequest("localization.key", onConfirm: () => { }))` (the first argument is a localization key). Use this same method with a new request whether the dialog is opened for the first time or reused.

Add the window ID string as a constant in `UIWindowName.cs` (for example `public const string MyFeature = "UIWindowMyFeature";`) and reference the constant in code instead of repeating string literals.

### 11.3 Adding a Foundation Root

Service MonoBehaviours that must stay alive across all scenes (for example a global audio manager or a global object pool host) can be registered as foundation roots:

1. Turn the MonoBehaviour into a prefab and add it to Addressables.
2. Open `GameBootstrapConfig.asset`, expand `Foundation Roots`, click `+ Add Entry`, and expand the new card to configure it:
   - `Entry ID`: unique string ID (for example `"audio_manager"`), referenced by `Depends On IDs` of other entries that depend on it.
   - `Prefab`: select the prefab asset reference and verify `Runtime Location` below it is non-empty.
   - `Depends On IDs`: foundation IDs that must be created before this one (for example `"eventsystem"` if it needs an EventSystem; separate multiple IDs with commas, or use the `Pick` button to append from existing entry IDs). Leave empty if there are no dependencies. Using the Editor's `ENABLE_CHEAT` state, the Inspector checks active entries for duplicate IDs, cycles, and missing dependencies, shown as errors or warnings according to `Required`.
   - `Is Enabled`: whether this entry is enabled (checked by default).
   - `Required`: when checked, missing dependencies or load failures abort startup with an error. When unchecked, failures log a warning and skip this entry (and later optional entries depending on it also skip). Leave unchecked for non-essential optional tools.
   - `Requires Cheat`: when checked, the entry is created only when `ENABLE_CHEAT` is defined. Keep it unchecked for normal gameplay foundation services.

### 11.4 Configuring Launch Stages, Transitions, and Scene Roles

Edit these startup and transition settings in the `Scene Flow` and `Transition Presentation` modules of the `GameBootstrapConfig.asset` custom Inspector:

- `Launch Stages` (in `Scene Flow`): the startup stage list. A node-and-arrow preview diagram above it shows the flow (`Start` -> stage cards -> `Ready`, with disabled stages dimmed as `(off)`). Each stage sets `Stage Kind` (`Splash` or `SwitchScene`), `Scene ID` (`Pick` chooses from enabled main scene routes), `Transition Style` on `SwitchScene` stages, and `Is Enabled`. Use `+ Add Splash`, `+ Add Switch`, `Move Up` / `Move Down`, and `Reset Default` to edit it. To jump straight to Gameplay during development, uncheck the Splash stage and set the Switch stage `Scene ID` to `gameplay`.
- `Title Scene ID` and `Gameplay Scene ID` (under `Core Navigation Roles`): runtime navigation roles (`ReturnToTitleAsync` and transition-failure recovery use `Title`; `StartGameAsync` uses `Gameplay`). They do not order the launch pipeline.
- `Duration (Seconds)` and `Skippable` (under `Splash Presentation`): duration in seconds (default `3`) and confirm-to-skip setting for `SplashLaunchStage`. They apply only when an enabled `Splash` stage exists in Launch Stages.
- `Scene Routes` (under the `Scene Routes` foldout in `Scene Flow`): the single source of truth for the scene catalog, listing all StreamingScenes and `Is SubScene` routes with no hidden merging at runtime. SubScene card summaries show `used by:` which main scenes reference them.
- `Simple Enter Duration` / `Simple Exit Duration` (in `Transition Presentation`): fade in and fade out durations for Simple (seconds, both default `0.25`).
- `GridWipe Enter Duration` / `GridWipe Exit Duration` (in `Transition Presentation`): time for GridWipe to cover the screen and to clear it (seconds, both default `0.5`).
- `GridWipe Loading Delay` (in `Transition Presentation`): display delay while GridWipe is fully covering the screen (seconds, default `1`).
- `Transition Sorting Order` (in `Transition Presentation`): shared Canvas sorting order for both transition overlays (default `9000`, recommended `0 < value < 10000`). Out-of-range values show a warning and the effective layer range; click `Reset` next to the field to restore `9000`.

To override the transition style for a single call, pass a style argument to the `IGameFlow` method:

```csharp
// Start gameplay with a GridWipe cover for this transition only
bool started = await context.Flow.StartGameAsync(SceneTransitionStyle.GridWipe, token);

// Switch without any transition cover
var result = await context.Flow.SwitchToAsync("level1", SceneTransitionStyle.None, token);
```

### 11.5 Configuring the Hot Update Loader

By default the entry assembly compiles with the project and `DefaultHotUpdateAssemblyLoader` handles it. To load hot-update DLL bytes with HybridCLR, follow these steps:

1. Write a component deriving from `MonoBehaviour` and implementing `IHotUpdateAssemblyLoader`. `LoadAsync` returns the loaded `Assembly` (`System.Reflection.Assembly`):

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

2. Attach this component to a GameObject (for example a scene object in `Scene_Launch` whose reference you keep). In the `GameBootstrap` Inspector on `Scene_Launch`, drag this component into `Hot Update Assembly Loader Override` (a `MonoBehaviour` field). Before resolving the entry, `GameBootstrap` checks that the component implements `IHotUpdateAssemblyLoader` and uses it if assigned.
3. To run the `hot-update` step in the build pipeline, enable it in `recipeInvocations` on your Build Profile and configure the Hot Update provider in the build pipeline manual. The default Game Jam profiles leave this step disabled.

### 11.6 Other Extension Points

- Custom application composition or launch stage order: subclass `GameApplication`, override `CreateLaunchStages(GameBootstrapConfig config)` to return your own `ILaunchStage` list (you can combine `SceneSwitchLaunchStage`, `SplashLaunchStage`, or custom `ILaunchStage` types), and set `Hot Update Entry Type Name` in `GameBootstrapConfig` to the subclass's full name. Alternatively, implement `IGameApplication` directly to own the entire HotUpdate lifecycle.
- Additional services or modules: implement `IGameRuntimeExtension` and return an instance from `GameApplication.GetExtensions()`. In `Configure(IGameContext context)`, create your own service objects, register scene lifecycles via `context.RegisterSceneLifecycle`, or add custom UI binder logic.
- Custom transition visuals: write an `ISceneTransitionPresenter` implementation and bind it via `PresenterBinder.Bind` in `GameRuntime` (calling `Unbind` before disposal), or add another `SceneTransitionStyle` branch to `GameSceneTransitionPresenter`.
- Custom asset backends: `GameAssetPackageHost` creates the `IAssetModule` and `IAssetPackage`, and `GameSceneLeaseProvider` (implementing `ISceneLeaseProvider`) resolves scene addresses. Replace the wiring in those two places to swap the underlying resource provider without changing `SceneFlow` or UI session code.
