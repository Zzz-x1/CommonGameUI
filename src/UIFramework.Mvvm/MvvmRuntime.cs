using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace UIFramework.Mvvm;

public sealed partial class MvvmRuntime : IAsyncDisposable
{
    internal sealed class ReferenceComparer : IEqualityComparer<object>
    {
        internal static readonly ReferenceComparer Instance = new();
        public new bool Equals(object? x, object? y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(object obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }

    internal readonly struct UiTask(Task action, MvvmRuntime runtime) : INotifyCompletion
    {
        public bool IsCompleted => action.IsCompleted;

        public UiTask GetAwaiter()
        {
            return this;
        }

        public void OnCompleted(Action continuation)
        {
            // Use the host's context when available. Some contexts still post to a worker.
            int owner = runtime._owner;
            var queue = runtime._pendingContinuations;
            action.GetAwaiter().UnsafeOnCompleted(() =>
            {
                if (Environment.CurrentManagedThreadId == owner) continuation();
                else queue.Enqueue(continuation);
            });
        }

        public void GetResult()
        {
            action.GetAwaiter().GetResult();
        }
    }

    internal readonly struct UiResult(Task<Exception?> result, MvvmRuntime runtime) : INotifyCompletion
    {
        public bool IsCompleted => result.IsCompleted;

        public UiResult GetAwaiter()
        {
            return this;
        }

        public void OnCompleted(Action continuation)
        {
            new UiTask(result, runtime).OnCompleted(continuation);
        }

        public Exception? GetResult()
        {
            return result.GetAwaiter().GetResult();
        }
    }

    private sealed class CommandIdentity : IEqualityComparer<(IMvvmObject Vm, string Name)>
    {
        public bool Equals((IMvvmObject Vm, string Name) a, (IMvvmObject Vm, string Name) b)
        {
            return ReferenceEquals(a.Vm, b.Vm) && a.Name == b.Name;
        }

        public int GetHashCode((IMvvmObject Vm, string Name) key)
        {
            return RuntimeHelpers.GetHashCode(key.Vm) ^ key.Name.GetHashCode();
        }
    }

    private sealed class Observation(Task task, BindingScope? scope, CommandExecution? command)
    {
        internal readonly Task Task = task;
        internal readonly BindingScope? Scope = scope;
        internal readonly CommandExecution? Command = command;
        internal Task Signal = Task.CompletedTask;
    }

    static MvvmRuntime() => MvvmModule.Install();
    internal readonly BindingPlans Plans = new();
    private readonly Dictionary<string, (object Definition, IGlobalViewModelProvider Provider)> _globals = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, Func<object>> _factories = new();
    private readonly HashSet<object> _preparing = new(ReferenceComparer.Instance);
    private readonly Dictionary<object, object> _shared = new(ReferenceComparer.Instance);
    private readonly List<(object Value, IViewModelAssets? Assets)> _owned = new();
    private readonly List<BindingScope> _scopes = new();
    private readonly LinkedList<Observation> _tasks = new();
    private readonly ConcurrentQueue<LinkedListNode<Observation>> _completed = new();
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<Action> _pendingContinuations = new();
    private int _pendingDrains;
    private Exception? _idleFailure;
    private readonly HashSet<(IMvvmObject Vm, string Name)> _running = new(new CommandIdentity());
    internal bool IsRunning(IMvvmObject vm, string name) => _running.Contains((vm, name));
    private readonly List<CommandExecution> _commands = new();
    private readonly HashSet<Task> _releases = new();
    private Task? _dispose;
    private Task? _close;
    private bool _observeDisposal;
    public IUILog Log { get; }
    internal int PendingTaskCount => _tasks.Count;
    public bool IsDisposed => _dispose?.IsCompleted == true;
    internal bool CanDetach => IsDisposed && _pendingDrains == 0;
    public void Observe(Task task)
    {
        Observe(task, null);
    }
    internal void Observe(Task task, BindingScope? scope, CommandExecution? command = null)
    {
        var entry = _tasks.AddLast(new Observation(task, scope, command));
        // The completion thread only posts a receipt. All scope and runtime changes stay on the UI thread.
        if (task.IsCompleted) _completed.Enqueue(entry);
        else entry.Value.Signal = task.ContinueWith(_ => _completed.Enqueue(entry), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
    public async Task WhenIdleAsync()
    {
        ResumePending();
        var first = await new UiResult(DrainTasksAsync(), this);
        if (first != null) Failure(ref _idleFailure, first);
        if (_dispose != null)
            try { await new UiTask(_dispose, this); } catch (Exception error) { Failure(ref first, error); }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    private async Task<Exception?> DrainTasksAsync(Exception? first = null)
    {
        while (_tasks.Count != 0)
        {
            // Explicit waiters also observe operations that finish in a concurrent frame tick.
            var batch = _tasks.ToArray();
            // The frame can consume every receipt before the host delivers a posted waiter.
            _pendingDrains++;
            try { await new UiTask(Task.WhenAll(batch.Select(entry => entry.Signal)), this); }
            finally { _pendingDrains--; }
            first = await WaitForTasksAsync(batch.Select(entry => entry.Task), first);
            DrainCompleted(ref first);
        }
        return first;
    }
    internal void ObserveRelease(Task task) { _releases.Add(task); Observe(task); }
    public MvvmRuntime(IUILog? log = null) => Log = log ?? new ConsoleUILog();
    public void RegisterFactory<T>(Func<T> factory) where T : class => _factories.Add(typeof(T), () => factory());
    public void RegisterFactory(Type type, Func<object> factory) => _factories.Add(type, factory);
    public void RegisterGlobalViewModelProvider(IGlobalViewModelProvider provider)
    {
        if (_dispose != null) throw new ObjectDisposedException(nameof(MvvmRuntime));
        if (provider == null) throw new ArgumentNullException(nameof(provider));
        var definitions = provider.ViewModels.ToArray();
        foreach (var entry in definitions)
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || entry.Key.Contains(".")) throw new ArgumentException($"Global VM provider '{provider.GetType().FullName}' contains an invalid name '{entry.Key}'; names must be nonempty and contain no dots.");
            var definition = entry.Value;
            if (definition == null) throw new ArgumentException($"Global VM '{entry.Key}' from provider '{provider.GetType().FullName}' has a null asset reference.");
            if (provider.Assets is IViewModelAssetPolicy policy) policy.ValidateInstance(definition, true);
            if (!provider.Assets.IsAsset(definition)) throw new ArgumentException($"Global VM '{entry.Key}', asset '{definition}' ({definition.GetType().FullName}), from provider '{provider.GetType().FullName}' is not a native woven VM asset.");
            if (_globals.ContainsKey(entry.Key)) throw new ArgumentException($"Global VM name '{entry.Key}' is already registered; conflicting asset '{definition}' from provider '{provider.GetType().FullName}'.");
        }
        foreach (var entry in definitions) _globals.Add(entry.Key, (entry.Value, provider));
    }
    public T GetGlobalViewModel<T>(string name) where T : class => GetGlobalViewModel<T>(name, "direct lookup");
    internal T GetGlobalViewModel<T>(string name, string request) where T : class
    {
        if (_dispose != null) throw new ObjectDisposedException(nameof(MvvmRuntime));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"Global VM name is empty; requested by {request}.", nameof(name));
        var entry = _globals.TryGetValue(name, out var registered) ? registered
            : throw new KeyNotFoundException($"Global VM '{name}' is not registered by a provider; requested by {request}. Register this name in the Context's provider.");
        return (T)Create(typeof(T), entry.Definition, entry.Provider.Assets, true, (_, _) => { });
    }
    public T GetSharedViewModel<T>(T template, IViewModelAssets assets) where T : class => (T)Create(typeof(T), template, assets, true, (_, _) => { });
    internal object Create(Type type, object? template, IViewModelAssets? assets, bool shared, Action<object, IViewModelAssets?> own)
    {
        if (_dispose != null) throw new ObjectDisposedException(nameof(MvvmRuntime));
        if (assets is IViewModelAssetPolicy policy)
            policy.ValidateCreation(type, template, shared, _globals.Values.Any(entry => ReferenceEquals(entry.Definition, template)));
        var graph = shared ? _shared : new Dictionary<object, object>(ReferenceComparer.Instance);
        var added = new List<object>();
        var created = new List<(object Value, IViewModelAssets? Assets)>();
        try
        {
            var result = Resolve(type, template);
            if (_preparing.Contains(result) && !created.Any(item => ReferenceEquals(item.Value, result)))
                throw new InvalidOperationException("VM is still being initialized: " + result.GetType().FullName);
            for (var i = created.Count - 1; i >= 0; i--)
            {
                if (created[i].Assets is IViewModelAssetLifecycle initialization)
                {
                    try { initialization.Initialize(created[i].Value); }
                    catch (Exception error) { Report(error, "Initialize MVVM asset " + created[i].Value.GetType().FullName); throw; }
                }
                _preparing.Remove(created[i].Value);
            }
            return result;
        }
        catch { foreach (var key in added) graph.Remove(key); foreach (var item in created) _preparing.Remove(item.Value); throw; }
        object Resolve(Type requestedType, object? source)
        {
            if (source != null && graph.TryGetValue(source, out var cached)) return cached;
            if (shared && source == null) throw new ArgumentException("Shared Asset requires a template.");
            object value;
            if (source != null)
            {
                if (assets == null || !assets.IsAsset(source)) throw new ArgumentException("A native VM asset is required.");
                if (assets is IViewModelAssetPolicy sourcePolicy) sourcePolicy.ValidateInstance(source, shared);
                value = assets.Clone(source);
            }
            else value = _factories.TryGetValue(requestedType, out var factory) ? factory() : assets?.CanCreate(requestedType) == true ? assets.CreateInstance(requestedType) : Activator.CreateInstance(requestedType)
                ?? throw new InvalidOperationException("VM factory returned null.");
            if (assets is IViewModelAssetPolicy instancePolicy) instancePolicy.ValidateInstance(value, shared);
            var adapter = assets?.IsAsset(value) == true ? assets : null;
            if (shared) _owned.Add((value, adapter)); else own(value, adapter);
            if (!requestedType.IsInstanceOfType(value)) throw new InvalidCastException("VM factory/template type mismatch: " + requestedType.FullName);
            if (value is not IMvvmObject) throw new InvalidOperationException("ViewModel has not been woven: " + requestedType.FullName);
            created.Add((value, adapter)); _preparing.Add(value);
            if (source != null)
            {
                graph.Add(source, value); added.Add(source);
                assets!.Remap(source, value, nested => Resolve(nested.GetType(), nested));
            }
            return value;
        }
    }
    internal bool OwnsShared(object instance) => !_preparing.Contains(instance) && _shared.Values.Any(value => ReferenceEquals(value, instance));
    internal void Add(BindingScope scope) => _scopes.Add(scope);
    internal void Remove(BindingScope scope)
    {
        _scopes.Remove(scope);
    }
    // A plain await of an inner cleanup can still switch threads when the host pumps
    // under a different SynchronizationContext. Keep the caller on this runtime too.
    internal UiTask Release(object value, IViewModelAssets? assets)
    {
        return new UiTask(ReleaseCoreAsync(value, assets), this);
    }

    private async Task ReleaseCoreAsync(object value, IViewModelAssets? assets)
    {
        Exception? first = null;
        try
        {
            ValueTask disposal = default;
            if (assets is IViewModelAssetLifecycle lifecycle) disposal = lifecycle.DisposeAsync(value);
            else if (value is IAsyncDisposable asyncDisposable) disposal = asyncDisposable.DisposeAsync();
            else if (value is IDisposable disposable) disposable.Dispose();

            if (disposal.IsCompleted) disposal.GetAwaiter().GetResult();
            else await new UiTask(disposal.AsTask(), this);
        }
        catch (Exception error) { Failure(ref first, error); }
        try { assets?.Release(value); } catch (Exception error) { Failure(ref first, error); }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    internal Task Execute(BindingScope scope, IMvvmObject vm, string command, object? parameter)
    {
        if (_dispose != null) throw new ObjectDisposedException(nameof(MvvmRuntime));
        if (!_running.Add((vm, command))) throw new InvalidOperationException("Command is already running: " + command);
        var execution = new CommandExecution(scope);
        _commands.Add(execution);
        scope.Add(execution);
        Observe(execution.Completion, null, execution);
        execution.Start(Run);
        return execution.Completion;

        async Task Run()
        {
            Exception? first = null;
            using var lifetime = execution;
            Task? action = null;
            try
            {
                NotifyCommand(vm, command);
                action = vm.Execute(command, parameter, execution.Token);
                await new UiTask(action, this);
            }
            catch (Exception error)
            {
                first = error;
                if (action != null) CollectFaults(action, ref first);
                Report(error, "MVVM command " + command);
            }
            _running.Remove((vm, command));
            try { NotifyCommand(vm, command); } catch (Exception error) { Failure(ref first, error); }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
    }
    private void ResumePending()
    {
        if (Environment.CurrentManagedThreadId != _owner)
            throw new InvalidOperationException("Observe MVVM tasks on the runtime's UI thread.");
        while (_pendingContinuations.TryDequeue(out var resume))
            resume();
    }

    internal static void CollectResult(Task task, ref Exception? first)
    {
        if (task.IsFaulted) CollectFaults(task, ref first);
        else if (task.IsCanceled)
        {
            try { task.GetAwaiter().GetResult(); }
            catch (OperationCanceledException error) { Failure(ref first, Cancellations.GetValue(task, _ => error)); }
        }
    }
    private void DrainCompleted(ref Exception? first)
    {
        // Match explicit waits: a business failure takes priority over cancellation in the same batch.
        List<Observation>? canceled = null;
        while (_completed.TryDequeue(out var node))
        {
            _tasks.Remove(node);
            var entry = node.Value;
            if (entry.Task.IsCanceled) (canceled ??= new()).Add(entry);
            else Finish(entry, ref first);
        }
        if (canceled != null)
            foreach (var entry in canceled)
                Finish(entry, ref first);
    }
    private void Finish(Observation entry, ref Exception? first)
    {
        if (entry.Command is { } command)
        {
            _commands.Remove(command);
            command.Scope.Remove(command);
        }
        entry.Scope?.Forget(entry.Task);
        _releases.Remove(entry.Task);
        CollectResult(entry.Task, ref first);
    }
    /// <summary>Engine adapters call this from their persistent frame observer.</summary>
    public void ObserveTasks()
    {
        ResumePending();
        Exception? first = null;
        DrainCompleted(ref first);
        if (_observeDisposal && _dispose?.IsCompleted == true)
        {
            _observeDisposal = false;
            try { _dispose.GetAwaiter().GetResult(); } catch (Exception error) { Failure(ref first, error); }
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    public ValueTask DisposeAsync()
    {
        var caller = _commands.Any(command => command.IsCaller);
        if (_dispose == null)
        {
            _observeDisposal = caller;
            var closed = new TaskCompletionSource<Task>();
            var disposed = new TaskCompletionSource<Task>();
            _close = closed.Task.Unwrap(); _dispose = disposed.Task.Unwrap();
            ClearQueues();
            closed.SetResult(CloseAsync()); disposed.SetResult(DisposeCoreAsync());
        }
        return new ValueTask(caller ? _close! : _dispose);
    }
    private async Task CloseAsync()
    {
        Exception? first = _idleFailure;
        foreach (var command in _commands.Where(command => !command.IsCaller).ToArray())
            try { command.Cancel(); } catch (Exception error) { Failure(ref first, error); }
        foreach (var scope in _scopes.ToArray())
            try { await new UiTask(scope.DisposeAsync().AsTask(), this); } catch (Exception error) { Failure(ref first, error); }
        var callers = new HashSet<Task>(_commands.Where(command => command.IsCaller).Select(command => command.Completion));
        first = await WaitOnUiAsync(
            _tasks.Select(entry => entry.Task).Where(task => !callers.Contains(task) && !_releases.Contains(task)), first);
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    private async Task DisposeCoreAsync()
    {
        Exception? first = null;
        try { await new UiTask(_close!, this); } catch (Exception error) { Failure(ref first, error); }
        first = await new UiResult(DrainTasksAsync(first), this);
        foreach (var owned in _owned.AsEnumerable().Reverse())
            try { await Release(owned.Value, owned.Assets); } catch (Exception error) { Report(error, "MVVM shared VM release"); Failure(ref first, error); }
        _owned.Clear(); _shared.Clear(); _globals.Clear(); _commands.Clear(); _releases.Clear(); _tasks.Clear();
        Plans.Clear();
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
    internal UiResult WaitOnUiAsync(IEnumerable<Task> tasks, Exception? first = null)
    {
        return new UiResult(WaitForTasksAsync(tasks, first, this), this);
    }

    // A canceled Task can synthesize a new TaskCanceledException on every await.
    private static readonly ConditionalWeakTable<Task, OperationCanceledException> Cancellations = new();
    internal static async Task<Exception?> WaitForTasksAsync(IEnumerable<Task> tasks, Exception? first = null,
        MvvmRuntime? runtime = null)
    {
        var batch = tasks.Distinct().ToArray();
        var completion = Task.WhenAll(batch);
        try
        {
            // An unrelated worker can be the last task in a batch that also owns commands.
            if (runtime == null) await completion;
            else await new UiTask(completion, runtime);
        }
        catch
        {
            foreach (var task in batch) CollectFaults(task, ref first);
            foreach (var task in batch)
            {
                if (!task.IsCanceled) continue;
                try { await task; }
                catch (OperationCanceledException canceled)
                { Failure(ref first, Cancellations.GetValue(task, _ => canceled)); }
            }
        }
        return first;
    }
    private static void CollectFaults(Task task, ref Exception? first)
    {
        if (task.Exception is { } faults)
            foreach (var error in faults.InnerExceptions) Failure(ref first, error);
    }
    internal static void Failure(ref Exception? first, Exception error)
    {
        if (first == null) first = error;
        else UIFailure.AddSecondary(first, error);
    }
    internal void Report(Exception error, string context)
    { try { Log.Exception(error, context); } catch (Exception loggingError) { Exception? first = error; Failure(ref first, loggingError); } }
}

public sealed class MvvmNodeExtension : IUINodeExtension, INodePresentationExtension
{
    private MvvmRuntime _runtime;
    private Func<UINode, IViewBindingConfiguration?>? _configuration;
    private IViewModelAssets? _assets;
    public MvvmNodeExtension(MvvmRuntime runtime, Func<UINode, IViewBindingConfiguration?>? configuration = null, IViewModelAssets? assets = null)
    { _runtime = runtime; _configuration = configuration; _assets = assets; }
    internal void Configure(MvvmRuntime runtime, Func<UINode, IViewBindingConfiguration?>? configuration, IViewModelAssets? assets)
    { _runtime = runtime; _configuration = configuration; _assets = assets; }
    public void BeforeInitialize(UINode node)
    {
        var configuration = _configuration?.Invoke(node);
        var scope = new BindingScope(node, _runtime, _assets); MvvmExtensions.Scopes.Add(node, scope);
        scope.InitializePresentation();
        if (configuration != null) scope.Configure(configuration);
        if (MvvmExtensions.Initializers.TryGetValue(node, out var initialize))
        { MvvmExtensions.Initializers.Remove(node); initialize(node.Owner); }
    }
    void INodePresentationExtension.PresentationChanged(UINode node, bool dormant, bool subtree)
    {
        Exception? first = null;
        _runtime.EnterInput();
        try { Present(node); }
        catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        finally { _runtime.ExitInput(first); }

        void Present(UINode current)
        {
            if (MvvmExtensions.Scopes.TryGetValue(current, out var scope))
                scope.Present(dormant || current.IsCached, ref first);
            if (!subtree) return;
            var children = current.ChildrenCore;
            for (int i = 0; i < children.Count; i++)
                Present(children[i]);
        }
    }
    public Task AfterInitializeAsync(UINode node, CancellationToken token) => MvvmExtensions.Scope(node).InitializeAsync(token);
    public ValueTask DisposeAsync(UINode node) => MvvmExtensions.Scope(node).DisposeAsync();
}
public static partial class MvvmExtensions
{
    internal static readonly ConditionalWeakTable<UINode, BindingScope> Scopes = new();
    internal static readonly ConditionalWeakTable<UINode, Action<IUINode>> Initializers = new();
    internal static BindingScope Scope(UINode node) => Scopes.TryGetValue(node, out var scope) ? scope : throw new InvalidOperationException("MVVM was not installed when this node was created.");
    public static MvvmRuntime GetMvvm(this UIContext ui) => MvvmModule.Contexts.GetValue(ui, _ => throw new InvalidOperationException("MVVM module must be installed before creating the context.")).Runtime;
    public static void ConfigureMvvm(this UIContext ui, MvvmRuntime? runtime = null,
        Func<UINode, IViewBindingConfiguration?>? configuration = null, IViewModelAssets? assets = null) => MvvmModule.Contexts.GetValue(ui, _ => throw new InvalidOperationException("MVVM module is not installed.")).Configure(runtime, configuration, assets);
    public static T GetGlobalViewModel<T>(this UIContext ui, string name) where T : class => ui.GetMvvm().GetGlobalViewModel<T>(name);
    public static void ShareMvvm(this UIContext ui, UIContext owner) => ui.ConfigureMvvm(owner.GetMvvm());
    public static void RegisterViewModelFactory<T>(this UIContext ui, Func<T> factory) where T : class => ui.GetMvvm().RegisterFactory(factory);
    public static Task WhenMvvmIdleAsync(this UIContext ui) => ui.GetMvvm().WhenIdleAsync();
    public static void ObserveMvvmTask(this IUINode node, Task task) => Scope(node.Node).Observe(task);
    public static void SetViewModel(this IUINode node, string name, object vm) => Scope(node.Node).Set(name, vm);
    public static T GetViewModel<T>(this IUINode node, string name) where T : class => (T)Scope(node.Node).Get(name, typeof(T));
    public static T CreateViewModel<T>(this IUINode node, string name, object? template = null) where T : class => Scope(node.Node).Create<T>(name, template);
    public static IDisposable Bind(this IUINode node, string path, IBindingTarget target, BindingMode mode = BindingMode.OneWay,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame) =>
        Scope(node.Node).Bind(path, target, new BindingOptions { Mode = mode, UpdateTiming = timing });
    public static IDisposable Bind(this IUINode node, string path, IBindingTarget target, BindingOptions options) => Scope(node.Node).Bind(path, target, options);
    public static void PauseBinding(this IUINode node, string propertyName) => Scope(node.Node).PauseBinding(propertyName);
    public static void ResumeBinding(this IUINode node, string propertyName) => Scope(node.Node).ResumeBinding(propertyName);
    public static IDisposable BindCommand(this IUINode node, string path, ICommandTarget target, object? parameter = null) => Scope(node.Node).Command(path, target, parameter);
    public static IDisposable BindCommand(this IUINode node, string path, ICommandTarget target, CommandBindingOptions options) => Scope(node.Node).Command(path, target, options);
    public static IDisposable BindCollection(this IUINode node, string path, ICollectionTarget target, bool oneTime = false) => Scope(node.Node).Collection(path, target, oneTime);
}
