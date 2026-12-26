# PanelContainerNode：独立窗口与实例

用于独立打开、隐藏或关闭窗口：背包隐藏后保留筛选和滚动位置，或同时显示两张装备对比卡。打开一个窗口不会自动隐藏其他窗口，也不会建立返回历史。

## 可选窗口生成器

在 `ItemView : WindowView<int>` 上标记 `[Window("UI/Item")]`，同一命名空间会生成 `Views.Item`。用 `await windows.OpenAsync(Views.Item, 42)` 打开。结果弹窗还能推断结果类型。实例与缓存选项通过特性中的 `WindowMode` 和 `CacheMode` 设置。使用生成定义时省去对应的手写声明。

Unity 在仓库根目录运行 `dotnet build src/UIFramework.Generators -c Release -p:UnityProject=/absolute/path/to/project`。Godot 工程引用 `src/UIFramework.Generators/UIFramework.Generators.csproj` 时设置 `OutputItemType="Analyzer"` 和 `ReferenceOutputAssembly="false"`，资源地址使用 `res://Item.tscn` 等场景路径。此生成器独立于 MVVM 和 Weaver。

## 手写强类型窗口

在实现了 `IUIFrameHost` 的宿主中，用普通 C# View 和资源路径定义单实例窗口。下面的 `windows` 是已挂接的 Panel。资源根提供显示控件，项目无需生成器或 MVVM。

用 `UI.Create` 创建上下文时，Unity 和 Godot 会自动推进窗口操作。Unity 传入 Resources 下的 Prefab 路径，Godot 传入场景路径（如 `res://Item.tscn`）。在 `OnCreate()` 中调用 `BindClick("Close", () => this.CloseAsync())` 即可连接根控件下名为 Close 的按钮。显示根应为 Unity 的 RectTransform 或 Godot 的 Control，无需挂载业务脚本。

```csharp
public sealed class SettingsView : WindowView { }

public sealed class ItemView : WindowView<int>
{
    public int ItemId { get; private set; }

    protected override void OnSetArgs(int id)
    {
        ItemId = id;
    }
}

public static class Views
{
    public static readonly Window<SettingsView> Settings = new Window<SettingsView>("UI/Settings");
    public static readonly Window<ItemView, int> Item = new Window<ItemView, int>("UI/Item");
}
```

```csharp
await windows.OpenAsync(Views.Settings);
var item = await windows.OpenAsync(Views.Item, 1001);
await windows.OpenAsync(Views.Item, 1002);
await item.CloseAsync();
```

首次打开依次执行 `OnCreate()`、写入 `Parameters`、`OnSetArgs` 和 `OnOpen()`。无参页跳过参数交付。两个同步回调都返回后，才应用 `Prepare(load, apply)` 的结果。有入场动画时，框架先用本次参数刷新进入页的绑定，再准备布局并播放动画。播放成功后提交窗口，按输入保护状态开放交互。需要显示成功后的状态时使用 `OnEntered`。

同一 Panel 按 View 类型复用当前打开。第二次传参只触发 `OnSetArgs`，保留 `Self` 和 `OpenLifetime`。更新失败或取消会还原 `Parameters`，业务已写入的控件不会自动还原。可通过 `item.View` 访问打开的实例。真正关闭后引用失效，令牌取消，再执行一次 `OnClose()`。窗口内可在 `OnCreate` 中用 `BindClick(button, () => this.CloseAsync())` 绑定 `IWindowButton`。针对同一次打开的多个关闭请求各自取得结果。若在最终复核通过前全部撤回，原窗口和 `Self` 仍然有效。

## 同时对比两件装备

下面的 `cards` 是另一个 Panel。同一容器中同一 View 类型使用一致的实例策略。两次资源加载即使乱序完成，卡片仍按受理次序排列。

```csharp
var card = new Window<ItemView, int>("UI/Item", windowMode: WindowInstanceMode.Multiple);
var left = await cards.OpenAsync(card, 1001);
var right = await cards.OpenAsync(card, 1002);
await left.HideAsync();
await left.ShowAsync();
await right.CloseAsync();
```

要一次关闭所有对比卡，可调用 `await cards.CloseAllAsync()`。调用方无法撤回清空。隐藏的卡片也会关闭，先前尚未提交的打开请求会取消。Panel 继续挂载。强类型和注册式窗口一起提交关闭。同帧稍后通过任一入口提交的打开请求都独立执行。

隐藏保留打开身份和令牌。同一卡片的请求按序执行。左卡关闭较慢，右卡仍可操作。同时关闭时先发出两个请求，再分别等待结果。

关闭默认销毁实例。定义中指定 `cacheMode: NodeCacheMode.KeepAlive` 后可复用已关闭且空闲的实例。重开取得新的引用和令牌，旧引用失效。旧按钮回调还在运行时另建实例。用 `await ui.ClearCacheAsync<ItemView>()` 清除缓存，仍忙的实例会在回调结束后释放。

强类型窗口支持[入场和退场转场](transitions.md)，同一可见单实例更新参数时不重播。以下示例使用注册式节点。

## 资源结构

每个窗口使用独立 Prefab／PackedScene。Panel 挂载到项目提供的窗口区域，管理其下的实例：

```text
WindowMount              ← PanelContainerNode 挂载
├─ InventoryView         ← 单实例，显示或隐藏
├─ CompareView(item A)   ← 多实例
└─ CompareView(item B)   ← 多实例
```

## 用法

按[创建与挂载](concepts.md#创建与挂载)创建 `PanelContainerNode`，下例命名为 windows。单实例是默认注册方式；已有实例再次打开时复用。

```csharp
ui.Register<InventoryView>("inventory-resource");
var inventory = await windows.OpenAsync<InventoryView>();
await inventory.HideAsync();
var same = await windows.OpenAsync<InventoryView>();
bool exists = windows.TryGet<InventoryView>(out var existing);
await inventory.CloseAsync();
```

same、existing 和 inventory 是同一个实例。Hide 保留节点与控件状态，Open 或 Show 恢复显示；默认 Close 销毁实例，下次 Open 重新创建；配置 KeepAlive 则[关闭后缓存](resources.md#关闭后缓存)。资源字符串替换为 Godot 的 res:// 路径或 Unity 的 Resources 路径。

## 同时打开多个实例

```csharp
ui.Register<CompareView>("compare-resource", windowMode: WindowInstanceMode.Multiple);
var left = await windows.OpenAsync<CompareView>(new ItemArgs("sword-01"));
var right = await windows.OpenAsync<CompareView>(new ItemArgs("shield-01"));
await left.CloseAsync();
await right.CloseAsync();
```

CompareView 继承 `UINode<ItemArgs>`，每张卡接收自己的装备 ID。

## 行为与边界

- Open：单实例已有时复用，隐藏时恢复。
- Hide／Show：保留实例并切换显隐。Close：默认销毁；KeepAlive 退出窗口列表并缓存。
- TryGet 包含隐藏项；多个匹配实例会报歧义。
- 已隐藏再 Hide、已显示再 Show 正常完成，不重播生命周期或动画；其他容器的节点仍报错。窗口数量上限由项目控制。
- 同一次打开的多个关闭请求共用一次退场。每条请求可独立取消。全部在最终复核通过前取消时恢复原窗口。正常关闭后再次请求关闭原引用仍成功。关闭失败会传播原始错误。
- 多级菜单的自动隐藏和逐级返回使用 [Stack](stacks.md)；需要拦截背景页框架绑定操作的确认窗口使用 [Modal](modals-and-dialogs.md)。Panel 不自动恢复“上一个窗口”的输入或焦点。

[容器选择](concepts.md#按流程选择容器) · [资源](resources.md) · [游戏场景](../samples/game-ui-recipes.md)
