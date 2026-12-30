# MVVM API

命名空间为 `UIFramework.Mvvm`。引擎目标、配置和资产适配位于 `.Godot`／`.Unity` 子命名空间。

普通项目无需创建、启用或释放 Runtime。Core 在 Context 创建和清理时调用模块；需要共享时使用 `ShareMvvm`。下列 Runtime 与 `ConfigureMvvm` 签名用于适配、预览及高级配置，常规业务直接使用 Context／Node API。

## 生成的绑定成员

`WindowView<TArgs>` 只公开 `Parameters` 一个参数属性，准备期间可见本次候选值。播放入场动画前，进入页、选中的子页及其行绑定通过 `this.ArgsSource()` 读取本次参数。内核统一发布成功的变更后，外部绑定和可见窗口的原位更新才切换新的标量及嵌套 VM。入场或原位换参期间，窗口不接受新命令和双向写回。

结构体的 `ArgsSource()` 由声明该类型的程序集生成。以共享类库 `Contracts` 中的 `PriceArgs` 为例，升级时按以下顺序操作。

1. 一并更新 Core、MVVM、Weaver 和生成器。如果需要参数绑定，在 `Contracts` 中引用 MVVM、启用生成器，并给非泛型结构体 `PriceArgs` 添加 `[ViewModel]`。只通过 `Parameters` 或 `OnSetArgs` 读取的普通参数可保持原样。
2. 先编译 `Contracts`。生成的 `PriceArgsSource` 和 `ArgsSource()` 扩展位于参数类型的命名空间。跨程序集调用时，参数类型和外层类型都要公开。仅程序集内可见的类型生成内部来源，私有和文件局部类型不生成来源。
3. 在各窗口项目引用 `Contracts`，导入参数类型的命名空间，再重新编译。仅调用共享扩展无需在调用方运行生成器。要在本地生成 `Bind`、VM 来源或适配器，仍需启用生成器。

**类型名含下划线时。** 生成器用 `_` 分隔外层类型和内层类型，用 `_0` 表示类型名原有的下划线。例如，`Shop.ItemArgs` 生成 `Shop_ItemArgsSource`，`Shop_ItemArgs` 生成 `Shop_0ItemArgsSource`。若代码直接引用受影响的来源类型或扩展类，请更新名称，或改用 `var source = this.ArgsSource();` 或 `var source = vm.AsSource();`。先重新编译声明类型的程序集，再编译依赖它的项目。

`Binder.Apply(target, source1, …, handler, timing)` 接收一至三个 `PropertyRef<TOwner, TValue>`。处理函数依次接收目标和强类型值。默认在 `EndOfFrame` 合并刷新，`Immediate` 同步处理。提前释放返回的句柄可解除监听。`Binder.Command(target, command, parameter)` 接受 `ICommandTarget` 和生成的 `CommandRef<TVm>`。引擎扩展 `Text`、`Visible` 和 `Value` 转发到 Apply。参见[强类型报价](../manual/mvvm.md)。

`Binder.TwoWay(target, source1, …, apply, subscribe[, commit], timing)` 返回 `IDisposable`，默认 `Immediate`。传入一至三个生成的属性。`apply` 接收控件和各值，`subscribe` 接收控件与 `Action<TEdit>` 并返回解除操作。`commit` 按顺序接收当前叶成员的所有者，最后接收编辑值。仅单个可写成员且编辑类型与显示类型一致时可省略。字符串输入保留原有的默认时机。见[编辑价格区间](../manual/mvvm.md#编辑价格区间)。

## Runtime

```csharp
new MvvmRuntime(IUILog? log = null);
void RegisterFactory<T>(Func<T> factory) where T : class;
void RegisterFactory(Type type, Func<object> factory);
T GetSharedViewModel<T>(T template, IViewModelAssets assets) where T : class;
void RegisterGlobalViewModelProvider(IGlobalViewModelProvider provider);
T GetGlobalViewModel<T>(string name) where T : class;
Task WhenIdleAsync();
void Observe(Task task);
void ObserveTasks();
void FlushBindings();
ValueTask DisposeAsync();
```

`CreateViewModel<T>` 和编辑器的 Create Instance 遵守引擎资产规则。有模板时克隆模板。无模板时优先使用当前 Runtime 的 `RegisterFactory`，再由支持该类型的引擎适配器创建。普通 C# VM 和 Godot `Resource` 默认通过织入的工厂直接调用公开无参构造。构造异常原样传播。需要构造参数时，使用 `RegisterFactory`。

共享资产按原始资产身份缓存，跨 Context 共用。Runtime 关闭时取消并等待任务，释放拥有的 VM。`Manual` VM 由项目释放。

`ObserveTasks` 由引擎帧观察器调用，完成的失败原样抛出。`WhenIdleAsync` 等待已观察任务及执行期间产生的延迟释放。项目也应等待自己启动的 UI 操作，退出前完成清理。

命令内等待 Runtime 关闭时，先结束绑定，VM 保留到命令返回后释放。外部 `DisposeAsync` 等待完整释放；`IsDisposed` 表示完整清理已经结束。

只在 UI 线程更新和释放已绑定的 VM，`await` 之后也一样。资产释放、其余 VM 和作用域的清理，以及 Core 的节点清理也在该线程执行。首项失败也会继续必要清理，保留首个原始异常和后续错误。

Unity 和 Godot 自动驱动刷新。[自定义宿主](../integrations/custom-engine.md#转交异步结果)在 UI 线程上创建 `MvvmRuntime`，用 `MvvmFrameDriver.Attach(runtime)` 登记，在每帧的 UI 刷新点调用一次 `Tick()`。等待命令或清理完成时，包括关闭期间，也要在同一线程继续处理原宿主的回调并调用 `Tick()`。无引擎测试可用 `runtime.FlushBindings()` 同步刷新待处理的属性。延迟转换或显示失败时，帧入口会在执行其余绑定后传播原始异常。

## Context 与 Node

```csharp
void ShareMvvm(this UIContext ui, UIContext owner);
T GetGlobalViewModel<T>(this UIContext ui, string name) where T : class;
Task WhenMvvmIdleAsync(this UIContext ui);
MvvmRuntime GetMvvm(this UIContext ui);
void ConfigureMvvm(this UIContext ui, MvvmRuntime? runtime = null,
    Func<UINode, IViewBindingConfiguration?>? configuration = null, IViewModelAssets? assets = null);
void SetViewModel(this IUINode node, string name, object vm);
void NotifyChanged<TVm>(this TVm vm, string propertyName) where TVm : class;
T GetViewModel<T>(this IUINode node, string name) where T : class;
T CreateViewModel<T>(this IUINode node, string name, object? template = null) where T : class;
IDisposable Bind(this IUINode node, string path, IBindingTarget target,
    BindingMode mode = BindingMode.OneWay,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable Bind(this IUINode node, string path, IBindingTarget target, BindingOptions options);
void PauseBinding(this IUINode node, string propertyName);
void ResumeBinding(this IUINode node, string propertyName);
IDisposable BindCommand(this IUINode node, string path, ICommandTarget target,
    object? parameter = null);
void ObserveMvvmTask(this IUINode node, Task task);
```

`SetViewModel` 借用已有对象，`CreateViewModel` 创建的实例归节点所有。可以调用返回值的 `Dispose()` 提前解绑。隐藏或关闭后进入 `KeepAlive` 缓存时保留绑定，节点销毁时自动解绑。

路径格式为 `Source.Member`，支持经过已织入 VM 的嵌套路径。四种模式为 `OneTime`、`OneWay`、`OneWayToViewModel`、`TwoWay`。`BindingOptions` 另有 `Convert`、`ConvertBack`、`HasNullValue`、`NullValue`。

## 泛型回调与多来源投影

```csharp
IDisposable Bind<T>(this IUINode node, string path, Action<T> apply,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable Bind<T1, T2>(this IUINode node, string path1, string path2, Action<T1, T2> apply,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable Bind<T1, T2, T3>(this IUINode node, string path1, string path2, string path3, Action<T1, T2, T3> apply,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable Bind<T1, T2, TResult>(this IUINode node, string path1, string path2,
    IBindingTarget target, Func<T1, T2, TResult> project,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable Bind<T1, T2, T3, TResult>(this IUINode node, string path1, string path2, string path3,
    IBindingTarget target, Func<T1, T2, T3, TResult> project,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
```

来源须可通知；输入按路径顺序传入，计算结果须可赋给目标。用任一来源的完整路径暂停整条绑定，用同一路径恢复时只刷新一次。释放绑定或销毁节点会解除全部订阅；隐藏时记录变化，关闭进入缓存时解除订阅，重开再连接。

## 自定义控件双向输入

```csharp
IDisposable BindTwoWay<T>(this IUINode node, string path, Action<T> apply,
    Func<Action<T>, Action> subscribe,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable BindTwoWay<T1, TEdit>(this IUINode node, string path, Action<T1> apply,
    Func<Action<TEdit>, Action> subscribe, Action<TEdit> commit,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable BindTwoWay<T1, T2, TEdit>(this IUINode node, string path1, string path2,
    Action<T1, T2> apply, Func<Action<TEdit>, Action> subscribe, Action<TEdit> commit,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
IDisposable BindTwoWay<T1, T2, T3, TEdit>(this IUINode node, string path1, string path2, string path3,
    Action<T1, T2, T3> apply, Func<Action<TEdit>, Action> subscribe, Action<TEdit> commit,
    BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame);
```

`apply` 接收当前来源值。`subscribe` 接收输入处理函数，返回解除订阅的动作。单参数类型重载将控件输入写回当前可写属性。提供 `commit` 时，业务决定如何处理一次 `TEdit` 输入，显示来源可以是只读属性。输入同步提交，回显由 `timing` 决定。属性目标也可在 `BindingOptions.UpdateTiming` 配置。`EndOfFrame` 合并刷新，`Immediate` 在当前调用结束前更新。

## 标记与转换

| 标记 | 作用 |
|---|---|
| `[ViewModel]` | 类 VM 参与织入。非泛型参数结构体生成只读窗口来源，保留嵌套类 VM 的通知和写入能力 |
| `[FieldNotify]` | 实际值改变即通知，写入后抛错仍通知并传播原始异常 |
| `[FieldNotify(nameof(Gold))]` | 计算属性依赖，支持传递依赖 |
| `[Command(CanExecute = nameof(CanBuy))]` | 业务方法及标有 `[FieldNotify]` 的公开布尔资格属性 |
| `[Converter]` | 公共静态单参数转换函数 |

```csharp
IEnumerable<ConverterInfo> Converters.Discover();
Func<object?, object?> Converters.Find(string name);
BindingOptions Converters.Configure(string converter, string convertBack, BindingMode mode,
    ConverterInput input, string constant, bool hasNullValue, object? nullValue);
bool Converters.SupportsConstant(Type type);
void PreviewSources.Register<T>(Func<T> factory) where T : class;
```

内置转换名称：`FormatNumber`、`PercentText`、`InvertBoolean`、`IntToFloat`、`FloatToInt`。项目转换名称为完整类型名加方法名。反向转换必须显式提供。

`Converters.Configure` 是 GUI／预览共用的配置入口：ViewModel 输入使用绑定来源路径，Constant 输入按函数类型解析常量。常量只允许 OneWay／OneTime。`BindingOptions.HasConstantValue`／`ConstantValue` 也可显式配置常量，不要求 VM 来源。

Weaver 为 `IMvvmObject` 生成 `Read`、`Write`、`CanExecute`、`Execute`、`Describe`、`NotifyChanged` 和 `PropertyChanged`。手写该接口的 VM 也需实现 `void NotifyChanged(string propertyName)`。升级后请用配套 Weaver 重新编译包含 VM 的程序集。

## 引擎适配

| 用途 | Godot | Unity |
|---|---|---|
| 启用配置和观察器 | 自动 | 自动 |
| 共享资产 | `ui.GetSharedViewModel(resource)` | `ui.GetGlobalViewModel<PlayerVm>("Player")` |
| 文本 | Label／LineEdit `.Bindable().Text` | Text／TMP／InputField `.Bindable().Text` |
| 滑杆 | Range `.Bindable().Value` | Slider `.Bindable().Value` |
| 开关 | BaseButton `.Bindable().ButtonPressed` | Toggle `.Bindable().IsOn` |
| 命令 | BaseButton `.Bindable().Click` | Button `.Bindable().Click` |
| 列表 | `ListView.RowTemplate`（PackedScene） | `ListView.RowPrefab`（RectTransform） |

Godot 和 Unity uGUI 的命名空间为 `UIFramework.Mvvm.Godot` 和 `UIFramework.Mvvm.Unity`。`TMP_Text`、`TMP_InputField` 的 `.Bindable()` 来自 `UIFramework.Mvvm.Unity.TMP`，使用它们的 asmdef 需引用 `Unity.TextMeshPro`。已声明的属性返回 `IBindingTarget`，命令返回 `ICommandTarget`。Unity 的 `.Bindable().Text`、`.Value`、`.IsOn` 分别对应序列化键 `text`、`value`、`isOn`；Godot 保留 `Text`、`Value`、`ButtonPressed`。按成员名动态创建属性目标可用两端的 `BindingTargets.Property(control, member)`，可选参数 `mode` 默认为 `BindingMode.OneWay`。

Godot `MvvmBindings` 保存具名来源和绑定配置，Unity 仅保存绑定列表。Godot 使用 `ViewModelSourceResource`／`ViewBindingResource`；Unity 使用保存来源字符串的 `ViewBindingData`。配置种类为 Property、Command、Collection。

自定义适配实现 `IViewModelAssets`、`IBindingTarget`、`ICommandTarget`、`IListViewport`，或使用 `BindingValueTarget<T>`。目标负责原生控件读写和事件；模块负责订阅、路径、转换、所有权及任务。

`ViewBindingData.Rule`（Unity）和 `ViewBindingResource.Rule`（Godot）将配置行表示为 `BindingRule`。适配器通过 `IViewBindingSlots` 提供每个实例的目标控件，`ViewBindingPlans.Apply(UINode, IViewBindingSlots, ...)` 连接各行。预览沿用相同规则，校验命令但不执行。Unity 来源使用字符串 `ViewBindingData.Source`，先查本地注入，再由 Provider 按名称解析；Godot 使用 `ViewModelSourceResource.Template`，不存类型名。Godot `MvvmBindings.AddBinding(Control target, ViewBindingResource binding)` 同步添加引用与配置，`GetTarget(ViewBindingResource binding)` 返回原生控件。`Targets` 与 `Bindings` 按行对应，由 GUI 共同维护。

相关：[入门](../manual/mvvm.md) · [GUI](../manual/mvvm-editor.md)

## ListView

`Binder.Items(list, source, key, setup)` 返回 `IDisposable`。传入类型为 `ObservableList<T>` 或 `ObservableCollection<T>` 的生成属性、返回唯一非空键的函数及 `Action<IUINode, BindingSource<T>>`。每个视口同时只绑定一次。列表借用条目 VM。隐藏时推迟刷新，休眠时断开观察并保留行池。

需要提前解绑时调用返回值的 `Dispose()`。销毁视口或所属节点也会解绑并释放行。旧句柄不再持有视口、数据源或条目，重复释放不会影响后续绑定。

序列化 Collection 绑定也指向该控件。`BindingRule.ItemKey` 指定行 VM 上稳定、唯一且非空的键成员名，默认为 `Id`。列表为行提供 `Item`，行内绑定路径可直接使用父级来源名。`GetViewModel` 仍按当前节点和全局来源查找。见[列表配置](../manual/mvvm-editor.md#命令与集合配置)。

代码绑定和编辑器保存的 **Collection** 绑定都支持这两种集合的实时更新。

- **新建列表默认推荐** `UIFramework.Mvvm.ObservableList<T>`。条目须为引用类型，集合按值通知变化。用 `new ObservableList<ItemVm>()` 创建空列表，或用 `new ObservableList<ItemVm>(items)` 复制条目引用。`Move(from, to)` 将条目移到最终索引。
- 需要 `INotifyCollectionChanged` 或 [`ApplySnapshot`](#按键应用集合快照) 时使用 `System.Collections.ObjectModel.ObservableCollection<T>`。

只提供 `IEnumerable` 的资产在换源时读取快照。

自定义控件实现 `IListViewport`。如需支持序列化配置，实现 `ISerializedListViewport.GetRowBindings(IUINode row)` 返回物理行的 `IViewBindingSlots`。通过 `ListViewState.IsPreview` 识别编辑器预览。

Godot 的 `ViewportSize` 是沿滚动方向可显示内容的长度。它扣除主题的 `panel` 边距。启用 `DrawFocusBorder` 时，每侧取 `panel` 与 `focus` 较大的边距。布局、定位和手动滚动共用这一范围。只有需要额外留白时才设置 `Padding`。

- `TryGetItemView<TKey>(key, out row, out long version)` 查询就绪行，包含缓冲区。键类型须与绑定一致。同步读取可省略代次。
- `ForEachVisibleItem(Action<IUINode, int>)` 按索引顺序访问核对后实际可见的就绪行。
- `ScrollToTop()` 和 `ScrollToBottom()` 提交定位请求。`ScrollToAsync<TKey>(key, cancellationToken)` 返回 Task&lt;bool&gt;。更换集合、目标缺失、目标被移除或替换、请求被取代时返回 false。令牌取消会取消任务，目标创建失败会使任务抛出异常。
- 每次刷新合并一个变化区间。等量替换和移动只重新计算覆盖范围内的键。增删或不等量替换从变化位置更新到末尾。更换集合、重置或通知缺少位置时重建全部索引。显式定位记录当时的目标实例，索引尚未更新时可能需要按键扫描当前集合。普通滚动只核对视口和缓冲区。行池按峰值保留物理行。项目负责排序、筛选和动画。

## 按键应用集合快照

```csharp
void ApplySnapshot<TRow, TData, TKey>(
    this ObservableCollection<TRow> rows, IReadOnlyList<TData> snapshot,
    Func<TRow, TKey> rowKey, Func<TData, TKey> dataKey,
    Func<TData, TRow> create, Action<TRow, TData> update)
    where TRow : class where TKey : notnull;
```

在 UI 线程调用 `UIFramework.Mvvm.CollectionSnapshotExtensions.ApplySnapshot`。集合与快照各自的键须唯一且非空，框架在修改前验证两侧键。`create` 提供相同键的新行，`update` 须保持键稳定，两个回调均不能重入修改该集合。回调或订阅者失败时传播原异常，已发布的更改保留。集合持有者继续管理 VM 的释放。

## 目标扩展

以下标记来自 `UIFramework.Mvvm`，加在独立声明类上，填写的成员名也是 GUI 属性键。见[声明与追加示例](../manual/mvvm.md#声明控件绑定)。

| 标记 | 生成结果 |
|---|---|
| `[ControlAdapter(typeof(TControl))]` | 该类型的主适配、`control.Bindable()` 和可补全的属性。已适配基类的成员也可用 |
| `[ExtendControlAdapter(typeof(TControl))]` | 为现有主适配追加扩展方法，导入声明类所在的命名空间后可用 |
| `[BindProperty(member, Read = ..., Write = ..., Changed = ...)]` | 默认使用同名原生属性读写。可指定访问方法和原生变化事件。提供通知的属性支持输入回写 |
| `[BindCommand(member, Factory = nameof(CreateClick))]` | 工厂接受控件并返回 `ICommandTarget`，供代码传给 `BindCommand` |

```csharp
BindingTargetDefinition BindingTargetDefinition.Create<TTarget, TValue>(
    string member, Func<TTarget, TValue> read, Action<TTarget, TValue> write,
    Func<TTarget, Action, Action>? subscribe = null) where TTarget : class;
IReadOnlyList<BindingTargetDefinition> BindingTargetRegistry.Members(Type targetType);
BindingTargetDefinition BindingTargetRegistry.Find(Type targetType, string member);
bool BindingTargetDefinition.Supports(BindingMode mode);
IBindingTarget BindingTargetDefinition.CreateTarget(object target,
    BindingMode mode = BindingMode.OneWay);
IDisposable BindCommand(this IUINode node, string path, ICommandTarget target,
    CommandBindingOptions options);
```

`BindingTargetDefinition` 提供 TargetType、Member、ValueType、Observable。提供者实现 `GetTargets()` 并使用程序集 `BindingTargetProvider` 标记；Subscribe 返回解绑函数。`CommandBindingOptions` 包含 Mode（None/Constant/SourcePath）、ConstantValue、ConstantText、ParameterPath；设置 ParameterPath 自动选择 SourcePath。无业务参数的命令其 `MvvmMember.ParameterType` 为 null。

## 全局 Provider

```csharp
interface IGlobalViewModelProvider
{
    IReadOnlyDictionary<string, object> ViewModels { get; }
    IViewModelAssets Assets { get; }
}
[assembly: GlobalViewModelProvider(typeof(ProjectProvider))]
// UIFramework.Mvvm.Unity
class GlobalViewModelCatalog : ScriptableObject
{
    List<GlobalViewModel> ViewModels;
}
class GlobalViewModelProvider : IGlobalViewModelProvider
{
    const string ResourcePath = "UIFramework/Mvvm";
    GlobalViewModelProvider(IEnumerable<GlobalViewModel> viewModels, bool preview = false);
    static GlobalViewModelProvider Load(bool preview = false);
}
```

Unity 默认 Provider 由适配器自动注册；自定义 Provider 可用程序集标记自动注册，需要公开无参构造。Weaver 生成直接调用构造函数的工厂，Unity 启动入口会在 IL2CPP 裁剪后保留。Provider 只提供定义及资产适配，不持有 Context VM 实例。重复名称、缺失名称或资产和未织入 VM 直接报错。Godot 的来源编辑器本轮保持原行为。


## Unity 全局 SO VM

```csharp
// UIFramework.Mvvm.Unity
abstract class GlobalViewModel : ScriptableObject
{
    protected virtual void OnInitialize();
    protected virtual ValueTask OnDisposeAsync();
}
class ViewModelAssets : IViewModelAssets, IViewModelAssetLifecycle, IViewModelAssetPolicy
{
    ViewModelAssets(bool preview = false);
}
// UIFramework.Mvvm: optional adapter hooks
interface IViewModelAssetLifecycle
{
    void Initialize(object instance);
    ValueTask DisposeAsync(object instance);
}
interface IViewModelAssetPolicy
{
    void ValidateCreation(Type type, object? template, bool shared, bool registeredTemplate);
    void ValidateInstance(object instance, bool shared);
    void ValidateBorrowed(object instance, bool ownedShared);
}
```

Unity 仅接受 GlobalViewModel 资产。独立 SO 创建被拒绝；共享模板必须已登记，借用实例须由当前 Runtime 持有。首次使用初始化，Context 最终释放等待清理；preview=true 不执行业务回调。Godot 保留原有资源创建方式。
