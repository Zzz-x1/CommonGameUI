using System.Runtime.ExceptionServices;

namespace UIFramework;

public class UINode : IUINode
{
    internal sealed class OperationFrame
    {
        public OperationFrame(UINode node, OperationFrame? previous) { Node = node; Previous = previous; Request = ContainerOperations.ExecutingRequest; }
        public bool Active = true;
        public ContainerOperations.Request? Request { get; }
        public UINode Node { get; }
        public OperationFrame? Previous { get; }
    }
    private static readonly AsyncLocal<OperationFrame?> Executing = new();
    internal static OperationFrame? CurrentOperation => Executing.Value;
    internal virtual Task WaitForOperationsAsync() => Task.CompletedTask;
    private readonly List<UINode> _children = new();
    private readonly CancellationTokenSource _lifetime = new();
    private int _busy;
    private TaskCompletionSource<bool>? _idle;
    private Task? _disposeTask;
    private int _transitionParticipants;
    private TaskCompletionSource<bool>? _transitionsIdle;
    private bool _visible;
    private bool _interactive;
    private bool _committedVisible;
    private bool _inputLocked;
    internal bool PublishedVisible, PublishedActive;
    private readonly List<INodeLifecycle> _handlers = new();
    private readonly List<INodeLifecycle> _initializedHandlers = new();
    private bool _handlersStarted;
    private readonly List<IUINodeExtension> _initializedExtensions = new();
    private UIContext? _context;

    public UINode() { Owner = this; }
    protected UINode(IUINode owner) { Owner = owner ?? throw new ArgumentNullException(nameof(owner)); }
    internal void VerifyAccess()
    {
        _context?.Host.VerifyAccess();
    }

    public IUINode Owner { get { VerifyAccess(); return field; } }
    UINode IUINode.Node { get { VerifyAccess(); return this; } }
    IUINode? IUINode.Parent => Parent?.Owner;
    internal IReadOnlyList<UINode> ChildrenCore => _children;

    public bool HasEntered { get { VerifyAccess(); return field; } internal set; }
    internal Type? RegisteredType;
    internal NodeCacheMode CacheMode;
    internal bool Cached, CacheReuse;
    internal object? CacheFactory;
    internal WindowInstanceMode CacheInstanceMode;
    public bool IsNested { get { VerifyAccess(); return field; } private set; }
    internal PresentationSession? Presentation;
    internal object? LastFocus;
    public bool IsCached { get { VerifyAccess(); return Cached || (Parent?.IsCached ?? false); } }
    public Guid Id { get { VerifyAccess(); return field; } } = Guid.NewGuid();
    public string Name { get { VerifyAccess(); return field; } private set; } = "";
    public UINode? Parent { get { VerifyAccess(); return field; } private set; }
    public IReadOnlyList<IUINode> Children { get { VerifyAccess(); return _children.Select(n => n.Owner).ToArray(); } }
    /// <summary>Available from attach onward, including while the node is still initializing. Null while detached.</summary>
    public UIContext Context { get { VerifyAccess(); return _context ?? throw new InvalidOperationException("Node is not attached to a UI context."); } }
    public IUIElement? Element { get { VerifyAccess(); return field; } private set; }
    internal UIResourceLease? ResourceLease { get; set; }
    public NodeState State { get { VerifyAccess(); return field; } private set; }
    public bool IsVisible { get { VerifyAccess(); return _visible && (Parent?.IsVisible ?? true); } }
    internal bool LocallyVisible => _committedVisible;
    internal bool CommittedVisible => _committedVisible && (Parent?.CommittedVisible ?? true);
    public bool IsActive { get { VerifyAccess(); return CommittedVisible && _interactive && Context.AllowsInput(this) && (Parent?.IsActive ?? true); } }
    internal int ButtonLocks;
    internal bool LocallyActive => _interactive && _committedVisible;
    internal bool CanActivate => _interactive && CommittedVisible;
    internal bool InputUnlocked => ButtonLocks == 0 && !_inputLocked && Presentation is not { Exiting: true };
    internal bool CanAnswer => IsActive && Context.InputOwnerNode == this && !_inputLocked && Parent?.CanRouteInput == true;
    internal bool CanRouteInput => IsVisible && IsActive && InputUnlocked && Context.PendingModal == null && (Parent?.CanRouteInput ?? true);
    /// <summary>Whether this node's own controls can start a new action.</summary>
    public bool IsInteractive => CanRouteInput && (Context.InputOwnerNode is not { } owner || UIContext.IsWithin(this, owner));
    public CancellationToken Lifetime { get { VerifyAccess(); return _lifetime.Token; } }
    private int _transitionOrder;
    /// <summary>Higher values draw on top during paired transitions; equal values use the container's default.</summary>
    public int TransitionOrder
    {
        get { VerifyAccess(); return _transitionOrder; }
        set { try { VerifyConfiguration(); _transitionOrder = value; }
            catch (Exception ex) { ReportFailure(ex, "Configure transition order"); throw; } }
    }
    public TransitionState? TransitionState { get { VerifyAccess(); return field; } private set; }
    public bool IsTransitioning => TransitionState?.IsRunning == true;
    private Action<TransitionState>? _transitionChanged;
    public event Action<TransitionState>? TransitionChanged
    {
        add { VerifyAccess(); _transitionChanged += value; }
        remove { VerifyAccess(); _transitionChanged -= value; }
    }
    internal void PublishTransition(TransitionContext context, TransitionStage stage, float progress)
    {
        var state = new TransitionState(context, stage, progress);
        TransitionState = state;
        Context.Notify(() => _transitionChanged?.Invoke(state), $"Transition {Name} ({Id}) {stage}");
    }
    private IUITransition? _transition;
    /// <summary>Null explicitly inherits the managing container/context configuration.</summary>
    public IUITransition? Transition
    {
        get { VerifyAccess(); return _transition; }
        set { try { VerifyConfiguration(); _transition = value; }
            catch (Exception ex) { ReportFailure(ex, "Configure transition"); throw; } }
    }
    private void VerifyConfiguration()
    {
        _context?.Host.VerifyAccess(); _context?.VerifyMutation();
        if (this is ContainerNode { HasPendingOperations: true })
            throw new InvalidOperationException("Cannot configure a busy container.");
    }
    public Func<CancellationToken, Task>? DismissRequested
    {
        get { VerifyAccess(); return field; }
        set { VerifyAccess(); field = value; }
    }

    protected virtual bool InitiallyVisible => false;
    protected virtual Task OnInitializeAsync(CancellationToken token) => Task.CompletedTask;
    protected virtual Task OnEnteringAsync(LifecycleContext context, CancellationToken token) => Task.CompletedTask;
    protected virtual void OnEntered(LifecycleContext context) { }
    protected virtual Task OnExitingAsync(LifecycleContext context, CancellationToken token) => Task.CompletedTask;
    protected virtual void OnExited(LifecycleContext context) { }
    protected virtual void OnActivated(StateChangeContext context) { }
    protected virtual void OnDeactivated(StateChangeContext context) { }
    protected virtual void OnVisibilityChanged(StateChangeContext context) { }

    /// <summary>
    /// Registers a lifecycle behavior. The node accepts registrations until its handlers start initializing, which
    /// includes configuration callbacks that run during initialization, such as collection item factories.
    /// </summary>
    public void AddLifecycle(INodeLifecycle handler)
    {
        try
        {
            if (State != NodeState.Detached && !(State == NodeState.Initializing && !_handlersStarted))
                throw new InvalidOperationException("Register lifecycle behaviors before they start initializing.");
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (_handlers.Any(h => ReferenceEquals(h, handler))) throw new InvalidOperationException("Lifecycle behavior already registered.");
            _handlers.Add(handler);
        }
        catch (Exception ex) { ReportFailure(ex, "AddLifecycle"); throw; }
    }
    public void RemoveLifecycle(INodeLifecycle handler)
    {
        try
        {
            _context?.Host.VerifyAccess();
            _context?.VerifyMutation();
            if (_busy != 0 || this is ContainerNode { HasPendingOperations: true } || State == NodeState.Initializing || State == NodeState.Disposing || State == NodeState.Disposed)
                throw new InvalidOperationException("Cannot change lifecycle behaviors during an operation or after disposal.");
            var index = _handlers.FindIndex(h => ReferenceEquals(h, handler));
            if (index < 0) throw new InvalidOperationException("Lifecycle behavior is not registered.");
            _handlers.RemoveAt(index);
            // Initialized behaviors remain owned until disposal, including removed subscribers.
        }
        catch (Exception ex) { ReportFailure(ex, "RemoveLifecycle"); throw; }
    }
    protected virtual Task OnDisposeAsync() => Task.CompletedTask;
    protected virtual Task OnChildRemovedAsync(UINode child) => Task.CompletedTask;
    protected virtual void OnChildRemoved(UINode child) { }
    internal void SetParameters(object? args) => OnSetParameters(args);
    protected virtual void OnSetParameters(object? args)
    {
        if (args != null) throw new ArgumentException($"{GetType().Name} does not accept parameters.", nameof(args));
    }

    internal void InitializeRoot(UIContext context, bool cache = false)
    {
        _context = context;
        Name = cache ? "CacheRoot" : "Root";
        State = NodeState.Ready;
        Cached = cache;
        _visible = _committedVisible = _interactive = PublishedVisible = PublishedActive = !cache;
    }

    internal IUIElement CacheMount(IUIElementHierarchy display)
    {
        return Element ??= display.CreateCacheRoot();
    }

    internal void ReuseIn(ContainerNode parent)
    {
        if (Element is IUIElementHierarchy display) display.Reparent(parent.Element);
        MoveTo(parent);
    }

    internal void MoveTo(UINode parent)
    {
        Parent!._children.Remove(this);
        Parent = parent;
        parent._children.Add(this);
        Cached = parent == Context.CacheRoot;
        CacheReuse = !Cached;
    }

    /// <summary>Bind an existing display or attach a logical node. Does not load or clone a resource.</summary>
    public Task AttachAsync(IUINode owner, string name, IUIElement? element = null, CancellationToken cancellationToken = default, Action? configure = null, bool? initiallyVisible = null) =>
        AttachCoreAsync(owner, name, element, cancellationToken, configure, initiallyVisible, false);
    internal Task AttachRetainedAsync(IUINode owner, string name, IUIElement element, CancellationToken token, bool initiallyVisible) =>
        AttachCoreAsync(owner, name, element, token, null, initiallyVisible, true);
    internal Task AttachNestedAsync(IUINode owner, string name, IUIElement? element, CancellationToken token, bool? initiallyVisible = null)
    {
        return AttachCoreAsync(owner, name, element, token, null, initiallyVisible, false, nested: true);
    }

    private async Task AttachCoreAsync(IUINode owner, string name, IUIElement? element, CancellationToken cancellationToken, Action? configure,
        bool? initiallyVisible, bool allowCached, bool nested = false)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        var parent = owner.Node;
        if (State != NodeState.Detached)
        {
            var failure = new InvalidOperationException("Node is already attached or disposed.");
            ReportFailure(failure, "Attach existing node");
            throw failure;
        }
        try
        {
            if (parent.IsCached && !allowCached) throw new InvalidOperationException("Cannot attach to a cached node.");
            if (parent.State != NodeState.Ready && parent.State != NodeState.Initializing)
                throw new InvalidOperationException("Parent is not attached to an available UI context.");
            _context = parent.Context;
            Context.VerifyStructure();
            Context.Host.VerifyAccess();
            Context.VerifyMutation();
            cancellationToken.ThrowIfCancellationRequested();
            if (State != NodeState.Detached) throw new InvalidOperationException("Node is already attached or disposed.");
            if (parent.IsCached && !allowCached) throw new InvalidOperationException("Cannot attach to a cached node.");
            if (parent.State != NodeState.Ready && parent.State != NodeState.Initializing)
                throw new InvalidOperationException("Parent is not available.");
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A node name is required.", nameof(name));
            for (var p = parent; p != null; p = p.Parent)
                if (ReferenceEquals(p, this)) throw new InvalidOperationException("Cyclic hierarchy.");
            IsNested = nested || RegisteredType == null && element is IUIElementHierarchy display &&
                parent.Element != null && display.IsNestedIn(parent.Element);
            Parent = parent; Name = name; Element = element;
            parent._children.Add(this);
            State = NodeState.Initializing;
            SetLocalState(false, false);
            await RunAsync("Initialize", async token =>
            {
                configure?.Invoke();
                foreach (var extension in Context.NodeExtensions)
                {
                    _initializedExtensions.Add(extension);
                    extension.BeforeInitialize(this);
                }
                await new UIContext.CleanupTask(Context.Host, OnInitializeAsync(token));
                // Snapshot registration: behaviors added afterwards have missed their initialization.
                _handlersStarted = true;
                foreach (var handler in _handlers)
                {
                    _initializedHandlers.Add(handler);
                    await new UIContext.CleanupTask(Context.Host, handler.InitializeAsync(Owner, token));
                }
                foreach (var extension in _initializedExtensions)
                    await new UIContext.CleanupTask(Context.Host, extension.AfterInitializeAsync(this, token));
                token.ThrowIfCancellationRequested();
                State = NodeState.Ready;
                SetLocalState(initiallyVisible ?? InitiallyVisible, initiallyVisible ?? InitiallyVisible);
                var modalChanged = Context.ReconcileModalInput();
                Context.PublishChanges(new LifecycleContext(this, Parent as ContainerNode, LifecycleReason.Initialization), subtree: modalChanged ? null : this);
            }, cancellationToken, allowInitializing: true, allowCached: allowCached);
        }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested)
                ContainerOperations.RecordLifetimeCancellation(ex);
            if (!UIFailure.IsCancellation(ex, cancellationToken, _lifetime.IsCancellationRequested))
                ReportFailure(ex, $"Attach {GetType().Name}/{name} ({Id})");
            // Only clean an attachment established by this call, never an existing node on an invalid reattach.
            if (Parent == parent && State != NodeState.Disposed) await Context.CleanupAsync(ex, () => DisposeOwnedAsync().AsTask());
            throw;
        }
    }

    public IUINode GetChild(string name)
    {
        try
        {
            Context.Host.VerifyAccess();
            var matches = _children.Where(x => x.Name == name).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException($"Expected one child named '{name}', found {matches.Length}.");
            return matches[0].Owner;
        }
        catch (Exception ex) { ReportFailure(ex, $"GetChild {Name}/{name}"); throw; }
    }

    internal void BeginTransition()
    {
        if (_transitionParticipants++ == 0) _transitionsIdle = new TaskCompletionSource<bool>();
    }
    internal void EndTransition()
    {
        if (--_transitionParticipants == 0) _transitionsIdle!.SetResult(true);
    }

    internal Task PrepareEnterAsync(LifecycleContext context, CancellationToken token) => RunAsync("Entering", async ct =>
    {
        await new UIContext.CleanupTask(Context.Host, OnEnteringAsync(context, ct));
        foreach (var handler in _handlers)
            await new UIContext.CleanupTask(Context.Host, handler.EnteringAsync(context, ct));
        ct.ThrowIfCancellationRequested();
    }, token);

    internal Task PrepareExitAsync(LifecycleContext context, CancellationToken token) => RunAsync("Exiting", async ct =>
    {
        await new UIContext.CleanupTask(Context.Host, OnExitingAsync(context, ct));
        foreach (var handler in _handlers)
            await new UIContext.CleanupTask(Context.Host, handler.ExitingAsync(context, ct));
        ct.ThrowIfCancellationRequested();
    }, token);

    internal void NotifyEntered(LifecycleContext context) => Context.Notify(() =>
    { OnEntered(context); foreach (var handler in _handlers) handler.Entered(context); }, $"Entered {GetType().Name}/{Name} ({Id})");
    internal void NotifyExited(LifecycleContext context) => Context.Notify(() =>
    { OnExited(context); foreach (var handler in _handlers) handler.Exited(context); }, $"Exited {GetType().Name}/{Name} ({Id})");
    internal void NotifyActive(StateChangeContext context) => Context.Notify(() =>
    {
        if (context.Current) { OnActivated(context); foreach (var h in _handlers) h.Activated(context); }
        else { OnDeactivated(context); foreach (var h in _handlers) h.Deactivated(context); }
    }, $"{(context.Current ? "Activated" : "Deactivated")} {GetType().Name}/{Name} ({Id})");
    internal void NotifyVisible(StateChangeContext context) => Context.Notify(() =>
    { OnVisibilityChanged(context); foreach (var h in _handlers) h.VisibilityChanged(context); }, $"VisibilityChanged {GetType().Name}/{Name} ({Id})");
    internal void ProtectInput(bool locked)
    {
        _inputLocked = locked;
    }

    internal void NotifyPresentation(bool dormant = false, bool subtree = false)
    {
        foreach (var extension in _initializedExtensions)
        {
            if (extension is not INodePresentationExtension listener) continue;
            try { listener.PresentationChanged(this, dormant, subtree); }
            catch (Exception error) { Context.Report(error, $"Presentation extension {Name}"); }
        }
    }

    internal void PublishPageState(bool selected, bool visible, bool active)
    {
        _visible = _committedVisible = _interactive = selected;
        PublishedVisible = visible;
        PublishedActive = active;
        HasEntered |= selected;
    }

    internal void DispatchPageState(LifecycleContext operation, bool entering, bool visible, bool active)
    {
        if (!entering && active)
            Dispatch(new StateChangeContext(operation, true, false),
                static (node, state) => node.OnDeactivated(state), static (h, state) => h.Deactivated(state));
        if (visible)
            Dispatch(new StateChangeContext(operation, !entering, entering),
                static (node, state) => node.OnVisibilityChanged(state), static (h, state) => h.VisibilityChanged(state));
        if (entering && active)
            Dispatch(new StateChangeContext(operation, false, true),
                static (node, state) => node.OnActivated(state), static (h, state) => h.Activated(state));
    }

    internal void DispatchPageExit(LifecycleContext exit)
    {
        Dispatch(exit, static (node, e) => node.OnExited(e), static (h, e) => h.Exited(e));
    }

    internal void DispatchPageEnter(LifecycleContext enter)
    {
        Dispatch(enter, static (node, e) => node.OnEntered(e), static (h, e) => h.Entered(e));
    }

    private void Dispatch<T>(T data, Action<UINode, T> view, Action<INodeLifecycle, T> notify)
    {
        try { view(this, data); }
        catch (Exception error) { Context.Report(error, $"Page notification {Name}"); }
        foreach (var handler in _handlers)
        {
            try { notify(handler, data); }
            catch (Exception error) { Context.Report(error, $"Page handler {Name}"); }
        }
    }

    internal void SetInputLocked(bool locked) { _inputLocked = locked; ApplyState(); }

    internal void PublishLocalState(bool visible, bool interactive)
    {
        _visible = _committedVisible = visible;
        _interactive = interactive;
    }
    internal void SetLocalState(bool visible, bool interactive)
    {
        PublishLocalState(visible, interactive);
        ApplyState();
    }
    internal void StageVisibility(bool visible) { _visible = visible; ApplyState(); }
    // A native ancestor can rewrite every descendant's input. Reapply child locks
    // after enabling the parent without disturbing staged visibility.
    internal void ApplyInput()
    {
        Element?.SetInteractive(CanRouteInput);
        if (this is ModalContainerNode modal) modal.UpdateBackdropInput(updateVisibility: false);
        foreach (var child in _children) child.ApplyInput();
    }

    internal void ApplyState()
    {
        Element?.SetVisible(IsVisible);
        Element?.SetInteractive(CanRouteInput);
        OnApplyState();
        foreach (var child in _children) child.ApplyState();
    }
    protected virtual void OnApplyState() { }

    protected async Task RunAsync(string operation, Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default, bool allowInitializing = false, bool allowCached = false)
    {
        var acquired = false;
        var previousFrame = Executing.Value;
        OperationFrame? frame = null;
        try
        {
            Context.Host.VerifyAccess();
            Context.VerifyMutation();
            if (IsCached && !allowCached) throw new InvalidOperationException("Cannot operate on a cached node.");
            if (State != NodeState.Ready && !(allowInitializing && State == NodeState.Initializing))
                throw new InvalidOperationException($"Node {Name} is {State}.");
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
                throw new InvalidOperationException($"Concurrent or reentrant operation on {Name}: {operation}.");
            acquired = true;
            Executing.Value = frame = new OperationFrame(this, previousFrame);
            _idle = new TaskCompletionSource<bool>();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Lifetime);
            await action(linked.Token);
        }
        catch (Exception ex) when (!UIFailure.IsCancellation(ex, cancellationToken, _lifetime.IsCancellationRequested))
        {
            ReportFailure(ex, $"{operation} {GetType().Name}/{Name} ({Id})");
            throw;
        }
        finally
        {
            if (acquired) { frame!.Active = false; Executing.Value = previousFrame; Interlocked.Exchange(ref _busy, 0); _idle!.TrySetResult(true); }
        }
    }

    internal void VerifyIndependentLifetime()
    {
        if (!IsNested && _context?.CacheRoot != this) return;
        var error = new InvalidOperationException("Only the owner can dispose this node.");
        ReportFailure(error, $"Dispose {Name}");
        throw error;
    }

    public ValueTask DisposeAsync()
    {
        VerifyIndependentLifetime();
        return DisposeOwnedAsync();
    }

    internal ValueTask DisposeOwnedAsync()
    {
        if (_context == null)
        {
            var failure = new InvalidOperationException("Detached node has no lifetime owner.");
            ReportFailure(failure, "Dispose detached node"); throw failure;
        }
        Context.Host.VerifyAccess();
        Context.VerifyMutation();
        for (var frame = Executing.Value; frame != null; frame = frame.Previous)
            for (var node = frame.Node; node != null; node = node.Parent)
                if (frame.Active && ReferenceEquals(node, this))
                {
                    var failure = new InvalidOperationException("Cannot dispose an active operation's owner from its own lifecycle; await the operation from outside first.");
                    Context.Report(failure, $"Reentrant dispose {Name}");
                    throw failure;
                }
        if (_disposeTask != null) return new ValueTask(_disposeTask);
        if (State == NodeState.Detached) throw new InvalidOperationException("Detached node has no lifetime owner.");
        State = NodeState.Disposing;
        if (Parent == Context.CacheRoot) Context.RemoveCached(this);
        Context.InvalidateNode(this);
        // Publish the shared task before cancellation can synchronously call back into disposal.
        var completion = new TaskCompletionSource<Task>();
        _disposeTask = completion.Task.Unwrap();
        Presentation?.End(_disposeTask);
        completion.SetResult(DisposeCoreAsync());
        return new ValueTask(_disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        var previous = Executing.Value;
        var disposalFrame = new OperationFrame(this, previous);
        Executing.Value = disposalFrame;
        try
        {
            Exception? first = null;
            Action<Exception> failed = ex =>
            {
                Context.Report(ex, $"Dispose {GetType().Name}/{Name} ({Id})");
                if (first == null) first = ex; else UIFailure.AddSecondary(first, ex);
            };
            UIContext.CleanupTask Attempt(Func<Task> action)
            {
                Task task;
                try { task = action(); }
                catch (Exception error) { failed(error); task = Task.CompletedTask; }
                return new UIContext.CleanupTask(Context.Host, task, failed);
            }
            await Attempt(() =>
            {
                if (this is IDialogResult dialog) dialog.EndSession();
                Context.CancelAndReport(_lifetime, "Node lifetime");
                return Task.CompletedTask;
            });
            if (_busy != 0 && _idle != null) await new UIContext.CleanupTask(Context.Host, _idle.Task);
            if (this == Context.Root) await Attempt(Context.ShutdownKernelAsync);
            await Attempt(WaitForOperationsAsync);
            if (_transitionParticipants != 0) await new UIContext.CleanupTask(Context.Host, _transitionsIdle!.Task);
            await Attempt(() =>
            {
                SetLocalState(false, false);
                var modalChanged = Parent is ModalContainerNode modals && ReferenceEquals(Context.InputOwnerNode, this)
                    ? Context.ReconcileModalInput(modals, modals.FocusBefore(this))
                    : Context.ReconcileModalInput();
                Context.PublishChanges(new LifecycleContext(this, Parent as ContainerNode, LifecycleReason.Disposal),
                    continueOnFailure: true, subtree: modalChanged ? null : this);
                return Task.CompletedTask;
            });
            foreach (var child in Enumerable.Reverse(_children.ToArray()))
                await Attempt(() => child.DisposeOwnedAsync().AsTask());
            if (this == Context.Root) await Attempt(() => Context.CacheRoot.DisposeOwnedAsync().AsTask());
            foreach (var extension in _initializedExtensions.AsEnumerable().Reverse())
                await Attempt(() => extension.DisposeAsync(this).AsTask());
            await Attempt(OnDisposeAsync);
            foreach (var handler in _initializedHandlers.AsEnumerable().Reverse())
                await Attempt(() => handler.DisposeAsync(Owner));
            if (!IsNested && Element != null) await Attempt(() => Element.DisposeAsync().AsTask());
            await Attempt(() => { ResourceLease?.Dispose(); ResourceLease = null; return Task.CompletedTask; });
            var formerParent = Parent;
            await Attempt(() =>
            {
                if (Parent != null)
                {
                    var parent = Parent; parent._children.Remove(this); Parent = null; parent.OnChildRemoved(this);
                }
                return Task.CompletedTask;
            });
            if (formerParent != null) await Attempt(() => formerParent.OnChildRemovedAsync(this));
            if (this is WindowViewBase { LostModal: { } lost } && lost.Backdrop != null)
                await Attempt(() => WindowRequest.ReleaseBackdrop(lost).AsTask());
            Cached = CacheReuse = false;
            State = NodeState.Disposed;
            _lifetime.Dispose();
            if (this is WindowViewBase { LostModal: { } removed } view)
            {
                view.LostModal = null;
                removed.Dialog?.Finish(first == null ? null : ExceptionDispatchInfo.Capture(first), null);
                ((ModalContainerNode)formerParent!).CheckQueue();
            }
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
        }
        finally { disposalFrame.Active = false; Executing.Value = previous; }
    }

    internal void ReportFailure(Exception failure, string context)
    {
        if (_context != null) _context.Report(failure, context);
        else new ConsoleUILog().Exception(failure, context);
    }
}

public class UINode<TArgs> : UINode, IParameterizedNode<TArgs>
{
    public TArgs Parameters { get { VerifyAccess(); return field; } private set; } = default!;
    protected override void OnSetParameters(object? args)
    {
        if (!(args is TArgs typed)) throw new ArgumentException($"Expected parameters of type {typeof(TArgs).FullName}.", nameof(args));
        Parameters = typed;
    }
}
