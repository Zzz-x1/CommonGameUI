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

本次覆盖优先，其次是目标 View 的 `Transition`，最后是容器的 `DefaultTransition`。用 `UIFramework.Transitions.None` 显式跳过。打开成功后，直接返回同一次打开的来源时沿用原组合，可用本次返回参数覆盖。跨层返回时按实际目标页重新选择。单个关闭效果作用于离开的页面，组中的两端各自作用于对应页面。配置了 `shared` 就会执行该段。`context.Source` 与 `context.Target` 表示实际两端，任一端都可能为空。使用 `context.Entering` 区分方向。若物品已移除，项目可以跳过该图标的绘制和恢复，或为该段选择 `Transitions.None`。不需要图标效果时省略 `shared`。Tab 动画可读 `context.SourceIndex` 和 `context.TargetIndex` 获取声明顺序。

入场动画第一次采样时，新窗口已应用异步准备结果，刷新绑定并完成布局。使用 `ListView` 时可读取已就绪的可见行。此时输入仍受保护，当前窗口和窗口外的参数绑定尚未切换。取消或失败会撤回入场显示，项目仍负责清理自己创建的动画对象。

### 共用一个自定义效果

同一 UIContext 中，两张卡可共享同一个 `TransitionSystem<TState, TArgs>`。配置时调用 `slide.WithArgs(settings)` 并复用返回的效果。参数为实现 `ITransitionTiming` 的结构体，时长单位为秒。系统为每次播放保存独立状态。

1. 数据应用、显示两端并更新布局后，`Prepare` 缓存目标及其初值。
2. `Process(float progress, ref TState state, in TArgs args)` 更新画面。可重写 `Evaluate` 应用曲线。零时长只采样终点。
3. 若同组还有原生动画，先完成的段不再采样。整组停写后执行 `Cleanup`，最后再提交窗口操作。准备中途失败也会清理，请判断资源是否已经取得。

参考 仓库中的 `Demo/Godot/Scripts/CompareView.cs` 和 `Demo/Unity/Assets/Scripts/CompareView.cs`。异步效果可使用 `UIFramework.Transitions.Async(play, cleanup)`，在 `play` 中响应 `context.CancellationToken` 并等待写入停止。

## 注册式节点

## 用法

优先级：节点 Transition → 直接容器 ChildTransition → Context.DefaultTransition。默认 Instant；容器配置不穿透后代容器。

```csharp
var fade = Transitions.Fade(.15);
var slide = Transitions.SlideHorizontal(.20, targetPath: "Content");
ui.DefaultTransition = fade;
pages.ChildTransition = Transitions.Select(context =>
    context.Direction == TransitionDirection.Backward ? fade :
    context.Source is ShopView ? slide : fade);
var inventory = await pages.PushAsync<InventoryView>();
// The ordering/state properties are available on every node:
inventory.TransitionOrder = 10;
inventory.TransitionChanged += state => decoration.Update(state.Progress);
await pages.PopAsync(playAnimation: true);
```

## 要点

- Select 同步按 Phase、Source／Target、Direction 或业务设置选择配方，不修改框架。
- playAnimation=false 只跳过动画，资源、生命周期与清理仍执行。
- TransitionOrder 高值临时画在上方，结束恢复。
- 进度表示动画时间；整个操作是否成功以 await 为准。缓动参数见各引擎 API。

[时间轴](timeline-animation.md) · [Godot API](../api/godot.md) · [Unity API](../api/unity.md)
