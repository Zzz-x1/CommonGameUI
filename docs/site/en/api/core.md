# Core API Reference

Namespace: UIFramework. Signatures and defaults are listed below; see the [Manual](../manual/concepts.md) for usage.

All APIs require the [owning UI thread](../manual/async-and-errors.md#resuming-on-the-ui-thread). This includes queries, registering a wait, reading a completed result and disposal.

## UIContext

Root is structural. Register is synchronous and rejects duplicate types. Null resource means a resource-less node. The generator passes attribute paths; handwritten registration must supply them explicitly. `DefaultTransition` starts as `Transitions.None` and rejects null. Repeated disposal shares its outcome.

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

## Context module extensions

Optional modules register a factory once. Context initializes them and disposes them in reverse order after Root and resource cleanup. Ordinary UI code does not call these interfaces.

```csharp
interface IUIContextExtension
{
    void Initialize(UIContext context);
    ValueTask DisposeAsync();
}
void UIContextExtensions.Register(Func<IUIContextExtension> factory);
```

## Shared node identity

Core structural nodes and native business scripts implement `IUINode`. Container results, Children, History, Current, input ownership and lifecycle descriptions preserve business identity. Interface Name / IsVisible map to native UIName / IsUIVisible. Business code normally does not need the backing Core Node.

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

## Window and node operations

`WindowRef` identifies one opening. Inside a View, `this.CloseAsync()` targets the opening current when the method is called. The kernel keeps that target while the request waits. A Panel window also supports `this.HideAsync()` and `this.ShowAsync()` without ending the opening. Bind `BindClick("Close", () => this.CloseAsync())` once in `OnCreate`.

```csharp
UIOperation CloseAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation HideAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation ShowAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
```

Import `UIFramework` for the `IUINode` extensions. Use `CloseAsync` on a registered window and `DestroyAsync` to release an independently owned node and its subtree. A node with `IsNested` belongs to its enclosing asset. Only its owner can release it. Use `ui.ClearCacheAsync<T>()` to evict closed instances of one type.

```csharp
static UIOperation CloseAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation HideAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation ShowAsync(this IUINode node, bool playAnimation = true, CancellationToken cancellationToken = default)
static UIOperation DestroyAsync(this IUINode node, CancellationToken cancellationToken = default)
```

For a standalone node, `HideAsync()` and `ShowAsync()` change visibility and input eligibility when the kernel processes the request. Only Panel windows support individual visibility transitions. A Stack or Modal controls visibility through navigation.

For `EmbeddedTabs` and `TabContainerNode`, use `tabs.SwitchAsync(name)` to select a page or `tabs.HideAsync()` to clear selection. The kernel rejects `page.ShowAsync()` and `page.HideAsync()` with `InvalidOperationException` when it executes the request, even if the page already has the requested visibility.

`CloseAllAsync()` takes no arguments and queues a clear that callers cannot cancel. It retains the target Panel, Stack or Modal. It cancels earlier pending opens in that container and closes all its open windows, including hidden ones, in one commit. Later opens have independent results and cancellation, even in the same frame. See [match flow examples](../samples/game-ui-recipes.md#close-match-menus-and-open-results).

Await a `UIOperation` directly. When a callback requires a task, `operation.AsTask()` returns `Task` or `Task<T>` and preserves the operation’s result.

## WaitForCloseAsync

```csharp
// UINodeExtensions: using UIFramework;
static Task WaitForCloseAsync(this IUINode node, CancellationToken cancellationToken = default)
```

Captures the current Panel/Stack/Modal opening and waits for closure including cleanup. Hide and covering do not end it; KeepAlive closure does. Cancellation affects only the caller. Cache reopening does not change the captured session. No opening session or waiting from a related active lifecycle fails. See [waiting for closure](../manual/async-and-errors.md#open-a-page-and-continue-after-it-closes).

## UINode / `UINode<TArgs>`

Ordinary nodes start hidden. To show one on attachment, pass `initiallyVisible: true` to `AttachAsync`. Framework input bindings check activity, input locks and modal ownership. Check the owning View yourself in native handlers. See [IsInteractive](../manual/input-and-focus.md).

Context is unavailable before attach. Framework controls state properties; null Transition inherits. AddLifecycle registers before attach or during initialization before handlers start; a collection item factory's configure callback is the latter. Registering after handlers start fails. RemoveLifecycle can unsubscribe while idle and Ready, but initialized behaviors still receive disposal. Attach does not reparent.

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

Override in lifecycle order. Post-commit notifications are read-only toward the framework. OnApplyState and child-removal hooks extend presentation/container cleanup; ordinary business should favor standard lifecycle.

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
<summary>Node and custom-container extension hooks</summary>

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


## Containers and result dialogs

Navigation calls queue requests on the UI thread. The Unity and Godot adapters drive the frame loop. A custom host implements `IUIFrameHost` and calls `Clock.Advance(deltaSeconds)` once per frame on the UI thread. Input protection begins when the kernel starts the operation. See [when requests run](../manual/async-and-errors.md#when-requests-run).

WindowInstanceMode applies to Panel, Stack and Modal, defaults to Single, and deduplicates by registered type within one container. Panel restores hidden items; an existing Stack or Modal item follows PopTo or CloseTo. If the item is current when scheduled, the kernel reuses it without replaying entry. Open Single instances reject new creation arguments; Multiple creates independent entries. Close/Pop destroy by default or cache with KeepAlive. Tab retains bound controls. Modal allows top-layer input. PopTo/CloseTo take live instances in their container; the current target completes without changes. ShowDialog waits for answer and cleanup; unanswered external closure cancels. RequestDismiss returns false when no handler is configured.

### `ContainerNode : UINode`

Default child transition.

```csharp
IUITransition? DefaultTransition { get; set; }
```


### `PanelContainerNode`

Independent windows; hide retains, while close destroys or caches according to registration. No return history. See the [Panel guide](../manual/panels.md) for scenarios and code.

```csharp
UIOperation CloseAllAsync()
UIOperation<WindowRef<T>> OpenAsync<T>(Window<T> window, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation<WindowRef<T>> OpenAsync<T, TArgs>(Window<T, TArgs> window, TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null)
Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode
bool TryGet<T>(out T? node) where T : class, IUINode
```

### `StackContainerNode`

One current window with history; covered windows are hidden and Back restores their instances. Popping the last item leaves an empty stack. See the [Stack guide](../manual/stacks.md).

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

Use one navigation style per stack. `PopAsync()` operates on typed openings. For registered nodes, pass `playAnimation` explicitly, as in `PopAsync(playAnimation: true)`.

### `EmbeddedTabs`

Call `BindView` in the parent’s `OnCreate` to register a factory for an existing child. Initial selection or the first switch request creates the View. See the [Tab guide](../manual/tabs.md).

```csharp
string? CurrentName { get; }
void BindView<TView>(string name) where TView : TabView, new()
UIOperation SwitchAsync(string name, CancellationToken cancellationToken = default, IUITransition? transition = null)
UIOperation HideAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
```

### `TabContainerNode`

Bind embedded pages and select one without recording switching history. See the [Tab guide](../manual/tabs.md) for resource structure and code.

```csharp
IReadOnlyDictionary<string, IUINode> Items { get; }
string? CurrentName { get; }
IUINode? Current { get; }
Task BindAsync(string name, IUINode node, IUIElement? embeddedElement = null, CancellationToken cancellationToken = default)
Task SwitchAsync(string name, bool playAnimation = true, CancellationToken cancellationToken = default)
Task HideAsync(bool playAnimation = true, CancellationToken cancellationToken = default)
```

### `ModalContainerNode`

Lower modals remain visible. The top modal owns framework input. See the [Modal guide](../manual/modals-and-dialogs.md) for single-window menu history and result waiting.

**Typed windows**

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

Use `Dialog<TArgs, TResult>` for a required argument. A fixed question may derive from `Dialog<TResult>` and use `Window<T, ValueTuple, TResult>` with the argument-free overloads. `BindDismiss` accepts `Action<DismissSource>` or `Func<DismissSource, Task>`. Both it and `BindClick` accept a group from `CreateInputGroup()` or the current page as `protect`.

**Registered windows**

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

`CloseCurrentAsync` closes the top modal according to its cache policy. If it owned input, the lower modal regains input and the adapter attempts to restore focus. An input owner in another container keeps input and focus. Closing the last modal leaves the container empty. An empty container throws `InvalidOperationException`. Transition, cancellation, result waiting and cleanup follow the same behavior as `CloseAsync`.

### `DialogNode<TResult>`

Call `Complete` on the UI thread. Registered and typed dialogs follow the [same answer and cancellation rules](../manual/modals-and-dialogs.md#when-an-answer-takes-effect). An already canceled caller token wins. Otherwise the first valid answer takes effect immediately. Later cancellation and duplicate answers cannot change it. `ShowDialogAsync` delivers the outcome after closure and required cleanup. If either fails, the caller receives the original exception.

```csharp
void Complete(TResult result)
```

## Lifecycle

IsFirstEnter follows HasEntered. Reason describes the operation; Source/Target can be null. Previous/Current are effective state, not local widget switches.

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

### Optional node modules

Modules prepare sources synchronously. After business initialization, binding preparation is awaited before setting the node to Ready. Asynchronous module work, such as initial collection creation, can delay display through this phase.

```csharp
void UIContext.AddNodeExtension(IUINodeExtension extension)
// IUINodeExtension:
void BeforeInitialize(UINode node)
Task AfterInitializeAsync(UINode node, CancellationToken token)
ValueTask DisposeAsync(UINode node)
```

## Transitions / resources / failures

Select is synchronous/read-only; Create produces a run and Restore always executes after a run is successfully created. Progress is monotonic 0..1. UIResourceLease.Dispose releases ownership synchronously. Secondary failures do not wrap the primary. ConsoleUILog.Exception(Exception exception, string context) provides basic console logging.

For typed windows and embedded tabs, each direction of a `Pair` accepts one effect or a `Group`. Each group segment accepts one effect. Invalid nesting throws `ArgumentException` at construction. If a `Select` branch returns an invalid combination at runtime, the framework logs the original exception and skips that branch.

Selectors on a window or a direction of a pair run once after the window applies preparation results and before it refreshes incoming bindings. Selecting `None` skips animation preparation. Segment selectors can read controls after layout. `Source` and `Target` describe the actual pages. A configured `shared` segment runs even if one endpoint is absent. Supply project data with `WithArgs(in TArgs args)`. See the [transition guide](../manual/transitions.md).

For both typed windows and registered nodes, the `play` callback of `Transitions.Async` receives the group’s playback cancellation signal through `context.CancellationToken`. A failed effect leaves that signal unchanged. The framework reports effect errors through `IUILog.Exception` and commits the window when its requirements are met.

For typed windows and registered nodes, a request override wins over the View’s `Transition`, then the direct container’s `DefaultTransition`, then `ui.DefaultTransition`. An explicit `Transitions.None` stops inheritance. Use `Transitions.None.Create(context)` when a run is required. The public `InstantTransition` type supports type checks. Its constructor is internal. Read `node.TransitionState?.Progress ?? 0`. The current phase is available through `state.Context.Phase` while `state.IsRunning`.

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

Loader owns acquired resources, Element owns engine display management; adapters implement owned/borrowed semantics.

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

These enums prescribe no HUD/Overlay layers. UIResource declares paths for the generator. Handwritten Register must pass the path explicitly.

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
