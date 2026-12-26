# Core API Reference

命名空间：UIFramework。以下列出签名与默认值；用法见 [Manual](../manual/concepts.md)。

所有 API 仅限在[所属 UI 线程](../manual/async-and-errors.md#在-ui-线程继续执行)调用，包括查询、登记等待、读取已完成结果和释放资源。

## UIContext

Root 为结构根；Register 同步且同类型重复注册报错。resource 为 null 表示无资源节点；属性资源由生成器传入，手写注册必须明确提供路径。`DefaultTransition` 初值是 `Transitions.None`，不能设 null。Dispose 重复调用共享结果。

```csharp
UIContext(IUIHost host, IUIResourceLoader loader, IUILog? log = null)
UINode Root { get; }
IUIHost Host { get; }
IUIResourceLoader Loader { get; }
IUILog Log { get; }
IUINode? InputOwner { get; } // Set by the framework.
IUITransition DefaultTransition { get; set; }
IUIBackdropFactory? DefaultBackdropFactory { get; set; } // default null.
void Register<T>(string resource, Action<T>? configure = null, WindowInstanceMode windowMode = WindowInstanceMode.Single, NodeCacheMode cacheMode = NodeCacheMode.None) where T : class, IUINode
void Register<T>(Func<T> factory, string? resource = null, WindowInstanceMode windowMode = WindowInstanceMode.Single, Action<T>? configure = null, NodeCacheMode cacheMode = NodeCacheMode.None) where T : class, IUINode
Task ClearCacheAsync<T>(CancellationToken cancellationToken = default) where T : class, IUINode
Task ClearCacheAsync(CancellationToken cancellationToken = default)
Task<UIResourceLease> PreloadAsync<T>(CancellationToken cancellationToken = default) where T : class, IUINode
Task<UIResourceLease> PreloadAsync(Type nodeType, CancellationToken cancellationToken = default)
ValueTask DisposeAsync()
```

## Context 模块扩展

可选模块注册一次工厂。Context 自动初始化模块，并在 Root 与资源清理后按反序释放；普通 UI 业务无需调用这些接口。

```csharp
interface IUIContextExtension
{
    void Initialize(UIContext context);
    ValueTask DisposeAsync();
}
void UIContextExtensions.Register(Func<IUIContextExtension> factory);
```

## 共有节点身份

Core 结构节点与引擎业务脚本均实现 `IUINode`。容器的返回值、Children、History、Current、输入所有者和生命周期描述使用实际业务身份。接口的 Name／IsVisible 对应原生基类 UIName／IsUIVisible；业务通常无需访问背后的 Core Node。

```csharp
// IUINode: common state and lifecycle operations listed below.
UINode Node { get; }
IUINode? Parent { get; }
IReadOnlyList<IUINode> Children { get; }
// IParameterizedNode<out TArgs> : IUINode
TArgs Parameters { get; }
// IDialogNode<TResult> : IUINode
void Complete(TResult result);
Task<TResult> WaitForResultAsync(CancellationToken cancellationToken);
// IUIResourceNodeProvider: implemented by native display adapters.
IUINode GetNode(Type businessType);
```

## 窗口和节点操作

`WindowRef` 标识一次打开。View 内默认用 `this.CloseAsync()`，调用时就确定当前打开的身份，内核执行时仍沿用该身份。Panel 窗口还可以使用 `this.HideAsync()` 和 `this.ShowAsync()`，显隐保留这次打开。在 `OnCreate` 中用 `BindClick("Close", () => this.CloseAsync())` 绑定一次即可。

```csharp
UIOperation CloseAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation HideAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation ShowAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
```

引入 `UIFramework` 即可使用 `IUINode` 扩展方法。注册窗口调用 `CloseAsync` 关闭。`DestroyAsync` 释放独立节点及其子树。`IsNested` 为 true 的内嵌节点由所属资源统一释放。用 `ui.ClearCacheAsync<T>()` 清理指定类型的已关闭实例。

```csharp
static UIOperation CloseAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation HideAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation ShowAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation DestroyAsync(this IUINode node, CancellationToken cancellationToken = default)
```

独立节点的 `HideAsync()` 和 `ShowAsync()` 在内核调度时更新可见性和输入资格。只有 Panel 窗口支持单独的显隐转场，Stack 和 Modal 窗口由导航操作控制显示。

`EmbeddedTabs` 和 `TabContainerNode` 用 `tabs.SwitchAsync(name)` 选择页面，用 `tabs.HideAsync()` 清空选择。直接调用 `page.ShowAsync()` 或 `page.HideAsync()` 时，即使页面已处于请求的显隐状态，内核也会在执行时以 `InvalidOperationException` 拒绝请求。

`CloseAllAsync()` 无参数，调用时只入队，调用方无法撤回。目标 Panel、Stack 或 Modal 保持挂载。它取消该容器中先前尚未提交的打开请求，一次提交所有已打开窗口的关闭，包括隐藏窗口。即使同帧提交，后续打开请求也各自取消、各自返回结果。见[比赛流程示例](../samples/game-ui-recipes.md#比赛结束时关闭菜单并打开结算页)。

可直接等待 `UIOperation`。回调要求任务时，`operation.AsTask()` 返回 `Task` 或 `Task<T>` 并保留原操作结果。

## WaitForCloseAsync

```csharp
// UINodeExtensions: using UIFramework;
static Task WaitForCloseAsync(this IUINode node, CancellationToken cancellationToken = default)
```

捕获当前 Panel／Stack／Modal 打开会话，等待关闭及清理完成；隐藏和覆盖不算关闭，进入 KeepAlive 算关闭。取消仅影响调用方等待，缓存重开不改变已捕获会话。无打开会话或从相关活动生命周期内等待会报错。见[等待关闭](../manual/async-and-errors.md#打开页面等待关闭后继续)。

## UINode / `UINode<TArgs>`

普通节点初始隐藏。要让普通节点从挂载起就显示，请在 `AttachAsync` 中传入 `initiallyVisible: true`。框架输入绑定会检查激活状态、输入锁和模态归属。直接处理原生事件时，项目自行检查所属 View 的 [IsInteractive](../manual/input-and-focus.md)。

Context 在未挂载时不可取。状态属性由框架维护；Transition=null 表示继承。AddLifecycle 可在挂载前或初始化期间、处理器开始初始化前注册，集合条目工厂的配置回调属于后者；处理器开始初始化后注册直接报错。RemoveLifecycle 可在静止的 Ready 状态取消后续通知，但已初始化行为仍在销毁时清理。Attach 不支持重挂载。

```csharp
Guid Id { get; }
string Name { get; }
UINode? Parent { get; }
IReadOnlyList<IUINode> Children { get; }
UIContext Context { get; }
IUIElement? Element { get; }
NodeState State { get; }
bool HasEntered { get; }
bool IsCached { get; }
bool IsNested { get; }
bool IsVisible { get; }
bool IsActive { get; }
bool IsInteractive { get; }
CancellationToken Lifetime { get; }
IUITransition? Transition { get; set; }
int TransitionOrder { get; set; }
TransitionState? TransitionState { get; }
bool IsTransitioning { get; }
event Action<TransitionState>? TransitionChanged;
Func<CancellationToken, Task>? DismissRequested { get; set; }
void AddLifecycle(INodeLifecycle handler)
void RemoveLifecycle(INodeLifecycle handler)
Task AttachAsync(IUINode parent, string name, IUIElement? element = null, CancellationToken cancellationToken = default, Action? configure = null, bool? initiallyVisible = null)
IUINode GetChild(string name)
ValueTask DisposeAsync()
// UINode<TArgs>:
TArgs Parameters { get; }
```

## UINode hooks

按生命周期顺序覆写；提交后通知只读框架。OnApplyState 与子节点移除钩子用于扩展节点表现／容器清理，正常业务优先标准生命周期。

```csharp
protected virtual bool InitiallyVisible { get; } // default false; Container default true.
protected virtual Task OnInitializeAsync(CancellationToken token)
protected virtual Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
protected virtual void OnEntered(LifecycleContext context)
protected virtual Task OnExitingAsync(LifecycleContext context, CancellationToken token)
protected virtual void OnExited(LifecycleContext context)
protected virtual void OnActivated(StateChangeContext context)
protected virtual void OnDeactivated(StateChangeContext context)
protected virtual void OnVisibilityChanged(StateChangeContext context)
protected virtual Task OnDisposeAsync()

```

<details>
<summary>节点与自定义容器扩展钩子</summary>

```csharp
protected virtual void OnChildRemoved(UINode child)
protected virtual Task OnChildRemovedAsync(UINode child)
protected virtual void OnApplyState()
protected Task RunAsync(string operation, Func<CancellationToken, Task> action, CancellationToken cancellationToken = default, bool allowInitializing = false, bool allowCached = false)
// ContainerNode extension helpers:
protected abstract bool IsPresented(UINode child)
protected void CommitState(Action apply)
protected virtual void OnOperationLockChanged(bool locked)
protected Task<T> OperateAsync<T>(string operation, Func<CancellationToken, Task<T>> action, CancellationToken token, Action? beforeLock = null, bool allowCached = false)
protected LifecycleContext Describe(UINode node, LifecycleReason reason, UINode? source, UINode? target)
protected void CompleteChange(LifecycleContext operation, UINode? exiting, LifecycleContext? exit, UINode? entering, LifecycleContext? enter, Action? focus = null, ModalContainerNode? closingModal = null, object? restoreFocus = null)
protected Task FinishCloseAsync(UINode node, Action notify)
protected Task PrepareChangeAsync(LifecycleContext? exit, LifecycleContext? enter, CancellationToken token, bool playAnimation, TransitionDirection direction = TransitionDirection.None, Func<CancellationToken, Task>? accompanyingAnimation = null)
```

</details>


## 容器与结果弹窗

容器导航调用在 UI 线程入队。Unity 与 Godot 适配器已接入帧循环。自定义宿主实现 `IUIFrameHost`，每帧在 UI 线程调用一次 `Clock.Advance(deltaSeconds)`。输入保护从内核启动操作时生效。参见[请求何时执行](../manual/async-and-errors.md#请求何时执行)。

WindowInstanceMode 对 Panel、Stack、Modal 均生效，默认 Single，按同一容器中的注册类型去重。Panel 恢复隐藏项；Stack 已有项相当于 PopTo，Modal 已有项相当于 CloseTo；调度时目标已在顶层则沿用原实例，不重播入场。已打开 Single 不接受新的创建参数；Multiple 每次创建独立项。Close／Pop 默认销毁，KeepAlive 缓存。Tab 绑定保留控件；Modal 仅顶层输入。PopTo／CloseTo 接收同容器存活实例，当前目标正常完成。ShowDialog 等待结果和关闭清理；外部未回答关闭会取消。RequestDismiss 返回 false 表示未配置处理。

### `ContainerNode : UINode`

子节点的默认转场。

```csharp
IUITransition? DefaultTransition { get; set; }
```


### `PanelContainerNode`

独立窗口；隐藏保留，关闭按注册策略销毁或缓存；没有返回历史。场景与代码见 [Panel 指南](../manual/panels.md)。

```csharp
UIOperation CloseAllAsync()
UIOperation<WindowRef<T>> OpenAsync<T>(Window<T> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<WindowRef<T>> OpenAsync<T, TArgs>(Window<T, TArgs> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode
bool TryGet<T>(out T? node) where T : class, IUINode
```

### `StackContainerNode`

单窗口历史；隐藏被覆盖窗口，返回恢复原实例；最后一项可 Pop 至空栈。场景与代码见 [Stack 指南](../manual/stacks.md)。

```csharp
UIOperation CloseAllAsync()
UIOperation<WindowRef<T>> PushAsync<T>(Window<T> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<WindowRef<T>> PushAsync<T, TArgs>(Window<T, TArgs> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation PopAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation PopToAsync(WindowRef window, CancellationToken cancellationToken = default, IUITransition? transition = null)
IReadOnlyList<IUINode> History { get; }
IUINode? Current { get; }
Task<T> PushAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode
Task PopAsync(bool playAnimation, CancellationToken cancellationToken = default)
Task PopToAsync(IUINode owner, bool playAnimation = true, CancellationToken cancellationToken = default)
```

同一栈使用一套调用方式。`PopAsync()` 操作强类型窗口。注册式节点需要显式传入 `playAnimation`，例如 `PopAsync(playAnimation: true)`。

### `EmbeddedTabs`

在父页 `OnCreate` 中用 `BindView` 为已有子节点登记工厂。初选或首次请求切换到该页时才创建 View。见 [Tab 指南](../manual/tabs.md)。

```csharp
string? CurrentName { get; }
void BindView<TView>(string name) where TView : TabView, new()
UIOperation SwitchAsync(string name, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation HideAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
```

### `TabContainerNode`

绑定内嵌页面并选择显示项，不记录切换历史。资源结构与代码见 [Tab 指南](../manual/tabs.md)。

```csharp
IReadOnlyDictionary<string, IUINode> Items { get; }
string? CurrentName { get; }
IUINode? Current { get; }
Task BindAsync(string name, IUINode node, IUIElement? embeddedElement = null, CancellationToken cancellationToken = default)
Task SwitchAsync(string name, bool playAnimation = true, CancellationToken cancellationToken = default)
Task HideAsync(bool playAnimation = true, CancellationToken cancellationToken = default)
```

### `ModalContainerNode`

下层弹窗保持可见，栈顶弹窗持有框架输入。单窗口多级菜单与结果等待见 [Modal 指南](../manual/modals-and-dialogs.md)。

**强类型窗口**

```csharp
UIOperation CloseAllAsync()
UIOperation<WindowRef<T>> OpenAsync<T>(Window<T> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<WindowRef<T>> OpenAsync<T, TArgs>(Window<T, TArgs> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<TResult> ShowDialogAsync<T, TResult>(Window<T, ValueTuple, TResult> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<TResult> EnqueueDialogAsync<T, TResult>(Window<T, ValueTuple, TResult> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<TResult> ShowDialogAsync<T, TArgs, TResult>(Window<T, TArgs, TResult> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<TResult> EnqueueDialogAsync<T, TArgs, TResult>(Window<T, TArgs, TResult> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation CloseToAsync(WindowRef window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation CloseCurrentAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
bool RequestDismiss(DismissSource source)
```

必传参数使用 `Dialog<TArgs, TResult>`。固定问题可继承 `Dialog<TResult>`，使用 `Window<T, ValueTuple, TResult>` 定义并调用无参重载。`BindDismiss` 接受 `Action<DismissSource>` 或 `Func<DismissSource, Task>`。它与 `BindClick` 都可将 `CreateInputGroup()` 的返回值或当前页传给 `protect`。

**注册式窗口**

```csharp
IUINode? Current { get; }
ModalBackdropMode BackdropMode { get; }
IUIBackdrop? CurrentBackdrop { get; }
void ConfigureBackdrop(IUIBackdropFactory factory, ModalBackdropMode mode = ModalBackdropMode.Shared)
void DisableBackdrop()
void UseDefaultBackdrop(ModalBackdropMode mode = ModalBackdropMode.Shared)
Task<bool> RequestDismissAsync(CancellationToken token = default)
Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode
Task CloseToAsync(IUINode target, bool playAnimation = true, CancellationToken cancellationToken = default)
Task CloseCurrentAsync(bool playAnimation, CancellationToken cancellationToken = default)
Task<TResult> ShowDialogAsync<T, TResult>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IDialogNode<TResult>
```

`CloseCurrentAsync` 按缓存策略关闭本容器的栈顶弹窗。若它持有输入，下层弹窗恢复输入，适配器尝试恢复焦点。其他容器持有的输入与焦点不变。关闭最后一层后容器为空。没有打开的弹窗时抛出 `InvalidOperationException`。它沿用 `CloseAsync` 的转场、取消、结果等待和清理行为。

### `DialogNode<TResult>`

在 UI 线程调用 `Complete`。注册式和强类型弹窗遵循[相同的作答与取消规则](../manual/modals-and-dialogs.md#答案何时生效)。若调用方令牌已经取消，按取消处理。否则首次有效作答立即生效，后续取消和重复作答不会改变答案。`ShowDialogAsync` 在关闭和必要清理成功后交付结果。若关闭或清理失败，调用方收到原始异常。

```csharp
void Complete(TResult result)
```

## Lifecycle

IsFirstEnter 由 HasEntered 决定。Reason 区分实际操作原因，Source／Target 可能为 null。StateChangeContext 的 Previous／Current 是有效状态，非局部控件开关。

```csharp
LifecycleContext(IUINode node, ContainerNode? container, LifecycleReason reason, IUINode? source = null, IUINode? target = null)
// Properties: Node, Container, Reason, Source, Target, IsFirstEnter, IsCacheReuse (all get-only).
StateChangeContext(LifecycleContext operation, bool previous, bool current)
// Properties: Operation, Node, Previous, Current (all get-only).
// INodeLifecycle; NodeLifecycle provides virtual no-op implementations:
Task InitializeAsync(IUINode node, CancellationToken token)
Task EnteringAsync(LifecycleContext context, CancellationToken token)
void Entered(LifecycleContext context)
Task ExitingAsync(LifecycleContext context, CancellationToken token)
void Exited(LifecycleContext context)
void Activated(StateChangeContext context)
void Deactivated(StateChangeContext context)
void VisibilityChanged(StateChangeContext context)
Task DisposeAsync(IUINode node)
```

### 可选节点模块

模块同步准备来源，业务初始化结束后等待绑定准备，再将节点设为 Ready。异步集合等模块任务可通过初始化后阶段阻止未完成窗口显示。

```csharp
void UIContext.AddNodeExtension(IUINodeExtension extension)
// IUINodeExtension:
void BeforeInitialize(UINode node)
Task AfterInitializeAsync(UINode node, CancellationToken token)
ValueTask DisposeAsync(UINode node)
```

## Transitions / resources / failures

Select 同步只读；每次 Create 产生执行对象，成功创建执行对象后，Restore 总会执行。进度单调 0..1。UIResourceLease.Dispose 同步归还持有；附加失败不包装主异常。ConsoleUILog.Exception(Exception exception, string context) 可用作基础控制台日志。

强类型窗口和内嵌 Tab 的 `Pair` 每个方向接受单个效果或 `Group`。组内每段只接受单个效果。静态构造时非法嵌套会抛出 `ArgumentException`。若 `Select` 在播放时返回非法组合，框架记录原异常，仅跳过相应分支。

窗口及配对方向的选择器在应用准备结果后、刷新入场绑定前各执行一次，选择 `None` 直接走无动画流程。组内选择器可在布局就绪后读取控件。`Source` 和 `Target` 表示实际参与的页面，缺少一端时仍执行已配置的 `shared`。用 `WithArgs(in TArgs args)` 提供业务数据。见[转场指南](../manual/transitions.md)。

`Transitions.Async` 的 `play` 通过 `context.CancellationToken` 接收本组播放的取消信号，适用于强类型窗口和注册式节点。单个效果失败不会取消该信号。框架通过 `IUILog.Exception` 报告效果异常，窗口按正常条件提交。

强类型和注册式按同一顺序选择转场。依次取本次请求、View 的 `Transition`、直接容器的 `DefaultTransition`、`ui.DefaultTransition`。显式 `Transitions.None` 停止继承。需要运行对象时使用 `Transitions.None.Create(context)`。`InstantTransition` 仍可用于类型判断，构造函数仅供框架内部使用。进度用 `node.TransitionState?.Progress ?? 0`。仅在 `state.IsRunning` 时从 `state.Context.Phase` 读取当前阶段。

```csharp
IUITransition Transitions.None { get; }
IUITransition Transitions.Pair(IUITransition open, IUITransition close)
IUITransition Transitions.Group(IUITransition? exit = null, IUITransition? enter = null, IUITransition? shared = null)
IUITransition Transitions.Async(Func<TransitionContext, Task> play, Action<TransitionContext>? cleanup = null)
IUINode? TransitionContext.Source { get; }
IUINode? TransitionContext.Target { get; }
int? TransitionContext.SourceIndex { get; }
int? TransitionContext.TargetIndex { get; }
CancellationToken TransitionContext.CancellationToken { get; }
float ITransitionTiming.DurationSeconds { get; }
IUITransition TransitionSystem<TState, TArgs>.WithArgs(in TArgs args)
UIFrameClock IUIFrameHost.Clock { get; }
TimeSpan UIFrameClock.PrewarmBudget { get; set; }
int UIFrameClock.PrewarmOverruns { get; }
void UIFrameClock.Advance(float deltaSeconds)
IUITransition Transitions.Select(Func<TransitionContext, IUITransition> select)
IUITransitionRun IUITransition.Create(TransitionContext context)
Task IUITransitionRun.PlayAsync(CancellationToken cancellationToken)
void IUITransitionRun.Restore()
TransitionContext(LifecycleContext lifecycle, bool entering, TransitionDirection direction)
// Properties: Lifecycle, Entering, Direction, Phase, Node, Element, Container, Source, Target, Reason.
void TransitionContext.ReportProgress(float progress)
// TransitionState properties: Context, Stage, Progress, IsRunning.
Task<IUIBackdrop> IUIBackdropFactory.CreateAsync(IUIElement? mount, Func<Task> requestDismiss, CancellationToken token)
Task IUIBackdrop.ShowAsync(bool playAnimation, CancellationToken token)
Task IUIBackdrop.HideAsync(bool playAnimation, CancellationToken token)
void IUIBackdrop.Restore(bool visible) // Also implements IUIElement.
void UIResourceLease.PrewarmInstance()
void UIResourceLease.Dispose()
IReadOnlyList<Exception> UIFailure.GetSecondaryExceptions(Exception exception)
```

## Backend contracts

Loader 管真实资源，Element 管引擎显示实例；owned／borrowed 由适配实现。

```csharp
public interface IUIElement : IAsyncDisposable
{
    void SetVisible(bool visible);
    void SetInteractive(bool interactive);
    void BringToFront();
    object CaptureOrder();
    void RestoreOrder(object order);
}
public interface IUIElementHierarchy : IUIElement
{
    bool IsNestedIn(IUIElement parent);
    IUIElement CreateCacheRoot();
    void Reparent(IUIElement? mount);
}
public interface IUIResourceLoader
{
    Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken);
}
public interface IUIResource : IDisposable
{
    IUIElement Instantiate(IUIElement? mount);
}
public interface IPrewarmableUIResource : IUIResource
{
    void PrewarmInstance();
}
public interface IUIHost
{
    void VerifyAccess();
    object? CaptureFocus();
    bool ContainsFocus(IUIElement scope, object target);
    bool TryFocus(IUIElement? scope, object? target);
    void ClearFocus();
}
public interface IPreferredFocus
{
    object? PreferredFocus { get; }
}
public interface IUILog
{
    void Error(string message);
    void Exception(Exception exception, string context);
}
```

## Enums / attributes

这些枚举不定义 HUD／Overlay 等项目层级。UIResource 声明生成器使用的资源路径；手写 Register 需明确传入路径。

```csharp
enum NodeState { Detached, Initializing, Ready, Disposing, Disposed }
enum WindowInstanceMode { Single, Multiple }
enum NodeCacheMode { None, KeepAlive }
enum ModalBackdropMode { Shared, PerModal }
enum TransitionDirection { None, Forward, Backward }
enum TransitionPhase { Enter, Exit, PushEnter, PushExit, PopEnter, PopExit }
enum TransitionStage { Preparing, Playing, Completed, Canceled, Failed }
enum LifecycleReason { Initialization, Open, Show, Hide, Push, Covered, Switch, Return, Close, Modal, Ancestor, Disposal }
UIResourceAttribute(string resource)
string UIResourceAttribute.Resource { get; }
WindowInstanceMode UIResourceAttribute.WindowMode { get; set; } // default Single.
NodeCacheMode UIResourceAttribute.CacheMode { get; set; } // default None.
const string UIFailure.SecondaryExceptionsKey = "UIFramework.SecondaryExceptions"
```

[Manual](../manual/concepts.md) · [Godot API](godot.md) · [Unity API](unity.md)
