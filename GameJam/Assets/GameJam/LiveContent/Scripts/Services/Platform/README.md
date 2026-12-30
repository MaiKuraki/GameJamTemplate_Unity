# Platform（平台服务模块）

## 概述

Platform 模块提供设备设置持久化、图形与画质参数应用以及主相机管理三项平台层功能。代码位于 `Assets/GameJam/LiveContent/Scripts/Services/Platform/`，命名空间为 `GameJam.Services.Platform`。

该模块由 `GameRuntime`（HotUpdate 组合根）统一创建和持有。业务代码通过 `IGameContext.DeviceSettings` 和 `IGameContext.GraphicsSettings` 访问设置与画质服务。

## 目录与类型说明

- 设置接口与基础契约（`Settings/ISettingsService.cs`）：`ISettingsService<T>`、`ISettingsVersionMigrator<T>`、`IDefaultProvider<T>` 和完整性校验辅助 `SettingsIntegrity`。设置对象通过 `UpdateSettings` 修改才会触发变更事件和后续保存。
- 设备设置服务（`Settings/DeviceSettingsService.cs`）：`DeviceSettingsService` 负责把设置数据以 YAML 格式写入磁盘（`DeviceSettings.yaml`），支持设置数据版本升级（`ISettingsVersionMigrator<T>`）和基于 xxHash64 的 `.checksum` 校验文件。同目录的 `SettingsYamlResolver.cs` 负责组合 VYaml 序列化解析器。
- 图形设置服务（`Rendering/`）：`GraphicsSettingService`（接口 `IGraphicsSettingService`）在运行时应用画质等级、分辨率、全屏状态、帧率上限、垂直同步等参数，并根据设备档位选择初始默认画质（`GraphicsSettingsDefaultProvider`）。
- 主相机与相机栈（`MainCamera/`）：`MainCamera` 组件挂在常驻主相机 Prefab 上，提供 `CameraInst` 属性以及 URP 相机栈操作接口 `AddCameraToStack`、`RemoveCameraFromStack`、`ClearCameraStack` 和 `CameraStackCount`。

注意一个同名类区别：`Services/Settings/DeviceSettings.cs` 中定义的 `GraphicsSettingsData`（命名空间 `GameJam.Service`）是设备设置持久化数据结构的一部分；本模块 `Rendering/` 下的 `GraphicsSettingsData`（命名空间 `GameJam.Services.Platform`）是图形设置服务接口的数据参数。两者名称相同但类型不同，引用时请写全命名空间，不要混用。

## 初始化与生命周期

服务初始化由 `GameRuntime.InitializeAsync` 自动按顺序完成，正常业务代码不需要手动调用初始化方法：

1. 日志后端由 `CycloneGames.Logging.Unity` 在 `BeforeSceneLoad` 阶段自动引导初始化，业务模块直接使用日志接口写日志即可。
2. `GameRuntime` 调用 `new DeviceSettingsService()` 并执行 `Initialize()` 和 `LoadSettings()` 读取磁盘设置，然后创建 `GraphicsSettingService` 并应用画质配置。
3. 进入运行后，业务代码通过注入的 `IGameContext` 获取服务实例。由 Unity 直接实例化的 MonoBehaviour 可通过 `GameRuntimeBridge.TryGet` 获取上下文。
4. 应用停机时由 `GameRuntime` 负责先调用 `SaveSettings()` 保存设置，再调用 `Dispose()` 释放服务。不要绕过组合根手动销毁这些服务实例。

## 修改设置与画质

修改设置时调用 `UpdateSettings` 传入对结构体引用进行修改的委托。注意 `DeviceSettings` 中的 `Graphics`、`Audio`、`Localization` 属性只有 `private set` 访问器，而 `GraphicsSettingsData` 本身是结构体。在 `ref` 委托中应该先取出属性值的局部副本，修改字段后调用 `SetGraphics`（或 `SetAudio`、`SetLocalization`）写回。直接写 `s.Graphics.VSyncCount = ...` 会触发 CS1612 编译错误。

```csharp
using GameJam.Runtime;
using GameJam.Service;
using GameJam.Services.Platform;

public static class GraphicsSettingExample
{
    public static void SetVSync(IGameContext context, bool enabled)
    {
        int vSyncCount = enabled ? 1 : 0;

        // Persist to settings data (saved to disk on shutdown).
        context.DeviceSettings.UpdateSettings((ref DeviceSettings s) =>
        {
            GraphicsSettingsData g = s.Graphics;
            g.VSyncCount = vSyncCount;
            s.SetGraphics(g);
        });

        // Apply to Unity immediately in the current session.
        context.GraphicsSettings.SetVSyncCount(vSyncCount);
    }
}
```

需要把画面相机叠加到主相机上时，获取主相机组件并调用栈接口：

```csharp
using GameJam.Services.Platform;

if (MainCamera.Instance != null)
{
    MainCamera.Instance.AddCameraToStack(uiOverlayCamera, index: 0);
}
```

## 设置文件位置与完整性

设置文件默认写入 `Application.persistentDataPath` 下的 `Settings/DeviceSettings.yaml`。在 Windows 上对应 `%USERPROFILE%/AppData/LocalLow/<公司名>/<产品名>/Settings/DeviceSettings.yaml`，同目录生成 `DeviceSettings.yaml.checksum` 文件记录哈希值。

如果设置文件被外部工具手动修改导致哈希不一致，`LastLoadIntegrity` 会标记为 `Modified`。服务仍然会读取其中的设置值，并在下次执行 `SaveSettings()` 时按新内容重写校验和。

## 常见错误与排查

- 修改了设置但重启后丢失：确认是通过 `UpdateSettings` 修改的，而不是直接改 `Settings` 结构体字段；并确认退出时走的是正常停机流程（`ShutdownAsync` 会执行 `SaveSettings`）。
- 按钮设置项没有触发 UI 刷新：直接改字段不会触发 `OnSettingsChanged` 事件，改用 `UpdateSettings` 后订阅该事件刷新界面。
- 控制台出现 `[DeviceSettings] Not initialized`：在 `GameRuntime` 初始化完成前访问了 `context.DeviceSettings`。业务访问应放在 `GameBootstrap` 状态到达 `Ready` 之后，或场景生命周期的 `OnInitializeSceneAsync` 之后。
