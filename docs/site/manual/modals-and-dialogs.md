# ModalContainerNode：模态与结果弹窗

购买确认或退出确认期间，栈顶弹窗持有框架输入，**下层弹窗保留实例并保持可见**。直接处理引擎事件时，请在操作前[检查所属 View](input-and-focus.md#原生事件与自定义处理)。键盘与手柄导航、原生焦点由引擎和项目管理。

先用 `await` 等待父面板显示或所属 Tab 切换完成，再打开弹窗。如果容器的 `IsActive` 为 `false`，或其他 Modal 容器已占用输入，打开操作以 `InvalidOperationException` 失败。`EnqueueDialogAsync` 在轮到该请求时检查。

## 失去输入后如何关闭弹窗

隐藏商店、切到其他页面或 Tab 时，购买确认框保留实例并交还输入。回到商店时，原确认框可重新接收输入。若其他弹窗已占用输入，原确认框等到该弹窗关闭后再恢复。取消隐藏或切换会保留原焦点。

即使商店隐藏或其他容器持有输入，也可调用 `CloseAsync` 关闭商店弹窗栈的栈顶。已有弹窗的取消、过期和销毁照常处理。清理不会显示商店或抢走其他弹窗的输入与焦点。

例如，商店打开确认框后隐藏，根容器弹出重连提示。在玩家作答前取消传给 `ShowDialogAsync` 的令牌，清理后等待方收到 `OperationCanceledException`。即使取消前重新显示了商店，重连提示仍保留输入与焦点。

## UI 线程上的强类型弹窗

设置页需要当场确认是否恢复默认值时，用 `ShowDialogAsync`。窗口定义、参数和结果类型应与 View 一致。下面使用 Godot 控件并引入 `using UIFramework.Godot;`。Unity 项目改用预制体地址及对应的文本控件。需要动画时可在 View 的 `OnCreate` 中设置 [`Transition`](transitions.md)，也可在本次显示时传入 `transition`。

```csharp
public sealed class ConfirmView : Dialog<string, bool>
{
    protected override void OnCreate()
    {
        BindClick("Center/Confirm", () => Complete(true));
        BindClick("Center/Cancel", () => Complete(false));
        BindClick("Center/Close", Cancel);
        BindDismiss(source =>
        {
            if (source == DismissSource.Escape) Complete(false);
        });
    }

    protected override void OnSetArgs(string message)
    {
        this.GetControl<Godot.Label>("Center/Body").Text = message;
    }
}
```

```csharp
var confirm = new UIFramework.Window<ConfirmView, string, bool>("res://Confirm.tscn");
bool reset = await modals.ShowDialogAsync(confirm, "Restore defaults?", cancellationToken: token);
```

示例中 Esc 返回正常结果 `false`，关闭按钮调用 `Cancel()`，点击遮罩继续等待。使用 `protect: this` 时，当前弹窗的按钮回调仍可调用 `Complete` 作答。同一个操作可重复等待。重复直接发起同一强类型单实例问题时，只拒绝新请求。

独立邀请用 `EnqueueDialogAsync`，每次调用独享答案。尚未显示的请求不创建窗口，不占输入，可分别过期。已显示的邀请在被覆盖时取消，单独移除该层。即使在最终校验期间才收到取消，框架也会先撤销相关子操作，等子页停写后再回收弹窗并交付结果。等待期间不重播上层退场。即使取消上层返回，过期邀请仍会独立移除。若单独移除时原生写入失败，框架销毁过期实例，等待方收到原始异常。容器清空、清理结束并恢复直接等待者后才复核队首。因此详情关闭后直接打开奖励，奖励会先于排队邀请出现。

```csharp
var answer = modals.EnqueueDialogAsync(confirm, invite.Message, cancellationToken: invite.ExpirationToken);
bool accepted = await answer;
```

普通弹窗使用 `var page = await modals.OpenAsync(Views.Settings)`。返回下层单实例须明确调用 `await modals.CloseToAsync(page)`。只有栈顶可以自关。最终复核通过前，每条普通关闭请求可独立撤回。宿主将 Esc 交给 `modals.RequestDismiss(DismissSource.Escape)`，返回 `true` 后停止分发。参见[输入保护](input-and-focus.md)。

假设从底到顶依次是 A、B、C。请求 `CloseToAsync(a)` 后，又请求 `b.CloseAsync()` 和 `c.CloseAsync()`。若在最终复核前只撤回返回 A 的请求，B 和 C 仍然关闭。若同时撤回关闭 B 的请求，则只关闭 C，回到原来的 B。新弹窗轮到执行时，容器必须处于激活状态。

## 答案何时生效

强类型 `ShowDialogAsync(window, ...)` 和注册式 `ShowDialogAsync<T, TResult>(...)` 遵循同一规则。**本次打开以首次有效作答或取消为准。** 在 UI 线程调用 `Complete(value)` 时，框架当场检查调用方令牌并记下有效答案，无需等待异步回调。结果确定后忽略本次打开的重复作答。

| 事件顺序 | 清理成功后调用方收到的结果 |
| --- | --- |
| 玩家确认时，房间令牌已取消 | 即使取消回调仍在排队，也收到 `OperationCanceledException` |
| 先确认，在下一次内核推进前或退场中取消房间令牌 | `true` |
| 先接受 `Complete(false)`，第二次点击调用 `Complete(true)` | `false` |
| 强类型弹窗调用 `Cancel()`，或未作答的弹窗关闭 | `OperationCanceledException` |

内核按本次打开身份排队关闭，作答后无需再调用 `CloseAsync`。若已有关闭正在进行，只清理一次。撤回单独发起的 `CloseAsync` 请求不会中断必要清理。缓存实例重开时开始新的提问。

`ShowDialogAsync` 等待关闭和必要清理。任一步失败时，即使此前已确定取消，调用方也会收到原始错误。即使宿主没有同步上下文，框架也在宿主的 UI 线程处理外部取消。

## 带转场的注册式窗口

以下示例使用注册式接口。同一已打开的弹窗栈只使用一套接口。注册式返回显式传入 `playAnimation`。

只显示一个窗口、按历史逐级返回的菜单，用 [Stack](stacks.md)。需要同时具备遮罩和历史时，组合一个 Modal 外壳与内部 Stack，见下例。

## 资源与遮罩

弹窗资源放窗口内容，遮罩由容器创建，不在每个弹窗里重复制作。modals 为已挂载的 `ModalContainerNode`；`Observe` 是项目的异步任务观察入口。

```csharp
ui.DefaultBackdropFactory = Backdrops.Dim(Observe, duration: .2);

// Most Modal containers inherit this configuration automatically.
var details = await modals.OpenAsync<ProductDetailsView>();
var confirm = await modals.OpenAsync<PurchaseConfirmView>();
await confirm.CloseAsync();
```

确认框默认关闭并销毁；KeepAlive 时缓存，原商品详情仍是同一个实例。`Shared` 共用一张遮罩，放在当前弹窗下；`PerModal` 每个弹窗创建一张，允许背景逐层加深。两种配置都不会自动隐藏下层窗口。

### 覆盖或禁用

`Backdrops` 使用对应引擎的命名空间。Factory 同时定义外观和动画，默认配置仅属于当前 Context；新容器自动继承，默认使用 Shared。需要覆盖、禁用或恢复默认时，在没有打开窗口且没有执行操作的容器上配置：

```csharp
modals.ConfigureBackdrop(Backdrops.Dim(Observe, duration: .35), ModalBackdropMode.PerModal);
modals.DisableBackdrop();
modals.UseDefaultBackdrop(ModalBackdropMode.Shared);
```

明确禁用时不创建遮罩；否则优先使用容器覆盖，再使用 Context 默认。默认为 null 时不创建。每次打开开始时确定默认配置，修改只影响后续打开时新建的遮罩；已有 Shared 遮罩保留到最后一层关闭。流程中途首次创建的 Shared 遮罩也会服务仍存在的下层窗口。

### 动画时序

窗口初始化、遮罩创建和进入准备完成后，窗口与新遮罩的入场动画同时播放。关闭时，窗口和需要移除的遮罩也同时退出。整个操作等待两者结束后才提交交互／焦点或销毁资源。

Shared 遮罩仍被下层弹窗使用时保留，不重新淡入／淡出。传 `playAnimation: false` 同时关闭窗口和遮罩动画。窗口动画与遮罩动画独立播放。动画出错时记录原异常，另一侧继续。遮罩动画出错时，框架会直接设置所需的显隐状态。若这一步失败，或禁用动画时无法显示或隐藏遮罩，窗口操作失败。

窗口显示和内置动画起点与新遮罩在同一帧开始。这里的显示不等于交互激活：双方动画结束后才开放输入并提交焦点。Unity 基础转场同步刷新布局，不先等待一帧；自定义动画也应在首次等待前应用起点。

## 堆叠菜单：逐级返回

设置 → 画质 → 高级画质，保留下层窗口显示。返回按钮／Esc 调用 `CloseCurrentAsync`，无需先取得当前实例：

```csharp
await modals.OpenAsync<SettingsWindow>();
await modals.OpenAsync<GraphicsWindow>();
await modals.OpenAsync<AdvancedGraphicsWindow>();
await modals.CloseCurrentAsync(playAnimation: true); // AdvancedGraphics → Graphics
await modals.CloseCurrentAsync(playAnimation: true); // Graphics → Settings
```

每次关闭都会等待退出动画，再按注册策略销毁或缓存。若关闭的弹窗持有输入，下层弹窗恢复输入，适配器尝试恢复焦点。关闭最后一层后容器为空。空容器调用此方法直接报错。正常关闭不重播下层窗口的入场动画。

## 单窗口多级菜单：Modal + Stack

设置 → 画质 → 高级画质，每次只显示当前内容，返回一次恢复一个历史窗口。整个流程只打开一个 Modal；各级窗口使用独立资源，通过内部 Stack 推进。

```text
ModalContainerNode
└─ SettingsFlowWindow              ← 一个 Modal 外壳
   └─ PageMount                    ← StackContainerNode 挂载
      ├─ SettingsWindow            ← 历史实例，隐藏
      ├─ GraphicsWindow            ← 历史实例，隐藏
      └─ AdvancedGraphicsWindow    ← 当前显示
```

SettingsFlowWindow 资源的根挂载业务脚本，内部放一个空的 PageMount。各窗口资源根挂载自己的业务脚本；背景与内容样式由各窗口资源定义，外壳不必制作可见面板。

Godot 的全屏外壳和 PageMount 设 `MouseFilter.Ignore`，实际窗口面板接收输入；Unity 的空挂载不添加可拦截射线的 Graphic。这样窗口外的点击才能到达容器遮罩。

Godot 外壳脚本：

```csharp
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UIFramework;
using UIFramework.Godot;
using UINode = UIFramework.Godot.UINode;

public partial class SettingsFlowWindow : UINode
{
    public StackContainerNode Pages { get; private set; } = null!;

    protected override async Task OnInitializeAsync(CancellationToken token)
    {
        Pages = await this.CreateContainerAsync<StackContainerNode>(
            "Pages", this.GetControl<Control>("PageMount"), token);
        await Pages.PushAsync<SettingsWindow>(
            playAnimation: false, cancellationToken: token);
    }
}
```

Unity 使用相同的属性和初始化方法；导入 `UnityEngine`、`UIFramework.Unity`，UINode 别名指向 `UIFramework.Unity.UINode`，挂载查询替换为：

```csharp
Pages = await this.CreateContainerAsync<StackContainerNode>(
    "Pages", this.GetControl<RectTransform>("PageMount"), token);
```

注册外壳及三个窗口资源后，业务流程为：

```csharp
var window = await modals.OpenAsync<SettingsFlowWindow>();
await window.Pages.PushAsync<GraphicsWindow>();
await window.Pages.PushAsync<AdvancedGraphicsWindow>();
await window.Pages.PopAsync(playAnimation: true); // AdvancedGraphics → Graphics
await window.Pages.PopAsync(playAnimation: true); // Graphics → Settings
```

返回按钮／Esc 由项目按历史决定回退还是关闭整个流程：

```csharp
if (window.Pages.History.Count > 1)
    await window.Pages.PopAsync(playAnimation: true);
else
    await window.CloseAsync();
```

内部切换复用外层遮罩，不新增 Modal 层。关闭外壳会清理整个 Stack 和历史窗口。稳定状态只显示当前窗口；Stack 转场期间可能同时显示前后窗口，无需动画时传 `playAnimation: false`。

## 等待确认与多层返回

需要返回用户答案时，ConfirmView 继承对应引擎的 `DialogNode<bool>`。确认／取消按钮分别调用 `Complete(true)`／`Complete(false)`。

```csharp
var shop = await modals.OpenAsync<ShopView>();
await modals.OpenAsync<PurchaseView>();
bool confirmed = await modals.ShowDialogAsync<ConfirmView, bool>();
if (confirmed) player.BuySelectedItem();
await modals.CloseToAsync(shop);
```

ShowDialogAsync 等待确认窗口关闭及清理后返回答案。CloseToAsync 保留原商店并清理其上的弹窗；跳过的中间层不会逐层恢复交互。

## 避免重复弹窗

BattlePass 从大厅和活动入口打开时，可使用默认 Single 注册，避免叠加同类型窗口：

```csharp
ui.Register<BattlePassWindow>("UI/BattlePass");
var first = await modals.OpenAsync<BattlePassWindow>();
var same = await modals.OpenAsync<BattlePassWindow>();
```

同一容器按注册类型去重。请求轮到执行时，目标已在顶层则沿用当前实例。位于下层时按 `CloseToAsync` 关闭上层，恢复原实例、输入与焦点。不会重新初始化或重播目标入场。已打开 Single 不接受新的创建参数；内容更新使用业务方法。需要独立弹窗时注册 `windowMode: WindowInstanceMode.Multiple`。

注册式 `ShowDialogAsync<T, TResult>` 重复调用时若没有传入新参数，沿用已打开 Single 弹窗的结果会话。任一参与方在作答前取消都会取消这次共同提问。需要彼此独立的确认流程时使用 Multiple。

## 行为与边界

- `OpenAsync` 遵守 Single／Multiple；新弹窗叠加显示，没有“自动隐藏上一层”的选项。
- `CloseCurrentAsync` 关闭顶层，无需实例参数；`CloseAsync` 用于显式关闭当前顶层实例。`CloseToAsync` 目标必须是同一容器中存活的实例；当前目标正常完成。
- 下层窗口保留显示和状态，无法触发框架绑定的操作。恢复时不重播进入生命周期和动画。
- 在弹窗可交互时调用 `Complete`，本次打开的重复作答无效。
- 遮罩点击关闭通过 `DismissRequested` 配置；Esc 和项目返回入口由项目处理。
- 独立 Modal 容器不能同时拥有输入。相关弹窗放在同一个容器中。

[容器选择](concepts.md#按流程选择容器) · [Stack 历史](stacks.md) · [输入与焦点](input-and-focus.md) · [异步关闭](async-and-errors.md)

`KeepAlive` 支持[关闭后缓存](resources.md#关闭后缓存)。遮罩仍按原规则释放。旧关闭请求不会移除重开的弹窗。

同一次打开的多个普通 `CloseAsync` 请求共用一次退场。若在最终复核通过前全部撤回，且没有必须执行的弹窗清理，原窗口保持打开。已正常关闭的实例再次关闭成功，关闭失败仍传播原错误。`ShowDialogAsync` 等待答案期间不占容器队列。详见[操作协调](async-and-errors.md)。
