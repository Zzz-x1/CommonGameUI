# 转场与条件分支

同一背包从大厅进入淡入，从商店进入横移，返回时使用短动画。

## 强类型窗口和内嵌 Tab

背包进入详情时，背包淡出，详情滑入，物品图标飞到标题旁。返回时详情淡出，物品仍匹配时图标飞回。以下效果由项目预先配置。使用 `UIFramework.Transitions` 组合不同来源的效果。

给图标效果定义项目参数。时长从可编辑配置读取，单位为秒。

```csharp
public readonly struct IconArgs : ITransitionTiming
{
    public int ItemId { get; }
    public float DurationSeconds { get; }

    public IconArgs(int itemId, float seconds)
    {
        ItemId = itemId;
        DurationSeconds = seconds;
    }
}
```

这里的 `flyIcon` 是项目实现的 `TransitionSystem<IconState, IconArgs>`。在 `Prepare` 中根据背包页面和物品 ID 查找当前图标。返回时背包是目标页，需要重新核对。

```csharp
var args = new IconArgs(itemId, settings.FlightSeconds);
var flight = flyIcon.WithArgs(args);
var open = UIFramework.Transitions.Group(
    exit: fadeInventory, enter: slideDetails, shared: flight);
var close = UIFramework.Transitions.Group(exit: fadeDetails, shared: flight);
var pair = UIFramework.Transitions.Pair(open, close);
await pages.PushAsync(itemDetails, itemId, transition: pair);
await pages.PopAsync();
```

本次调用的配置优先，其次是目标 View 的 `Transition`、直接容器的 `DefaultTransition` 和 `ui.DefaultTransition`。上下文初值为 `Transitions.None`。直接返回原来那次打开的页面时，沿用已选效果，包括显式的 `Transitions.None`。返回请求可以覆盖这个选择。打开时没有配置效果的页面，返回时可以继承之后设置的默认效果。跨层返回按实际目标页重新选择。

`Pair` 的每个方向可以是单个效果或一个 `Group`。单个关闭效果作用于离开的页面。组内的 `exit`、`enter` 和 `shared` 各接收单个效果。`context.Source` 与 `context.Target` 表示实际两端，任一端都可能为空。用 `context.Entering` 区分方向，Tab 动画还可通过 `SourceIndex` 和 `TargetIndex` 读取声明顺序。

### 根据设置或控件选择效果

- 需要根据动效设置跳过整次播放时，在窗口或 `Pair` 的对应方向使用 `UIFramework.Transitions.Select`。异步准备结果应用后，选择器只执行一次。返回 `Transitions.None` 与直接指定它一样，无需等待动画所需的可见行。
- 需要查找物品图标时，在 `shared` 段使用 `UIFramework.Transitions.Select`，或在效果的 `Prepare` 中查找。此时绑定已刷新，布局和可见行已就绪。即使缺少一端，配置的 `shared` 仍会执行。若物品已移除，选择器可返回 `Transitions.None`，只跳过图标动画。

第一次采样前，缓存重开的窗口也已排到正确层级。多个 Panel 按请求受理顺序排列。播放期间输入仍受保护，当前窗口和窗口外的参数绑定尚未切换。取消或失败会撤回入场显示并保留原页面顺序，项目负责清理自己创建的动画对象。

### 共用一个自定义效果

同一 UIContext 中，两张卡可共享同一个 `TransitionSystem<TState, TArgs>`。配置时调用 `slide.WithArgs(settings)` 并复用返回的效果。参数为实现 `ITransitionTiming` 的结构体，时长单位为秒。系统为每次播放保存独立状态。

1. 数据应用、显示两端并更新布局后，`Prepare` 缓存目标及其初值。
2. `Process(float progress, ref TState state, in TArgs args)` 更新画面。可重写 `Evaluate` 应用曲线。零时长只采样终点。
3. 若同组还有原生动画，先完成的段不再采样。整组停写后执行 `Cleanup`，最后再提交窗口操作。准备中途失败也会清理，请判断资源是否已经取得。

参考仓库中的 `Demo/Godot/Scripts/CompareView.cs` 和 `Demo/Unity/Assets/Scripts/CompareView.cs`。强类型窗口和注册式节点都可用 `UIFramework.Transitions.Async(play, cleanup)`。同组其他段失败时，`play` 收到的 `context.CancellationToken` 会取消。请在播放器停止写入后再结束任务。

## 注册式节点

## 用法

两种调用方式都会继承 `ui.DefaultTransition`。显式指定 `Transitions.None` 会停止继承。注册式节点还可以用 `playAnimation: false` 跳过本次动画。两个引擎使用 Core 的选择器，效果由各自的适配器提供。以下以 Unity 为例。

```csharp
var fade = UIFramework.Unity.Transitions.Fade();
var slide = UIFramework.Unity.Transitions.SlideHorizontal(targetPath: "Content");
ui.DefaultTransition = fade;
pages.DefaultTransition = UIFramework.Transitions.Select(context =>
    context.Direction == TransitionDirection.Backward ? fade :
    context.Source is ShopView ? slide : fade);
var inventory = await pages.PushAsync<InventoryView>();
inventory.TransitionOrder = 10;
inventory.TransitionChanged += state => decoration.Update(state.Progress);
var snapshot = inventory.TransitionState;
float progress = snapshot?.Progress ?? 0;
TransitionPhase? phase = snapshot != null && snapshot.IsRunning
    ? snapshot.Context.Phase
    : (TransitionPhase?)null;
await pages.PopAsync(playAnimation: true);
```

## 要点

- Select 同步按 Phase、Source／Target、Direction 或业务设置选择配方，不修改框架。
- playAnimation=false 只跳过动画，资源、生命周期与清理仍执行。
- TransitionOrder 高值临时画在上方，结束恢复。
- 进度表示动画时间；整个操作是否成功以 await 为准。缓动参数见各引擎 API。

[时间轴](timeline-animation.md) · [Godot API](../api/godot.md) · [Unity API](../api/unity.md)
