# StackContainerNode：窗口历史

用于“只显示当前窗口，返回上一个历史窗口”的流程：大厅 → 背包 → 物品详情，或设置 → 画质 → 高级画质。业务节点可以叫 Window 或 View，不必继承专用 Page 类型。

## 强类型返回与背包状态

用 Unity 或 Godot 适配器创建名为 `pages` 的 Stack。下面使用[内嵌分类的背包](tabs.md)和[物品详情](panels.md)中的 View。资源路径换成项目地址，Godot 场景使用 `res://` 开头的路径。

```csharp
var inventory = new Window<InventoryView>("UI/Inventory", cacheMode: NodeCacheMode.KeepAlive);
var detail = new Window<ItemView, int>("UI/Item");
var bag = await pages.PushAsync(inventory);
await pages.PushAsync(detail, 1001);
await pages.PopToAsync(bag);
await pages.PopAsync();
await ui.ClearCacheAsync<InventoryView>();
```

详情覆盖背包。返回时保留原分类、打开引用和令牌，不重复 `OnOpen`。无参再次推入同一个单实例背包也会直接返回。栈内已有的单实例不接受重新传参。`PopToAsync(bag)` 保留背包并移除上层页面。最后的 `PopAsync()` 真正关闭背包，之后才允许缓存复用。

详情按钮绑定 `() => this.CloseAsync()`，只在本次打开仍是栈顶时关闭。全局返回使用 `PopAsync()`。前序进入在提交前失败时，依赖它的连续返回一起取消。后续指定目标的请求仍独立执行。

以下注册式节点示例用 `playAnimation: true` 显式选择原有动画重载。同一个 Stack 使用一套调用方式。

## 资源结构

每个窗口使用独立 Prefab／PackedScene，业务脚本挂在各自资源根。所有窗口进入同一个 Stack 挂载：

```text
项目宿主
└─ PageMount              ← StackContainerNode 挂载

独立资源：SettingsWindow、GraphicsWindow、AdvancedGraphicsWindow
```

先注册各窗口资源，再按[创建与挂载](concepts.md#创建与挂载)创建 Stack。下例的 windows 为已经初始化的 `StackContainerNode`。

## 多级菜单与逐级返回

```csharp
var settings = await windows.PushAsync<SettingsWindow>();
await windows.PushAsync<GraphicsWindow>();
await windows.PushAsync<AdvancedGraphicsWindow>();

await windows.PopAsync(playAnimation: true); // AdvancedGraphics → Graphics
await windows.PopAsync(playAnimation: true); // Graphics → Settings
```

推进高级画质后，设置和画质窗口保留原实例并隐藏。返回一次销毁高级画质，恢复原画质实例；再次返回恢复原设置实例，其已保存于节点／控件中的状态继续保留。

## 一次回到指定窗口

```csharp
var lobby = await pages.PushAsync<LobbyView>();
await pages.PushAsync<InventoryView>();
await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
await pages.PopToAsync(lobby);
```

`PopToAsync` 清理目标之上的全部窗口，只恢复原大厅，不逐层显示中间窗口。调用时目标已失效或属于其他栈，请求报错。轮到执行时目标已是当前窗口，请求直接成功。

强类型和注册式调用都保留原来的返回目标。若引擎在首次 Tick 前、排队中或转场中销毁原大厅，请求取消，不会改用新开的大厅。

若场景在转场期间销毁背包，详情到大厅的动画继续播放。返回成功后，栈中只剩可交互的大厅。框架不会再次通知或释放背包。

若详情页被销毁，栈根据剩余历史继续返回原大厅。若栈被销毁，或调用方在最终复核通过前取消，请求以取消结束。`CloseAsync` 等业务请求仍按队列调度。

## 避免重复页面

注册默认 `Single`。同一容器、同一种注册类型只保留一个已打开实例。内核调度时，目标已在栈顶则沿用当前实例。位于历史中时按 `PopToAsync` 返回，关闭它上面的页面，不重复插入历史。

```csharp
ui.Register<InventoryView>("inventory-resource");
var inventory = await pages.PushAsync<InventoryView>();
await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
var same = await pages.PushAsync<InventoryView>();
```

same 是原背包，详情已关闭。已打开的 Single 再传创建参数会报错；更新内容使用业务方法。需要同类型多个历史项时，注册 `windowMode: WindowInstanceMode.Multiple`，例如逐层查看不同物品的详情。KeepAlive 只复用已关闭实例，与打开去重独立。

## 行为与边界

| 操作／查询 | 行为 |
| --- | --- |
| PushAsync&lt;T&gt; | Single 复用或返回已有窗口；无已有实例或 Multiple 时创建并加入历史 |
| PopAsync | 移除当前窗口，按注册策略销毁或缓存，恢复前一个实例 |
| PopToAsync(target) | 关闭目标之上的窗口，按注册策略销毁或缓存，直接恢复目标实例 |
| Current | 当前窗口；空栈时为 null |
| History | 从最早到当前的实例列表，包含当前窗口 |

- 没有正在执行的返回请求时，若栈顶详情绑定的游戏对象或场景销毁，栈会直接显示上一页，按实际状态变化发送可见性与激活通知。此时只恢复已有实例，不播放返回动画，也不执行 `OnEnteringAsync`／`OnEntered`；需要每次重新激活都运行的逻辑放在 `OnActivated`。直接销毁中间页只移除该条历史，父级整体销毁时不会重新激活页面。
- 稳定状态只有当前窗口显示；过场动画可能同时显示前后窗口。无需切换动画时，对 Push／Pop 传 `playAnimation: false`。
- `PopAsync` 可以移除最后一个窗口，此后栈为空；空栈再次 Pop 正常完成；连续提交两次 Pop 会依次返回两步，不合并请求。多级弹窗的首页返回通常关闭整个流程，见 [Modal 内的 Stack](modals-and-dialogs.md#单窗口多级菜单modal--stack)。
- 默认出栈销毁；KeepAlive 启用[关闭后缓存](resources.md#关闭后缓存)，缓存实例不属于历史。
- Stack 管历史和显隐，不自动创建遮罩或取得模态输入所有权。需要这些能力时组合 Modal。

[容器选择](concepts.md#按流程选择容器) · [生命周期](lifecycle.md) · [返回与焦点](input-and-focus.md)
