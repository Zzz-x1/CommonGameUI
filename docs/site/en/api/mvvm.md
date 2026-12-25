# MVVM API

The runtime namespace is `UIFramework.Mvvm`. Engine targets, configuration and asset adapters belong to the `.Godot` / `.Unity` namespaces.

Projects do not construct, enable or dispose a Runtime. Core invokes the module during Context creation and cleanup; use `ShareMvvm` for sharing. Runtime and `ConfigureMvvm` signatures below serve adapters, preview and advanced configuration. Ordinary code uses Context and Node APIs.

## Generated binding members

`WindowView<TArgs>.Parameters` is the only public argument property. It includes pending changes. Before opening playback, `this.ArgsSource()` supplies the new arguments to the entering page, its selected child pages and their rows. External bindings and in-place updates to visible windows switch scalar fields and nested VMs after the entire batch publishes. The window rejects new commands and two-way writes during entry and in-place updates.

The assembly declaring an argument struct generates its `ArgsSource()` extension. To migrate a shared `PriceArgs` in a library named `Contracts`, follow these steps.

1. Update Core, MVVM, the Weaver and the generator together. To bind the arguments, reference MVVM in `Contracts`, enable the generator there and add `[ViewModel]` to the non-generic `PriceArgs` struct. Keep plain arguments unchanged if you only read them through `Parameters` or `OnSetArgs`.
2. Build `Contracts` first. The generated `PriceArgsSource` and `ArgsSource()` extension share the argument type’s namespace. Make the type and all containing types public to use the source across assemblies. Effectively internal types get internal sources. Private and file-local types get no source.
3. Reference `Contracts` from each window project, import the argument type’s namespace and rebuild. Calling the shared extension alone requires no generator in the consumer. Keep it enabled for local `Bind` properties, VM sources or adapters.

`Binder.Apply(target, source1, …, handler, timing)` accepts one to three `PropertyRef<TOwner, TValue>` inputs. The handler receives the target followed by typed values. The default is `EndOfFrame`. Use `Immediate` for synchronous updates. Dispose the returned handle to disconnect early. `Binder.Command(target, command, parameter)` uses an `ICommandTarget` and a generated `CommandRef<TVm>`. Engine extensions `Text`, `Visible` and `Value` forward to Apply. See [typed price display](../manual/mvvm.md).

`Binder.TwoWay(target, source1, …, apply, subscribe[, commit], timing)` returns `IDisposable` and defaults to `Immediate`. Pass one to three generated properties. `apply` receives the control and each value. `subscribe` receives the control and an `Action<TEdit>` and returns an unsubscribe action. `commit` receives the current leaf owners in source order followed by the edit. Omit it only for a single writable member with matching edit and display types. String-based inputs retain their existing timing defaults. See [editing a price range](../manual/mvvm.md#editing-a-price-range).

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

Factories create fresh instances with project-provided constructor dependencies. Shared assets are cached by original asset identity across Contexts. Runtime disposal cancels and awaits tasks, then releases owned VMs. `Manual` VMs are never automatically destroyed.

Engine frame observers call `ObserveTasks`, which rethrows completed failures unchanged. `WhenIdleAsync` waits for observed tasks and deferred release created while they run. Projects must also await their UI operations and finish cleanup before exiting.

When a command awaits Runtime disposal, bindings end first and its VM remains alive until the command returns. External `DisposeAsync` awaits complete release; `IsDisposed` indicates that complete phase has ended.

Asynchronous VM disposal can finish on a worker. The framework releases assets and cleans up the remaining VMs in the binding scope on the owning UI thread. The runtime processes subsequent scopes on that thread, and Core continues node cleanup there too. If the first step fails, required cleanup continues and preserves the original exception and any later errors.

Unity and Godot advance bindings automatically. [Custom hosts](../integrations/custom-engine.md#deliver-asynchronous-results) construct each `MvvmRuntime` on the UI thread, attach it to a `MvvmFrameDriver` with `Attach(runtime)`, and call `Tick()` once per UI frame. Keep processing callbacks from that host and calling `Tick()` on the same thread while waiting for commands or cleanup, including during shutdown. A headless test can call `runtime.FlushBindings()` to present pending properties. Delayed conversion and display errors propagate from the frame call after the remaining bindings run.

## Context and Node

```csharp
void RegisterViewModelFactory<T>(this UIContext ui, Func<T> factory) where T : class;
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
IDisposable BindCollection(this IUINode node, string path, ICollectionTarget target,
    bool oneTime = false);
void ObserveMvvmTask(this IUINode node, Task task);
```

`SetViewModel` borrows an existing object. The node owns instances created by `CreateViewModel`. Call `Dispose()` on a returned binding to detach it early. Bindings survive hiding or closing into the `KeepAlive` cache and are released when the node is disposed.

Paths use `Source.Member` and may traverse woven intermediate VMs. Modes are `OneTime`, `OneWay`, `OneWayToViewModel` and `TwoWay`. `BindingOptions` also provides `Convert`, `ConvertBack`, `HasNullValue` and `NullValue`.

## Typed callbacks and multi-source projections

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

Sources must support change notification. Arguments follow path order, and the result must be assignable to the target. Pause with any participating path, then resume with that same path for a single refresh. Disposing the binding or its node releases all subscriptions. A hidden window tracks changes. A cached window disconnects and reconnects on reopen.

## Two-way input from custom controls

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

`apply` receives the current source values. `subscribe` connects the input handler it receives and returns an unsubscribe action. The overload with one type parameter writes edits to the current writable property. With `commit`, the project handles one `TEdit` input and the display sources can be read-only. Input is synchronous. Display uses `timing` (or `BindingOptions.UpdateTiming` on property targets). `EndOfFrame` coalesces changes; `Immediate` updates before the call returns.

## Attributes and conversions

| Attribute | Purpose |
|---|---|
| `[ViewModel]` | Selects a class VM for weaving. A non-generic argument struct gets a read-only window source. Nested class VMs keep their notifications and writable members |
| `[FieldNotify]` | Notifies when the value changes, even if the setter throws after writing. The original error propagates |
| `[FieldNotify(nameof(Gold))]` | Computed dependencies, including transitive dependencies |
| `[Command(CanExecute = nameof(CanBuy))]` | Command with a public bool guard marked with `[FieldNotify]` |
| `[Converter]` | Public static conversion function with one parameter |

```csharp
IEnumerable<ConverterInfo> Converters.Discover();
Func<object?, object?> Converters.Find(string name);
BindingOptions Converters.Configure(string converter, string convertBack, BindingMode mode,
    ConverterInput input, string constant, bool hasNullValue, object? nullValue);
bool Converters.SupportsConstant(Type type);
void PreviewSources.Register<T>(Func<T> factory) where T : class;
```

Built-in names: `FormatNumber`, `PercentText`, `InvertBoolean`, `IntToFloat`, `FloatToInt`. Project converters use the fully qualified type name plus method name. Reverse conversions must be supplied explicitly.

`Converters.Configure` is shared by GUI and preview. ViewModel input uses the binding source path; Constant input parses the literal as the function's input type. Constants support OneWay / OneTime only. `BindingOptions.HasConstantValue` / `ConstantValue` can also explicitly configure a constant without a VM source.

The Weaver implements `Read`, `Write`, `CanExecute`, `Execute`, `Describe`, `NotifyChanged` and `PropertyChanged` on `IMvvmObject`. Handwritten implementations must also implement `void NotifyChanged(string propertyName)`. Recompile assemblies containing VMs with the matching Weaver after upgrading.

## Engine integration

| Purpose | Godot | Unity |
|---|---|---|
| Enable configuration and observer | Automatic | Automatic |
| Shared asset | `ui.GetSharedViewModel(resource)` | `ui.GetGlobalViewModel<PlayerVm>("Player")` |
| Text | Label / LineEdit `.Bindable().Text` | Text / TMP / InputField `.Bindable().Text` |
| Slider | Range `.Bindable().Value` | Slider `.Bindable().Value` |
| Toggle | BaseButton `.Bindable().ButtonPressed` | Toggle `.Bindable().IsOn` |
| Command | BaseButton `.Bindable().Click` | Button `.Bindable().Click` |
| Collection | `CollectionTarget(owner, mount, scene)` | `CollectionTarget(owner, mount, prefab)` |

Import `UIFramework.Mvvm.Godot` for Godot or `UIFramework.Mvvm.Unity` for uGUI. For `TMP_Text` and `TMP_InputField`, import `UIFramework.Mvvm.Unity.TMP` and reference `Unity.TextMeshPro` from your asmdef. Declared properties return `IBindingTarget` and commands return `ICommandTarget`. Unity's `.Bindable().Text`, `.Value` and `.IsOn` use the serialized keys `text`, `value` and `isOn`. Godot keeps `Text`, `Value` and `ButtonPressed`. Both adapters offer `BindingTargets.Property(control, member)` for member names resolved at runtime. The optional `mode` argument defaults to `BindingMode.OneWay`.

Godot `MvvmBindings` stores named sources and bindings; Unity stores only binding rows. Godot uses `ViewModelSourceResource` / `ViewBindingResource`; Unity uses `ViewBindingData` with source strings. Binding kinds are Property, Command and Collection.

Custom integrations implement `IViewModelAssets`, `IBindingTarget`, `ICommandTarget`, `ICollectionTarget`, or use `BindingValueTarget<T>`. Targets handle native control access and events; the module handles subscriptions, paths, conversions, ownership and tasks.

`ViewBindingData.Rule` (Unity) and `ViewBindingResource.Rule` (Godot) expose the saved row as a `BindingRule`. Adapters implement `IViewBindingSlots` to supply the target control and collection factory for each instance. `ViewBindingPlans.Apply(UINode, IViewBindingSlots, ...)` connects the rows. Preview uses the same rules and validates commands without executing them. Unity sources use `ViewBindingData.Source`, resolving local sources first and then provider names; Godot uses `ViewModelSourceResource.Template`, without type names. Godot `MvvmBindings.AddBinding(Control target, ViewBindingResource binding)` adds the reference and configuration together; `GetTarget(ViewBindingResource binding)` returns the native control. GUI edits maintain matching `Targets` and `Bindings` rows.

Related: [Getting started](../manual/mvvm.md) · [GUI](../manual/mvvm-editor.md)

## ListView

`Binder.Items(list, source, key, setup)` returns an IDisposable. Supply a generated property of type `ObservableCollection<T>`, a unique non-null key and an `Action<IUINode, BindingSource<T>>`. One binding owns the viewport. T is a borrowed reference. Dispose to release the rows. Pausing detaches observers and keeps the pool. Hiding defers display updates.

- `TryGetItemView<TKey>(key, out row, out long version)` finds a ready row including the buffer. Use the exact key type. Omit the version for synchronous reads.
- `ForEachVisibleItem(Action<IUINode, int>)` visits ready visible rows in index order after reconciliation.
- `ScrollToTop()` and `ScrollToBottom()` schedule a position. `ScrollToAsync<TKey>(key, cancellationToken)` returns Task&lt;bool&gt;. The task returns false if the collection changes identity, the item is missing, removed or replaced, or a new request supersedes this one. Token cancellation cancels the task. Target creation errors fault it.
- Structural changes rebuild the key index once per dirty refresh in O(N). An explicit seek captures the item instance at request time and may scan the current collection by key if the index is stale. Normal scrolling only reconciles the buffered range. Physical rows remain pooled up to peak demand. The project owns sorting, filtering and animation.

## Keyed collection snapshots

```csharp
void ApplySnapshot<TRow, TData, TKey>(
    this ObservableCollection<TRow> rows, IReadOnlyList<TData> snapshot,
    Func<TRow, TKey> rowKey, Func<TData, TKey> dataKey,
    Func<TData, TRow> create, Action<TRow, TData> update)
    where TRow : class where TKey : notnull;
```

Call `UIFramework.Mvvm.CollectionSnapshotExtensions.ApplySnapshot` on the UI thread. Keys in each input must be unique and non-null. Both inputs are validated before mutation. `create` returns a row with the requested key. `update` preserves the key. Callbacks must not reenter the collection. Callback or observer failures propagate with previously notified changes intact. The collection owner manages VM disposal.

## Extensible targets and collection creation

Apply these attributes from `UIFramework.Mvvm` to a separate declaration class. The property member name is also the GUI key. See [Declare control bindings](../manual/mvvm.md#declare-control-bindings).

| Attribute | Generated API |
|---|---|
| `[ControlAdapter(typeof(TControl))]` | The primary adapter, `control.Bindable()` and typed properties. Includes members of adapted base classes |
| `[ExtendControlAdapter(typeof(TControl))]` | Extension methods on an existing adapter. Import the declaration namespace to use them |
| `[BindProperty(member, Read = ..., Write = ..., Changed = ...)]` | Reads and writes the named native property by default. Supports explicit accessors and a native change event. An observable property supports input |
| `[BindCommand(member, Factory = nameof(CreateClick))]` | A factory receives the control and returns an `ICommandTarget` for `BindCommand` |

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
Task<IUINode> ICollectionItemFactory.CreateAsync(CollectionItemContext context,
    CancellationToken cancellationToken);
Task<IUINode> CollectionItemContext.LoadAsync(string resource,
    Action<IUINode>? configure = null, CancellationToken cancellationToken = default);
```

`BindingTargetDefinition` exposes TargetType, Member, ValueType and Observable. Providers implement `GetTargets()` and are declared with the assembly attribute `BindingTargetProvider`. Subscribe returns a disconnect action. `CommandBindingOptions` exposes Mode (None/Constant/SourcePath), ConstantValue, ConstantText and ParameterPath; assigning ParameterPath selects SourcePath. `MvvmMember.ParameterType` is null for commands without a business argument.

Both engine CollectionTarget constructors accept optional preview, factory and sources arguments. `CollectionItemContext.CreateAsync` is an engine extension accepting GameObject or PackedScene, the configure callback and token. Return the node created by that context. Built-in targets implement IAsyncDisposable. Custom ICollectionTarget implementations can also implement it for awaited cleanup.

When a shop row finishes loading, the target inserts it at its position in the collection. Moving a row repositions that row alone. Removing a row preserves the order of the remaining rows. Subscribe to `Changed` to update layout. Clearing a nonempty list raises the event once.

Built-in targets and `CollectionTargetBase` include item creation and removal cleanup in the owning node's initialization wait, including nested collections. Changes after the node is ready remain incremental updates. Implement `ICollectionTarget` for synchronous targets; derive asynchronous targets from `CollectionTargetBase` for preparation, cancellation and release. `ObserveMvvmTask` observes tasks rather than acting as an initialization barrier.

## Global providers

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

Unity automatically registers its default Provider. Custom providers require an assembly attribute and a public parameterless constructor. The weaver generates a factory that calls the constructor directly, and the Unity startup entry survives IL2CPP stripping. Providers expose definitions and asset adapters, while the Runtime owns Context instances. Duplicate names, missing names or assets, and unwoven VMs are errors. Godot source editing remains unchanged in this iteration.


## Unity global SO VMs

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

Unity accepts only GlobalViewModel assets. Independent SO creation is rejected; shared templates must be registered and borrowed instances must belong to the current Runtime. First use initializes; final Context disposal awaits cleanup. preview=true skips business callbacks. Godot retains its existing resource creation modes.
