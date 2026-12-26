# Godot 适配

完整接入步骤见 [Godot Getting Started](../getting-started/godot.md)。

在 Godot 场景线程上创建 `UIContext`，只在该线程使用 CommonGameUI。加载数据后，先[回到该线程](../manual/async-and-errors.md#在-ui-线程继续执行)，再修改已绑定的 ViewModel 或打开窗口。

## 资源与控件

- PackedScene 根挂载继承适配 UINode 的业务脚本（Control），注册使用 res:// 路径。
- 空挂载与全屏资源根设 MouseFilter.Ignore；实际面板接收输入。
- AttachToAsync／BindAsync 借用已有 Control；GetControl 按相对路径访问控件。

```csharp
var ui = UI.Create(this);
ui.Register<InventoryView>("res://UI/Inventory.tscn");
var windows = await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows", mount);
var inventory = await windows.OpenAsync<InventoryView>();
Button close = inventory.GetControl<Button>("Content/Close");
```

使用 `BindClick("Save", SaveAsync, protect: this)` 锁定整个 View 时，Godot 适配器会同时禁用 `ScrollContainer`（含 `ListView`）内部横向和纵向滚动条的鼠标输入与焦点。每次解除保护时，各滚动条恢复本次锁定前的 `MouseFilter` 和 `FocusMode`。例如，第一次保存后禁用的滚动条在第二次保存结束后仍保持禁用。

## 原生按钮事件

为键盘和手柄配置焦点邻居及 Tab 顺序。通过 `GrabFocus()` 选择或恢复目标控件。若 Tab 移到背景按钮，Enter 仍可能触发原生信号或改变选中状态。

强类型 View 优先使用 `BindClick("Content/Sell", SellItem)`。若直接通过 `button.Pressed += OnSellRequested` 订阅事件，请自行管理订阅，在回调中[检查所属 View](../manual/input-and-focus.md#原生事件与自定义处理)。所属 View 销毁时要解除监听。

## 要点

- 用 `ui.BindLifetime(sceneRoot)` 绑定场景，或 `node.BindLifetime(owner)` 绑定节点，见[生命周期](../manual/lifecycle.md)。
- 在场景线程、owner 进入树后调用 Create；loader／logger 可自行替换。
- Slide／Scale 使用独立内容包装层，避免布局 Container 重写动画位置。
- 动态场景实例由框架销毁；借用控件由原场景拥有。转移新控件所有权时显式传 owned: true。
- 默认资源加载器在场景线程同步调用 `ResourceLoader.Load`；`LoadAsync` 返回已完成任务，不代表后台加载。加载期间无法中断，返回后会检查取消令牌。释放场景前 await `ui.DisposeAsync()`。

[Godot API](../api/godot.md) · [资源管理](../manual/resources.md)
