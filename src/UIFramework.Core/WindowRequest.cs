namespace UIFramework;

internal enum WindowAction { Open, Close, Hide, Show, Pop, PopTo, Restore, Expire, CloseAll }

// One record per request, including parameter updates that reuse the opening.
// A loader has no right to apply data just because its opening is still current.
internal sealed partial class WindowRequest
{
    // The dependency scope follows a Prepare delegate across its own awaits. No
    // worker completion runs the kernel, and delivery severs the outgoing edges.
    private static readonly AsyncLocal<WindowRequest?> Preparing = new();
    internal List<UIOperation>? Dependencies;
    internal readonly ContainerNode Owner;
    internal readonly WindowAction Action;
    internal bool ClosingAll => Action == WindowAction.CloseAll;
    internal IUITransition? Transition;
    private WindowChannel? _channel;
    private readonly WindowInstanceMode _mode;
    private readonly bool _withArgs;
    private List<WindowRef>? _removed;
    internal IReadOnlyList<WindowRef>? Removed => _removed;
    internal bool MayRemove => StackReturn || _removed != null || Owner is ModalContainerNode;
    internal bool WaitingForRemoval;
    internal object Key => ClosingAll || Owner is StackContainerNode or ModalContainerNode or EmbeddedTabs ? Owner : (object?)_channel ?? Owner;
    internal UINode? Current => Owner switch
    {
        EmbeddedTabs group => group.Selected?.View,
        StackContainerNode or ModalContainerNode => Owner.Top?.Instance,
        _ when ClosingAll => Owner.Top?.Instance,
        _ => _channel!.Current?.Instance
    };
    internal PageView? Next;
    internal LifecycleReason Reason;
    internal bool Returning => Action == WindowAction.Pop;

    internal bool Leaves(UINode node)
    {
        if (!ClosingAll) return Current == node && Next != node;
        return node.Parent == Owner && node is WindowViewBase && node != Next;
    }
    private bool StackReturn => Action == WindowAction.PopTo && Owner is StackContainerNode;
    internal bool Revoked
    {
        // A preceding close retires the opening normally. Only external loss cancels a live target.
        get => field || StackReturn && (Owner.State != NodeState.Ready ||
            Opening is { Closed: false } && View is { State: not NodeState.Ready });
        set;
    }
    internal WindowRef? Opening;
    internal WindowViewBase? View;
    internal bool NewOpening;
    private readonly string? _path;
    internal object? CacheFactory;
    private readonly Func<WindowChannel, WindowViewBase?, WindowRef>? _factory;
    private readonly Action<WindowRef>? _configure;
    private CancellationTokenSource? _preparation;
    private List<Action>? _apply;
    private IUIResource? _resource;
    private bool _configured, _ended;
    private int _pending;
    private UIKernel.Receipt _wake;
    private Exception? _failure;

    internal WindowRequest(WindowChannel channel, WindowInstanceMode mode, string resource, Func<WindowChannel, WindowViewBase?, WindowRef> factory, Action<WindowRef> configure, bool withArgs)
    {
        _channel = channel;
        _mode = mode;
        Owner = channel.Owner;
        _withArgs = withArgs;
        _path = resource;
        _factory = factory;
        _configure = configure;
    }

    internal void ResolveChannel()
    {
        if (_factory == null) return;
        _channel = Owner.ResolveChannel(_channel!, _mode);
        if (Dialog != null && _mode == WindowInstanceMode.Single)
            Dialog.Owner.ReserveQuestion(Dialog, _channel.ViewType);
    }

    internal bool SameChannel(WindowRequest other)
    {
        if (Owner != other.Owner) return false;
        if (ClosingAll || other.ClosingAll || Owner is not PanelContainerNode || _channel == other._channel) return true;
        return _channel != null && _channel.ViewType == other._channel?.ViewType &&
            (_factory == null || _mode == WindowInstanceMode.Single) &&
            (other._factory == null || other._mode == WindowInstanceMode.Single) &&
            (_factory != null || other._factory != null);
    }

    internal WindowRequest(ContainerNode owner, WindowRef window, WindowAction action)
    {
        _channel = window.Channel;
        Owner = owner;
        Action = action;
        Opening = window;
        View = StackReturn && window.Instance?.State != NodeState.Ready ? null : window.Instance;
    }

    internal WindowRequest(ContainerNode stack, WindowAction action = WindowAction.Pop)
    {
        Owner = stack;
        Action = action;
    }

    private UIContext Context => Owner.Context;
    private CancellationToken LoadToken => (_preparation ??= new CancellationTokenSource()).Token;

    internal void Register<T>(Func<CancellationToken, Task<T>> load, Action<T> apply)
    {
        var previous = Preparing.Value;
        Task<T> task;
        Preparing.Value = this;
        try { task = load(LoadToken) ?? throw new InvalidOperationException("Prepare returned no task."); }
        finally { Preparing.Value = previous; }
        Observe(task);
        (_apply ??= new()).Add(() => apply(task.GetAwaiter().GetResult()));
    }

    internal static void Awaiting(UIOperation result)
    {
        if (Preparing.Value is not { _ended: false } request || result.IsCompleted) return;
        request.Owner.VerifyAccess();
        if (request.Context.Kernel.DependsOn(result, request))
            throw new InvalidOperationException("Circular UI preparation dependency.");
        (request.Dependencies ??= new()).Add(result);
    }

    private void Observe(Task task, bool resource = false)
    {
        if (task.IsCompleted)
        {
            Read(task, resource);
            return;
        }
        _pending++;
        ((IUIFrameHost)Context.Host).Observe(task, () =>
        {
            Context.Host.VerifyAccess();
            Read(task, resource);
            if (--_pending == 0 || _failure != null)
            {
                if (!_ended) _wake.Complete(_failure);
            }
        });
    }

    private void Read(Task task, bool resource)
    {
        try
        {
            if (task == _backdrop)
            {
                var mask = _backdrop.GetAwaiter().GetResult() ?? throw new InvalidOperationException("Missing backdrop.");
                if (!_ended)
                {
                    Opening!.Backdrop = mask;
                    return;
                }
                var release = mask.DisposeAsync().AsTask();
                if (release.IsCompleted) release.GetAwaiter().GetResult();
                else ((IUIFrameHost)Context.Host).Observe(release, () => Read(release, false));
            }
            else if (!resource) task.GetAwaiter().GetResult();
            else
            {
                var loaded = ((Task<IUIResource>)task).GetAwaiter().GetResult()
                    ?? throw new InvalidOperationException("Loader returned no resource.");
                if (_ended) loaded.Dispose();
                else _resource = loaded;
            }
        }
        catch (Exception error)
        {
            if ((_ended || Revoked) && error is OperationCanceledException) return;
            if (_failure == null) _failure = error;
            else UIFailure.AddSecondary(_failure, error);
            Context.Report(error, "Window preparation");
        }
    }

    private void Check(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Revoked) throw new OperationCanceledException();
        if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failure).Throw();
        if (!Valid) throw new ObjectDisposedException("Window");
    }

    internal bool Valid
    {
        get
        {
            if (Context.Root.State != NodeState.Ready || Owner.State != NodeState.Ready || Owner.IsCached) return false;
            if (_pages != null)
            {
                foreach (var page in _pages)
                    if (page.View?.State is NodeState.Disposing or NodeState.Disposed) return false;
            }
            if (!StackReturn && _source != null && _source.State != NodeState.Ready) return false;
            if (Next != null && Next.State != NodeState.Ready) return false;
            if (Owner is EmbeddedTabs tabs)
                return !Revoked && _parent is { Published: true } && tabs.ParentView.Window == _parent.Instance &&
                    (_page?.View == null || _page.View.State is NodeState.Ready or NodeState.Initializing);
            if (Opening != null && (View is not { State: NodeState.Ready } || Opening.Instance != View ||
                (NewOpening ? _channel!.Current != null : _channel!.Current != Opening))) return false;
            if (_removed != null)
            {
                for (int i = 0; i < _removed.Count; i++)
                    if (!_removed[i].Published || _removed[i].Instance?.State != NodeState.Ready) return false;
            }
            return true;
        }
    }

    private void ResolveReturn(WindowRef? target)
    {
        var history = Owner.Openings;
        int keep = target == null ? Math.Max(0, history.Count - 1) : history.IndexOf(target) + 1;
        if (target != null && keep == 0) throw new InvalidOperationException("Opening is no longer in this stack.");
        // Never borrow the direct return effect from an expired dialog.
        while (keep > 0 && history[keep - 1].Dialog?.Expired == true)
            keep--;
        Next = keep == 0 ? null : history[keep - 1].Instance;
        Reason = Next == Current ? LifecycleReason.Show : LifecycleReason.Return;
        for (int i = history.Count - 1; i >= keep; i--)
            (_removed ??= new()).Add(history[i]);
    }

    // All removals share the same writer barrier. Keep the explicit return
    // entries across waits, but resolve expiry again after cancellation callbacks.
    internal UIOperation? CheckRemovals()
    {
        // The return keeps its original destination. Check live children now,
        // but leave the surviving removal list to publication after all writes.
        if (StackReturn) return RevokeChildren();
        bool modal = Owner is ModalContainerNode;
        int returning = _removed?.Count ?? 0;
        UIOperation? pending = null;
        bool again;
        do
        {
            var destination = modal ? ResolveModal(returning) : null;
            again = false;
            if (_removed != null)
            {
                foreach (var entry in _removed)
                {
                    pending = Context.Kernel.CancelPages(entry.Instance!, out bool revoked) ?? pending;
                    again |= revoked;
                }
            }
            if (!modal) return pending;
            if (pending == null)
            {
                Destination = destination;
                Next = destination?.Instance;
                return null;
            }
            _removed!.RemoveRange(returning, _removed.Count - returning);
        } while (again);
        return pending;
    }

    internal bool Advance(UIKernel.Receipt wake, CancellationToken token)
    {
        _wake = wake;
        Check(token);
        if (_recipe == null)
        {
            if (!PrepareWindow(token)) return false;
            _recipe = Choose(token);
            if (_recipe == null || _recipe is InstantTransition) return true;
            if (Next is { IsVisible: false } && Owner.IsVisible)
                PreparePresentation(Next, _configured && _withArgs ? View : null);
        }
        else
        {
            // A visible-row receipt can arrive before the next normal binding flush.
            foreach (var presentation in _presentations!) presentation.RefreshPending();
        }
        return MeasurePresentation(token);
    }

    private bool PrepareWindow(CancellationToken token)
    {
        if (Owner is EmbeddedTabs tabs) return AdvanceTab(tabs, token);
        if (Action == WindowAction.CloseAll)
        {
            Reason = LifecycleReason.Close;
            return true;
        }
        if (Action == WindowAction.Restore)
        {
            Next = Owner.Top?.Instance;
            Reason = Next?.IsVisible == false ? LifecycleReason.Return : LifecycleReason.Show;
            return true;
        }
        if (Action != WindowAction.Open)
        {
            if (Action == WindowAction.Expire) return true;
            if (StackReturn)
            {
                // Keep the exact destination. Covered pages can disappear during playback.
                Next = View;
                Reason = View!.IsVisible ? LifecycleReason.Show : LifecycleReason.Return;
                return true;
            }
            if (Owner is StackContainerNode or ModalContainerNode)
            {
                if (Action == WindowAction.Close && Opening != Owner.Top)
                    throw new InvalidOperationException("Only the top opening can close itself.");
                if (Owner is ModalContainerNode && Owner.Top == null)
                    throw new InvalidOperationException("Cannot close an empty modal container.");
                ResolveReturn(Action == WindowAction.PopTo ? Opening : null);
            }
            else if (Action == WindowAction.Close)
            {
                _removed = new() { Opening! };
                Reason = LifecycleReason.Close;
            }
            else if (Action == WindowAction.Hide) Reason = LifecycleReason.Hide;
            else
            {
                Next = View;
                Reason = View!.IsVisible ? LifecycleReason.Show : LifecycleReason.Open;
            }
            return true;
        }
        if (Opening == null)
        {
            if (_channel!.Current is { } current)
            {
                if (Owner is ModalContainerNode && (_withArgs || Owner.Top != current))
                    throw new InvalidOperationException("A modal already owns this opening. Use CloseToAsync for a covered modal.");
                if (Owner is StackContainerNode && _withArgs)
                    throw new InvalidOperationException("Cannot replace arguments of an existing stack entry.");
                Opening = current;
                View = current.Instance;
            }
            else
            {
                var cached = _resource == null && CacheFactory != null
                    ? (WindowViewBase?)Context.TakeCached(_channel.ViewType, _path, CacheFactory, _mode)
                    : null;
                if (cached == null && _resource == null)
                {
                    Observe(Context.Loader.LoadAsync(_path!, LoadToken), resource: true);
                    Check(token);
                    if (_pending != 0) return false;
                }
                Opening = _factory!(_channel, cached);
                var view = Opening.Instance ?? throw new InvalidOperationException("Factory returned no view.");
                if (cached == null && view.State != NodeState.Detached) throw new InvalidOperationException("Expected a fresh view.");
                View = view;
                NewOpening = true;
                if (cached != null) cached.ReuseIn(Owner);
                else
                {
                    var element = _resource!.Instantiate(Owner.Element);
                    view.CacheFactory = CacheFactory;
                    view.CacheInstanceMode = _mode;
                    view.RegisteredType = _channel.ViewType;
                    view.CacheMode = _channel.Cache;
                    view.ResourceLease = new UIResourceLease(Context, _resource, _resource.Dispose);
                    _resource = null;
                    Observe(view.AttachAsync(Owner, _path!, element, LoadToken, initiallyVisible: false));
                    if (_pending != 0) return false;
                    Check(token);
                }
            }
        }
        if (!_configured)
        {
            if (NewOpening)
            {
                if (Owner is ModalContainerNode modal)
                {
                    Opening.Dialog = Dialog;
                    if (Dialog != null) Dialog.Opening = Opening;
                    if (!PrepareBackdrop(modal, token)) return false;
                }
                View!.Begin(Opening);
            }
            _configured = true;
            View!.Preparing = this;
            try
            {
                _configure!(Opening);
                if (NewOpening)
                {
                    View.Open();
                    IncludeChildren(View);
                }
            }
            finally { View.Preparing = null; }
        }
        if (!FinishPreparation(token)) return false;
        Next = View;
        if (Owner is StackContainerNode)
        {
            if (NewOpening) Reason = LifecycleReason.Push;
            else ResolveReturn(Opening);
        }
        else Reason = NewOpening || !View!.IsVisible ? LifecycleReason.Open : LifecycleReason.Show;
        return true;
    }

    internal void MoveCachedDisplays(UIKernel kernel)
    {
        if (StackReturn)
        {
            var history = Owner.Openings;
            for (int i = history.Count - 1; i >= 0 && history[i] != Opening; i--)
                kernel.MoveToCache(history[i].Instance);
        }
        else if (_removed != null)
        {
            foreach (var entry in _removed)
                kernel.MoveToCache(entry.Instance);
        }
    }

    internal void Publish(long order)
    {
        if (_pages != null)
        {
            foreach (var page in _pages)
            {
                page.View!.Opened = true;
                if (page != _page) page.Group.Selected = page;
            }
        }
        if (Owner is EmbeddedTabs group) group.Selected = _page;
        if (StackReturn)
        {
            // Snapshot surviving entries only after the whole batch's native writes succeeded.
            var history = Owner.Openings;
            for (int i = history.Count - 1; i >= 0 && history[i] != Opening; i--)
            {
                var entry = history[i];
                if (entry.Instance!.State == NodeState.Ready)
                    (_removed ??= new()).Add(entry);
                else
                {
                    // Unpublish the singleton now. Its ongoing disposal owns OnClose and release.
                    entry.Closed = true;
                    Owner.RemoveOpening(entry);
                }
            }
        }
        RemoveOpenings();
        if (_removed != null)
        {
            foreach (var entry in _removed)
                if (entry.Instance!.CacheMode == NodeCacheMode.KeepAlive)
                    entry.Evicted = (WindowViewBase?)Context.StoreCached(entry.Instance);
        }
        if (NewOpening)
        {
            _channel!.Current = Opening;
            Opening!.Published = true;
            Opening.Order = order;
            Opening.From = _from;
            Opening.ReturnTransition = Transition;
            var index = Owner.Openings.Count;
            while (index != 0 && Owner.Openings[index - 1].Order > order) index--;
            Owner.Openings.Insert(index, Opening);
        }
        if (_configured) View!.FinishArgs(true);
    }

    private void RemoveOpenings()
    {
        if (_removed == null) return;
        foreach (var entry in _removed)
        {
            if (Owner is ModalContainerNode { BackdropMode: ModalBackdropMode.Shared } &&
                (Destination != null || entry != Owner.Openings[0])) entry.Backdrop = null;
            entry.Closed = true;
            Owner.RemoveOpening(entry);
        }
    }

    internal void NotifyArguments()
    {
        if (_configured && (NewOpening || _withArgs)) View!.NotifyArguments();
        FinishPresentation(true);
    }

    internal void NotifyClose()
    {
        if (_removed == null) return;
        foreach (var entry in _removed)
            entry.Instance!.End(true);
    }

    private async ValueTask ReleaseRemoved(bool discard = false)
    {
        Exception? failure = null;
        void Record(Exception error)
        {
            if (failure == null) failure = error;
            else UIFailure.AddSecondary(failure, error);
        }

        if (discard)
        {
            // A failed expiry rolled back native visibility. Hide the entire set
            // before any disposal can delay the remaining dialogs.
            foreach (var entry in _removed!)
            {
                try { entry.Instance!.SetLocalState(false, false); }
                catch (Exception error) { Record(error); }
                try { entry.Backdrop?.SetVisible(false); }
                catch (Exception error) { Record(error); }
            }
            NotifyClose();
        }
        foreach (var entry in _removed!)
        {
            try
            {
                var release = discard || entry.Instance!.CacheMode == NodeCacheMode.None
                    ? entry.Instance!.DisposeAsync()
                    : entry.Evicted?.Evict() ?? default;
                entry.Evicted = null;
                if (release.IsCompleted) release.GetAwaiter().GetResult();
                else await new UIContext.CleanupTask(Context.Host, release.AsTask());
            }
            catch (Exception error) { Record(error); }
            if (entry.Backdrop != null)
            {
                try { await new UIContext.CleanupTask(Context.Host, ReleaseBackdrop(entry).AsTask()); }
                catch (Exception error) { Record(error); }
            }
            entry.Detach();
        }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal void CancelPreparation()
    {
        if (_preparation == null || _preparation.IsCancellationRequested) return;
        try { _preparation.Cancel(); }
        catch (Exception error) { Context.Report(error, "Cancel window preparation"); }
    }

    internal void RollbackArguments()
    {
        if (!_configured) return;
        View!.FinishArgs(false);
        _configured = false;
    }

    internal void EndPreparation(bool published)
    {
        _ended = true;
        Dependencies = null;
        _wake = default;
        _apply = null;
        if (!published) FinishPresentation(false);
    }

    internal ValueTask Cleanup(bool published)
    {
        EndPreparation(published);
        if (!published) RollbackArguments();
        if (!published && NewOpening) View!.End(false);
        if (!published && NewOpening) Opening!.Detach();
        if (_preparation != null)
        {
            if (!published) CancelPreparation();
            _preparation.Dispose();
        }
        _resource?.Dispose();
        if (published && NewOpening) View!.CacheReuse = false;
        if (published && _removed != null) return ReleaseRemoved();
        if (!published && NewOpening && _backdrop != null && Opening!.Backdrop != null) return AbortModal();
        if (!published && Action == WindowAction.Expire && _removed != null)
        {
            // Claim the whole expired set before cleanup can yield to another expiry.
            // Failed native writes make these instances unsafe to cache.
            RemoveOpenings();
            return ReleaseRemoved(discard: true);
        }
        if (!published && Action == WindowAction.Close && Opening is { Published: true, Dialog.Settled: true })
        {
            // A committed answer cannot be retried. Retire the unresponsive native
            // window after rollback and report the original write failure at delivery.
            Dialog = Opening.Dialog;
            Opening.Dialog = null;
            return View!.DisposeAsync();
        }
        return !published && NewOpening && View!.State != NodeState.Detached
            ? View.DisposeAsync() : default;
    }
}
