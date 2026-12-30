namespace UIFramework;

public sealed class UIContext : IAsyncDisposable
{
    internal readonly struct CleanupTask(IUIHost host, Task task, Action<Exception>? failed = null)
        : System.Runtime.CompilerServices.INotifyCompletion
    {
        public bool IsCompleted => task.IsCompleted;

        public CleanupTask GetAwaiter()
        {
            return this;
        }

        public void OnCompleted(Action continuation)
        {
            if (host is not IUIFrameHost frames)
            {
                task.GetAwaiter().UnsafeOnCompleted(continuation);
                return;
            }

            // Register the worker wake from the UI. A nested cleanup can also finish inside
            // the UI pump under a different synchronization context, with no wake needed.
            int owner = Environment.CurrentManagedThreadId;
            var signal = new CancellationTokenSource();
            var registration = frames.RegisterCancellation(signal.Token, continuation);
            task.ContinueWith(_ =>
            {
                using (signal)
                using (registration)
                {
                    if (Environment.CurrentManagedThreadId == owner) continuation();
                    else signal.Cancel();
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        public void GetResult()
        {
            try { task.GetAwaiter().GetResult(); }
            catch (Exception error) when (failed != null) { failed(error); }
        }
    }

    private sealed class Registration(Func<IUINode>? factory, string? resource, WindowInstanceMode windowMode, Action<IUINode>? configure, NodeCacheMode cacheMode)
    {
        public Func<IUINode>? Factory { get; } = factory;
        public string? Resource { get; } = resource;
        public WindowInstanceMode WindowMode { get; } = windowMode;
        public NodeCacheMode CacheMode { get; } = cacheMode;
        public Action<IUINode>? Configure { get; } = configure;
    }
    private readonly Dictionary<Type, Registration> _registrations = new();
    private readonly UIResources _resources;
    private readonly List<IUINodeExtension> _extensions = new();
    internal IReadOnlyList<IUINodeExtension> NodeExtensions => _extensions;
    public void AddNodeExtension(IUINodeExtension extension)
    {
        Host.VerifyAccess(); VerifyMutation();
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (Root.ChildrenCore.Count != 0 || CacheRoot.ChildrenCore.Count != 0 || Root.State != NodeState.Ready)
            throw new InvalidOperationException("Configure node extensions before creating nodes.");
        if (_extensions.Contains(extension)) throw new InvalidOperationException("Extension already registered.");
        _extensions.Add(extension);
    }
    private Task? _disposeTask;
    private readonly IUIContextExtension[] _contextExtensions;

    public UIContext(IUIHost host, IUIResourceLoader loader, IUILog? log = null)
    {
        Host = host ?? throw new ArgumentNullException(nameof(host));
        Loader = loader ?? throw new ArgumentNullException(nameof(loader));
        Log = log ?? new ConsoleUILog();
        Host.VerifyAccess();
        Root = new UINode();
        Root.InitializeRoot(this);
        CacheRoot = new UINode();
        CacheRoot.InitializeRoot(this, cache: true);
        _resources = new UIResources(this);
        _contextExtensions = UIContextExtensions.Create();
        foreach (var extension in _contextExtensions) extension.Initialize(this);
    }

    private UIKernel? _kernel;
    internal UIKernel Kernel
    {
        get
        {
            Host.VerifyAccess();
            if (_kernel == null)
            {
                _kernel = new UIKernel(this);
                if (Host is IUIFrameHost frames)
                {
                    frames.Clock.Frame += _kernel.OnFrame;
                }
            }
            return _kernel;
        }
    }

    internal Task ShutdownKernelAsync()
    {
        Host.VerifyAccess();
        if (_kernel == null) return Task.CompletedTask;
        if (Host is IUIFrameHost frames)
        {
            frames.Clock.Frame -= _kernel.OnFrame;
        }
        return _kernel.ShutdownAsync();
    }

    internal void InvalidateNode(UINode node)
    {
        _kernel?.Invalidate(node);
    }

    internal void VerifyStructure()
    {
        if (Root.State != NodeState.Ready) throw new ObjectDisposedException(nameof(UIContext));
        if (_kernel?.Stopped == true)
            throw new InvalidOperationException("Structural changes stopped after failed restoration.");
    }

    public UINode Root { get { Host.VerifyAccess(); return field; } }
    public IUIHost Host { get; }
    public IUIResourceLoader Loader { get { Host.VerifyAccess(); return field; } }
    public IUILog Log { get { Host.VerifyAccess(); return field; } }
    public IUINode? InputOwner { get { Host.VerifyAccess(); return InputOwnerNode?.Owner; } }
    internal UINode? InputOwnerNode { get; set; }
    internal ModalContainerNode? PendingModal;
    private IUITransition _defaultTransition = Transitions.None;
    public IUITransition DefaultTransition
    {
        get { Host.VerifyAccess(); return _defaultTransition; }
        set
        {
            try { Host.VerifyAccess(); VerifyMutation(); _defaultTransition = value ?? throw new ArgumentNullException(nameof(value)); }
            catch (Exception ex) { Report(ex, "Configure default transition"); throw; }
        }
    }

    internal IUITransition DefaultEffect(ContainerNode container, IUINode? view)
    {
        return view?.Transition ?? container.DefaultTransition ?? DefaultTransition;
    }

    private IUIBackdropFactory? _defaultBackdropFactory;
    public IUIBackdropFactory? DefaultBackdropFactory
    {
        get { Host.VerifyAccess(); return _defaultBackdropFactory; }
        set
        {
            try
            {
                Host.VerifyAccess(); VerifyMutation();
                if (Root.State != NodeState.Ready) throw new ObjectDisposedException(nameof(UIContext));
                _defaultBackdropFactory = value;
            }
            catch (Exception ex) { Report(ex, "Configure default backdrop"); throw; }
        }
    }

    private int _notificationDepth;
    internal void VerifyMutation()
    {
        if (_notificationDepth != 0 || _kernel?.Publishing == true) throw new InvalidOperationException("Read-only callbacks allow queries, not framework mutations.");
    }
    internal T Query<T>(Func<T> query, string stage)
    {
        _notificationDepth++;
        try { return query(); }
        catch (Exception ex) { Report(ex, stage); throw; }
        finally { _notificationDepth--; }
    }
    internal void Notify(Action action, string stage)
    {
        _notificationDepth++;
        try { action(); }
        catch (Exception ex) { Report(ex, stage + "; remaining notification chain aborted"); throw; }
        finally { _notificationDepth--; }
    }
    internal void PublishChanges(LifecycleContext operation, LifecycleContext? source = null, bool continueOnFailure = false,
        UINode? subtree = null, IReadOnlyList<PresentationSession>? removed = null)
    {
        var changes = new List<(UINode Node, bool Visible, bool Active, bool OldVisible, bool OldActive)>();
        void Visit(UINode node)
        {
            var visible = node.CommittedVisible;
            var active = node.IsActive;
            if (visible != node.PublishedVisible || active != node.PublishedActive)
            {
                changes.Add((node, visible, active, node.PublishedVisible, node.PublishedActive));
                node.PublishedVisible = visible;
                node.PublishedActive = active;
            }
            foreach (var child in node.ChildrenCore) Visit(child);
        }
        // Snapshot and commit the affected tree before the first callback.
        Visit(subtree ?? Root);
        // A registered close already detached these branches. Include only this batch's
        // departures so their final visibility and activation callbacks still run.
        if (removed != null)
        {
            foreach (var entry in removed)
                if (entry.Node.Cached) Visit(entry.Node);
        }
        else if (source?.Node.Node is { Cached: true } exiting) Visit(exiting);
        Exception? first = null;
        void Deliver(Action callback)
        {
            try { callback(); }
            catch (Exception ex)
            {
                Report(ex, $"State notification {operation.Node.Name} ({operation.Node.Id})");
                if (!continueOnFailure) throw;
                if (first == null) first = ex; else UIFailure.AddSecondary(first, ex);
            }
        }
        LifecycleContext Describe(UINode node)
        {
            for (var n = node; n != null; n = n.Parent)
                if (source != null && ReferenceEquals(n.Owner, source.Node)) return source.For(node);
            return operation.For(node);
        }
        foreach (var change in changes)
            if (change.Visible != change.OldVisible)
                change.Node.NotifyPresentation(subtree: change.Node.CacheReuse);
        for (var index = changes.Count - 1; index >= 0; index--)
        {
            var c = changes[index];
            if (!(c.OldActive && !c.Active || c.OldVisible && !c.Visible)) continue;
            var context = Describe(c.Node);
            if (c.OldActive && !c.Active) Deliver(() => c.Node.NotifyActive(new StateChangeContext(context, true, false)));
            if (c.OldVisible && !c.Visible) Deliver(() => c.Node.NotifyVisible(new StateChangeContext(context, true, false)));
        }
        foreach (var c in changes)
        {
            if (!(!c.OldVisible && c.Visible || !c.OldActive && c.Active)) continue;
            var context = Describe(c.Node);
            if (!c.OldVisible && c.Visible) Deliver(() => c.Node.NotifyVisible(new StateChangeContext(context, false, true)));
            if (!c.OldActive && c.Active) Deliver(() => c.Node.NotifyActive(new StateChangeContext(context, false, true)));
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal bool AllowsInput(UINode node)
    {
        return AllowsInput(node, InputOwnerNode);
    }

    internal static bool AllowsInput(UINode node, UINode? owner)
    {
        return owner == null || IsWithin(node, owner) || IsWithin(owner, node);
    }

    // Retained modal containers keep their history while their panel, page or tab is hidden.
    private readonly List<ModalContainerNode> _modalContainers = new();
    internal void TrackModal(ModalContainerNode container, bool open)
    {
        if (open) _modalContainers.Add(container);
        else _modalContainers.Remove(container);
    }
    internal bool HasModals => _modalContainers.Count != 0;

    internal UINode? ResolveModalInput(UIKernel? batch = null)
    {
        UINode? Top(ModalContainerNode modal)
        {
            return batch == null ? modal.VisibleTop : batch.ProjectedTop(modal);
        }
        // A reappearing subtree must not displace the visible modal that already owns input.
        var current = InputOwnerNode?.Parent is ModalContainerNode owner ? Top(owner) : null;
        for (var i = _modalContainers.Count - 1; current == null && i >= 0; i--)
            current = Top(_modalContainers[i]);
        return current;
    }

    internal bool ReconcileModalInput(ModalContainerNode? closing = null, object? restoreFocus = null, bool apply = true)
    {
        var previous = InputOwnerNode;
        var current = ResolveModalInput();
        if (ReferenceEquals(previous, current)) return false;
        InputOwnerNode = current;
        if (apply) Root.ApplyState();
        if (previous is WindowViewBase || current is WindowViewBase) return true;
        if (current != null)
        {
            var history = current.Parent == closing ? restoreFocus : current.LastFocus;
            if (history is FocusBookmark saved)
            {
                if (saved.TryRestore(this)) return true;
                history = null;
            }
            if (!FocusPage(current, history)) Host.ClearFocus();
        }
        else
        {
            var background = closing != null ? restoreFocus : (previous?.Parent as ModalContainerNode)?.BackgroundFocus;
            var restored = background is FocusBookmark bookmark
                ? bookmark.TryRestore(this)
                : background != null && Host.TryFocus(null, background);
            if (!restored) ClearDepartingFocus(previous);
        }
        return true;
    }

    private sealed class FocusBookmark
    {
        private readonly object _control;
        private readonly UINode _page;
        private readonly List<PresentationSession> _openings = new();
        internal FocusBookmark(object control, UINode page)
        {
            _control = control;
            _page = page;
            for (UINode? owner = page; owner != null; owner = owner.Parent)
                if (owner.Presentation is { } opening) _openings.Add(opening);
        }
        internal bool TryRestore(UIContext context)
        {
            var page = _page;
            object? target = _control;
            // A cached window can retain the same tab or inner stack across different openings.
            // Use the outermost reopened window's entry focus in that case.
            foreach (var opening in _openings)
                if (opening.Ended) { page = opening.Node; target = null; }
            return page.IsInteractive && context.FocusPage(page, target);
        }
    }

    internal object? CaptureModalFocus(object? control)
    {
        if (control == null) return null;
        UINode? Find(UINode parent)
        {
            foreach (var child in parent.ChildrenCore)
            {
                if (!child.CanRouteInput) continue;
                var nested = Find(child);
                if (nested != null) return nested;
                if (parent is ContainerNode && child.Element is { } scope && Host.ContainsFocus(scope, control)) return child;
            }
            return null;
        }
        var page = Find(Root);
        return page == null ? control : new FocusBookmark(control, page);
    }

    internal void RememberFocus(UINode node, object? captured)
    {
        if (captured != null && node.Element is { } scope && Host.ContainsFocus(scope, captured))
            node.LastFocus = captured;
    }

    private bool FocusPage(UINode page, object? history)
    {
        if (page.Element is not { } scope) return false;
        if (history != null && Host.TryFocus(scope, history)) return true;
        var preferred = (page.Owner as IPreferredFocus)?.PreferredFocus;
        if (preferred != null)
        {
            if (!Host.ContainsFocus(scope, preferred))
                throw new InvalidOperationException($"Preferred focus for '{page.Name}' must belong to the page.");
            if (Host.TryFocus(scope, preferred)) return true;
        }
        return Host.TryFocus(scope, null);
    }

    private void ClearDepartingFocus(UINode? exiting)
    {
        if (exiting?.Element is { } scope && Host.CaptureFocus() is { } selected && Host.ContainsFocus(scope, selected))
            Host.ClearFocus();
    }

    internal void FocusAfterChange(ContainerNode container, UINode? exiting, UINode? entering, object? captured, bool modalChanged)
    {
        if (modalChanged && InputOwnerNode != null) return;
        if (!container.IsInteractive) return;
        var current = Host.CaptureFocus();
        if (modalChanged && current != null) return;
        var wasInPage = captured != null && exiting?.Element is { } oldScope && Host.ContainsFocus(oldScope, captured);
        // An operation lock may temporarily remove focus from a tab header or a sibling panel.
        if (current == null && captured != null && !wasInPage && Host.TryFocus(InputOwnerNode?.Element, captured)) return;
        if (container is not (StackContainerNode or TabContainerNode)) return;
        if (container is TabContainerNode && !wasInPage) return;
        if (current != null && (exiting?.Element == null || !Host.ContainsFocus(exiting.Element, current))) return;
        if (entering == null || !FocusPage(entering, entering.LastFocus)) ClearDepartingFocus(exiting);
    }

    internal UINode? CaptureStackFocusOwner(ContainerNode container, object? captured)
    {
        if (container is not StackContainerNode stack || !stack.CanRouteInput || stack.Current?.Node is not { } page) return null;
        var scope = InputOwnerNode is { } modal && IsWithin(modal, page) ? modal.Element : page.Element;
        return captured == null || scope != null && Host.ContainsFocus(scope, captured) ? page : null;
    }

    internal void RestoreInterruptedFocus(ContainerNode container, object? captured, UINode? previousPage)
    {
        if ((captured == null && previousPage == null) || Host.CaptureFocus() != null || !container.CanRouteInput) return;
        if (previousPage != null && container is StackContainerNode stack && !ReferenceEquals(previousPage, stack.Current?.Node))
        {
            // A lifetime exposed this page while the stack was still locked. The failed operation
            // never reached its own focus commit and its original control went away with the old page.
            if (stack.Current?.Node is { CanRouteInput: true } page)
            {
                var owner = InputOwnerNode is { } modal && IsWithin(modal, page) ? modal : page;
                FocusPage(owner, owner.LastFocus);
            }
            return;
        }
        if (captured != null) Host.TryFocus(InputOwnerNode?.Element, captured);
    }

    internal static bool IsWithin(UINode node, UINode ancestor)
    {
        for (UINode? n = node; n != null; n = n.Parent)
            if (ReferenceEquals(n, ancestor)) return true;
        return false;
    }
    private int _modalInputBlocks;
    internal bool IsModalInputBlocked => _modalInputBlocks != 0;
    internal void BeginModalInputBlock() { _modalInputBlocks++; Root.SetInputLocked(true); }
    internal void EndModalInputBlock(bool apply = true)
    {
        if (_modalInputBlocks <= 0) throw new InvalidOperationException("Modal input block is unbalanced.");
        _modalInputBlocks--;
        if (apply) Root.SetInputLocked(_modalInputBlocks != 0);
        else Root.ProtectInput(_modalInputBlocks != 0);
    }

    public void Register<T>(string resource, Action<T>? configure = null, WindowInstanceMode windowMode = WindowInstanceMode.Single, NodeCacheMode cacheMode = NodeCacheMode.None) where T : class, IUINode =>
        RegisterCore<T>(null, resource, windowMode, configure, cacheMode);

    public void Register<T>(Func<T> factory, string? resource = null, WindowInstanceMode windowMode = WindowInstanceMode.Single, Action<T>? configure = null, NodeCacheMode cacheMode = NodeCacheMode.None) where T : class, IUINode
    {
        if (factory == null) throw new ArgumentNullException(nameof(factory));
        RegisterCore(factory, resource, windowMode, configure, cacheMode);
    }

    private void RegisterCore<T>(Func<T>? factory, string? resource, WindowInstanceMode windowMode, Action<T>? configure, NodeCacheMode cacheMode) where T : class, IUINode
    {
        try
        {
            Host.VerifyAccess(); VerifyMutation();
            if (Root.State != NodeState.Ready) throw new ObjectDisposedException(nameof(UIContext));
            if (_registrations.ContainsKey(typeof(T))) throw new InvalidOperationException($"Node {typeof(T).FullName} is already registered.");
            if (factory == null && string.IsNullOrWhiteSpace(resource)) throw new ArgumentException("A native node requires a resource.", nameof(resource));
            if (windowMode != WindowInstanceMode.Single && windowMode != WindowInstanceMode.Multiple) throw new ArgumentOutOfRangeException(nameof(windowMode));
            if (!Enum.IsDefined(typeof(NodeCacheMode), cacheMode)) throw new ArgumentOutOfRangeException(nameof(cacheMode));
            _registrations.Add(typeof(T), new Registration(factory == null ? null : () => factory(), resource, windowMode,
                configure == null ? null : owner => configure((T)owner), cacheMode));
        }
        catch (Exception ex) { Report(ex, $"Register {typeof(T).FullName}"); throw; }
    }

    internal WindowInstanceMode GetWindowMode<T>() where T : class, IUINode =>
        _registrations.TryGetValue(typeof(T), out var registration) ? registration.WindowMode :
            throw new KeyNotFoundException($"Node {typeof(T).FullName} has not been registered.");

    // The cache owns only dormant instances. Its root never participates in screen traversal or input.
    internal UINode CacheRoot { get; }
    private readonly Dictionary<(Type Type, string? Resource, object? Factory, WindowInstanceMode Mode), UINode> _cache = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Delegate, object> _factories = new();

    internal object CacheFactory(Delegate create)
    {
        // A factory can close over a scene. Keep a stable identity without retaining the delegate.
        return _factories.GetOrCreateValue(create);
    }

    private static (Type, string?, object?, WindowInstanceMode) CacheKey(UINode node)
    {
        return (node.RegisteredType!, node.CacheFactory == null ? null : node.Name, node.CacheFactory, node.CacheInstanceMode);
    }

    internal UINode? StoreCached(UINode node)
    {
        var key = CacheKey(node);
        _cache.TryGetValue(key, out var previous);
        if (node.Parent != CacheRoot) node.MoveTo(CacheRoot);
        _cache[key] = node;
        return previous;
    }

    internal bool RemoveCached(UINode node)
    {
        var key = CacheKey(node);
        return _cache.TryGetValue(key, out var cached) && cached == node && _cache.Remove(key);
    }

    internal UINode? TakeCached(Type type, string? resource = null, object? factory = null,
        WindowInstanceMode mode = WindowInstanceMode.Single)
    {
        if (!_cache.Remove((type, resource, factory, mode), out var node)) return null;
        if (node is WindowViewBase { Callbacks: > 0 } busy)
        {
            _ = busy.Evict();
            return null;
        }
        return node;
    }

    public Task ClearCacheAsync<T>(CancellationToken cancellationToken = default) where T : class, IUINode
    {
        return ClearCacheAsync(typeof(T), cancellationToken);
    }

    public Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        return ClearCacheAsync(null, cancellationToken);
    }

    private async Task ClearCacheAsync(Type? type, CancellationToken cancellationToken)
    {
        Host.VerifyAccess();
        VerifyMutation();
        if (Root.State != NodeState.Ready) throw new ObjectDisposedException(nameof(UIContext));
        cancellationToken.ThrowIfCancellationRequested();
        // Claim the whole snapshot before a disposal callback can open a new instance.
        var nodes = _cache.Values.Where(node => type == null || node.RegisteredType == type).ToArray();
        foreach (var node in nodes)
            RemoveCached(node);
        Exception? first = null;
        foreach (var node in nodes)
        {
            try
            {
                var release = node is WindowViewBase view ? view.Evict() : node.DisposeAsync();
                if (release.IsCompleted) release.GetAwaiter().GetResult();
                else await new CleanupTask(Host, release.AsTask());
            }
            catch (Exception error)
            {
                Report(error, "Clear cached node");
                if (first == null) first = error;
                else UIFailure.AddSecondary(first, error);
            }
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    public Task<UIResourceLease> PreloadAsync<T>(CancellationToken cancellationToken = default) where T : class, IUINode =>
        PreloadAsync(typeof(T), cancellationToken);

    public async Task<UIResourceLease> PreloadAsync(Type nodeType, CancellationToken cancellationToken = default)
    {
        if (nodeType == null) throw new ArgumentNullException(nameof(nodeType));
        try
        {
            Host.VerifyAccess(); VerifyMutation();
            if (!_registrations.TryGetValue(nodeType, out var registration))
                throw new KeyNotFoundException($"Node {nodeType.FullName} has not been registered.");
            if (registration.Resource == null) throw new InvalidOperationException($"Node {nodeType.FullName} has no resource to preload.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Root.Lifetime);
            return await _resources.AcquireAsync(registration.Resource, linked.Token);
        }
        catch (Exception ex) when (!UIFailure.IsCancellation(ex, cancellationToken, Root.State != NodeState.Ready))
        {
            Report(ex, $"Preload {nodeType.FullName}");
            throw;
        }
    }

    internal async Task<UINode> CreateAsync<T>(UINode parent, object? args, CancellationToken token) where T : class, IUINode
    {
        Host.VerifyAccess();
        token.ThrowIfCancellationRequested();
        if (!_registrations.TryGetValue(typeof(T), out var registration))
            throw new KeyNotFoundException($"Node {typeof(T).FullName} has not been registered.");
        UINode? node = null;
        IUIElement? element = null;
        UIResourceLease? lease = null;
        try
        {
            IUINode? owner = registration.Factory == null ? null : registration.Factory()
                ?? throw new InvalidOperationException("A node factory returned null.");
            if (owner != null)
            {
                node = owner.Node;
                if (!ReferenceEquals(node.Owner, owner) || node.State != NodeState.Detached)
                    throw new InvalidOperationException("A factory must provide a fresh, detached node.");
                node.SetParameters(args);
            }
            if (registration.Resource != null)
            {
                lease = await _resources.AcquireAsync(registration.Resource, token);
                if (parent is ContainerNode container) await container.ResumeOnFrame();
                token.ThrowIfCancellationRequested();
                element = lease.Resource.Instantiate(parent.Element)
                    ?? throw new InvalidOperationException($"Resource '{registration.Resource}' returned no instance.");
            }
            owner ??= element is IUIResourceNodeProvider provider ? provider.GetNode(typeof(T)) :
                throw new InvalidOperationException($"Resource '{registration.Resource}' does not provide native business nodes.");
            if (owner is not T) throw new InvalidOperationException($"Resource must provide {typeof(T).FullName}.");
            node = owner.Node;
            if (!ReferenceEquals(node.Owner, owner) || node.State != NodeState.Detached)
                throw new InvalidOperationException("Creation must provide a fresh, detached node with the same business identity.");
            if (registration.Factory == null) node.SetParameters(args);
            node.RegisteredType = typeof(T); node.CacheMode = registration.CacheMode;
            node.ResourceLease = lease;
            token.ThrowIfCancellationRequested();
            await node.AttachAsync(parent, typeof(T).Name, element, token, () => registration.Configure?.Invoke(owner),
                initiallyVisible: parent is PanelContainerNode ? false : null);
            return node;
        }
        catch (Exception ex)
        {
            if (!UIFailure.IsCancellation(ex, token))
                Report(ex, $"Create {typeof(T).FullName}");
            await CleanupAsync(ex, async () =>
            {
                if (node != null && node.State != NodeState.Detached) await node.DisposeAsync();
                else if (element != null) await element.DisposeAsync();
            });
            await CleanupAsync(ex, () => { lease?.Dispose(); return Task.CompletedTask; });
            throw;
        }
    }

    internal void CancelAndReport(CancellationTokenSource? source, string stage)
    {
        if (source == null || source.IsCancellationRequested) return;
        try { source.Cancel(); }
        catch (AggregateException callbacks)
        {
            // Linked tokens wrap the same callback failures at each cancellation boundary.
            foreach (var error in callbacks.Flatten().InnerExceptions)
                Report(error, stage);
        }
    }

    internal void Report(Exception exception, string context)
    {
        Host.VerifyAccess();
        const string key = "UIFramework.Logged";
        if (exception.Data.Contains(key)) return;
        exception.Data[key] = true;
        try { Log.Exception(exception, context); }
        catch (Exception logFailure) { UIFailure.AddSecondary(exception, logFailure); Console.Error.WriteLine(logFailure); }
    }

    internal async Task CleanupAsync(Exception primary, Func<Task> cleanup)
    {
        Host.VerifyAccess();
        try { await new CleanupTask(Host, cleanup()); }
        catch (Exception secondary) { Report(secondary, "Cleanup after failure"); UIFailure.AddSecondary(primary, secondary); }
    }

    public ValueTask DisposeAsync()
    {
        Host.VerifyAccess(); VerifyMutation();
        // Root validates reentrant disposal before a context disposal task is retained.
        var root = Root.DisposeAsync();
        if (_disposeTask == null)
        {
            var completion = new TaskCompletionSource<Task>();
            _disposeTask = completion.Task.Unwrap();
            completion.SetResult(DisposeCoreAsync(root));
        }
        return new ValueTask(_disposeTask);
    }
    private async Task DisposeCoreAsync(ValueTask root)
    {
        Exception? first = null;
        try { await new CleanupTask(Host, root.AsTask()); } catch (Exception error) { first = error; }
        try { await new CleanupTask(Host, _resources.DisposeAsync()); }
        catch (Exception error) { Report(error, "Dispose resources"); if (first == null) first = error; else UIFailure.AddSecondary(first, error); }
        foreach (var extension in Enumerable.Reverse(_contextExtensions))
            try { await new CleanupTask(Host, extension.DisposeAsync().AsTask()); }
            catch (Exception error) { Report(error, "Dispose context extension"); if (first == null) first = error; else UIFailure.AddSecondary(first, error); }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
}
