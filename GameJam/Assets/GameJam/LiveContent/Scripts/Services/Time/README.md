# 玩法时间（GameplayTime）

本模块提供统一的玩法暂停、慢动作和加速入口，并提供一个按倍率缩放的时间源 `GameplayClock` 供玩法代码读取。模块只修改 `Time.timeScale` 和自身的时钟值，不改变 UI 动画调度器和音频播放速度。

## 目录结构

```text
LiveContent/Scripts/Services/Time/
  策略层（纯 C# 逻辑，不依赖 UnityEngine）
  IGameplayTimeService.cs            接口、GameplayTimeState 与 GameplayTimeHandle
  GameplayTimeService.cs             暂停与倍率合成实现
  应用层（把合成结果写入具体的引擎时间载体）
  IGameplayTimeApplier.cs            时间载体接口
  UnityTimeScaleApplier.cs           写入 Time.timeScale 并调整 fixedDeltaTime
  CompositeGameplayTimeApplier.cs    把结果同时分发给多个载体
  时钟层（提供给玩法代码读取的时钟）
  IGameplayClock.cs                  时钟接口
  GameplayClock.cs                   纯 C# 时钟实现，由外部逐帧推进
  UnityGameplayClockDriver.cs        MonoBehaviour 驱动器，每帧把引擎时间喂给时钟
```

## 分层结构

数据流向如下：

```text
  PushPause / PushScale / ReleaseAll / ResetAll（业务调用入口）
                      ↓
  策略层 IGameplayTimeService（GameplayTimeService）
          存在任一暂停句柄则倍率为 0；多个倍率句柄相乘后限制在 [0.05, 8]
                      ↓ Apply(appliedTimeScale)
  应用层 CompositeGameplayTimeApplier（向 UnityTimeScaleApplier 等载体分发）
          决定倍率写入哪些时间载体
                      ↓
  时钟层 GameplayClock（由 UnityGameplayClockDriver 在 Update 中推进）
          为玩法代码提供 DeltaTime、FixedDeltaTime、Time、Tick 等只读属性
```

策略层不引用 `UnityEngine`，只处理暂停句柄和倍率句柄的合成规则。`IGameplayTimeApplier` 决定把合成后的倍率写到哪个载体（默认写 `Time.timeScale` 和 `fixedDeltaTime`）。业务代码读取 `GameplayClock` 而不是直接读 `Time.deltaTime`，方便后续调整底层时间载体。

策略层的合成规则：

- 只要存在任意一个暂停句柄，`AppliedTimeScale` 就为 `0`（玩法冻结）。
- 没有暂停时，所有有效的倍率句柄相乘得到目标倍率，并夹到 `[0.05, 8]` 区间。
- 暂停期间 `Scale` 属性仍保留当前的倍率值，`AppliedTimeScale` 为 `0`，HUD 可以据此显示类似“2 倍速（已暂停）”的状态。
- 句柄 `Dispose` 是幂等的；`ReleaseAll(owner)` 释放指定 owner 名下的全部句柄；`ResetAll()` 释放所有句柄并恢复为 1 倍速。

## 使用方法

### 1. 暂停玩法

`UIWindowInGameMenu` 在 `OnOpened` 中压入暂停句柄、在 `OnClosed` 中归还，并在 `OnDisable` 中做兜底释放。其他需要暂停玩法的窗口也按同样模式处理（`gameplayTime` 取自 `GameContext.GameplayTime`）：

```csharp
private GameplayTimeHandle _pauseHandle;

protected override void OnOpened()
{
    base.OnOpened();
    var service = GameContext?.GameplayTime;
    if (service != null) _pauseHandle = service.PushPause(this);
}

protected override void OnClosed()
{
    ReleasePause();
    base.OnClosed();
}

private void OnDisable()
{
    ReleasePause();
}

private void ReleasePause()
{
    _pauseHandle.Dispose();
    _pauseHandle = default;
    GameContext?.GameplayTime?.ReleaseAll(this);
}
```

在 `OnDisable` 中兜底是因为 GameObject 被直接销毁或停用时不会走完整的 `OnClosed` 流程，避免窗口销毁后留下未释放的暂停句柄导致游戏一直处于 0 倍速。

### 2. 慢动作与加速

使用 `PushScale` 推入一个倍率，效果结束后 `Dispose` 对应句柄：

```csharp
IGameplayTimeService time = GameContext.GameplayTime;

// Slow down to 0.3x for 0.2 real-time seconds, then release
GameplayTimeHandle slow = time.PushScale(this, 0.3f);
await UniTask.Delay(200, DelayType.Realtime, cancellationToken: token);
slow.Dispose();
```

多个倍率句柄叠加时按乘法计算（例如 `0.5 × 2 = 1.0`）。如果项目需要改为“取最小倍率”或其他合成规则，在 `GameplayTimeService` 的倍率合成方法中调整。

### 3. 玩法代码读取时钟

在窗口中通过 `GameContext.GameplayClock` 获取，在普通 MonoBehaviour 中通过注入的 `IGameContext.GameplayClock` 获取：

```csharp
IGameplayClock clock = gameContext.GameplayClock;

float dt = clock.DeltaTime;              // 本帧缩放后的时间步长，暂停时为 0
float fixedDt = clock.FixedDeltaTime;    // FixedUpdate 中使用的步长
float realDt = clock.UnscaledDeltaTime;  // 未缩放的真实帧间隔，暂停时也有值
double elapsed = clock.Time;             // 累计玩法时间，暂停时不增长
long frame = clock.Tick;                 // 累计时钟推进次数，每次 Advance 都会加 1
```

做“每隔若干次推进执行一次”的逻辑时读 `Tick`，不要用 `Time`：因为 `Time` 会受倍率影响增长变慢或停止，而 `Tick` 每次时钟推进都会递增（包括暂停期间的推进）。需要“每隔 N 秒游戏时间执行一次”的逻辑才读 `Time`。

### 4. 组合多个时间应用器（Applier）

在 `GameRuntime.InitializeGameplayTime` 中可以配置 `CompositeGameplayTimeApplier` 的载体列表，策略层和所有调用方都不需要修改：

```csharp
var applier = new CompositeGameplayTimeApplier(new IGameplayTimeApplier[]
{
    new UnityTimeScaleApplier(),
    // Add additional IGameplayTimeApplier implementations here.
});
```

`CompositeGameplayTimeApplier` 允许传入空集合：当项目的时间完全由自定义驱动器接管、不再需要修改 `Time.timeScale` 时，传入空数组后策略层照常合成并分发结果，只是没有引擎载体接收。

### 5. 在 HUD 上显示当前倍率

订阅 `IGameplayTimeService.Changed` 属性可以在暂停、恢复或倍率改变时更新 HUD 文本（`label` 为 `TMP_Text` 组件，`gameplayTime` 为 `GameContext.GameplayTime`）：

```csharp
gameplayTime.Changed.Subscribe(state => label.SetText($"x{state.Scale:0.#}")).AddTo(this);
```

## 与 World 时间的关系

`CycloneGames.GameplayFramework` 包中的 `GameplayWorldTickDriver` 在内部直接读取 `Time.deltaTime` 推进 World，没有对外开放时间源注入接口。因此当前 World 的 Tick 速度由 `UnityTimeScaleApplier` 通过修改 `Time.timeScale` 间接控制。

本模块的 `GameplayClock` 只服务于项目层的玩法代码（如窗口、项目内自定义组件、玩法逻辑），不直接驱动 GameplayFramework 的 World。

驱动执行顺序已经对齐：`UnityGameplayClockDriver` 的 `DefaultExecutionOrder` 为 `-10000`，包内 `GameplayWorldTickDriver` 为 `-9999`，保证同一帧内先推进 `GameplayClock` 再执行 World 的 Tick。

## 联机与确定性说明

本模块控制的是表现层时间（`float` 帧间隔乘以倍率），不用于联机权威模拟或帧同步模拟。浮点帧间隔随帧率浮动，相同的输入序列在不同机器上推进结果会不同。

如果项目后续接入帧同步或权威 Tick 模拟：

- 模拟推进需要改为整数 Tick 的固定步长累加器，倍率只用于换算“一个渲染帧执行几个模拟 Tick”，不直接乘进模拟状态。
- 可以新增一个由模拟循环推进的时钟类（实现 `IGameplayClock` 接口或单独的 `ISimulationClock`）供模拟层读取，把现有的 `GameplayClock` 用于动画、特效和镜头阻尼等表现逻辑。
- 联机中的暂停由权威端决定；本地调用的 `PushPause` 只应作用于本地表现，不能停止模拟 Tick。

## 物理步长策略

`UnityTimeScaleApplier` 采用的策略是“慢放时缩短 `fixedDeltaTime`、加速时保持 `fixedDeltaTime` 不变”：

- 慢放时把 `fixedDeltaTime` 按当前倍率缩短（下限比例限制由内部的 `MIN_FIXED_DELTA_RATIO` 控制），使物理引擎在单位真实时间内执行同样频率的模拟步，慢放画面平滑。副作用是步长与项目默认物理步长不同，对步长敏感的物理对象（如车辆、布娃娃）在慢放下行为可能略有偏差。
- 加速时保持 `fixedDeltaTime` 不变，避免把物理步长放大导致物体穿透碰撞体（隧穿）。倍率上限设为 `8` 也是为了避免单步位移过大。

另外两种物理时间方案的特点供调整时参考：

- 固定 `fixedDeltaTime` 不变、只改 `timeScale`：物理行为在任何倍率下最一致，但慢放时单位真实时间内的物理步数变少，画面会显得一顿一顿。
- 关闭 Unity 自动物理模拟并手动调用 `Physics.simulate`：可以完全自定义物理推进时间，但需要自己处理与 `FixedUpdate` 和其他物理控制组件的时序关系。

## 边界保护规则

`GameplayClock` 内部对异常输入做了保护：

- 单帧时间上限：真实帧间隔 `unscaledDeltaTime` 超过 `0.25` 秒时按 `0.25` 秒计算（常量 `GameplayClock.MAX_DELTA_SECONDS`），避免切后台、断点调试或卡顿恢复后一帧位移过大。注意这个上限作用于缩放前的真实帧时间，加速倍率会在此基础上等比放大结果。
- `FixedDeltaTime` 计算：暂停时 `DeltaTime` 和 `FixedDeltaTime` 都为 `0`；非暂停时 `FixedDeltaTime` 取自传入的固定步长参数（同样限制在 `0.25` 秒以内）。
- 同帧重复推进去重：每次 `Advance` 传入一个推进戳 `stamp`（Unity 驱动传 `Time.frameCount`），如果与上一次推进戳相同则直接忽略。场景中即使存在第二个驱动器也不会把同一帧时间加两次。
- 非法倍率处理：传入的倍率为 `NaN`、小于等于 0 或无穷大时，本帧按 `0` 倍率处理，不污染累计时间 `Time`。
- 组件停用保护：驱动器 `OnDisable` 时调用 `Halt()` 把本帧的 `DeltaTime`、`UnscaledDeltaTime` 和 `FixedDeltaTime` 立即归零。
- 首次推进前状态：第一次调用 `Advance` 之前，时钟的所有时间属性都是 `0`。

## 使用约定

1. UI 动画使用非缩放时间：LitMotion 动画使用 `LMotion.Create(...).WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)`。LitMotion 默认使用受 `timeScale` 影响的调度器，漏设会在暂停时卡住 UI 动画。窗口自身的开合动画和转场动画也要确认使用非缩放调度。
2. 流程等待使用真实时间：资源加载超时、过场计时、UI 延迟关闭等使用 `DelayType.Realtime` 或 `UnityEngine.Time.unscaledDeltaTime`。只有“玩法内的战斗倒计时”才用 `DeltaTime`（暂停时这种倒计时应跟着停）。
3. 音频独立处理：本模块不修改 `AudioListener` 或音频播放器速度。需要暂停或压低背景音乐时，在音频管理代码中订阅 `IGameplayTimeService.Changed` 自行处理。
4. 场景切换前复位倍率：`Time.timeScale` 是全局状态，带着暂停离开 Gameplay 会冻住后续转场动画。`GameplaySceneLifecycle.OnExitSceneAsync` 在清理的第一步调用 `GameplayTime.ResetAll()` 恢复 `timeScale = 1`。
5. 不要在 `FixedUpdate` 中读取 `DeltaTime`：在 `FixedUpdate` 阶段做移动请读取 `FixedDeltaTime`，`DeltaTime` 是帧间隔，在 `FixedUpdate` 中读取会导致不同帧率下速度不一致。
6. 命名空间冲突提醒：本模块目录的命名空间是 `GameJam.Service.Time`，在该命名空间或其子命名空间中直接写 `Time` 会被编译器解析为该命名空间而不是 `UnityEngine.Time`，报 CS0234。在本模块代码中访问引擎时间请写全 `UnityEngine.Time`。

## 常见错误

- 关闭暂停菜单后游戏仍不动：暂停句柄没有归还。检查窗口关闭路径是否走到了 `OnClosed`，或 `OnDestroy` 是否有兜底 `ReleaseAll(this)`。
- 暂停菜单打开后按钮无响应或动画卡住：检查菜单动画是否使用了 LitMotion 默认时间缩放调度器，或计时是否用了 `Time.deltaTime`。
- 慢放时物理抖动或行为异常：检查 `UnityTimeScaleApplier` 是否生效、`MIN_FIXED_DELTA_RATIO` 下限是否过小，或对物理参数敏感的对象是否受步长变化影响。
- 加速后物体穿过碰撞体：检查倍率是否过高，必要时调整倍率上限或改用固定步长累加器方案。
- 时钟属性一直为 0：`[GameplayClock]` 宿主对象被外部销毁，或 `UnityGameplayClockDriver` 被停用触发了 `Halt()`。该宿主由 `GameRuntime.InitializeGameplayTime` 创建并经 `SceneRootHost` 放入常驻场景，不应被手动删除。
- 在 `FixedUpdate` 中速度随帧率变化：确认移动计算读取的是 `FixedDeltaTime` 而不是 `DeltaTime`。

## 手动检查清单

修改时间系统相关逻辑后，可在 Gameplay 中按以下顺序手动检查行为是否符合预期：

1. 按 ESC 打开游戏内菜单：角色移动、物理模拟和过场计时停止，菜单按钮动画和鼠标点击响应正常。
2. 点击返回游戏：游戏恢复原有速度，没有残留暂停。
3. 在暂停状态下点击返回标题：转场遮罩动画正常播放并完成场景切换，不会卡在黑屏。
4. 连续开关暂停菜单数次后返回游戏：`Time.timeScale` 恢复为 `1`。
5. 在代码中临时调用 `PushScale` 推入 `0.5` 倍率：角色移动和物理变慢，UI 动画速度不变，句柄释放后恢复 `1` 倍速。
