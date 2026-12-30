# 异步、取消与错误

打开、转场、等待答案和关闭用 `await`。注册、查询和配置保持同步。

## 请求何时执行

调用 `OpenAsync`、`CloseAsync`、`CloseAllAsync`、`SwitchAsync` 或返回方法只把请求入队。即使资源已经就绪，调用本身也不会启动动画、禁用输入或切换页面。Unity 和 Godot 适配器在 UI 线程推进内核。内核每帧收集一次请求，按顺序启动可执行的操作并保护关联输入。回调中新增的请求最早在下一帧启动。需要防止同一动作在这之前重复触发时，使用[按钮保护](input-and-focus.md)。

每次调用有自己的结果。`CloseAsync` 的每个请求都可独立取消。比如两个入口请求关闭同一窗口，退场只播放一次。最终复核通过前，任一入口取消，另一条请求仍能关闭窗口。若两条都取消，内核停止播放、恢复原窗口和交互，不发 `OnClose()`。最终复核通过后，取消不能撤销这次提交。放弃等待也不会撤回请求。

`CloseAllAsync()` 不接收取消令牌。清空入队后，调用方无法撤回。容器销毁或上下文关闭仍可能中断清空。等待返回的操作可确认清理完成并获知错误。

当 `CloseAllAsync()` 取消尚未提交的 `OpenAsync()` 时，调用方通过 `await` 等待该打开请求时会收到 `OperationCanceledException`。框架不为正常的请求取消记录错误。若清理另有失败，仍单独报告。

多个调用方可以等待同一个 `UIOperation`。完成前登记的 `OnCompleted` 回调按登记顺序执行。如果某个回调同步抛错，框架记录异常并继续通知其他等待者。操作结果保持不变。完成后手动登记的回调立即执行，异常直接抛给调用方。

## 一个请求失败时

例如，左右两个栈在同一帧分别打开背包和装备页。

```csharp
var inventory = left.PushAsync<InventoryView>();
var equipment = right.PushAsync<EquipmentView>();
await Task.WhenAll(inventory, equipment);
```

如果引擎在启用装备页的子控件时抛错，且原状态可以恢复，右栈保留原页，左栈仍然打开背包。第一条进入通知就能读到两个栈的最终状态。`Task.WhenAll` 会向调用方报告失败，`inventory` 任务仍然成功。

一次 `CloseAllAsync()` 或 `PopToAsync()` 可以影响多个窗口，这些变更一起成功或回滚。清空同时包含强类型和注册式窗口时也遵守这条规则。后续打开单独结算。若多个调用方共用一次关闭，仍在等待的调用方都收到这次关闭的执行结果。

## 用法

异步任务直接 await，或交给帧入口观察。正常退出先清理 Context，再销毁引擎挂载。

```csharp
await pages.PushAsync<InventoryView>(cancellationToken: token);
await modals.CloseToAsync(shop, playAnimation: false, cancellationToken: token);
await ui.DisposeAsync();
// When handling an exception at an application boundary, secondary cleanup
// failures remain available as original exceptions:
// IReadOnlyList<Exception> secondary = UIFailure.GetSecondaryExceptions(error);
```

## 在 UI 线程继续执行

**CommonGameUI 仅支持单线程使用。** 所有框架调用都在创建 `UIContext` 的 UI 线程上执行，包括查询、等待 `UIOperation`、读取已完成结果和释放资源。多条请求可以在同一线程上跨帧等待。

例如，收到对局结果后，先回到 UI 线程，再更新已绑定的 ViewModel 或打开结算页。业务代码在 `await` 外部任务后负责回到该线程。在 View 内调用 `this.CloseAsync()`，目标是调用时的那次打开。

保存完成时若只想关闭发起保存的那次打开，在第一次 `await` 前先保存 `Self`。以下示例中的保存操作在 UI 线程恢复。即使缓存的 View 已经重开，旧引用也无法关闭新窗口。

```csharp
var opening = Self;
await SaveAsync();
await opening.CloseAsync();
```

## 打开页面，等待关闭后继续

例如玩家关闭背包后，调用方继续刷新大厅。`OpenAsync／PushAsync` 只等待打开；`WaitForCloseAsync` 等待玩家或其他代码结束这次打开：

```csharp
using UIFramework;

var inventory = await pages.PushAsync<InventoryView>();
await inventory.WaitForCloseAsync(token);
// Continue the caller's flow after inventory closes.
```

同一扩展适用于 Panel、Stack 和 Modal，两端引擎用法一致。等待包含退出动画、关闭通知及缓存归还／销毁清理；Hide、覆盖或失活不会完成它。KeepAlive 关闭也会完成，不能用 Lifetime 替代。

调用时捕获当前打开会话；缓存重开是新会话，不改变旧等待。重复 Single 打开等待同一会话。取消 Token 只取消当前等待，不关闭界面或取消其他等待。关闭准备失败时窗口仍在，等待继续；关闭提交后的清理失败原样传播。直接销毁或父级清理也会在该窗口清理完成后结束等待。

在外部流程中等待，不在自身、祖先或子节点的活动生命周期内等待自身关闭。未通过 Panel／Stack／Modal 打开的 Root、结构容器和内嵌 Tab 没有打开会话，不能使用此接口。需要业务答案时仍使用 `ShowDialogAsync`。

## 一次提交多个关闭请求

离开装备详情时，可以先请求关闭两张已注册的对比浮窗，再用 `WhenAll` 等待两个任务的结果。

```csharp
var closeLeft = left.CloseAsync();
var closeRight = right.CloseAsync();
await Task.WhenAll(closeLeft.AsTask(), closeRight.AsTask());
```

## 要点

- 同一容器按入队顺序处理冲突操作。不同容器可以独立推进。每个请求等待自己的结果和必要清理。
- 生命周期中请求当前操作所属容器或祖先仍报重入错误；初始化子容器可以等待其操作。
- 排队时撤回的请求不会启动。退场中撤回最后一条普通关闭请求时，若无[必须执行的弹窗清理](modals-and-dialogs.md#答案何时生效)，先等待停写和恢复。销毁父节点时仍需清理其子树。
- 商店关闭时，尚未进入的详情页会被取消。框架等待子动画停写和必要清理，重开缓存的商店时保留最后一次提交的子页。强类型与注册式容器可以混用。关闭期间提交的新子请求也会取消。若尝试在失活的父页下新开弹窗，框架会拒绝打开。
- 框架取消操作令牌时，若通过 `CancellationToken.Register` 注册的回调抛错，框架记录原始异常并继续取消。调用方仍会收到取消结果，其他请求照常执行。
- [转场效果](transitions.md)是可选的。效果出错或自行取消时记录原异常，其他效果和窗口操作继续。
- 窗口资源、必要布局或原生状态写入失败时，受影响的操作在清理后传播原始异常。若无法安全恢复显隐、输入或层级，请销毁并重建受影响的 `UIContext`。
- 发布后，同步通知异常只记日志，后续通知继续执行。必要清理的失败仍交给调用方。两者都保留已发布的状态。用 `UIFailure.GetSecondaryExceptions(error)` 查看附加异常。
- 不用 Wait／Result 或未观察任务；帧入口仅在 IsCompleted 后取结果。
- 外部重复 Dispose 共享结果；生命周期中不能销毁自己或祖先。

[生命周期](lifecycle.md) · [常见错误](../troubleshooting.md)
