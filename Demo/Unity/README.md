# 星庭远征 · Unity Demo

Unity 6000.3.24f1 / uGUI 的纯 UI 客户端，使用与 Godot 共用的 Core。

## 业务脚本

每个窗口脚本单独保存在同名文件，并直接挂载在窗口资源根节点上。继承 `UIFramework.Unity.UINode`，参数窗口使用 `UINode<TArgs>`，确认窗口使用 `DialogNode<TResult>`。注册从资源取得脚本实例；确认文本在注册配置回调中赋值，脚本构造函数不注入服务。

## 运行

安装 .NET 10 SDK，从仓库根执行：

```powershell
./scripts/Run-UnityDemo.ps1 -PrepareOnly
```

然后手动打开 Demo/Unity，运行 Assets/Scenes/Client.unity。首次打开前必须准备核心及 MVVM DLL；本地包位于 src/UIFramework.Unity 和 src/UIFramework.Mvvm.Unity。

修改 Core／MVVM 源码后，再执行 `-PrepareOnly` 同步 Unity 包内的 DLL。仅编译核心测试不会更新 Unity 实际引用的程序集。

可选 Unity CLI 操作：

| 参数 | 操作 |
| --- | --- |
| -Play | 启动普通编辑器并进入 Play Mode |
| -SelfTest | 原生 Play Mode 测试 |
| -RebuildAssets | 停止播放后重建场景、Prefab 与 Clip |
| -Resolution | 1280x720／1600x900／1920x1080 |

这些操作会连接编辑器。客户端、适配和已保存时间轴资源通过 26 项原生 Play Mode 回归；状态见[Unity 适配](../../docs/site/integrations/unity.md)。

## 功能

| 入口 | 操作 |
| --- | --- |
| 标题／大厅 | 进入客户端，切换功能；Esc 按顶层返回 |
| 角色 | 选择、更换／卸下装备、消耗材料培养 |
| 背包 | 装备／材料 Tab、详情、最多两张对比卡 |
| 编队 | 四槽选择与清空，禁止重复角色 |
| 商店 | 数量、确认／取消购买，扣款并增加库存 |
| 任务 | 购买后领取一次奖励 |
| 设置 | 内嵌分类、画质弹窗、演出偏好与默认恢复 |

用键盘打开确认框时默认选中“取消”。在页面内选中控件并打开详情，返回时会选回原控件；原控件已失效时会尝试页面的 Preferred Focus。

存档：Application.persistentDataPath/unity-client-save.json。保存成功后发布状态，失败直接报错；测试使用隔离档案。

## 动画

- 大厅与奖励：原生 legacy AnimationClip，可在 Animation 窗口编辑。
- 背包↔商店：按真实来源选择横移方向，返回用短动画。
- 商店奖励用时间轴，任务奖励用短缩放；简化模式使用短表现。
- 模态窗口与新遮罩同时入场；最后一层关闭时同时退出，两者结束后恢复输入。Shared 遮罩在嵌套窗口开关时保留。
- 遮罩悬停或按下不改变颜色；淡入／淡出只改变 CanvasGroup.alpha。
- 背包与商店入场前自动等待初始异步条目与布局完成；显示后的数据变化继续增量更新。

Unity 端未包含 Godot 的 Shader 揭开、Partner、粒子或跳过功能。当前 .anim 完整轨道保存尚未重新生成并验证。

## 资源与关闭

进入登录页前，客户端先加载大厅预制体并调用 `PrewarmInstance()`。在登录页选择进入游戏，页面栈将已经创建的副本挂到页面层，完成初始化并释放预加载句柄。停留在登录页时大厅不会参与输入或播放转场。

Resources/UI 保存业务 Prefab；ClientRoot 用于隔离测试。ClientSceneAuthoring 仅负责编辑器创作，UnityClient 管初始化、返回与任务观察。

销毁 Canvas／EventSystem 前 await ui.DisposeAsync。自动化先等待 ClientAutomation.Shutdown，再停止播放；编辑器强制 Stop 不属于正常关闭。

[接入教程](../../docs/site/getting-started/unity.md) · [素材](Assets/SOURCES.md) · [验收记录](../../docs/design-decisions.md)

生命周期：客户端 Context 通过隐藏管理对象绑定所属 Scene；UnityLifetimeTests 覆盖对象销毁、场景卸载、异步清理和动画取消。使用方法见[生命周期指南](../../docs/site/manual/lifecycle.md)。

隔离且无窗口的原生生命周期测试：`./scripts/Test-UnityLifetimes.ps1`，可通过 `-UnityPath` 指定编辑器路径。

## MVVM 示例

创建 UIContext 即自动启用 MVVM，关闭 Context 时自动清理；Demo 不创建或释放 Runtime。

金币使用共享 ScriptableObject 克隆；详情和设置为节点独立 VM。背包和商店通过 `Binder.Items` 将各自的 `ObservableCollection` 绑定到 `ListView`，共用 `Resources/MVVM/InventoryRow.prefab`。背包使用 `ApplySnapshot` 同步筛选结果，因此保留标准集合。新建列表默认推荐使用 [`ObservableList<T>`](../../docs/site/manual/mvvm.md#自动复用的物品卡)。购买使用可等待确认的命令，购买窗口的关闭按钮直接绑定 VM 命令并等待关闭自身。Window → UIFramework → View Bindings 打开 GUI；玩家初始模板位于 Resources/MVVM/Player.asset。

[模块入门与 GUI](../../docs/site/manual/mvvm.md)。

## Timeline 过场

大厅首次入场和购买奖励采用真实 Timeline 多轨动画，资产位于 Assets/Timelines。打开对应 .playable 可编辑立绘、面板、文字和装饰轨道；Prefab 的 Transitions/Enter、Exit 配置 PlayableDirector 及本地绑定。其他来源或简化演出沿用条件分支选择轻量动画。制作脚本 ClientTimelineAuthoring.Build 用 Unity 原生 API 保存资源，不在运行时生成轨道。

角色培养：进入角色详情并点击培养，先保存等级和属性，再暂停 Hero.Power 绑定播放战力／攻击数值增长，动画完成后显式 ResumeBinding 同步最新值。简化演出使用较短计数动画。

商店条目由异步资源工厂创建，借用共享金币与商店来源，点击时读取商品 ID 作为命令参数。金币不足时卡片变暗，仍可进入详情查看。列表移动／删除保持或释放对应实例。

代码里输入 `control.Bindable().` 即可选择内置控件的可绑定成员。设置窗口通过 `toggle.Bindable().IsOn` 双向编辑演出选项，购买窗口通过 `button.Bindable().Click` 绑定购买命令。

使用 TextMeshPro 的界面在自己的 asmdef 引用 `Unity.TextMeshPro`，并导入 `UIFramework.Mvvm.Unity.TMP`，即可使用 `TMP_Text` 或 `TMP_InputField` 的 `.Bindable().Text`。常规 uGUI 控件直接导入 `UIFramework.Mvvm.Unity`。

需要给滑杆增加可绑定的下限时，参见独立程序集 `StarCourt.UnityDemo.ControlAdapters` 中的 [ClientSliderAdapter.cs](Assets/ControlAdapters/ClientSliderAdapter.cs)。声明一次 `Slider.minValue` 后，引用该程序集的代码可用 `slider.Bindable().MinValue()`，编辑器选中滑杆时也能选择 `minValue`。该属性适用于 VM 设置滑杆范围。

打开商店并选择商品，在购买窗口切换数量下拉框。`this.GetBinder().TwoWay` 将从 0 开始的选项编号加一，通过 `purchase.AsSource().Quantity` 的生成 setter 写入购买数量。默认立即回显，显示时将数量减一并调用 `SetValueWithoutNotify`。报价使用默认的 `EndOfFrame`，在 Canvas 更新前一次读取最新数量和金币；同帧改动两者只刷新一次。余额不足时购买命令立即禁用，报价显示还差多少金币。

## 关闭后缓存

背包与装备详情启用 KeepAlive：返回后重开背包保留 Tab，点击另一件装备复用详情并刷新 VM。确认弹窗复用原生实例，每次打开有独立文本参数和结果会话。返回标题后的会话清理由项目负责。`UIContext` 用隐藏的 `CacheRoot` 持有已关闭实例，原容器销毁后仍可复用。释放上下文时清空缓存。

默认遮罩在 UIContext 上统一配置为 0.2 秒淡入／淡出，Modal 容器自动继承；特殊容器可覆盖、禁用或恢复默认。

在背包的装备详情中打开两张对比卡，左右两侧分别滑入。两张卡各自通过 `this.ArgsSource()` 绑定 `[ViewModel]` 只读结构体 `CompareArgs` 中的物品和位置，显示各自的名称、攻击值和标题。两张卡使用同一个 `CompareView.Slide`，在 Compare 预制体中调整 Duration Seconds（秒）和 Distance Pixels（像素）。关闭按钮只关闭自己的卡。离开装备详情时调用 `await Windows.CloseAllAsync()`，在一次提交中清空对比层，保留容器。

容器挂载：客户端保留场景中显式配置的内容区和绘制层序。简单全区域容器可用 `await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows")` 自动创建挂载；完整示例见 `docs/examples` 两端入门工程。

Unity MVVM：窗口不再维护 ViewModels 列表。全局 SO VM 放入 GlobalViewModelCatalog，目录资产保存到 Resources/UIFramework/Mvvm；绑定行只保存来源字符串，例如 Player.Wallet。背包和商店共用物品卡预制体，各自提供查看和购买操作。全局目录、Context 隔离和编辑器预览示例分别见 MvvmNativeTests、MvvmEditorVerification 与用户指南。


全局 SO VM：ClientPlayerVm 继承 GlobalViewModel，通过 Resources/UIFramework/Mvvm/Client.asset 登记。首次获取时 OnInitialize 订阅本地玩家存档变化，Context 释放时 OnDisposeAsync 解除订阅；窗口关闭或缓存不释放玩家状态。独立详情、购买与列表条目继续使用普通 C# VM。缺少目录时可在编辑器执行 ClientSceneAuthoring.PrepareGlobalViewModels，不在运行时补建目录。

Panel、Stack、Modal 默认 Single，重复打开复用当前实例；再次打开历史中的背包或下层设置，会直接返回原实例。Godot 通用 ClientModalView 承载不同参数菜单，显式注册 Multiple；需要同时存在不同内容的项目类型也应使用 Multiple。

等待本次窗口关闭：打开返回后调用 `await window.WaitForCloseAsync(token)`。返回或关闭完成（包括进入缓存）后继续，隐藏／覆盖不结束等待；取消等待不关闭窗口。

物品详情通过 `vm.AsSource()` 生成的成员绑定标题和说明。打开背包并选择另一件物品，可检查详情是否随当前数据更新。

### 背包和商店列表

打开背包，点击装备，在详情中点「收藏」并返回。选择「只看收藏」后再次打开这件装备，取消收藏再返回，列表会移除该卡片。「显示全部」恢复完整背包。商店使用同一张卡片，点击打开购买窗口，金币不足的商品会变暗。

在 `UI/Inventory` 的 `Pages/装备` 或 `UI/Shop` 的 `Cards` 上查看 `ScrollRect` 和 `ListView`。指定独立的 Content 子节点和物品卡根 `RectTransform`，使用 `RectMask2D` 裁切视口。示例每行 4 格，格子为 340 × 195，前后各缓冲 1 行。横向滚动时 Lanes 表示行数。Budget 限制每次新建的卡片数。

`GetBinder().Items` 按物品 ID 连接集合。`ViewBindings.SetupItem` 只在创建卡片时连接文字和选择命令。列表复用会取消尚未完成的按下动作，点击和键盘提交使用原生事件。项目按需使用 `TryGetItemView` 查询已就绪的行和绑定代次，等待图标后应核对行和代次。需要主动定位时使用 `await list.ScrollToAsync(id)`，筛选后找不到物品会返回 `false`。Play Mode 的 `InventoryScrollAndRecycledPress` 用 1,000 件装备验证原生滚动和过期点击。
