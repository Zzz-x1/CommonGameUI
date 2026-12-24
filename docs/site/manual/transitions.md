# 转场与条件分支

同一背包从大厅进入淡入，从商店进入横移，返回时使用短动画。

## 强类型窗口和内嵌 Tab

背包进入详情时，背包淡出，详情滑入，物品图标飞到标题旁。返回时只淡出详情。以下效果由项目预先配置。使用 `UIFramework.Transitions` 组合不同来源的效果。

```csharp
var open = UIFramework.Transitions.Group(
    exit: fadeInventory, enter: slideDetails, shared: flyIcon);
var pair = UIFramework.Transitions.Pair(open, close: fadeDetails);
await pages.PushAsync(itemDetails, itemId, transition: pair,
    origin: () => inventory.FindBoundIcon(itemId));
await pages.PopAsync();
```

本次覆盖优先，其次是目标 View 的 `Transition`，最后是容器的 `DefaultTransition`。用 `UIFramework.Transitions.None` 显式跳过。打开成功后，直接返回同一次打开的来源时沿用原组合，可用本次返回参数覆盖。跨层返回时按实际目标页重新选择。单个关闭效果作用于离开的页面，组中的两端各自作用于对应页面。来源回调在布局后重新定位控件。没有回调或返回 null 时只省略关联段。请捕获稳定的物品键，避免复用格子指向其他物品。Tab 动画可读 `context.SourceIndex` 和 `context.TargetIndex` 获取声明顺序。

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
