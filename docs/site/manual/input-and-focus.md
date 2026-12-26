# 输入与焦点

Esc 先处理顶层弹窗，再关对比窗，再返回页面，最后确认退出。

## 判断控件能否接收新输入

CommonGameUI 管理模态输入归属，并保护 `BindClick`、`BindDismiss`、MVVM 命令和双向写回。通过控件所属 View 的 `IsInteractive` 判断能否开始新操作。节点隐藏、尚未完成入场、正在关闭，或自身及祖先有输入锁时，都不接受新操作。内核开始执行操作时才施加保护。取消其中一条请求不会解除其他请求的保护。

商店内弹出购买确认框时，商店可以保持激活，但它的 `IsInteractive` 为 `false`。只有 `UIContext.InputOwner` 指向的弹窗及其子树能通过框架绑定发起新操作。Esc 和遮罩点击只交给持有输入且可交互的弹窗。其他容器仍可[通过代码关闭已有弹窗](modals-and-dialogs.md#失去输入后如何关闭弹窗)。

## 原生事件与自定义处理

内嵌确认框下的原生按钮仍可能收到引擎事件或改变自身选中状态。强类型 View 建议用 `BindClick("Sell", SellItem)` 保护出售操作。若直接订阅 [Unity `onClick`](../integrations/unity.md#原生按钮事件)、[Godot `Pressed`](../integrations/godot.md#原生按钮事件) 或自行处理快捷键，请在执行业务前检查所属 View。

```csharp
private void OnSellRequested()
{
    if (!IsInteractive)
        return;

    SellItem();
}
```

这项检查保护出售操作。若还要求控件自身状态保持不变，请在引擎中配置原生导航和控件行为。

## 强类型窗口按钮

在 `OnCreate` 中绑定一次。同步动作使用 `BindClick("Sort", Sort)`。直接返回 `UIOperation` 的关闭使用 `BindClick("Close", () => this.CloseAsync())`。返回 `Task` 的方法可先等待业务，再等待自己关闭。关闭不会反过来等待按钮回调。

异步动作默认只防止当前按钮重复触发。使用 `BindClick("Equip", EquipAsync, protect: this)` 保护当前页，其他卡片仍可操作。回调完成只解除自己的保护。UI 操作及其等待都在宿主 UI 线程上执行。后台数据交回宿主后再访问 View。

## 关闭、返回和 Esc 共用一组保护

在 `OnCreate` 里为需要互斥的操作创建同一个 `InputGroup`。示例中的 `_modals`、`Views.Confirm` 和草稿标记 `_dirty` 由项目提供。

```csharp
protected override void OnCreate()
{
    var leave = CreateInputGroup();
    BindClick("Panel/Close", TryCloseAsync, protect: leave);
    BindClick("Panel/Back", TryCloseAsync, protect: leave);
    BindDismiss(source => source == DismissSource.Escape
        ? TryCloseAsync() : Task.CompletedTask, protect: leave);
}

private async Task TryCloseAsync()
{
    var lifetime = OpenLifetime;
    if (_dirty && !await _modals.ShowDialogAsync(Views.Confirm, "Discard changes?", lifetime))
        return;
    if (!lifetime.IsCancellationRequested) await this.CloseAsync();
}
```

业务回调开始前就占用该组。重复输入被消费，事后不会重放。同步返回、异步成功、取消或失败都只解除本次保护。框架记录回调失败，保留业务禁用状态。整页保护传 `protect: this`，省略时每个绑定独立保护。强类型 Modal 只向可交互的栈顶投递 `DismissSource.Escape` 或 `DismissSource.Backdrop`。在遮罩上按下后若栈顶发生变化，松开不会误关新栈顶。项目可在 `OnActivated` 中选择原生焦点。

下面的导航示例使用注册式窗口。

## 用法

项目决定返回顺序，由外壳控制挂载外的按钮和全局按键。

```csharp
async Task BackAsync()
{
    if (modals.Current is ConfirmView confirm) confirm.Complete(false);
    else if (modals.Current is SettingsFlowWindow flow && flow.Pages.History.Count > 1)
        await flow.Pages.PopAsync(playAnimation: true);
    else if (modals.Current is { } modal) await modal.CloseAsync();
    else if (compareWindows.Count > 0)
    {
        var window = compareWindows[^1];
        await window.CloseAsync();
        compareWindows.Remove(window);
    }
    else if (pages.History.Count > 1) await pages.PopAsync(playAnimation: true);
    else await AskQuitAsync();
}
// Call only after the project verifies that the current layer is interactive.
```

## 页面首选焦点与历史返回

引擎和项目负责键盘与手柄导航、原生焦点选择和恢复。注册式窗口可在根脚本的 Inspector 中设置 **Preferred Focus**，也可覆写 `GetPreferredFocus()`。Unity 使用 uGUI Selectable，Godot 使用 Control。指定的控件必须属于此窗口。

强类型背包页可记录选中物品的 ID。重新获得输入时，查找当前对应的物品行，通过引擎接口选中它。若该行已移除或禁用，可选择仍然可见的分类按钮。

## 要点

- compareWindows 由项目维护，关闭后移除引用。确认弹窗用业务答案表达取消。
- 当前 Modal 包含多级菜单时，先返回其内部 Stack；首页再关闭 Modal。SettingsFlowWindow 见 [Modal + Stack](modals-and-dialogs.md#单窗口多级菜单modal--stack)。
- 适配器的输入保护保留项目设置的 Disabled 或 interactable 状态。
- 分别测试原生焦点移动和业务操作是否触发。

[Godot 教程](../getting-started/godot.md) · [Unity 教程](../getting-started/unity.md)
