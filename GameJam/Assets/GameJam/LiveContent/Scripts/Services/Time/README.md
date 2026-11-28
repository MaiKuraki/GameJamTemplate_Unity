# 玩法时间（GameplayTime）

暂停、慢动作、加速的统一入口，外加一个给玩法代码读的可缩放时钟。**UI 与音频不跟随。**

## 目录结构

```text
LiveContent/Scripts/Services/Time/
  ── 策略层（纯逻辑，不碰 UnityEngine）
  IGameplayTimeService.cs            契约 + GameplayTimeState + GameplayTimeHandle
  GameplayTimeService.cs             暂停 / 倍率合成器
  ── 应用层（把合成结果写进某个时间载体，可多个并联）
  IGameplayTimeApplier.cs            载体抽象
  UnityTimeScaleApplier.cs           写 Time.timeScale / fixedDeltaTime
  CompositeGameplayTimeApplier.cs    多个载体扇出（允许空集合）
  ── 时钟层（给玩法代码读的时间）
  IGameplayClock.cs                  时钟契约
  GameplayClock.cs                   纯 C# 实现，只接受外部推进
  UnityGameplayClockDriver.cs        MonoBehaviour，每帧把引擎时间推进给时钟
```

## 三层结构

```text
          PushPause / PushScale / ReleaseAll / ResetAll        ← 调用方只认这一层
                      ↓
  策略层  IGameplayTimeService → GameplayTimeService
          任一暂停即冻结，多个倍率相乘后夹到 [0.05, 8]
                      ↓ Apply(appliedTimeScale)
  应用层  CompositeGameplayTimeApplier → [UnityTimeScaleApplier, ...]
          决定「倍率落到哪个时钟载体上」
                      ↓
  时钟层  GameplayClock ← UnityGameplayClockDriver（Update，执行序 -10000）
          给玩法代码一个暂停即停的 DeltaTime / Time / Tick
```

分层理由：策略层不认识 `UnityEngine`，所以暂停语义可以脱离引擎单测；载体可以换（`Time.timeScale` → WorldTime → 联机 tick 累加器）而策略层不改；玩法代码读时钟而不是 `Time.deltaTime`，将来即使不再用 `timeScale` 也无需改玩法。

合成规则（策略层）：

- 任一个暂停句柄存在 → 玩法时间冻结（`appliedTimeScale = 0`）。
- 多个倍率句柄**相乘**，再夹到 `[0.05, 8]`。
- 暂停期间 `Scale` 保留原值、`AppliedTimeScale` 为 0，HUD 可以显示「2x 已挂起」。
- 句柄重复 `Dispose` 安全；`ReleaseAll(owner)` 释放某 owner 的全部句柄；`ResetAll()` 释放全部并恢复 1 倍速。

## 接入

### 1. 暂停（已接入）

`UIWindowInGameMenu` 在 `OnOpened` 压入暂停、`OnClosed` 归还、`OnDisable` 兜底 `ReleaseAll`。其它窗口要暂停玩法照抄：

```csharp
private GameplayTimeHandle _pauseHandle;

protected override void OnOpened()
{
    base.OnOpened();
    _pauseHandle = gameplayTime.PushPause(this);
}

protected override void OnClosed()
{
    base.OnClosed();
    _pauseHandle.Dispose();
    _pauseHandle = default;
}

private void OnDisable()
{
    gameplayTime?.ReleaseAll(this);
}
```

### 2. 慢动作 / 加速

```csharp
// 命中时慢放到 0.3 倍，0.2 秒后恢复
GameplayTimeHandle slow = gameplayTime.PushScale(this, 0.3f);
await UniTask.Delay(200, DelayType.Realtime, cancellationToken: token);
slow.Dispose();
```

多个来源叠加时乘算，例如 0.5 × 2 = 1；要「取最慢」而不是相乘，改 `GameplayTimeService.Apply` 里的合成方式。

### 3. 玩法代码读时间

```csharp
IGameplayClock clock = Singleton<GameInstance>.Instance.GameplayClock;

float dt = clock.DeltaTime;              // 暂停时为 0，倍率已乘好
float fixedDt = clock.FixedDeltaTime;    // FixedUpdate 阶段用这个，不要用 dt
float realDt = clock.UnscaledDeltaTime;  // 真实帧间隔，暂停也有值
double elapsed = clock.Time;             // 累计玩法时间，暂停不增长
long frame = clock.Tick;                 // 推进次数，暂停期间仍递增
```

用 `Tick` 而不是 `Time` 做「每 N 帧一次」的逻辑：`Time` 受倍率影响，`Tick` 与驱动帧对齐。

### 4. 换 / 加 applier（WorldTime 场景）

只在组合根改一行，策略层与所有调用方零改动：

```csharp
// GameInstance.InitializeGameplayTime
var applier = new CompositeGameplayTimeApplier(new IGameplayTimeApplier[]
{
    new UnityTimeScaleApplier(),   // 过渡期保留，UI/Timeline 仍吃 timeScale
    new WorldTimeApplier(world),   // 新增：把倍率写进 World 的时间源
});
```

`CompositeGameplayTimeApplier` 允许**空集合**：当上层完全接管时间、不再需要写 `Time.timeScale` 时，传空列表即可，策略层照常合成，只是没有人接收。

### 5. HUD 显示

```csharp
gameplayTime.Changed.Subscribe(state => label.SetText($"x{state.Scale:0.#}")).AddTo(this);
```

## 与 World 时间的关系（当前边界）

包内 `CycloneGames.GameplayFramework.Runtime.GameplayWorldTickDriver` 是 **sealed**，`Bind/Unbind` 为 **internal**，`Update` 里直接读 `Time.deltaTime`，没有任何可注入的时间源。**项目侧无法替换 World 的 tick 时间源**，所以现阶段：

- World 的时间仍然只能由 `Time.timeScale` **间接**控制（`UnityTimeScaleApplier` → `timeScale` → `Time.deltaTime`）。
- 本模块的 `GameplayClock` 只服务项目侧玩法代码，不驱动 World。
- 将来要接 WorldTime，**必须由包提供公开扩展点**（例如可注入的 `ITimeProvider`）。在包提供之前，项目侧不越界改包，也不用反射去改 private 字段。

另外 `GameplayWorldTickDriver` 的执行序是 `-9999`，本项目 `UnityGameplayClockDriver` 取 `-10000`，保证同一帧里时钟先推进、玩法 tick 后执行。

## 联机 / 确定性的边界

**本模块只管表现时间，不管模拟时间。**

- `IGameplayClock` 的输入是 `float` 帧间隔，随帧率浮动，**不可用于权威模拟**：同一段逻辑在两台机器上会得到不同的结果。
- 联机 / 回放 / 帧同步需要的是**整数 tick**：固定步长累加器（或服务器下发 tick）逐 tick 推进模拟，倍率只是「一帧跑几个 tick」的换算，不进入模拟状态。
- 因此当项目接入联机后，应该新增一个 tick 驱动的时钟实现（`IGameplayClock` 的另一个实现，或独立的 `ISimulationClock`），把 `Time`/`Tick` 由模拟循环喂进；`GameplayClock` 退回纯表现用途（动画、粒子、镜头阻尼）。
- 暂停在联机下必须由权威端决定；客户端本地 `PushPause` 只应影响本地表现，不能影响模拟 tick。

## 物理三档取舍

`UnityTimeScaleApplier` 选的是第一档：

| 方案 | 做法 | 优点 | 代价 |
| --- | --- | --- | --- |
| **改步长**（当前） | 慢放时 `fixedDeltaTime = base * max(timeScale, 0.1)` | 物理仍按实时步频跑，帧数不暴增，慢放手感自然 | 步长与项目设定不一致，参数敏感的物理（车辆、布娃娃）在慢放下行为会有偏差；倍率下限被 10% 卡住 |
| `Physics.simulate` | 关掉自动模拟，自己按倍率调 `Physics.simulate(dt)` | 完全掌控物理时间，可实现逐帧精确慢放 | 与 `FixedUpdate` 的时序耦合复杂，易与其他包（角色控制器）打架，调试成本高 |
| 固定步长不缩放 | `fixedDeltaTime` 保持不变，只改 `timeScale` | 物理行为在任何倍率下完全一致，最好预测 | 慢放时物理「一顿一顿」：单位时间内的模拟步数不够，画面抖动 |

加速时刻意不改步长（保持基线），因为放大步长会直接带来穿透和隧穿；倍率上限 `MAX_SCALE = 8` 就是为这条兜底。

## 鲁棒性约定

时钟层是玩法的唯一时间来源，五个边界条件在实现里硬性兜住，不依赖调用方自觉：

| 情形 | 处理 | 位置 |
| --- | --- | --- |
| 切后台 / 断点 / 编辑器卡顿后的一帧长达数秒 | 单帧时长夹到 `0.25s`，避免一帧位移几秒 | `GameplayClock.MAX_DELTA_SECONDS` |
| `FixedUpdate` 阶段读时间 | 用 `FixedDeltaTime`；`DeltaTime` 在那里是帧时长，语义错误 | `IGameplayClock` |
| 同帧被推进两次（场景里出现第二个 driver） | 按驱动戳去重，第二次直接丢弃 | `GameplayClock.Advance` 的 `stamp` |
| 倍率为 `NaN` / `0` / 负数 / 无穷 | 当帧按 0 处理，不污染累计时间 | `GameplayClock.Advance` |
| 驱动宿主被 `SetActive(false)` 或组件被 disable | 立即 `Halt()` 把本帧时长归零 | `UnityGameplayClockDriver.OnDisable` |

驱动戳由驱动侧决定：Unity 传 `Time.frameCount`，联机 tick 驱动传 tick 序号。只要同一帧内戳不变，重复调用就是无害的空操作。

两点边界要清楚：上限夹的是**真实**帧时长，加速倍率会等比放大玩法步长，这是加速的本意；首次 `Advance` 之前所有属性都是 0，第一帧的 `FixedUpdate` 因此拿不到步长。

## 必须遵守的约定

1. **UI 动画一律走 unscaled**：`LMotion.Create(...).WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)`。LitMotion 默认吃 `timeScale`，漏设会在暂停时冻住。窗口开合由 UIFramework 的 `LitMotionTransitionDriver` 负责，已满足。
2. **流程类等待用 `DelayType.Realtime`**：资源加载、过场、UI 计时。只有「玩法内倒计时」才用 `DeltaTime`，暂停时那种倒计时本就该停。
3. **音频与暂停无关**：本模块不碰 `AudioListener`、不碰 Wwise / CycloneAudio，需要压低 BGM 请在音频侧自行订阅 `Changed`。
4. **`timeScale` 是全局状态**：带着暂停切场景会把过场冻住。`SceneEntryPointGameplay.OnFinalize` 已调用 `ResetAll()` 兜底。
5. **玩法代码不要直接读 `Time.deltaTime`**：读 `GameplayClock.DeltaTime`，否则将来去掉 `timeScale` 时会漏改。

## 常见错误

- **退出暂停后游戏仍是静止的**：句柄没有归还，或窗口被销毁时未走 `OnClosed`。用 `ReleaseAll` / `ResetAll` 兜底。
- **暂停菜单打开后按钮点不动**：UI 用到了受 `timeScale` 影响的动画或 `DelayType.DeltaTime`。
- **慢放时物理抖动**：`UnityTimeScaleApplier` 已按倍率缩短 `fixedDeltaTime`，若改倍率下限记得同步检查 `MIN_FIXED_DELTA_RATIO`。
- **加速后物理穿透**：加速刻意不改 `fixedDeltaTime`，倍率过高时单帧位移会变大，必要时调 `MAX_SCALE`。
- **时钟不动**：`[GameplayClock]` 宿主被误销毁，或 `UnityGameplayClockDriver.Bind` 没被调用。它在 `GameInstance.Initialize` 里创建，`Dispose` 里解绑销毁。
- **`FixedUpdate` 里位移明显偏快或偏慢**：读了 `DeltaTime` 而不是 `FixedDeltaTime`。帧率越高偏差越大，是语义错误而非精度问题。
- **物理行为在慢放下和正常速度不一致**：慢放改写了 `fixedDeltaTime`，参数敏感的物理（车辆、布娃娃）本来就会偏离；要完全一致就得放弃慢放改步长的做法，见上面的取舍表。
- **`Time.timeScale` 编译报 CS0234**：本目录的命名空间是 `GameJam.Service.Time`，裸写 `Time` 会被解析成这个命名空间而不是 `UnityEngine.Time`。本目录内的引擎时钟访问一律写全名 `UnityEngine.Time.xxx`。

## 验证步骤

1. Gameplay 里按 ESC 打开暂停菜单：角色、物理、Timeline 全部停住，菜单动画与鼠标响应正常。
2. 点「返回游戏」：玩法恢复，无「卡一帧」以外的异常。
3. 暂停状态下点「返回标题」：过场正常播放并完成（不会停在黑屏）。
4. 连续开关暂停菜单 5 次：`Time.timeScale` 最终为 1，Console 无异常。
5. 调 `PushScale(this, 0.5f)` 后观察角色位移变慢、UI 动画速度不变。
6. 打印 `GameplayClock.DeltaTime` / `Tick`：暂停时 `DeltaTime == 0` 且 `Tick` 继续递增，恢复后 `DeltaTime` 回到正常帧间隔。
