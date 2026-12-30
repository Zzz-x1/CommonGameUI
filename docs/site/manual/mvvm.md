# MVVM 入门

MVVM 是可选模块。它把金币、设置、背包等界面数据放在 VM 中，通过绑定更新控件。未安装时，原有框架接入方式不变。

## 强类型报价

打开商店时传入玩家和价格。让玩家从入场动画第一帧就看到购买资格。余额或报价变化时自动重算。安装下文的 MVVM 模块后导入 `UIFramework` 和 `UIFramework.Mvvm`。
```csharp
[ViewModel]
public class WalletVm
{
    [FieldNotify] public int Gold { get; set; }
}

[ViewModel]
public readonly struct PriceArgs
{
    public readonly WalletVm Player;
    public int Price { get; }

    public PriceArgs(WalletVm player, int price)
    {
        Player = player;
        Price = price;
    }
}

public sealed partial class PriceView : WindowView<PriceArgs>
{
    public bool Affordable { get; private set; }

    protected override void OnCreate()
    {
        var args = this.ArgsSource();
        Bind.Apply(this, args.Player.Gold, args.Price,
            static (view, gold, price) => view.Affordable = gold >= price);
    }
}
```

在顶层 `partial` 窗口中可用生成的 `Bind`。其他 View 使用 `this.GetBinder()`。固定玩家用 `player.AsSource()`，业务选择用 `new BindingSource<WalletVm>()` 的 `AsSource()`，设置 `Value` 后首次显示。来源类型保留完整的 VM 名，例如 `WalletVm` 生成 `WalletVmSource`。直接接收 VM 的窗口使用 `this.ArgsSource().Gold`。VM 由提供者释放。

需要通过 `ArgsSource()` 绑定时，给非泛型参数结构体加上 `[ViewModel]`。生成器把公开的实例字段和可读属性作为只读快照成员。`args.Price` 随窗口换参更新，不能双向写入。引用的类 VM 保留通知、可写属性和命令，因此修改 `Player.Gold` 仍可直接刷新报价。结构体本身不织入通知或命令，也没有 `AsSource()` 和 `BindingSource<T>` 入口。

只用 `Parameters` 或 `OnSetArgs` 接收参数的窗口可以继续使用未标记的结构体，纯 Core 项目无需引入 MVVM。在 `OnSetArgs` 和 `OnOpen` 中通过 `Parameters` 读取本次参数。异步准备完成后，即将入场的页面通过 `ArgsSource()` 显示新值，再布局、播放动画。缓存的详情页从盾牌换成剑，第一帧就显示剑。提交时不会为这次交付再画一次。

其他页面观察这个窗口时，内核统一发布成功的变更后才看到新参数。原位更新可见 Panel 也遵守这条规则，每次成功换参只刷新一次相关绑定，即使值相同。窗口操作取消或失败会还原 `Parameters` 并丢弃本次入场显示。仅有转场效果出错时，窗口仍可提交新参数。显示回调可能在提交前执行，请在 `OnEntered` 中处理需要成功进入的业务。单独改变金币只通知相关成员。对可空的中间 VM 使用 `args.Player.Gold.WhenNull(0)`。计算属性可用 `[FieldNotify("Player.Gold", nameof(Price))]` 声明跨 VM 依赖，路径上的 VM 属性都要标记。

## 编辑价格区间

用两个 `WalletVm` 实例 `low`、`high` 表示金币下限和上限。项目控件 `PricePicker` 显示两个整数，一次提交一对值。将两次写入放在同一个同步回调里，即时报价只读最终区间。

```csharp
var range = this.GetBinder();
range.TwoWay(picker, low.AsSource().Gold, high.AsSource().Gold,
    static (control, min, max) => control.Display(min, max),
    static (PricePicker control, Action<(int Min, int Max)> edit) =>
    {
        control.Edited += edit;
        return () => control.Edited -= edit;
    },
    static (left, right, value) =>
    {
        left.Gold = value.Min;
        right.Gold = value.Max;
    });
```

单个可写生成成员可以省略最后的回调，直接调用 setter。浮点属性配合 Unity Slider 或 Godot Range 可写成 `this.GetBinder().TwoWay(slider, settings.AsSource().Volume)`。窗口参数里的标量只读，修改业务数据时使用显式提交。

Unity uGUI 的 `Toggle`、`InputField` 和 Godot 的 `CheckButton`、`LineEdit` 可分别通过 `Bind.TwoWay(toggle, vm.Fullscreen)`、`Bind.TwoWay(input, vm.PlayerName)` 绑定生成的布尔和字符串成员。购买按钮使用 `Bind.Command(buyButton, vm.Buy)`，点击时再次核对命令资格。

强类型输入默认使用 `Immediate`，每次编辑独立提交。写入后抛错仍会回显已生效的值，传播原始异常。显示时同步触发的编辑不会再次写回。普通展示使用 `EndOfFrame` 按声明顺序合并刷新，已经刷过的绑定再次变化时留到下一帧。即时回调引起的变化分轮处理，连续 128 轮仍有工作会报错。

**升级已有 VM。** 命令资格必须是带 `[FieldNotify]` 的公开 `bool` 属性，并声明依赖，例如 `[FieldNotify(nameof(Gold))] public bool CanBuy => Gold >= 100;`。重写只读计算属性时，重新声明的依赖会完全替换基类依赖。Weaver 拒绝隐藏通知属性或重写可写通知属性。自定义写入逻辑可放入基类 setter 或显式提交。

**选择绑定属性。** 物品 ID 可用 `public int Id { get; init; }`，绑定只能读取它。需要编辑的值使用公开的 `set`。返回引用、指针或 `Span<T>` 等仅限栈上使用的值无法绑定。可用普通属性公开数值或文本。将不支持的类型显式用于通知、命令参数或转换器会导致构建失败。

## 安装

- **Unity**：运行 `scripts/Prepare-Mvvm.ps1`，通过本地 UPM 路径安装 `src/UIFramework.Mvvm.Unity`。项目 asmdef 引用 `UIFramework.Mvvm.Unity`。普通 uGUI 使用 `UIFramework.Mvvm.Unity` 命名空间；绑定 TextMeshPro 控件时，再引用 `Unity.TextMeshPro` 并导入 `UIFramework.Mvvm.Unity.TMP`。Unity 的 ILPostProcessor 自动织入项目程序集。
- **Godot**：运行 `scripts/Prepare-GodotMvvm.ps1 -Project <项目目录>`，安装源代码插件。项目引用 `UIFramework.Mvvm.csproj` 和现有 Godot 适配器，并导入 `build/UIFramework.Mvvm.targets`。在项目设置启用 **UIFramework MVVM**。
- **普通 .NET**：引用 `UIFramework.Mvvm.csproj`，导入上述 targets。构建工具需要 .NET 10 SDK；游戏运行时模块仍为 `netstandard2.1`。

Cecil 只用于构建。普通 VM 不需要继承框架基类；Unity 全局资产继承 `GlobalViewModel`，Godot 资产继承 `Resource`。

## 第一个绑定

```csharp
[ViewModel]
public class PlayerVm
{
    [FieldNotify]
    public int Gold { get; set; }

    [FieldNotify(nameof(Gold))]
    public bool CanBuy => Gold >= 100;

    [Command(CanExecute = nameof(CanBuy))]
    public void Buy() => Gold -= 100;
}
```

正常创建 UIContext 即可，MVVM 自动初始化和释放：

```csharp
var ui = UI.Create(this); // Unity: UI.Create(canvas, events)
```

在节点初始化中提供数据源并绑定：

```csharp
this.SetViewModel("Player", player);
this.Bind("Player.Gold", goldLabel.Bindable().Text, new BindingOptions
{
    Convert = Converters.Find("FormatNumber")
});
this.BindCommand("Player.Buy", buyButton.Bindable().Click);
```

导入 `UIFramework.Mvvm.Godot` 或 `UIFramework.Mvvm.Unity`，在控件后输入 `.Bindable().` 即可补全可用成员。标签的 `Text` 用于显示，按钮的 `Click` 用于执行命令。纯 C# 项目自行提供目标接口。

### 通知 UI 重读服务数据

血量由战斗服务持有时，VM 可以直接读取服务。收到服务的血量事件后，在 UI 线程调用 `NotifyChanged`，已绑定的血条和依赖属性都会刷新。

```csharp
[FieldNotify]
public int Health => combat.Health;

[FieldNotify(nameof(Health))]
public bool IsDefeated => Health <= 0;

private void OnHealthChanged() => this.NotifyChanged(nameof(Health));
```

手动通知接受本 VM 的一个 `[FieldNotify]` 属性名，每次调用都会发布。通过已标记的 setter 修改值时，框架会自动比较新旧值并通知。

## 来源自动解析

`GetViewModel`、代码绑定和 GUI 绑定使用同一规则：先查当前节点的本地来源，没有时按名称查询 Provider。无需提前注入全局 VM。序列化列表会向行提供 `Item`。已有本地实例类型错误时直接报错，不改用全局实例。

背包列表绑定 `Inventory.Items`，详情面板绑定 `Selection`。调用 `SetViewModel("Selection", next)` 只刷新详情，现有列表行和正在加载的行都保留。替换嵌套 VM 时，绑定改为监听新对象；如果它仍提供同一个集合，列表行继续复用。更换集合实例或收到集合的 `Reset` 通知时会重建键索引，按可见范围和缓冲区复用行。

```csharp
var shop = this.GetViewModel<ShopVm>("Shop");
```

自动解析只取得实例，业务准备仍由项目执行。共享实例由 Context 释放；后续 `SetViewModel` 可提供同名本地实例，已有绑定随之更新。

## Unity 全局 VM 目录

创建 `GlobalViewModelCatalog` SO，保存到 `Assets/Resources/UIFramework/Mvvm/` 并添加 SO VM 引用。默认 Provider 使用资产名作为名称（例如 `Player`）；绑定行保存 `Player.Gold`，不保存 VM 引用；无需来源列表、Creation 或手动初始化 Provider。Context 初始化自动注册目录，首次绑定时创建克隆。原资产保持不变，窗口关闭保留全局实例，Context 释放时销毁；Item 与本地注入对象不进入目录。

业务需要直接修改全局状态时，可以取得该 Context 的实例：

```csharp
var player = ui.GetGlobalViewModel<PlayerVm>("Player");
```

## Unity 全局 SO VM

Unity SO VM 继承 `GlobalViewModel`，无需额外 `[ViewModel]` 标记或初始化注册。它用于同一 Context 共享的玩家、商店或设置状态；独立详情、购买流程和列表条目使用普通 C# VM。

```csharp
using System.Threading.Tasks;
using UnityEngine;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;

[CreateAssetMenu(menuName = "Game/ViewModels/Player")]
public sealed class PlayerVm : GlobalViewModel
{
    [SerializeField] private int gold;
    [FieldNotify] public int Gold { get => gold; set => gold = value; }

    protected override void OnInitialize()
    {
        // Prepare shared business state and subscribe to events.
    }

    protected override ValueTask OnDisposeAsync()
    {
        // Unsubscribe and await cleanup if needed.
        return default;
    }
}
```

将资产加入全局目录，通过名称获取。首次使用时克隆、准备数据并执行 `OnInitialize`，成功后才返回或绑定。窗口关闭、隐藏和缓存不会重复初始化或释放共享 VM；Context 最终释放时等待 `OnDisposeAsync`，再销毁 SO。

原始资产和编辑器预览不执行业务回调。初始化失败传播原异常，部分初始化实例仍执行清理。回调可订阅业务事件；不要使用 `async void`，也不要用 Unity `OnEnable／OnDisable` 替代框架回调。循环资产引用不保证循环业务依赖已经初始化。

模板初始值遵循 Unity 序列化规则，使用 SerializeField 或 SerializeReference 保存配置。嵌套 VM 引用会在克隆后的序列化字段中重映射，公开只读属性也可以读取正确的共享实例。

框架拒绝独立 SO 创建、SO 工厂返回值和未登记模板的直接共享获取。`SetViewModel` 仅可借用当前 Runtime 已有的共享 SO 克隆，不能传原资产、外部实例或其他 Runtime 的实例。创建和销毁由框架管理，没有公开的手工初始化／销毁入口。


## 普通 C# VM 与 Godot 的实例方式

| 方式 | 常见场景 | 释放时机 |
|---|---|---|
| Create Instance | 每张装备详情、每个购买流程 | 节点销毁 |
| Manual | 业务服务已经创建的玩家状态 | 项目负责 |
| Shared Asset | 多个窗口共享金币或设置 | 最后一个共享 Context 关闭 |

普通 C# 和 Godot `Resource` 的 `[ViewModel]` 类有公开无参构造时，直接调用 `CreateViewModel<T>` 即可。若背包需要库存服务，在首次创建前用 `RegisterFactory` 传入依赖。

```csharp
ui.GetMvvm().RegisterFactory(() => new InventoryVm(inventoryService));
var inventory = this.CreateViewModel<InventoryVm>("Inventory");
var player = ui.GetGlobalViewModel<PlayerVm>("Player");
this.SetViewModel("Player", player);
```

最后一行提供的是借用引用；共享克隆仍由 Runtime 持有。原始资产用于初始值，运行时不修改它。完全隐藏时只记录变化，重新显示前补齐。仍可见的模态背景照常刷新。KeepAlive 缓存保留 VM 和绑定定义，停用输入并解除监听，重开按本次参数恢复显示；销毁解除绑定并释放独立 VM。见[关闭后缓存](resources.md#关闭后缓存)。

多个 Context 需要共享资产克隆时，在创建节点前调用 `second.ShareMvvm(first)`。最后一个 Context 关闭时自动释放共享 Runtime；无需创建、初始化或释放 Runtime。

## 双向与嵌套绑定

```csharp
this.Bind("Settings.Volume", volumeSlider.Bindable().Value, BindingMode.TwoWay);
this.Bind("Player.Selected.Name", nameLabel.Bindable().Text, new BindingOptions
{
    HasNullValue = true,
    NullValue = "No selection"
});
```

双向绑定首次显示 VM 的值。玩家输入立即写入 VM。正向和反向转换分别配置 `Convert`、`ConvertBack`。

### 选择控件的刷新时机

Tab 首次显示时，`OneTime` 读取 VM，`OneWayToViewModel` 将控件初值写入 VM。完成首次同步后，缓存重开会保留显示值和草稿。显式调用 `ResumeBinding` 会立即读取 VM 的最新值。之后的属性变化默认使用 `EndOfFrame`。到了 UI 帧刷新点，每条待刷新的绑定只读取一次各来源的最新值，更新一次控件。手动通知、setter 校正后的回显也遵循这个时机。

后续代码需要在当前调用内使用新的控件状态时，显式选择 `Immediate`，例如余额变化后立即禁用订单确认。同一 UI 线程上的多个窗口即使用不同的 Runtime，也会等一次同步编辑提交结束后再显示最终值。弹窗接管输入后，背景仍刷新显示。背景和正在切出或关闭的页面都会忽略迟到的点击和编辑。

可见 Panel 原位换参时，绑定继续读取上次提交的数据。窗口暂停接受新点击、命令和编辑，启用 `KeepAlive` 时也一样。已开始的命令可以继续执行。提交后，新输入作用于新数据。若失败或取消，回滚完成后恢复对原数据的操作。

```csharp
this.Bind<bool>("Order.CanConfirm", SetConfirmEnabled,
    timing: BindingUpdateTiming.Immediate);
```

中间对象替换后重新订阅。响应路径的中间属性也需要 `FieldNotify`。空路径默认报错；显式空值不会隐藏成员缺失或类型错误，也不会创建缺失对象。

## 使用多个 VM 计算报价

购物车数量、单价或玩家余额在同一帧变化，下面的报价只计算一次。按 lambda 参数顺序列出来源路径。余额足够时显示总价，余额不足时显示还差多少金币。

```csharp
this.Bind("Player.Gold", "Offer.Price", "Cart.Quantity", quoteLabel.Bindable().Text,
    (int gold, int price, int quantity) =>
    {
        long total = (long)price * quantity;
        return gold >= total ? $"{total}" : $"-{total - gold}";
    });

this.Bind<int>("Cart.Quantity", quantityBadge.ShowCount);
```

传目标和返回值函数可以更新一个控件属性。传同步回调则由项目自由更新表现，`ShowCount` 是本例中角标的显示方法。首次绑定会立即显示；路径中的 VM 被替换后，绑定从当前实例读取全部来源。

## 接入自定义控件的输入

**数量选择器**只编辑一个属性。将控件的显示方法传给 `apply`，在 `subscribe` 中连接输入事件并返回解绑动作。这里的控件方法和事件由项目提供。

```csharp
this.BindTwoWay<int>("Cart.Quantity",
    apply: quantityPicker.SetValueWithoutNotify,
    subscribe: edited =>
    {
        quantityPicker.ValueEdited += edited;
        return () => quantityPicker.ValueEdited -= edited;
    }, timing: BindingUpdateTiming.Immediate);
```

打开窗口时，选择器立即显示 `Cart.Quantity`。玩家输入 120，如果 setter 将数量限制为 99，选择器最终显示 99。框架只订阅一次输入，初始化和回显时控件同步发出的事件不会写回 VM。

**价格范围滑杆**同时显示两个属性。拖动时控件本地预览，松手时发出一个项目定义的 `PriceRange`。由 `commit` 一次提交最低价和最高价。回调中按名称获取当前 VM，替换筛选条件后，后续编辑会提交给新实例。

```csharp
this.BindTwoWay<int, int, PriceRange>("Filter.MinPrice", "Filter.MaxPrice",
    apply: rangeSlider.SetRangeWithoutNotify,
    subscribe: committed =>
    {
        rangeSlider.RangeCommitted += committed;
        return () => rangeSlider.RangeCommitted -= committed;
    },
    commit: range => this.GetViewModel<FilterVm>("Filter")
                         .SetPriceRange(range.Min, range.Max));
```

默认情况下，一帧内多次提交只回显一次最终区间。其他绑定按各自的时机刷新。提交中途失败会立即传播原始异常，已生效的值按所选时机回显。编辑器配置见[声明控件绑定](#声明控件绑定)。

## 暂停绑定，让动画接管

角色培养保存了新的战力，但界面需要逐步增长显示时，先暂停该属性绑定，动画结束后恢复：

```csharp
this.PauseBinding(nameof(HeroVm.Power));
// Commit the business value, then animate the control.
// The application decides completion, cancellation and cleanup timing.
this.ResumeBinding(nameof(HeroVm.Power));
```

暂停期间 VM 可以继续更新；绑定既不覆盖动画，也不将控件变化回写 VM。恢复立即显示 VM 最新值，包含转换器与显式空值规则。OneTime 也在恢复时同步一次。

同一来源属性绑定到多个控件时一起暂停。其他属性、子节点、命令和列表继续工作。同名属性用完整路径区分，例如 `"Hero.Power"` 或 `"Selected.Gold"`。若两个独立来源仍有相同路径，可将控件绑定到不同节点。歧义、重复暂停、未暂停就恢复或缺失绑定都会报错。

多来源绑定可用任一参与的路径暂停整条绑定。暂停期间忽略输入，恢复时读取各来源的最新值并重绘一次。动画结束、取消或失败时，由项目决定何时恢复。释放绑定或销毁节点时会解除输入订阅。

## 列表和命令

### 自动复用的物品卡

Unity uGUI 在配有视口和内容节点的 `ScrollRect` 上挂 `UIFramework.Mvvm.Unity.ListView`。将根节点带 Button、子节点 Text 带同名文本控件的预制体指定给 `RowPrefab`。Godot 使用继承 ScrollContainer 的 `UIFramework.Mvvm.Godot.ListView`，将以 Control 为根的场景指定给 `RowTemplate`。在检查器设置 `CellSize`、`Horizontal`、`Lanes`（竖向为列数，横向为行数）、`Spacing` 和 `Padding`。`Buffer` 指视口每侧额外保留的行或列数，`Budget` 只限制每次刷新新建的物理行数。插入或移动物品后，已有行会在本次刷新中移到新位置。绘制前，宿主先处理各列表的可见行，再用 `Clock.PrewarmBudget` 的剩余时间补缓冲行。同一帧泵的列表共享这份时间预算，默认每帧 1 毫秒。设为零时暂停补缓冲行，可见行仍按各列表的 `Budget` 推进，Tab 照常切换。`Clock.PrewarmOverruns` 累计耗尽剩余时间的同步缓冲行创建次数。

新建列表绑定时，**默认推荐使用 `ObservableList<T>`**。在持有条目的 ViewModel 中声明并初始化集合。

```csharp
using UIFramework.Mvvm;

[ViewModel]
public class InventoryVm
{
    [FieldNotify]
    public ObservableList<ItemVm> Items { get; set; } = new();
}
```

在这个 Unity 示例中，给 `ItemVm` 标记 `[ViewModel]`。每个条目都有稳定且唯一的 `Id`、标记了 `[FieldNotify]` 的 `Text` 属性和标记了 `[Command]` 的 `Select` 方法。在 UI 线程调用一次 `BindCards`。

```csharp
private static void BindCards(IUINode page, UIFramework.Mvvm.Unity.ListView list, InventoryVm inventory)
{
    page.GetBinder().Items(list, inventory.AsSource().Items,
        key: static item => item.Id, setup: SetupItem);
}

private static void SetupItem(IUINode row, BindingSource<ItemVm> source)
{
    var item = source.AsSource();
    var bind = row.GetBinder();
    bind.Text(row.GetControl<Text>("Text"), item.Text);
    bind.Command(row.GetRoot().GetComponent<Button>(), item.Select);
}
```

已有的 `ObservableCollection<T>` 绑定可以继续使用。需要监听 `CollectionChanged` 或调用 `ApplySnapshot` 时，保留该类型。两种集合共用同一个 `BindCards` 方法。

有入场动画时，框架会在布局后复核视口，只等待可见行。缓冲区仍在加载或视口高度为零时，都不会额外等待。没有转场时，强类型窗口在提交后的绘制前刷新中挂接行，打开操作完成时异步行可能还未就绪。

每个物理行只执行一次 SetupItem。绑定使用传入的来源，复用时文本和命令一起切换。Unity 只在复用行内校验按压时的物品身份，列表中的固定按钮仍使用 `onClick`。Godot 背包与商店共用同一个卡片场景。商店还根据玩家金币更新卡片颜色。

异步加载图标前后都调用 `list.TryGetItemView(id, out var current, out var version)`。比较行引用和代次，即使同一物品回来也要丢弃过期结果。选中状态和效果由项目维护。需要主动定位时，先用 `if (await list.ScrollToAsync(id))` 检查结果，再查询当前行。集合或目标不存在、等待期间换源或用户手动滚动时，定位返回 `false`。

### 更新列表

准备一个空背包和两个 ID 不同的 `ItemVm` 实例 `sword` 和 `shield`。调用 `BindCards` 后，在 UI 线程直接修改集合和物品属性。

```csharp
inventory.Items.Add(sword);
inventory.Items.Add(shield);
inventory.Items.Move(1, 0);
sword.Text = "Iron Sword +1";
```

`ObservableList<T>` 按值报告新增和移动操作，避免为每次修改创建事件参数对象。`ItemVm.Text` 上的 `[FieldNotify]` 负责更新剑的名称。`InventoryVm.Items` 上的 `[FieldNotify]` 让你可以替换整个集合，无需重新绑定。

如果服务器下发完整的有序装备列表，需要**按键应用快照**，将 `Equipment` 声明为 `System.Collections.ObjectModel` 中的 `ObservableCollection<EquipmentRowVm>`，在 UI 线程调用 `ApplySnapshot`。用装备实例 ID 区分同型号物品。

```csharp
Equipment.ApplySnapshot(sortedItems,
    row => row.InstanceId, item => item.InstanceId,
    item => new EquipmentRowVm(item), (row, item) => row.UpdateFrom(item));
```

`create` 为新键创建并填充 VM。`update` 刷新保留行，其控件和进行中的加载沿用原实例。缺失的键触发移除。

命令支持 `void`、`Task`，最多一个业务参数，异步命令可接收 `CancellationToken`。不支持 `async void`。`CanExecute` 和执行状态控制按钮，任务完成时投递回执，UI 线程处理后解除跟踪。业务先保存，再展示奖励；取消确认时不提交。

命令可以等待关闭自己的窗口或祖先节点。销毁时解除绑定，VM 保留到命令结束再释放；销毁时请求取消。强类型窗口允许先完成关闭，再等待命令结束，避免多个命令等待同一次关闭时互相阻塞。`ui.WhenMvvmIdleAsync()` 同时等待延迟的 VM 释放。命令中等待 Runtime 关闭时先结束绑定，完整清理在该命令返回后完成。

退出前等待清理：

```csharp
await ui.DisposeAsync();
```

节点销毁或 `WhenMvvmIdleAsync()` 等待多个任务时，即使一个失败，也会等其余任务结束。调用方收到原始异常，通过 `UIFailure.GetSecondaryExceptions(error)` 可取得其他失败和取消原因。同一异常只列一次；同批次的失败优先于取消。

命令和绑定会记录原始错误。UI 绑定和通知在引擎线程执行。直接修改字段不会产生通知。

相关：[GUI 配置](mvvm-editor.md) · [MVVM API](../api/mvvm.md) · [生命周期](lifecycle.md)

## 声明控件绑定

### 适配新的引擎控件

任务列表使用 Unity `Scrollbar` 记录滚动位置时，可在项目中为它声明主适配。将下面的类放入项目的 C# 程序集。

```csharp
using UIFramework.Mvvm;
using UnityEngine.UI;

namespace Game.UI.Bindings
{
    [ControlAdapter(typeof(Scrollbar))]
    [BindProperty(nameof(Scrollbar.value),
        Write = nameof(Scrollbar.SetValueWithoutNotify),
        Changed = nameof(Scrollbar.onValueChanged))]
    internal static class QuestScrollbarAdapter { }
}
```

在界面脚本导入 `Game.UI.Bindings`，调用 `this.Bind("Quest.ScrollPosition", scrollbar.Bindable().Value, BindingMode.TwoWay)`。读取使用原生 `value` 属性，VM 回显调用无通知 setter，控件事件通知绑定重读当前值。纯显示属性可以省略 `Changed`。在 GUI 中选择注册名 `value` 即可使用同一属性。

### 给已有适配追加成员

Unity 的 `Slider` 已有主适配。设置页需要绑定允许的最低音量时，在项目中追加 `minValue`。

```csharp
using UIFramework.Mvvm;
using UnityEngine.UI;

namespace Game.UI.Bindings
{
    [ExtendControlAdapter(typeof(Slider))]
    [BindProperty(nameof(Slider.minValue))]
    internal static class SettingsSliderAdapter { }
}
```

在界面脚本导入 `UIFramework.Mvvm.Unity` 和 `Game.UI.Bindings` 后即可绑定：

```csharp
this.Bind("Settings.MinVolume", slider.Bindable().MinValue());
this.Bind("Settings.Volume", slider.Bindable().Value, BindingMode.TwoWay);
```

主适配暴露**属性**，例如 `Value`；追加声明暴露**扩展方法**，例如 `MinValue()`。在 View Bindings 里选择同一个滑杆，成员为 `minValue` 或 `value`。每种原生控件只能声明一个主适配。代码补全取决于变量的声明类型：声明为 `Slider` 可看到 `Value`；声明为 `Selectable` 时只显示该类型和已适配基类的成员。

Godot 的声明方式相同。内置 `Range.Value` 绑定以 `float` 读写，回显调用 `SetValueNoSignal`。Godot Demo 为 `Godot.Range` 追加 `[BindProperty(nameof(Godot.Range.MinValue))]`，代码入口为 `slider.Bindable().MinValue()`，GUI 成员名为 `MinValue`。

### 构建与注册

Godot 和 .NET 项目用 `BaseOutputPath` 或 `dotnet build --artifacts-path` 更改输出目录时，MSBuild 会自动使用本次构建的 Weaver，无需配置工具路径。

Roslyn 生成可补全的 C# 入口及强类型属性 Provider，Cecil 织入 VM 访问和 Provider 的注册入口。两者都是构建工具。Unity 的 MVVM UPM 包内含标记为 `RoslynAnalyzer` 的生成器。Godot／.NET 在入口项目和声明 VM、标记参数结构体、适配或 Provider 的类库中导入 `build/UIFramework.Mvvm.targets`。类库作为随项目复制的引用交付，启动和预览时会自动注册。共用参数的项目请参阅[程序集迁移步骤](../api/mvvm.md#生成的绑定成员)。

运行时才能确定成员名时，使用引擎适配层的 `BindingTargets.Property(control, member)`。手工实现的 `IBindingTargetProvider` 也可向同一注册表提供定义。代码绑定、属性选择器和预览复用定义，每个控件实例独立持有订阅。

## 行命令

命令可配置常量或来源路径。来源在点击时读取，不自动转换类型。GUI 常量支持文本、布尔、数字和枚举；取消 Token 由框架管理。

在序列化行模板上选择命令 `Shop.Buy`，参数设为来源路径 `Item.Id`。`Shop` 来自父级。滚动后同一个按钮会使用当前商品的 ID。

在列表外，同一命令可以从当前选择读取商品 ID。

```csharp
node.BindCommand("Shop.Buy", buyButton.Bindable().Click,
    new CommandBindingOptions { ParameterPath = "Selection.ProductId" });
```

## 列表迁移

1. 用 [`Binder.Items`](#自动复用的物品卡) 替换 `BindCollection` 和原有目标，保留业务集合。多个条目可对应同一种商品时，使用稳定的实例 ID。
2. 已保存的 [Collection 绑定](mvvm-editor.md#命令与集合配置) 需手动迁移。将原挂点换为 `ListView`，指定行模板、来源路径与条目键。移除旧工厂和来源映射，行内路径改用父级原有的来源名称。
3. 每个列表使用一个行根模板。根据当前条目切换角标或子内容。如需自定义布局或创建行，可实现 `IListViewport`。

原来使用一次性绑定的场景可传入内容固定的集合。列表只借用行 VM，释放时解除行绑定，数据仍由项目管理。

`ui.WhenMvvmIdleAsync()` 等待整个 Runtime 的任务，包括命令和延迟释放，适用于流程外的统一等待；不要用它代替窗口初始化等待。
