namespace UIFramework;

public abstract partial class ContainerNode : UINode
{
    private protected object? FocusBeforeOperation { get; private set; }
    private ContainerOperations? _operations;
    private protected ContainerOperations Operations { get { VerifyAccess(); return _operations ??= new ContainerOperations(this); } }
    internal Task ResumeOnFrame()
    {
        return Operations.ResumeOnFrame();
    }

    internal ContainerOperations? Queue => _operations;
    internal bool HasPendingOperations => _operations?.IsBusy == true;
    internal void BlockOperations(Exception failure) => Operations.Block(failure);
    internal override Task WaitForOperationsAsync()
    {
        _operations?.Shutdown();
        return _operations?.WhenIdle ?? Task.CompletedTask;
    }
    protected void CommitState(Action apply)
    { try { apply(); } catch (Exception error) { BlockOperations(error); throw; } }
    // Subclasses decide membership and visibility; the operation driver projects
    // the same stable records on commit, interrupted preparation and native loss.
    protected abstract bool IsPresented(UINode child);
    private protected void ApplyPresentation(UINode? child)
    {
        if (child?.State != NodeState.Ready) return;
        var shown = IsPresented(child);
        if (_operations?.DisplayApplied == true) child.PublishLocalState(shown, shown);
        else child.SetLocalState(shown, shown);
    }
    private protected Task RecoverPresentationAsync(Exception primary, UINode? child) =>
        Context.CleanupAsync(primary, () => { CommitState(() => ApplyPresentation(child)); return Task.CompletedTask; });
    private protected void RestoreBackdrop(IUIBackdrop backdrop, bool visible)
    { try { backdrop.Restore(visible); } catch (Exception error) { BlockOperations(error); throw; } }
    private protected void RestoreBackdropOrder(IUIBackdrop backdrop, object order)
    { try { backdrop.RestoreOrder(order); } catch (Exception error) { BlockOperations(error); throw; } }

    protected UIOperation CloseInstanceAsync(IUINode owner, Func<UINode, CancellationToken, Task> close, CancellationToken token)
    {
        VerifyAccess();
        var session = (owner ?? throw new ArgumentNullException(nameof(owner))).Node.Presentation;
        return Operations.EnqueueOperation("Close", async ct =>
        {
            if (session == null || session.Owner != OpeningOwner)
                throw new InvalidOperationException("The instance does not belong to this container.");
            if (session.Ended)
            {
                await session.EndTask!;
                return true;
            }
            RequireOpening(session.Node, session);
            return await ExecuteOperationAsync("Close", async cancellation =>
            {
                await close(session.Node, cancellation);
                return true;
            }, ct, null, false, session);
        }, token, false, session, ContainerOperations.Intent.Close);
    }

    private protected static void RequireOpening(UINode node, PresentationSession session)
    {
        if (!ReferenceEquals(node.Presentation, session) || session.Ended) throw new InvalidOperationException("The target opening is no longer available.");
    }

    private protected UIOperation OperateOpeningAsync(string operation, IUINode owner,
        Func<UINode, CancellationToken, Task<bool>> action, CancellationToken token,
        ContainerOperations.Intent intent = ContainerOperations.Intent.Other, bool exiting = false)
    {
        VerifyAccess();
        var session = (owner ?? throw new ArgumentNullException(nameof(owner))).Node.Presentation;
        var liveReturn = this is StackContainerNode && session is { Ended: false };
        return Operations.EnqueueOperation(operation, ct =>
        {
            if (session == null || session.Owner != OpeningOwner)
                throw new InvalidOperationException("The instance does not belong to this container.");
            if (liveReturn && session.Destroyed) throw new OperationCanceledException();
            RequireOpening(session.Node, session);
            return ExecuteOperationAsync(operation, cancellation => action(session.Node, cancellation),
                ct, null, false, exiting ? session : null);
        }, token, false, session, intent);
    }

    protected void MarkClosed(UINode node)
    {
        node.LastFocus = null;
        if (node.Presentation is not { Ended: false } session) return;
        session.End(Operations.CurrentTask);
        if (node.CacheMode == NodeCacheMode.KeepAlive && node.State == NodeState.Ready && State == NodeState.Ready)
            node.MoveTo(Context.CacheRoot);
    }

    protected async Task<UINode> AcquireAsync<T>(object? args, CancellationToken token) where T : class, IUINode
    {
        token.ThrowIfCancellationRequested();
        var node = Context.TakeCached(typeof(T));
        if (node != null)
        {
            try
            {
                node.ReuseIn(this);
                node.SetParameters(args);
                if (node is IDialogResult dialog) dialog.BeginSession();
            }
            catch (Exception ex) { await Context.CleanupAsync(ex, async () => await node.DisposeAsync()); throw; }
        }
        else
        {
            node = await Context.CreateAsync<T>(this, args, token);
            await ResumeOnFrame();
        }
        node.LastFocus = null;
        node.Presentation = CreateOpening(node);
        return node;
    }
    private protected virtual PresentationSession CreateOpening(UINode node) => new(this, node);

    protected async Task ReleaseClosedAsync(UINode node, bool retain = true)
    {
        MarkClosed(node);
        if (node is IDialogResult dialog) dialog.EndSession();
        node.CacheReuse = false;
        if (!retain || node.CacheMode == NodeCacheMode.None || State != NodeState.Ready)
        { await node.DisposeAsync(); return; }
        var opening = node.Presentation;
        var previous = Context.StoreCached(node);
        node.NotifyPresentation(dormant: true, subtree: true);
        if (previous == null) return;
        try { await new UIContext.CleanupTask(Context.Host, previous.DisposeAsync().AsTask()); }
        catch (Exception error)
        {
            if (node.Presentation == opening && Context.RemoveCached(node))
                await Context.CleanupAsync(error, () => node.DisposeAsync().AsTask());
            throw;
        }
    }

    protected override void OnChildRemoved(UINode child)
    {
        child.LastFocus = null;
    }

    protected virtual void OnOperationLockChanged(bool locked) { }
    private bool _operationLocked;
    private PresentationSession? _panelExit;
    internal bool ExitingPanel => _panelExit != null;
    private Task? _notification;
    private void LockOperation(bool locked, PresentationSession? exiting = null)
    {
        if (_operationLocked == locked) return;
        _operationLocked = locked;
        try
        {
            // Only the running hide or close protects its opening. A nested
            // container may also hold an independent lock on the same node.
            if (locked && this is PanelContainerNode) _panelExit = exiting;
            if (_panelExit is { } session)
            {
                session.Exiting = locked;
                if (!locked) _panelExit = null;
                var node = session.Node;
                if (node.Presentation == session && node.State == NodeState.Ready && node.IsVisible)
                    Context.Notify(node.ApplyInput, locked ? "Protect panel input" : "Restore panel input");
            }
            else if (!locked && _operations?.DisplayApplied == true) ProtectInput(false);
            else SetInputLocked(locked);
            OnOperationLockChanged(locked);
        }
        catch (Exception error) { BlockOperations(error); throw; }
    }
    protected override bool InitiallyVisible => true;

    protected Task<T> OperateAsync<T>(string operation, Func<CancellationToken, Task<T>> action, CancellationToken token, Action? beforeLock = null, bool allowCached = false) =>
        Operations.Enqueue(operation, ct => ExecuteOperationAsync(operation, action, ct, beforeLock, allowCached), token, allowCached);
    private protected Task OperateBackAsync(string operation, Func<CancellationToken, Task<bool>> action, CancellationToken token)
    {
        return Operations.Enqueue(operation, ct => ExecuteOperationAsync(operation, action, ct, null, false),
            token, false, intent: ContainerOperations.Intent.Back);
    }

    private async Task<T> ExecuteOperationAsync<T>(string operation, Func<CancellationToken, Task<T>> action,
        CancellationToken token, Action? beforeLock, bool allowCached, PresentationSession? exiting = null)
    {
        T result = default!;
        await RunAsync(operation, async ct =>
        {
            Exception? primary = null;
            UINode? focusedPage = null;
            try
            {
                FocusBeforeOperation = Context.Host.CaptureFocus();
                focusedPage = Context.CaptureStackFocusOwner(this, FocusBeforeOperation);
                beforeLock?.Invoke();
                if (Context.InputOwnerNode is { } modal) Context.RememberFocus(modal, FocusBeforeOperation);
                LockOperation(true, exiting);
                await Operations.AwaitPreparation(nextFrame: false);
                ct.ThrowIfCancellationRequested();
                try { result = await action(ct); }
                finally { await WaitForNotificationAsync(); }
            }
            catch (Exception ex) { primary = ex; throw; }
            finally
            {
                var captured = FocusBeforeOperation;
                FocusBeforeOperation = null;
                if (State == NodeState.Ready)
                {
                    void Unlock()
                    {
                        LockOperation(false);
                        Context.RestoreInterruptedFocus(this, captured, primary == null ? null : focusedPage);
                    }
                    if (primary == null) Unlock();
                    else await Context.CleanupAsync(primary, () => { Unlock(); return Task.CompletedTask; });
                }
                else
                {
                    // A disposing modal still owns a context-wide temporary input block.
                    if (primary == null) OnOperationLockChanged(false);
                    else await Context.CleanupAsync(primary, () => { OnOperationLockChanged(false); return Task.CompletedTask; });
                }
            }
        }, token, allowCached: allowCached);
        return result;
    }
    protected LifecycleContext Describe(UINode node, LifecycleReason reason, UINode? source, UINode? target) =>
        new(node, this, reason, source, target);

    protected void CompleteChange(LifecycleContext operation, UINode? exiting, LifecycleContext? exit,
        UINode? entering, LifecycleContext? enter, Action? focus = null,
        ModalContainerNode? closingModal = null, object? restoreFocus = null)
    {
        try
        {
            // Final input was enabled in the shared write phase. Publish state
            // without disabling it again between that write and unlock.
            if (_panelExit == null) ProtectInput(false);
            ApplyPresentation(exiting);
            ApplyPresentation(entering);
            if (entering != null) entering.HasEntered = true;
            LockOperation(false);
            var modalChanged = Context.ReconcileModalInput(closingModal, restoreFocus,
                apply: this is not ModalContainerNode || !Operations.DisplayApplied);
            Context.FocusAfterChange(this, exiting, entering, FocusBeforeOperation, modalChanged);
            FocusBeforeOperation = null;
        }
        catch (Exception error) { BlockOperations(error); throw; }
        _notification = NotifyChangeAsync(operation, exiting, exit, entering, enter, focus);
    }

    private async Task NotifyChangeAsync(LifecycleContext operation, UINode? exiting, LifecycleContext? exit,
        UINode? entering, LifecycleContext? enter, Action? focus)
    {
        await Operations.ReadyToNotify();
        try
        {
            if (focus != null) CommitState(focus);
            Context.PublishChanges(operation, exit, removed: Operations.Removed);
            if (exiting != null) exiting.NotifyExited(exit!);
            if (entering != null) entering.NotifyEntered(enter!);
        }
        finally { if (entering != null) entering.CacheReuse = false; }
    }

    // A close must observe notification errors before disposing the old view.
    // Other operations wait at the end of ExecuteOperationAsync.
    private protected Task WaitForNotificationAsync()
    {
        var pending = _notification;
        _notification = null;
        return pending ?? Task.CompletedTask;
    }

    private protected async Task CommitHiddenAsync(UINode node, CancellationToken token)
    {
        var lifetime = node.Lifetime;
        await Operations.StopChildrenAsync(node);
        lifetime.ThrowIfCancellationRequested();
        token.ThrowIfCancellationRequested();
        await Operations.ReadyToCommit(lifetime: lifetime);
        lifetime.ThrowIfCancellationRequested();
        token.ThrowIfCancellationRequested();
    }

    protected async Task FinishCloseAsync(UINode node, Action notify)
    {
        MarkClosed(node);
        try
        {
            notify();
            await WaitForNotificationAsync();
        }
        catch (Exception ex) { await Context.CleanupAsync(ex, async () => await node.DisposeAsync()); throw; }
        await ReleaseClosedAsync(node);
    }

    protected Task PrepareChangeAsync(LifecycleContext? exit, LifecycleContext? enter, CancellationToken token, bool playAnimation,
        TransitionDirection direction = TransitionDirection.None, Func<CancellationToken, Task>? accompanyingAnimation = null)
        => PrepareChangeAsync(exit, enter, token, playAnimation, direction, accompanyingAnimation, null);

    private protected async Task PrepareChangeAsync(LifecycleContext? exit, LifecycleContext? enter, CancellationToken token,
        bool playAnimation, TransitionDirection direction, Func<CancellationToken, Task>? accompanyingAnimation, Action? recoverAnimation,
        IReadOnlyList<PresentationSession>? removed = null)
    {
        var outgoing = exit?.Node.Node;
        var incoming = enter?.Node.Node;
        if (outgoing != null && this is StackContainerNode or TabContainerNode)
            Context.RememberFocus(outgoing, FocusBeforeOperation);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token,
            outgoing?.Lifetime ?? default, incoming?.Lifetime ?? default);
        try
        {
            if (outgoing != null && !ContainerOperations.Departing(outgoing))
            {
                await Operations.StopChildrenAsync(outgoing, removed);
                lifetime.Token.ThrowIfCancellationRequested();
            }
            await TransitionFlow.PrepareAsync(this, exit, enter, direction, playAnimation, lifetime,
                accompanyingAnimation, recoverAnimation);
            lifetime.Token.ThrowIfCancellationRequested();
            await Operations.ReadyToCommit(incoming ?? exit?.Target?.Node, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            if (lifetime.IsCancellationRequested)
                ContainerOperations.RecordLifetimeCancellation(error);
            await RecoverPresentationAsync(error, outgoing);
            await RecoverPresentationAsync(error, incoming);
            throw;
        }
    }

}

/// <summary>Independent windows with registration-defined instance identity and retained hiding.</summary>
public partial class PanelContainerNode : ContainerNode
{
    private sealed class WindowRecord(PanelContainerNode container, UINode node) : PresentationSession(container, node)
    {
        public bool Shown { get; set; } = true;
    }
    private readonly Dictionary<UINode, WindowRecord> _windows = new();
    private readonly Dictionary<Type, UINode> _single = new();
    private protected override PresentationSession CreateOpening(UINode node) => new WindowRecord(this, node);
    protected override bool IsPresented(UINode child) => _windows.TryGetValue(child, out var record) && record.Shown;

    public Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true,
        CancellationToken cancellationToken = default) where T : class, IUINode =>
        OperateOpenAsync("Open", async ct =>
        {
            ct.ThrowIfCancellationRequested();
            var supplied = args != null;
            var mode = Context.GetWindowMode<T>();
            if (mode == WindowInstanceMode.Single && _single.TryGetValue(typeof(T), out var existing))
            {
                var record = RequireWindow(existing);
                if (supplied) throw new InvalidOperationException("Creation parameters cannot be supplied to an existing single window; update it through its business API.");
                if (!record.Shown) await ShowCoreAsync(existing, record, playAnimation, ct);
                return (T)existing.Owner;
            }
            var node = await AcquireAsync<T>(args, ct);
            var enter = Describe(node, LifecycleReason.Open, null, node);
            try { await PrepareChangeAsync(null, enter, ct, playAnimation); }
            catch (Exception ex) { await Context.CleanupAsync(ex, async () => await node.DisposeAsync()); throw; }
            _windows.Add(node, (WindowRecord)node.Presentation!);
            if (mode == WindowInstanceMode.Single) _single.Add(typeof(T), node);
            CompleteChange(enter, null, null, node, enter);
            return (T)node.Owner;
        }, cancellationToken);

    public bool TryGet<T>([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? node) where T : class, IUINode
    {
        try
        {
            Context.Host.VerifyAccess();
            if (State != NodeState.Ready) throw new InvalidOperationException($"Window container is {State}.");
            var matches = _windows.Keys.Where(n => n.RegisteredType == typeof(T) && n.State == NodeState.Ready).ToArray();
            if (matches.Length > 1) throw new InvalidOperationException($"Several windows of registered type {typeof(T).Name} exist; use their instance references.");
            node = matches.Length == 0 ? null : (T)matches[0].Owner;
            return node != null;
        }
        catch (Exception ex) { ReportFailure(ex, $"TryGet<{typeof(T).Name}> {Name}"); throw; }
    }

    private WindowRecord RequireWindow(UINode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (node.Parent != this || node.State != NodeState.Ready || !_windows.TryGetValue(node, out var record))
            throw new InvalidOperationException("The instance is not an available window of this container.");
        return record;
    }

    internal UIOperation HideRegistered(IUINode owner, bool playAnimation, CancellationToken cancellationToken)
    {
        return OperateOpeningAsync("Hide", owner, async (node, ct) =>
        {
            var record = RequireWindow(node);
            if (!record.Shown) return true;
            var exit = Describe(node, LifecycleReason.Hide, node, null);
            await PrepareChangeAsync(exit, null, ct, playAnimation);
            record.Shown = false;
            CompleteChange(exit, node, exit, null, null);
            return true;
        }, cancellationToken, exiting: true);
    }

    internal UIOperation ShowRegistered(IUINode owner, bool playAnimation, CancellationToken cancellationToken)
    {
        return OperateOpeningAsync("Show", owner, async (node, ct) =>
        {
            var record = RequireWindow(node);
            if (record.Shown) return true;
            await ShowCoreAsync(node, record, playAnimation, ct);
            return true;
        }, cancellationToken);
    }

    private async Task ShowCoreAsync(UINode node, WindowRecord record, bool playAnimation, CancellationToken ct)
    {
        var enter = Describe(node, LifecycleReason.Show, null, node);
        await PrepareChangeAsync(null, enter, ct, playAnimation);
        record.Shown = true;
        CompleteChange(enter, null, null, node, enter);
    }

    internal UIOperation CloseRegistered(IUINode owner, bool playAnimation, CancellationToken cancellationToken)
    {
        return CloseInstanceAsync(owner, async (node, ct) =>
        {
            var record = RequireWindow(node);
            if (!record.Shown)
            {
                await CommitHiddenAsync(node, ct);
                RemoveWindow(node);
                await ReleaseClosedAsync(node);
                return;
            }
            var exit = Describe(node, LifecycleReason.Close, node, null);
            await PrepareChangeAsync(exit, null, ct, playAnimation);
            RemoveWindow(node);
            await FinishCloseAsync(node, () => CompleteChange(exit, node, exit, null, null));
        }, cancellationToken);
    }

    private void RemoveWindow(UINode node)
    {
        if (_windows.Remove(node) && _single.TryGetValue(node.RegisteredType!, out var single) && ReferenceEquals(single, node))
            _single.Remove(node.RegisteredType!);
    }
    protected override void OnChildRemoved(UINode child) { RemoveWindow(child); base.OnChildRemoved(child); }
}

public partial class StackContainerNode : ContainerNode
{
    private readonly List<PresentationSession> _history = new();
    public IReadOnlyList<IUINode> History { get { VerifyAccess(); return Top != null ? Openings.Select(entry => entry.Instance!.Owner).ToArray() : _history.Select(entry => entry.Node.Owner).ToArray(); } }
    public IUINode? Current { get { VerifyAccess(); return CurrentNode?.Owner; } }
    private UINode? CurrentNode => Top?.Instance ?? _history.LastOrDefault()?.Node;
    protected override bool IsPresented(UINode child) => ReferenceEquals(CurrentNode, child);

    public Task<T> PushAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode =>
        OperateOpenAsync("Push", async ct =>
        {
            ct.ThrowIfCancellationRequested();
            if (Context.GetWindowMode<T>() == WindowInstanceMode.Single)
            {
                var index = _history.FindIndex(entry => entry.Node.RegisteredType == typeof(T));
                if (index >= 0)
                {
                    if (args != null) throw new InvalidOperationException("Creation parameters cannot be supplied to an existing single window; update it through its business API.");
                    var existing = _history[index].Node;
                    if (index != _history.Count - 1) await ReturnCoreAsync(index, playAnimation, ct);
                    return (T)existing.Owner;
                }
            }
            var node = await AcquireAsync<T>(args, ct);
            // A lifetime may end the old page while the new resource is loading.
            var previous = CurrentNode;
            var enter = Describe(node, LifecycleReason.Push, previous, node);
            var exit = previous == null ? null : Describe(previous, LifecycleReason.Covered, previous, node);
            try
            {
                await PrepareChangeAsync(exit, enter, ct, playAnimation, TransitionDirection.Forward);
            }
            catch (Exception ex)
            {
                await Context.CleanupAsync(ex, async () => await node.DisposeAsync());
                throw;
            }
            _history.Add(node.Presentation!);
            CompleteChange(enter, previous, exit, node, enter);
            return (T)node.Owner;
        }, cancellationToken);

    public Task PopAsync(bool playAnimation, CancellationToken cancellationToken = default) => OperateBackAsync("Pop", async ct =>
    {
        if (CurrentNode == null) return true;
        await ReturnCoreAsync(_history.Count - 2, playAnimation, ct);
        return true;
    }, cancellationToken);

    internal UIOperation CloseRegistered(IUINode owner, bool playAnimation, CancellationToken cancellationToken)
    {
        return CloseInstanceAsync(owner, async (node, ct) =>
        {
            if (node != CurrentNode) throw new InvalidOperationException("Only the current page can be closed.");
            await ReturnCoreAsync(_history.Count - 2, playAnimation, ct);
        }, cancellationToken);
    }

    public Task PopToAsync(IUINode owner, bool playAnimation = true, CancellationToken cancellationToken = default) => OperateOpeningAsync("PopTo", owner, async (target, ct) =>
    {
        var index = _history.IndexOf(target.Presentation!);
        if (target.Parent != this || target.State != NodeState.Ready || index < 0)
            throw new InvalidOperationException("Target must be a live instance in this stack's history.");
        if (index == _history.Count - 1) return true;
        await ReturnCoreAsync(index, playAnimation, ct, followTarget: true);
        return true;
    }, cancellationToken).AsTask();

    private async Task ReturnCoreAsync(int targetIndex, bool playAnimation, CancellationToken ct, bool followTarget = false)
    {
        var target = targetIndex < 0 ? null : _history[targetIndex];
        var previous = target?.Node;
        UINode current;
        LifecycleContext exit;
        LifecycleContext? enter;
        while (true)
        {
            var source = _history[^1];
            current = source.Node;
            exit = Describe(current, LifecycleReason.Close, current, previous);
            enter = previous == null ? null : Describe(previous, LifecycleReason.Return, current, previous);
            try
            {
                // Drain child writers for the entire range. Only the two
                // endpoints own the transition and can interrupt playback.
                int firstRemoved = target == null ? 0 : _history.IndexOf(target) + 1;
                var departing = _history.Skip(firstRemoved).Reverse().ToArray();
                await PrepareChangeAsync(exit, enter, ct, playAnimation, TransitionDirection.Backward, null, null, departing);
                break;
            }
            catch (OperationCanceledException) when (followTarget && source.Ended && !ct.IsCancellationRequested && !target!.Ended)
            {
                // External removal reveals the next survivor. Keep the original opening and input lock.
                do
                {
                    await source.EndTask!;
                    await Operations.AwaitPreparation(nextFrame: true);
                    ct.ThrowIfCancellationRequested();
                    if (target.Ended) throw;
                    source = _history[^1];
                } while (source.Ended);
                if (source == target) return;
                playAnimation = false;
            }
        }

        // A removed sibling can shift the target or shrink the range. External disposal owns its cleanup.
        int keep = target == null ? 0 : _history.IndexOf(target) + 1;
        var removed = _history.GetRange(keep, _history.Count - keep);
        _history.RemoveRange(keep, removed.Count);
        removed.Reverse();
        foreach (var entry in removed)
            if (!entry.Ended) MarkClosed(entry.Node);
        Exception? first = null;
        try
        {
            CompleteChange(exit, current, exit, previous, enter);
            await WaitForNotificationAsync();
        }
        catch (Exception ex) { Context.Report(ex, "Return completion"); first = ex; }
        foreach (var entry in removed)
        {
            if (entry.Node.State != NodeState.Ready) continue;
            try { await ReleaseClosedAsync(entry.Node, first == null); }
            catch (Exception ex)
            {
                Context.Report(ex, "Return cleanup");
                if (first == null) first = ex; else UIFailure.AddSecondary(first, ex);
            }
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    protected override void OnChildRemoved(UINode child)
    {
        base.OnChildRemoved(child);
        var wasCurrent = CurrentNode == child;
        if (!_history.Remove(child.Presentation!) || !wasCurrent || CurrentNode is not { State: NodeState.Ready } previous) return;
        for (UINode? owner = this; owner != null; owner = owner.Parent)
            if (owner.State == NodeState.Disposing) return;

        // Ordinary pops remove history before disposal. A lifetime ending here
        // exposes the underlying page immediately, preserving any ongoing operation's lock.
        CommitState(() =>
        {
            ApplyPresentation(previous);
            var modalChanged = Context.ReconcileModalInput();
            Context.FocusAfterChange(this, child, previous, null, modalChanged);
        });
        Context.PublishChanges(Describe(previous, LifecycleReason.Return, child, previous));
    }
}

/// <summary>Switcher for existing embedded nodes. Names are ordinal and container-local.</summary>
public class TabContainerNode : ContainerNode
{
    private readonly Dictionary<string, UINode> _items = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, IUINode> Items { get { VerifyAccess(); return _items.ToDictionary(p => p.Key, p => p.Value.Owner, StringComparer.Ordinal); } }
    public string? CurrentName { get { VerifyAccess(); return field; } private set; }
    public IUINode? Current { get { VerifyAccess(); return CurrentNode?.Owner; } }
    private UINode? CurrentNode => CurrentName == null ? null : _items[CurrentName];
    protected override bool IsPresented(UINode child) => ReferenceEquals(CurrentNode, child);

    internal UINode PreparedPage(string name)
    {
        VerifyAccess();
        return _items[name];
    }

    internal void PublishSelection(UINode target)
    {
        CurrentName = target.Name;
    }

    public async Task BindAsync(string name, IUINode owner, IUIElement? embeddedElement = null,
        CancellationToken cancellationToken = default)
    {
        VerifyAccess();
        try
        {
            var node = owner?.Node ?? throw new ArgumentNullException(nameof(owner));
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Tab name is required.", nameof(name));
            // Attach adds the child before it awaits initialization.
            if (_items.ContainsKey(name) || ChildrenCore.Any(child => child.Name == name))
                throw new InvalidOperationException($"Duplicate tab name '{name}'.");
            if (node.State != NodeState.Detached) throw new InvalidOperationException("Tab node is already attached.");
            await node.AttachNestedAsync(this, name, embeddedElement, cancellationToken);
            _items.Add(name, node);
        }
        catch (Exception error) when (!UIFailure.IsCancellation(error, cancellationToken))
        {
            ReportFailure(error, $"Bind tab {name}");
            throw;
        }
    }

    public Task SwitchAsync(string name, bool playAnimation = true, CancellationToken cancellationToken = default) =>
        OperateAsync("SwitchTab", ct => SwitchCoreAsync(name, playAnimation, ct), cancellationToken);

    private async Task<bool> SwitchCoreAsync(string name, bool playAnimation, CancellationToken ct)
    {
        if (!_items.TryGetValue(name, out var next)) throw new KeyNotFoundException($"Tab '{name}' does not exist in '{Name}'.");
        if (ReferenceEquals(CurrentNode, next)) return true;
        var previous = CurrentNode;
        var enter = Describe(next, LifecycleReason.Switch, previous, next);
        var exit = previous == null ? null : Describe(previous, LifecycleReason.Switch, previous, next);
        await PrepareChangeAsync(exit, enter, ct, playAnimation);
        CurrentName = name;
        CompleteChange(enter, previous, exit, next, enter);
        return true;
    }

    public Task HideAsync(bool playAnimation = true, CancellationToken cancellationToken = default) =>
        OperateAsync("HideTab", async ct =>
        {
            var current = CurrentNode;
            if (current == null) return true;
            var exit = Describe(current, LifecycleReason.Hide, current, null);
            await PrepareChangeAsync(exit, null, ct, playAnimation);
            CurrentName = null;
            CompleteChange(exit, current, exit, null, null);
            return true;
        }, cancellationToken);

    protected override void OnChildRemoved(UINode child)
    {
        base.OnChildRemoved(child);
        var name = _items.FirstOrDefault(pair => ReferenceEquals(pair.Value, child)).Key;
        if (name != null) { _items.Remove(name); if (CurrentName == name) CurrentName = null; }
    }
}

/// <summary>Topmost modal owns input; this container owns its configured backdrop displays.</summary>
public partial class ModalContainerNode : ContainerNode
{
    // The opening that owned the control can end while a newer dialog is still open or loading.
    private readonly struct ReturnFocus(object? target, ModalRecord? source)
    {
        internal readonly object? Target = target;
        internal readonly ModalRecord? Source = source;
    }
    private sealed class ModalRecord(ModalContainerNode container, UINode node) : PresentationSession(container, node)
    {
        internal ReturnFocus Focus;
        internal IUIBackdrop? Backdrop;
        // The outcome is shared with result waiters, including failed close attempts.
        public TaskCompletionSource<Exception?>? CloseAttempt;
        internal Task? DialogClose;
    }
    private readonly List<ModalRecord> _modals = new();
    private ReturnFocus _loadingFocus;
    private protected override PresentationSession CreateOpening(UINode node) => new ModalRecord(this, node);
    protected override bool IsPresented(UINode child) =>
        child.Presentation is ModalRecord record && _modals.Contains(record);
    private IUIBackdropFactory? _backdropFactory;
    private bool _backdropDisabled;
    private IUIBackdrop? _sharedBackdrop;
    private bool _backdropLocked;
    private bool _dismissPending;
    internal bool OwnsInputBlock { get; private set; }
    public ModalBackdropMode BackdropMode { get { VerifyAccess(); return field; } private set; } = ModalBackdropMode.Shared;
    public IUIBackdrop? CurrentBackdrop { get { VerifyAccess(); return Top?.Backdrop ?? _modals.LastOrDefault()?.Backdrop; } }
    public IUINode? Current { get { VerifyAccess(); return Top?.Instance ?? CurrentNode?.Owner; } }
    private UINode? CurrentNode => _modals.LastOrDefault()?.Node;
    internal UINode? VisibleTop
    {
        get
        {
            if (!CommittedVisible) return null;
            if (Top != null)
            {
                for (int i = Openings.Count - 1; i >= 0; i--)
                    if (Openings[i].Instance is { State: NodeState.Ready, CommittedVisible: true } view) return view;
            }
            for (var i = _modals.Count - 1; i >= 0; i--)
                if (_modals[i].Node is { State: NodeState.Ready, CommittedVisible: true } top) return top;
            return null;
        }
    }
    internal object? FocusBefore(UINode modal) => modal is WindowViewBase ? null : ((ModalRecord)modal.Presentation!).Focus.Target;
    internal object? BackgroundFocus => _modals.FirstOrDefault()?.Focus.Target;

    public void ConfigureBackdrop(IUIBackdropFactory factory, ModalBackdropMode mode = ModalBackdropMode.Shared)
    {
        if (factory == null)
        {
            var failure = new ArgumentNullException(nameof(factory));
            ReportFailure(failure, "Configure modal backdrop"); throw failure;
        }
        ConfigureBackdropCore(factory, false, mode);
    }
    public void DisableBackdrop() => ConfigureBackdropCore(null, true, BackdropMode);
    public void UseDefaultBackdrop(ModalBackdropMode mode = ModalBackdropMode.Shared) => ConfigureBackdropCore(null, false, mode);
    private void ConfigureBackdropCore(IUIBackdropFactory? factory, bool disabled, ModalBackdropMode mode)
    {
        try
        {
            if (!Enum.IsDefined(typeof(ModalBackdropMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (State != NodeState.Detached) { Context.Host.VerifyAccess(); Context.VerifyMutation(); }
            if (Top != null || Outstanding != 0 || _modals.Count != 0 || HasPendingOperations || _backdropLocked || State is NodeState.Disposing or NodeState.Disposed)
                throw new InvalidOperationException("Configure backdrops before opening modals.");
            _backdropFactory = factory; _backdropDisabled = disabled; BackdropMode = mode;
        }
        catch (Exception ex) { ReportFailure(ex, "Configure modal backdrop"); throw; }
    }

    public async Task<bool> RequestDismissAsync(CancellationToken token = default)
    {
        try
        {
            Context.Host.VerifyAccess(); Context.VerifyMutation(); token.ThrowIfCancellationRequested();
            var node = CurrentNode ?? throw new InvalidOperationException("No modal is available to dismiss.");
            if (Context.InputOwnerNode != node) return false;
            if (_backdropLocked || _dismissPending || !node.IsInteractive) throw new InvalidOperationException("The modal cannot receive a dismiss request now.");
            if (node.DismissRequested == null) return false; // Explicitly non-dismissible business UI.
            _dismissPending = true;
            try { await node.DismissRequested(token); }
            finally { _dismissPending = false; }
            return true;
        }
        catch (Exception ex) when (!UIFailure.IsCancellation(ex, token))
        {
            Context.Report(ex, "Modal dismiss request");
            throw;
        }
    }

    protected override void OnOperationLockChanged(bool locked)
    {
        _backdropLocked = locked;
        // Closing a retained modal only locks its own branch.
        var block = locked && (Context.InputOwnerNode?.Parent == this ||
            _modals.Count == 0 && Context.InputOwnerNode == null && Context.PendingModal == null);
        var staged = !locked && Queue?.DisplayApplied == true;
        if (block != OwnsInputBlock)
        {
            OwnsInputBlock = block;
            if (block) Context.BeginModalInputBlock(); else Context.EndModalInputBlock(apply: !staged);
        }
        if (!staged) UpdateBackdropInput();
    }
    internal void ReleaseInputBlock()
    {
        if (!OwnsInputBlock) return;
        OwnsInputBlock = false;
        Context.EndModalInputBlock();
    }

    internal static IUIBackdrop? BackdropFor(UINode node)
    {
        return (node.Presentation as ModalRecord)?.Backdrop;
    }

    internal void UpdateBackdropInput(bool updateVisibility = true)
    {
        if (Top != null)
        {
            var current = VisibleTop;
            foreach (var entry in Openings)
            {
                if (entry.Backdrop == null) continue;
                if (BackdropMode == ModalBackdropMode.Shared && entry.Instance != current) continue;
                if (updateVisibility) entry.Backdrop.SetVisible(entry.Instance!.IsVisible);
                entry.Backdrop.SetInteractive(entry.Instance == current && CanRouteInput);
            }
            return;
        }
        if (_sharedBackdrop != null)
        {
            if (updateVisibility) _sharedBackdrop.SetVisible(IsVisible && _modals.Any(entry => entry.Node.IsVisible));
            _sharedBackdrop.SetInteractive(!_backdropLocked && CanRouteInput && CurrentBackdrop != null);
            return;
        }
        foreach (var entry in _modals)
        {
            if (updateVisibility) entry.Backdrop?.SetVisible(IsVisible && entry.Node.IsVisible);
            entry.Backdrop?.SetInteractive(!_backdropLocked && CanRouteInput && ReferenceEquals(entry.Backdrop, CurrentBackdrop));
        }
    }
    protected override void OnApplyState() => UpdateBackdropInput();
    private void OrderBackdrops()
    {
        if (BackdropMode == ModalBackdropMode.Shared)
        {
            foreach (var modal in _modals.Where(entry => !ReferenceEquals(entry.Node, CurrentNode))) modal.Node.Element?.BringToFront();
            _sharedBackdrop?.BringToFront(); CurrentNode?.Element?.BringToFront();
        }
        else foreach (var modal in _modals)
        {
            modal.Backdrop?.BringToFront();
            modal.Node.Element?.BringToFront();
        }
    }

    public Task<T> OpenAsync<T>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default) where T : class, IUINode =>
        OpenCoreAsync<T>(args, playAnimation, cancellationToken);
    private Task<T> OpenCoreAsync<T>(object? args, bool playAnimation, CancellationToken cancellationToken, Action<T, ModalRecord>? opened = null) where T : class, IUINode
    {
        ReturnFocus focus = default;
        return OperateOpenAsync("OpenModal", async ct =>
        {
            ct.ThrowIfCancellationRequested();
            if (Context.InputOwnerNode != null && Context.InputOwnerNode.Parent != this)
                throw new InvalidOperationException("Independent modal containers cannot own input simultaneously.");
            if (Context.GetWindowMode<T>() == WindowInstanceMode.Single)
            {
                var index = _modals.FindIndex(entry => entry.Node.RegisteredType == typeof(T));
                if (index >= 0)
                {
                    if (args != null) throw new InvalidOperationException("Creation parameters cannot be supplied to an existing single window; update it through its business API.");
                    var existing = _modals[index];
                    if (index != _modals.Count - 1) await CloseRangeAsync(index + 1, LifecycleReason.Return, playAnimation, ct);
                    opened?.Invoke((T)existing.Node.Owner, existing);
                    return (T)existing.Node.Owner;
                }
            }
            var backdropFactory = _backdropDisabled ? null : _backdropFactory ?? Context.DefaultBackdropFactory;
            _loadingFocus = focus;
            UINode node;
            try { node = await AcquireAsync<T>(args, ct); focus = _loadingFocus; }
            finally { _loadingFocus = default; }
            var previous = CurrentNode;
            var enter = Describe(node, LifecycleReason.Open, previous, node);
            IUIBackdrop? backdrop = null;
            var createdBackdrop = false;
            object? priorOrder = null;
            try
            {
                using var participants = CancellationTokenSource.CreateLinkedTokenSource(ct, node.Lifetime, previous?.Lifetime ?? default);
                backdrop = BackdropMode == ModalBackdropMode.Shared ? _sharedBackdrop : null;
                if (backdrop != null || backdropFactory != null)
                {
                    if (backdrop == null)
                    {
                        backdrop = await backdropFactory!.CreateAsync(Element, () => RequestDismissAsync(), participants.Token)
                            ?? throw new InvalidOperationException("Backdrop factory returned null.");
                        createdBackdrop = true;
                        await ResumeOnFrame();
                        participants.Token.ThrowIfCancellationRequested();
                        backdrop.SetInteractive(false);
                    }
                    else priorOrder = backdrop.CaptureOrder();
                    backdrop.BringToFront();
                    node.Element?.BringToFront();
                }
                participants.Token.ThrowIfCancellationRequested();
                ((ModalRecord)node.Presentation!).Backdrop = backdrop;
                await PrepareChangeAsync(null, enter, participants.Token, playAnimation, TransitionDirection.None,
                    createdBackdrop ? token => backdrop!.ShowAsync(playAnimation, token) : null,
                    createdBackdrop ? () => RestoreBackdrop(backdrop!, true) : null);
                participants.Token.ThrowIfCancellationRequested();
                VerifyActiveForOpen();
                if (Context.InputOwnerNode != null && Context.InputOwnerNode.Parent != this)
                    throw new InvalidOperationException("Another modal container acquired input while this modal was preparing.");
            }
            catch (Exception ex)
            {
                if (backdrop != null)
                {
                    if (createdBackdrop) await Context.CleanupAsync(ex, async () => await backdrop.DisposeAsync());
                    else if (priorOrder != null) await Context.CleanupAsync(ex, () => { RestoreBackdropOrder(backdrop, priorOrder); return Task.CompletedTask; });
                }
                await Context.CleanupAsync(ex, async () => await node.DisposeAsync());
                throw;
            }
            var record = (ModalRecord)node.Presentation!;
            record.Focus = focus;
            _modals.Add(record);
            if (_modals.Count == 1) Context.TrackModal(this, true);
            if (BackdropMode == ModalBackdropMode.Shared && !ReferenceEquals(_sharedBackdrop, backdrop))
            {
                _sharedBackdrop = backdrop;
                // A context default can be configured while an unshaded modal is open.
                foreach (var entry in _modals) entry.Backdrop = backdrop;
            }
            CompleteChange(enter, null, null, node, enter);
            await WaitForNotificationAsync();
            opened?.Invoke((T)node.Owner, record);
            return (T)node.Owner;
        }, cancellationToken, () =>
        {
            if (Outstanding != 0 || Top != null || Context.PendingModal != null || Context.IsModalInputBlocked || (Context.InputOwnerNode != null && Context.InputOwnerNode.Parent != this))
                throw new InvalidOperationException("Another modal container owns input or is preparing a modal operation.");
            VerifyActiveForOpen();
            var source = Context.InputOwnerNode?.Presentation as ModalRecord;
            if (FocusBeforeOperation != null && (source?.Node.Element is not { } scope || !Context.Host.ContainsFocus(scope, FocusBeforeOperation)))
                source = null;
            focus = new ReturnFocus(Context.CaptureModalFocus(FocusBeforeOperation), source);
        });
    }

    internal UIOperation CloseRegistered(IUINode owner, bool playAnimation, CancellationToken cancellationToken)
    {
        return CloseInstanceAsync(owner, async (node, ct) =>
        {
            if (!ReferenceEquals(node, CurrentNode)) throw new InvalidOperationException("Only the current modal can be closed.");
            await CloseRangeAsync(_modals.Count - 1, LifecycleReason.Close, playAnimation, ct);
        }, cancellationToken);
    }

    /// <summary>Close and dispose the top modal, restoring the preceding modal if present.</summary>
    public Task CloseCurrentAsync(bool playAnimation, CancellationToken cancellationToken = default) =>
        OperateBackAsync("CloseModal", async ct =>
        {
            if (CurrentNode == null) throw new InvalidOperationException("Cannot close an empty modal container.");
            await CloseRangeAsync(_modals.Count - 1, LifecycleReason.Close, playAnimation, ct);
            return true;
        }, cancellationToken);

    public Task CloseToAsync(IUINode owner, bool playAnimation = true, CancellationToken cancellationToken = default) =>
        OperateOpeningAsync("CloseToModal", owner, async (target, ct) =>
        {
            var index = _modals.IndexOf((ModalRecord)target.Presentation!);
            if (index < 0 || target.State != NodeState.Ready)
                throw new InvalidOperationException("Target must be a live modal of this container.");
            if (index == _modals.Count - 1) return true;
            await CloseRangeAsync(index + 1, LifecycleReason.Return, playAnimation, ct);
            return true;
        }, cancellationToken, ContainerOperations.Intent.CloseTo).AsTask();

    internal bool Above(PresentationSession target, PresentationSession candidate)
    {
        var index = _modals.FindIndex(item => item == target);
        return index >= 0 && _modals.FindIndex(item => item == candidate) > index;
    }

    internal bool CoversRange(PresentationSession target, List<ContainerOperations.Request> requests)
    {
        for (int i = _modals.Count - 1; i >= 0; i--)
        {
            var record = _modals[i];
            if (record == target) return true;
            if (!requests.Exists(request => request.Target == record)) break;
        }
        return false;
    }

    private async Task CloseRangeAsync(int firstRemoved, LifecycleReason reason, bool playAnimation, CancellationToken token)
    {
        var removed = _modals.Skip(firstRemoved).Reverse().ToArray();
        var current = removed[0].Node;
        var target = firstRemoved == 0 ? null : _modals[firstRemoved - 1].Node;
        var focus = removed[removed.Length - 1].Focus.Target;
        var outcome = new TaskCompletionSource<Exception?>();
        foreach (var entry in removed) entry.CloseAttempt = outcome;
        Exception? failure = null;
        try
        {
            var exit = Describe(current, reason, current, target);
            try
            {
                // Reveal the final destination behind the exiting top, not an intermediate modal.
                using var participants = CancellationTokenSource.CreateLinkedTokenSource(
                    removed.Select(entry => entry.Node.Lifetime).Append(target?.Lifetime ?? default).Append(token).ToArray());
                await Operations.StopChildrenAsync(current, removed);
                participants.Token.ThrowIfCancellationRequested();
                foreach (var entry in removed.Skip(1)) entry.Node.StageVisibility(false);
                UpdateBackdropInput();
                var backdrop = BackdropMode == ModalBackdropMode.PerModal || target == null ? CurrentBackdrop : null;
                await PrepareChangeAsync(exit, null, participants.Token, playAnimation, TransitionDirection.None,
                    backdrop == null ? null : ct => backdrop.HideAsync(playAnimation, ct),
                    backdrop == null ? null : () => RestoreBackdrop(backdrop, false));
                participants.Token.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                foreach (var entry in removed.Skip(1)) await RecoverPresentationAsync(ex, entry.Node);
                if (CurrentBackdrop is { } backdrop)
                    await Context.CleanupAsync(ex, () => { RestoreBackdrop(backdrop, true); return Task.CompletedTask; });
                await Context.CleanupAsync(ex, () => { UpdateBackdropInput(); return Task.CompletedTask; });
                throw;
            }
            // Commit the final history and input owner once. Intermediate modals never activate.
            _modals.RemoveRange(_modals.Count - removed.Length, removed.Length);
            if (_modals.Count == 0) Context.TrackModal(this, false);
            foreach (var entry in removed) { entry.Focus = default; MarkClosed(entry.Node); }
            Exception? first = null;
            foreach (var entry in removed)
                ApplyPresentation(entry.Node);
            try
            {
                CompleteChange(exit, current, exit, null, null,
                    closingModal: ReferenceEquals(Context.InputOwnerNode, current) ? this : null, restoreFocus: focus);
                await WaitForNotificationAsync();
            }
            catch (Exception error)
            {
                Context.Report(error, "Modal return completion");
                if (first == null) first = error;
                else UIFailure.AddSecondary(first, error);
            }
            foreach (var entry in removed)
            {
                try { await ReleaseClosedAsync(entry.Node, first == null); }
                catch (Exception ex)
                {
                    if (entry.Node.Presentation == entry)
                        await Context.CleanupAsync(ex, () => entry.Node.DisposeAsync().AsTask());
                    Context.Report(ex, "Modal return cleanup"); if (first == null) first = ex; else UIFailure.AddSecondary(first, ex); }
                try { await ReleaseBackdropAsync(entry); }
                catch (Exception ex)
                {
                    if (entry.Node.Presentation == entry)
                        await Context.CleanupAsync(ex, () => entry.Node.DisposeAsync().AsTask());
                    Context.Report(ex, "Modal backdrop cleanup"); if (first == null) first = ex; else UIFailure.AddSecondary(first, ex);
                }
            }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
        catch (Exception ex) { failure = ex; throw; }
        finally
        {
            if (failure != null)
                foreach (var record in removed)
                    if (!record.Ended && (failure is OperationCanceledException && token.IsCancellationRequested ||
                        record.Node is not IDialogResult { Settled: true }))
                        record.CloseAttempt = null; // Only a withdrawn close or an unanswered question may retry.
            outcome.SetResult(failure);
        }
    }

    private static async Task AwaitCloseAsync(ModalRecord record)
    {
        var failure = await record.CloseAttempt!.Task;
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private Task CloseDialogOpeningAsync(ModalRecord record, bool playAnimation)
    {
        if (record.CloseAttempt != null && (record.Ended || record.CloseAttempt.Task.IsCompleted))
            return AwaitCloseAsync(record);
        if (record.EndTask != null) return record.EndTask;
        RequireOpening(record.Node, record);
        // Join a live request through the kernel so withdrawing that caller
        // cannot stop playback still required for this specific opening.
        return CloseInstanceAsync(record.Node.Owner, async (node, ct) =>
        {
            if (record.CloseAttempt != null)
            {
                await AwaitCloseAsync(record);
                return;
            }
            if (node == CurrentNode)
            {
                await CloseRangeAsync(_modals.Count - 1, LifecycleReason.Close, playAnimation, ct);
                return;
            }
            // A question can expire under a newer modal. Retire just its own
            // opening in queue order, without playing an exit over the cover.
            var exit = Describe(node, LifecycleReason.Close, node, CurrentNode);
            await PrepareChangeAsync(exit, null, ct, playAnimation: false);
            RemoveRecord(record);
            try { await FinishCloseAsync(node, () => CompleteChange(exit, node, exit, null, null)); }
            catch (Exception error)
            {
                await Context.CleanupAsync(error, () => ReleaseBackdropAsync(record));
                throw;
            }
            await ReleaseBackdropAsync(record);
        }, default).AsTask();
    }

    public async Task<TResult> ShowDialogAsync<T, TResult>(object? args = null, bool playAnimation = true, CancellationToken cancellationToken = default)
        where T : class, IDialogNode<TResult>
    {
        ModalRecord record = null!;
        Task<TResult> waiting = null!;
        var node = await OpenCoreAsync<T>(args, playAnimation, cancellationToken, (owner, sessionRecord) =>
        { record = sessionRecord; waiting = owner.WaitForResultAsync(cancellationToken); });
        try
        {
            await new UIContext.CleanupTask(Context.Host, waiting);
            return waiting.GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Context.Report(error, $"Dialog {node.Name}");
            throw;
        }
        finally
        {
            // Once settled, the framework owns the close, including when the caller
            // cancelled. A failed close must reach the caller before any outcome.
            record.DialogClose ??= FinishDialogAsync(record, playAnimation);
            await new UIContext.CleanupTask(Context.Host, record.DialogClose);
        }
    }

    private async Task FinishDialogAsync(ModalRecord record, bool playAnimation)
    {
        try { await new UIContext.CleanupTask(Context.Host, CloseDialogOpeningAsync(record, playAnimation)); }
        catch (Exception failure)
        {
            if (!record.Ended && record.Node.Presentation == record)
                await Context.CleanupAsync(failure, () => record.Node.DisposeAsync().AsTask());
            throw;
        }
    }

    protected override void OnChildRemoved(UINode child)
    {
        base.OnChildRemoved(child);
        var ownsInput = ReferenceEquals(Context.InputOwnerNode, child);
        if (child.Presentation is not ModalRecord record) return;
        var focus = record.Focus;
        RemoveRecord(record);
        if (ownsInput)
        {
            CommitState(() => Context.ReconcileModalInput(this, focus.Target));
            Context.PublishChanges(new LifecycleContext(child, this, LifecycleReason.Disposal, child, CurrentNode), continueOnFailure: true);
        }
    }

    private void RemoveRecord(ModalRecord record)
    {
        var index = _modals.IndexOf(record);
        if (index >= 0)
        {
            _modals.RemoveAt(index);
            if (index < _modals.Count && _modals[index].Focus.Source == record) _modals[index].Focus = record.Focus;
            if (_loadingFocus.Source == record) _loadingFocus = record.Focus;
            if (_modals.Count == 0) Context.TrackModal(this, false);
        }
        record.Focus = default;
    }

    protected override Task OnChildRemovedAsync(UINode child) =>
        child.Presentation is ModalRecord record ? ReleaseBackdropAsync(record) : Task.CompletedTask;

    private async Task ReleaseBackdropAsync(ModalRecord record)
    {
        var backdrop = record.Backdrop;
        if (backdrop == null) return;
        record.Backdrop = null;
        IUIBackdrop? release = null;
        if (BackdropMode == ModalBackdropMode.PerModal || _modals.Count == 0 && ReferenceEquals(_sharedBackdrop, backdrop))
        {
            release = backdrop;
            if (ReferenceEquals(backdrop, _sharedBackdrop)) _sharedBackdrop = null;
        }
        Exception? first = null;
        try { OrderBackdrops(); UpdateBackdropInput(); }
        catch (Exception ex) { BlockOperations(ex); Context.Report(ex, "Restore remaining backdrops"); first = ex; }
        if (release != null)
        {
            if (first != null) await Context.CleanupAsync(first, async () => await release.DisposeAsync());
            else await new UIContext.CleanupTask(Context.Host, release.DisposeAsync().AsTask());
        }
        if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }
}

internal interface IDialogResult
{
    bool Settled { get; }
    void BeginSession();
    void EndSession();
}

public class DialogNode<TResult> : UINode, IDialogResult, IDialogNode<TResult>
{
    private sealed class Session
    {
        internal readonly TaskCompletionSource<TResult> Result = new();
        // A registered single can have several callers. Check the tokens at
        // acceptance even when the host has not pumped a worker cancellation yet.
        internal List<CancellationToken>? Tokens;
        internal bool Settled => Result.Task.IsCompleted || Tokens?.Exists(static token => token.IsCancellationRequested) == true;
    }

    private Session? _session = new();

    public DialogNode() { }
    protected DialogNode(IUINode owner) : base(owner) { }

    bool IDialogResult.Settled => _session?.Settled != false;

    void IDialogResult.BeginSession()
    {
        _session = new Session();
    }

    void IDialogResult.EndSession()
    {
        var session = _session;
        _session = null;
        session?.Result.TrySetCanceled();
    }

    public void Complete(TResult result)
    {
        try
        {
            Context.Host.VerifyAccess();
            if (_session is not { Settled: false } session) return;
            Context.VerifyMutation();
            if (State != NodeState.Ready || !IsInteractive) throw new InvalidOperationException("Dialog is not active.");
            session.Result.SetResult(result);
        }
        catch (Exception ex) { Context.Report(ex, $"CompleteDialog {Name}"); throw; }
    }

    public async Task<TResult> WaitForResultAsync(CancellationToken token)
    {
        VerifyAccess();
        var session = _session ?? throw new OperationCanceledException("Dialog already closed.");
        if (!token.CanBeCanceled || session.Result.Task.IsCompleted)
            return await session.Result.Task;

        (session.Tokens ??= new()).Add(token);
        using var registration = ((IUIFrameHost)Context.Host).RegisterCancellation(token, () => session.Result.TrySetCanceled(token));
        return await session.Result.Task;
    }
}
