# 输入与焦点

Esc 先处理顶层弹窗，再关对比窗，再返回页面，最后确认退出。

## 判断控件能否接收新输入

手动处理按键时，检查控件所属节点的 `IsInteractive`。`BindClick`、MVVM 命令和双向写回都会检查它。节点隐藏、尚未完成入场、正在关闭，或自身及祖先有输入锁时，都不接受新操作。隐藏一张对比卡时，另一张仍可点击。如果第二张卡也申请关闭，内核开始执行关闭操作时，它才停止接受新操作。取消其中一条请求不会解除其他请求的保护。

商店内弹出购买确认框时，商店可以保持激活，但它的 `IsInteractive` 为 `false`。只有 `UIContext.InputOwner` 指向的弹窗及其子树能接受新操作。Esc 和遮罩点击只交给持有输入且可交互的弹窗。其他容器仍可[通过代码关闭已有弹窗](modals-and-dialogs.md#失去输入后如何关闭弹窗)。

## 强类型窗口按钮

在 `OnCreate` 中绑定一次。同步动作使用 `BindClick("Sort", Sort)`。直接返回 `UIOperation` 的关闭使用 `BindClick("Close", CloseSelfAsync)`。返回 `Task` 的方法可先等待业务，再等待自己关闭。关闭不会反过来等待按钮回调。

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
    if (!lifetime.IsCancellationRequested) await CloseSelfAsync();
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
    else if (modals.Current is { } modal) await modals.CloseAsync(modal);
    else if (compareWindows.Count > 0)
    {
        var window = compareWindows[^1];
        await windows.CloseAsync(window);
        compareWindows.Remove(window);
    }
    else if (pages.History.Count > 1) await pages.PopAsync(playAnimation: true);
    else await AskQuitAsync();
}
// Call only after the project verifies that the current layer is interactive.
```

## 页面首选焦点与历史返回

在窗口根脚本的 Inspector 中，把首选按钮拖到 **Preferred Focus**。Unity 使用 uGUI Selectable，Godot 使用 Control；需要动态决定时，原生节点可覆写同名的 `GetPreferredFocus()`。指定的控件必须属于此窗口。

Stack 首次显示且没有其他窗口持有有效焦点时，选中首选控件。从装备行进入详情再返回，框架先尝试选中原来的装备行。若该行已移除或禁用，改选首选控件，再尝试窗口内首个可用控件。缓存重开按一次新打开处理。模态拥有输入时优先，显示普通 HUD 不会抢走其他页面的焦点。Tab 仅在焦点原属于切出的内容时把它移入新内容，分类按钮保留已有焦点。

## 要点

- compareWindows 由项目维护，关闭后移除引用。确认弹窗用业务答案表达取消。
- 当前 Modal 包含多级菜单时，先返回其内部 Stack；首页再关闭 Modal。SettingsFlowWindow 见 [Modal + Stack](modals-and-dialogs.md#单窗口多级菜单modal--stack)。
- 输入门保留按钮业务 Disabled／interactable 状态；焦点只恢复到有效、可见、可用的控件。
- 键盘导航由引擎配置，完整输入与任务观察见教程。

[Godot 教程](../getting-started/godot.md) · [Unity 教程](../getting-started/unity.md)
