using System.Runtime.ExceptionServices;

namespace UIFramework;

// Only the adapter registers callbacks on tokens that may be cancelled by workers.
// The supplied wake action must run on the UI thread.
public interface IUIFrameHost
{
    UIFrameClock Clock { get; }
    void Observe(Task task, Action completed);
    CancellationTokenRegistration RegisterCancellation(CancellationToken token, Action wake);
}

// Embedded pages and typed windows share a single commit and delivery boundary.
// The host owns frame advancement and hands off all external signals before calling Core.
internal sealed partial class UIKernel(UIContext ui)
{
    internal enum Wait { None, Preparation, Playback, Cleanup, Cancellation }

    internal readonly struct Receipt(UIKernel kernel, int index, long generation, Wait wait)
    {
        internal void Complete(Exception? error = null)
        {
            kernel.Receive(index, generation, wait, error);
        }

        // A sample is synchronous work in the current batch, not an external receipt.
        internal void ProgressReady()
        {
            var slot = kernel._slots[index];
            if (slot.Order != generation || slot.Runnable) return;
            slot.Runnable = true;
            kernel._batch.Add(slot);
        }

        internal void Wake()
        {
            Complete();
        }
    }

    private sealed class Slot(int index)
    {
        internal readonly int Index = index;
        // The monotonically increasing acceptance order also identifies this slot generation.
        internal long Order;
        internal int ChangeStart, ChangeEnd;
        internal object Key = null!;
        internal WindowRequest? Window, Retarget;
        internal NodeCommand? Node;
        internal TabContainerNode Tabs => (TabContainerNode)Key;
        internal UINode? Current => Window == null ? Tabs.Current?.Node : Window.Current;
        internal UINode Target = null!;
        internal UIOperation Result = null!;
        internal Slot? Previous, Next;
        internal Wait Waiting;
        internal CancellationToken Token;
        internal CancellationTokenRegistration Registration;
        internal Action<Receipt>? Prepare, Cleanup;
        internal CloseRequest? Closures, LastClosure;
        internal bool Started, CancellationPending;
        internal UINode? Protected;
        internal ExceptionDispatchInfo? Failure;
        internal bool Runnable, Published, Enabled, Abandoned;
        internal void Clear()
        {
            Prepare = null;
            Closures = LastClosure = null;
            Started = CancellationPending = false;
            Protected = null;
            Key = null!;
            Window = Retarget = null;
            Node = null;
            Target = null!;
            Result = null!;
            Previous = Next = null;
            Token = default;
            Registration = default;
            Cleanup = null;
            Failure = null;
            Runnable = Published = Enabled = Abandoned = false;
            Waiting = Wait.None;
            Order = 0;
        }
    }

    private readonly struct Change(Slot slot, ContainerNode parent, UINode? old, UINode? next, LifecycleReason reason, UINode? inputOwner, bool nested = false, bool active = true, bool removal = false)
    {
        internal readonly bool Nested = nested, Removal = removal;
        internal readonly Slot Slot = slot;
        internal readonly UINode? Old = old, Next = next;
        internal readonly bool WasVisible = old?.IsVisible == true;
        internal readonly bool WasActive = old?.IsActive == true;
        internal readonly bool Visible = next != null && (nested || parent.IsVisible);
        internal readonly bool Active = next != null && (nested ? active : parent.CanActivate) && UIContext.AllowsInput(next, inputOwner);
        internal readonly LifecycleContext? Exit = old == null ? null : new(old, parent, reason, old, next);
        internal readonly LifecycleContext? Enter = next == null || reason == LifecycleReason.Show ? null : new(next, parent, reason, old, next);
    }

    private readonly struct Write(IUIElement element, bool input, bool previous, object? order = null)
    {
        internal void Apply(bool restore)
        {
            var value = restore ? previous : !previous;
            if (order != null)
            {
                if (restore) element.RestoreOrder(order);
                else element.BringToFront();
            }
            else if (input) element.SetInteractive(value);
            else element.SetVisible(value);
        }
    }

    private List<(int Index, long Order, Wait Wait, Exception? Error, object? Cancel)> _incoming = new(), _collected = new();
    private readonly List<Slot> _slots = new();
    private readonly Stack<Slot> _free = new();
    private readonly Dictionary<object, (Slot Head, Slot Tail)> _queues = new();
    private List<Slot> _pending = new(), _requests = new();
    private List<Slot> _ready = new(), _batch = new();
    private readonly List<TransitionSystem> _systems = new();
    private readonly List<Change> _changes = new();
    private readonly List<Write> _writes = new();
    private readonly List<(IUIElementHierarchy Display, IUIElement? Parent, object Order)> _cacheMoves = new();
    private readonly List<WindowRef> _laterPanels = new();
    private readonly List<Slot> _finished = new();
    private readonly List<UIOperation> _delivery = new();
    private long _order, _lastPanelOrder;
    private bool _running;
    private TaskCompletionSource<bool>? _shutdown;
    internal bool Publishing { get { ui.Host.VerifyAccess(); return field; } private set; }
    private ExceptionDispatchInfo? _stop;
    internal bool Stopped
    {
        get
        {
            ui.Host.VerifyAccess();
            return _stop != null;
        }
    }

    internal UIOperation SwitchAsync(TabContainerNode tabs, string name, CancellationToken token = default,
        Action<Receipt>? prepare = null, Action<Receipt>? cleanup = null)
    {
        ui.Host.VerifyAccess();
        ui.VerifyStructure();
        if (prepare != null && token.CanBeCanceled && ui.Host is not IUIFrameHost)
            throw new InvalidOperationException("Suspended cancellation requires a UI host handoff.");
        var target = tabs.PreparedPage(name);
        if (tabs.Context != ui || tabs.HasPendingOperations || tabs.Current?.Node is not { } old ||
            !Available(tabs, old, target))
            throw new InvalidOperationException("Expected prepared embedded tabs in this context.");

        var slot = Rent(new UIOperation(), token);
        slot.Key = tabs;
        slot.Target = target;
        slot.Prepare = prepare;
        slot.Cleanup = cleanup;
        _pending.Add(slot);
        return slot.Result;
    }

    internal void Enqueue(WindowRequest request, UIOperation result, CancellationToken token)
    {
        ui.Host.VerifyAccess();
        var slot = Rent(result, token);
        slot.Window = request;
        _pending.Add(slot);
    }

    private Slot Rent(UIOperation result, CancellationToken token)
    {
        var slot = _free.Count == 0 ? new Slot(_slots.Count) : _free.Pop();
        if (slot.Index == _slots.Count) _slots.Add(slot);
        slot.Order = ++_order;
        slot.Result = result;
        slot.Closures = slot.LastClosure = result as CloseRequest;
        slot.Token = token;
        return slot;
    }

    // Only an already collected answer, expiry or queued invitation can start
    // an internal operation in this batch. Public calls always enter _pending.
    internal void AdmitWindow(WindowRequest request, UIOperation result, CancellationToken token)
    {
        var slot = Rent(result, token);
        slot.Window = request;
        Admit(slot);
    }

    private void Admit(Slot slot)
    {
        if (slot.Window is { } request)
        {
            var modal = request.Owner as ModalContainerNode;
            if (request.Dialog is { WaitForIdle: true } question)
            {
                if (question.Token.IsCancellationRequested)
                {
                    question.Finish(null, _delivery);
                    Recycle(slot);
                    return;
                }
                question.WaitForIdle = false;
                if (modal!.MustQueue)
                {
                    modal.QueueQuestion(question, request);
                    Recycle(slot);
                    return;
                }
            }
            if (slot.Result is CloseRequest close)
            {
                if (Join(slot, close)) return;
                slot.Token = default;
                WatchClose(slot, close);
            }
            if (modal != null) modal.Outstanding++;
            if (!slot.Token.IsCancellationRequested)
            {
                try
                {
                    if (request.Owner is EmbeddedTabs tabs && (!tabs.IsVisible || IsExiting(tabs.ParentView)))
                        throw new InvalidOperationException("Only an open, visible page can switch tabs.");
                    if (request.Opening is { } target && target.Owner != request.Owner.OpeningOwner)
                        throw new InvalidOperationException("Expected a live opening in this container.");
                    if (request.Action is WindowAction.Hide or WindowAction.Show && request.Owner is StackContainerNode or ModalContainerNode)
                        throw new InvalidOperationException("Only panel windows can be shown or hidden independently.");
                    request.ResolveChannel();
                    if (request.ClosingAll) SupersedeOpens(request.Owner);
                }
                catch (Exception error)
                {
                    Fail(slot, error);
                    _finished.Add(slot);
                    return;
                }
            }
            slot.Key = request.Key;
        }
        if (_queues.TryGetValue(slot.Key, out var queue))
        {
            slot.Previous = queue.Tail;
            queue.Tail.Next = slot;
            _queues[slot.Key] = (queue.Head, slot);
            if (slot.Token.CanBeCanceled) WatchCancellation(slot);
        }
        else
        {
            _queues.Add(slot.Key, (slot, slot));
            Schedule(slot);
        }
    }

    private void Start(Slot slot)
    {
        if (slot.Node != null) return;
        if (slot.Started || slot.Failure != null || slot.Token.IsCancellationRequested) return;
        slot.Started = true;
        try
        {
            if (slot.Window is { } request)
            {
                if (request.Owner is not EmbeddedTabs && IsDeparting(request.Owner)) request.Revoked = true;
                if (request.Revoked || request is { Action: WindowAction.Close, Opening.Closed: true }) return;
                if (request.Owner.State != NodeState.Ready || request.Owner.IsCached)
                    throw new InvalidOperationException("Unavailable window container.");
                if (request.Opening is { } opening && (!opening.Published || opening.Channel?.Owner != request.Owner || request.View == null))
                    throw new InvalidOperationException("Expected a live opening in this container.");
                if (request.Owner is EmbeddedTabs tabs && (!tabs.IsVisible || IsExiting(tabs.ParentView)))
                    throw new InvalidOperationException("Only an open, visible page can switch tabs.");
                if (request.Owner is ModalContainerNode modal) ReserveModal(slot, modal);
                if (request.Action == WindowAction.Expire) return;
                request.RevokeChildren();
            }
            else if (slot.Current is not { } current || !Available(slot.Tabs, current, slot.Target))
                throw new ObjectDisposedException(slot.Target.Name);
            if (slot.Window is { ClosingAll: true, Owner: PanelContainerNode, Removed: { } panels })
            {
                foreach (var panel in panels)
                    if (panel.Instance?.LocallyVisible == true) ProtectInput(slot, panel.Instance);
            }
            else if (slot.Current is { } old) ProtectInput(slot, old);
            if (slot.Prepare != null)
            {
                BeginWait(slot, Wait.Preparation, slot.Prepare);
                slot.Prepare = null;
            }
        }
        catch (Exception error) { Fail(slot, error); }
    }

    private static void ProtectInput(Slot slot, UINode node)
    {
        slot.Protected = node;
        var disable = node.CanRouteInput;
        node.ProtectInput(true);
        // A retained page remains visible while covered. Its native children
        // must observe the same lock as their parent until publication.
        if (disable) node.ApplyInput();
    }

    private void Recycle(Slot slot)
    {
        slot.Clear();
        _free.Push(slot);
    }

    internal bool DependsOn(UIOperation result, WindowRequest source)
    {
        if (result.IsCompleted) return false;
        if (source.Owner is ModalContainerNode modal && modal.WaitingForIdle(result)) return true;
        foreach (var pending in _pending)
        {
            if (pending.Result != result && pending.Window?.Dialog?.Result != result) continue;
            if (pending.Window?.SameChannel(source) == true) return true;
            if (pending.Window != null)
            {
                foreach (var queue in _queues.Values)
                    if (queue.Head.Window is { Dependencies: { } dependencies } head && pending.Window.SameChannel(head))
                        foreach (var dependency in dependencies)
                            if (DependsOn(dependency, source)) return true;
            }
            return false;
        }
        foreach (var queue in _queues.Values)
        {
            for (var slot = queue.Head; slot != null; slot = slot.Next)
            {
                if (slot.Result != result && slot.Window?.Dialog?.Result != result && !ContainsClose(slot, result)) continue;
                if (queue.Head.Window == source) return true;
                if (queue.Head.Window?.Dependencies is { } waits)
                {
                    foreach (var wait in waits)
                        if (DependsOn(wait, source)) return true;
                }
                return false;
            }
        }
        return false;
    }

    private static bool Available(TabContainerNode tabs, UINode old, UINode target)
    {
        for (UINode? node = tabs; node != null; node = node.Parent)
            if (node.State != NodeState.Ready || node.Cached) return false;
        return old.State == NodeState.Ready && target.State == NodeState.Ready &&
            old.Parent == tabs && target.Parent == tabs &&
            old.ChildrenCore.Count == 0 && target.ChildrenCore.Count == 0;
    }

    private void BeginWait(Slot slot, Wait wait, Action<Receipt> start)
    {
        slot.Waiting = wait;
        try
        {
            if (wait == Wait.Preparation && slot.Token.CanBeCanceled)
            {
                var wake = new Receipt(this, slot.Index, slot.Order, Wait.Cancellation);
                slot.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(slot.Token, wake.Wake);
            }
            start(new Receipt(this, slot.Index, slot.Order, wait));
        }
        catch (Exception error)
        {
            slot.Waiting = Wait.None;
            Fail(slot, error);
        }
    }

    private void Schedule(Slot slot)
    {
        if (slot.Runnable || _queues[slot.Key].Head != slot) return;
        if (!slot.Token.IsCancellationRequested &&
            (slot.Window?.Owner is PanelContainerNode panel && BlockedByPanelOrder(slot, panel) ||
             slot.Window is { Owner: ModalContainerNode modal, Action: WindowAction.Open } &&
             modal.Queue?.HasEarlierClear(slot.Order) == true))
        {
            WatchCancellation(slot);
            return;
        }
        if (slot.Waiting == Wait.Preparation && !slot.Token.IsCancellationRequested && !Stopped &&
            (slot.Window != null || slot.Target.State == NodeState.Ready && slot.Tabs.Current != null)) return;
        slot.Runnable = true;
        _ready.Add(slot);
    }

    internal bool IsExiting(PageView page)
    {
        while (page.Parent is EmbeddedTabs tabs)
        {
            if (_queues.TryGetValue(tabs, out var queue) && queue.Head.Window?.IsExiting(page) == true) return true;
            page = tabs.ParentView;
        }
        if (page.Parent is PanelContainerNode panel && _queues.TryGetValue(panel, out var batch) &&
            batch.Head.Window!.IsExiting(page)) return true;
        object key = page.Parent is StackContainerNode or ModalContainerNode ? page.Parent : page.Window.Self.Channel!;
        return _queues.TryGetValue(key, out var window) && window.Head.Window?.IsExiting(page) == true;
    }

    internal bool IsDeparting(UINode owner)
    {
        for (UINode? node = owner; node != null; node = node.Parent)
        {
            if (ContainerOperations.Departing(node)) return true;
            if (node is PageView page && page.Window.Opening is { Published: true, Closed: false } && IsExiting(page))
                return true;
        }
        return false;
    }

    internal UIOperation? CancelPages(UINode parent)
    {
        return CancelPages(parent, out _);
    }

    internal UIOperation? CancelPages(UINode parent, out bool revoked, ContainerOperations.Request? request = null)
    {
        var pending = CancelWindows(parent, out revoked);
        return ContainerOperations.StopDescendants(parent, request, ref revoked) ?? pending;
    }

    private UIOperation? CancelWindows(UINode parent, out bool revoked)
    {
        revoked = false;
        if (parent.ChildrenCore.Count == 0 && parent is not ContainerNode) return null;
        UIOperation? pending = null;
        List<WindowRequest>? cancel = null;
        foreach (var queue in _queues.Values)
        {
            if (queue.Head.Window is not { } window || !UIContext.IsWithin(window.Owner, parent)) continue;
            var first = !window.Revoked;
            // Cancelling preparation can expire another page. Recheck the batch after
            // the first cancellation, then wait only for writers still rolling back.
            if (first || window.Playing || window.Previewing)
                pending = queue.Head.Closures ?? queue.Head.Result;
            if (first) (cancel ??= new()).Add(window);
            for (var slot = queue.Head; slot != null; slot = slot.Next)
                slot.Window!.Revoked = true;
            if (!first || queue.Head.Waiting is not (Wait.Preparation or Wait.Playback)) continue;
            if (queue.Head.Waiting == Wait.Preparation) queue.Head.Waiting = Wait.None;
            Schedule(queue.Head);
        }
        // Token callbacks can enqueue other work. Mark every affected request first.
        if (cancel != null)
        {
            revoked = true;
            foreach (var request in cancel)
            {
                request.CancelPlayback();
                request.CancelPreparation();
            }
        }
        return pending;
    }

    internal void Invalidate(UINode node)
    {
        ui.Host.VerifyAccess();
        if (node is WindowViewBase window) CancelWindows(window, out _);
        if (node is PageView or ContainerNode)
        {
            foreach (var pair in _queues.Values)
            {
                var head = pair.Head;
                if (head.Window is { } request && request.Uses(node) &&
                    head.Waiting is Wait.Preparation or Wait.Playback)
                {
                    if (head.Waiting == Wait.Preparation) head.Waiting = Wait.None;
                    else request.PlaybackInvalid = true;
                    Schedule(head);
                }
            }
        }
        if (node.Parent is TabContainerNode tabs && _queues.TryGetValue(tabs, out var queue) &&
            (queue.Head.Target == node || tabs.Current?.Node == node) && queue.Head.Waiting == Wait.Preparation)
        {
            queue.Head.Waiting = Wait.None;
            Schedule(queue.Head);
        }
    }

    internal void Track(TransitionSystem system)
    {
        if (system.ActiveCount == 1 && !_systems.Contains(system)) _systems.Add(system);
    }

    internal void Untrack(TransitionSystem system)
    {
        _systems.Remove(system);
    }

    private void Sample(float deltaSeconds)
    {
        int count = 0;
        for (int i = 0; i < _systems.Count; i++)
        {
            var system = _systems[i];
            system.Advance(deltaSeconds);
            if (system.ActiveCount != 0) _systems[count++] = system;
        }
        _systems.RemoveRange(count, _systems.Count - count);
    }

    internal void OnFrame(float deltaSeconds)
    {
        Advance(deltaSeconds: deltaSeconds);
    }

    partial void CollectRegistered();
    partial void AdvanceRegistered(long before);
    partial void PrepareRegistered(long before);
    partial void ValidateRegistered();
    partial void CommitRegistered();
    partial void DeliverRegistered();
    partial void ShutdownRegistered();

    internal void Advance(Action? refresh = null, float deltaSeconds = 0)
    {
        ui.Host.VerifyAccess();
        if (ui.Root.State != NodeState.Ready) return;
        if (_running) throw new InvalidOperationException("Recursive frame advancement.");
        _running = true;
        try
        {
            CollectRegistered();
            (_requests, _pending) = (_pending, _requests);
            (_incoming, _collected) = (_collected, _incoming);
            foreach (var slot in _requests)
                Admit(slot);
            // A cancelled predecessor also cancels the consecutive returns behind it.
            // Link the entire snapshot before taking cancelled queue entries out.
            foreach (var slot in _requests)
            {
                if (slot.Previous == null) continue;
                if (slot.Closures != null) ResolveClosures(slot);
                if (slot.Token.IsCancellationRequested) CancelQueued(slot);
            }
            _requests.Clear();
            Collect();
            if (_shutdown != null) return;
            if (_promote.Count != 0) Promote();
            if (_ready.Count > 1) _ready.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            // Start every eligible head before sampling. A parent can wake and
            // revoke pending child work without admitting new public requests.
            for (int i = 0; i < _ready.Count; i++)
            {
                var slot = _ready[i];
                AdvanceRegistered(slot.Order);
                if (_shutdown != null) return;
                if (slot.Closures != null)
                {
                    ResolveClosures(slot);
                    if (slot.Token.IsCancellationRequested || slot.Retarget != null || slot.Failure != null)
                        slot.Window!.PlaybackInvalid = true;
                }
                Start(slot);
                if (_shutdown != null) return;
            }
            AdvanceRegistered(long.MaxValue);
            if (_shutdown != null) return;
            (_ready, _batch) = (_batch, _ready);
            if (_systems.Count != 0) Sample(deltaSeconds);
            if (_batch.Count != 0) PrepareHeads();
            if (_shutdown != null) return;
            PrepareRegistered(long.MaxValue);
            if (_shutdown != null) return;
            Publishing = true;
            if (_batch.Count != 0) Validate();
            ValidateRegistered();
            Commit();
            Publishing = false;
            CommitRegistered();
            if (_batch.Count != 0 || _stop != null)
            {
                Publishing = true;
                ReleaseHeads();
                Notify();
                Publishing = false;
            }
            NotifyRegistered(long.MaxValue);
            _registeredBatch.Clear();
            _registeredInput = null;
            if (_batch.Count != 0) Cleanup();
            Deliver();
            DeliverRegistered();
            if (ui.Root.State == NodeState.Ready) refresh?.Invoke();
        }
        finally
        {
            Publishing = false;
            _running = false;
            if (_shutdown != null) DrainShutdown();
        }
    }

    internal Task ShutdownAsync()
    {
        ui.Host.VerifyAccess();
        ShutdownRegistered();
        if (_slots.Count == _free.Count)
        {
            _incoming.Clear();
            return Task.CompletedTask;
        }
        _shutdown ??= new TaskCompletionSource<bool>();
        DrainShutdown();
        return _shutdown.Task;
    }

    private void DrainShutdown()
    {
        if (_running) return;
        _running = true;
        try
        {
            if (_queues.Count != 0 || _pending.Count != 0)
            {
                DrainQueues(ExceptionDispatchInfo.Capture(new ObjectDisposedException(nameof(UIContext))));
                Cleanup();
            }

            // The frame pump may already have stopped. Only cleanup can still complete.
            // A synchronous cleanup or resumed waiter can finish another pending cleanup.
            do
            {
                if (_incoming.Count != 0)
                {
                    (_incoming, _collected) = (_collected, _incoming);
                    Collect();
                }
                Deliver();
            }
            while (_incoming.Count != 0);
        }
        finally { _running = false; }
        if (_slots.Count == _free.Count) _shutdown!.TrySetResult(true);
    }

    private void Receive(int index, long generation, Wait wait, Exception? error)
    {
        ui.Host.VerifyAccess();
        var slot = _slots[index];
        if (slot.Order != generation) return;
        if (wait == Wait.Cancellation)
        {
            // One inspection covers all callers cancelled before this intake.
            if (slot.CancellationPending) return;
            slot.CancellationPending = true;
        }
        // A sibling can complete a writer inline during startup or cancellation,
        // before FinishPlayback has installed the wait. Collect still checks it.
        if (wait != Wait.Cancellation && slot.Waiting != wait &&
            !(wait == Wait.Playback && slot.Window?.Playing == true)) return;
        _incoming.Add((index, generation, wait, error, null));
        if (_shutdown != null) DrainShutdown();
    }

    private void Collect()
    {
        foreach (var item in _collected)
        {
            if (item.Cancel is DialogSession session)
            {
                if (_shutdown == null) session.Owner.CancelRequest(session, _delivery);
                continue;
            }
            var slot = _slots[item.Index];
            if (slot.Order != item.Order) continue;
            if (item.Wait == Wait.Cancellation)
            {
                slot.CancellationPending = false;
                if (slot.Abandoned || slot.Published || slot.Failure != null || slot.Waiting == Wait.Cleanup) continue;
                if (slot.Closures != null)
                {
                    if (!ResolveClosures(slot)) continue;
                    if (slot.Waiting == Wait.Preparation) slot.Waiting = Wait.None;
                }
                if (slot.Previous != null) CancelQueued(slot);
                else Schedule(slot);
                continue;
            }
            if (slot.Waiting != item.Wait) continue;
            if (item.Wait == Wait.Playback)
            {
                if (slot.Window!.StoppedWriting(item.Error, slot.Abandoned))
                {
                    if (slot.Abandoned) _batch.Add(slot);
                    else Schedule(slot);
                }
                continue;
            }
            slot.Waiting = Wait.None;
            if (item.Error != null) Fail(slot, item.Error);
            if (item.Wait == Wait.Cleanup) _finished.Add(slot);
            else Schedule(slot);
        }
        _collected.Clear();
        if (_batch.Count != 0) Cleanup();
    }

    // Unlink promptly even if the head is waiting indefinitely. A targetless return
    // depends on the structural outcome immediately ahead of it, never on cleanup.
    private void CancelQueued(Slot slot)
    {
        var previous = slot.Previous!;
        var failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(slot.Token));
        do
        {
            previous.Next = slot.Next;
            slot.Next = slot.Previous = null;
            slot.Registration.Dispose();
            slot.Failure = failure;
            _finished.Add(slot);
            if (previous.Next?.Window is not { Returning: true }) break;
            slot = previous.Next;
        }
        while (true);
        if (previous.Next != null) previous.Next.Previous = previous;
        else _queues[slot.Key] = (_queues[slot.Key].Head, previous);
    }

    private void PrepareHeads()
    {
        if (_batch.Count > 1)
            _batch.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        int count = 0;
        for (int i = 0; i < _batch.Count; i++)
        {
            if (_shutdown != null || _stop != null) break;
            var slot = _batch[i];
            PrepareRegistered(slot.Order);
            if (_shutdown != null) break;
            slot.Runnable = false;
            if (slot.Node is { } command)
            {
                RunNode(slot, command);
                continue;
            }
            if (slot.Window is { Action: WindowAction.Close, Opening.Closed: true } &&
                slot.Failure == null && !slot.Token.IsCancellationRequested)
            {
                Dequeue(slot);
                JoinRetired(slot);
                continue;
            }
            if (slot.Waiting == Wait.Preparation && slot.Failure == null && !slot.Token.IsCancellationRequested) continue;
            slot.Waiting = Wait.None;
            bool played = slot.Window is { Playing: true };
            if (played && !FinishPlayback(slot)) continue;
            if (slot.Retarget != null && slot.Failure == null)
            {
                Retarget(slot);
                played = false;
            }
            if (!played && slot.Window is { WaitingForRemoval: false } request && slot.Failure == null && !slot.Token.IsCancellationRequested)
            {
                try
                {
                    if (request.Revoked)
                    {
                        // A new modal cannot start under a departing parent. Preserve
                        // the same rejection as the final active-parent check.
                        if (request is { Owner: ModalContainerNode, Action: WindowAction.Open, NewOpening: false }
                            && IsDeparting(request.Owner))
                            throw new InvalidOperationException("Cannot publish a dialog in an inactive container.");
                        slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException());
                        _batch[count++] = slot;
                        continue;
                    }
                    if (request.RevokeChildren() is { } child)
                    {
                        WaitForChild(slot, child);
                        continue;
                    }
                    var wake = new Receipt(this, slot.Index, slot.Order, Wait.Preparation);
                    if (!request.Advance(wake, slot.Token))
                    {
                        // Hide a measured candidate while its visible rows are still pending.
                        RestorePreview(slot);
                        if (_stop != null) break;
                        slot.Waiting = Wait.Preparation;
                        WatchCancellation(slot);
                        continue;
                    }
                    request.StartPlayback(new Receipt(this, slot.Index, slot.Order, Wait.Playback), slot.Token);
                    if (request.Playing && !FinishPlayback(slot)) continue;
                }
                catch (OperationCanceledException error) when (request.Revoked || slot.Token.IsCancellationRequested)
                {
                    slot.Failure = ExceptionDispatchInfo.Capture(error);
                }
                catch (Exception error) { Fail(slot, error); }
            }
            _batch[count++] = slot;
        }
        _batch.RemoveRange(count, _batch.Count - count);
        // A failed preview rollback stops publication. ReleaseHeads drains all queues on stop.
        if (_shutdown != null || _stop != null)
        {
            _batch.Clear();
            return;
        }
    }

    private void WaitForChild(Slot slot, UIOperation child)
    {
        // Wait for rollback, then recheck any other participating child on wake.
        slot.Waiting = Wait.Preparation;
        WatchCancellation(slot);
        child.OnCompleted(new Receipt(this, slot.Index, slot.Order, Wait.Preparation).Wake);
    }

    private void WatchCancellation(Slot slot)
    {
        if (!slot.Token.CanBeCanceled || slot.Registration != default) return;
        var cancel = new Receipt(this, slot.Index, slot.Order, Wait.Cancellation);
        slot.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(slot.Token, cancel.Wake);
    }

    private bool FinishPlayback(Slot slot)
    {
        var request = slot.Window!;
        if (!request.TryFinishPlayback(slot.Token, slot.Abandoned || slot.Failure != null || slot.Retarget != null, out var error))
        {
            slot.Waiting = Wait.Playback;
            if (!slot.Abandoned) WatchCancellation(slot);
            return false;
        }
        if (error != null)
        {
            if (slot.Failure == null) slot.Failure = ExceptionDispatchInfo.Capture(error);
            else UIFailure.AddSecondary(slot.Failure.SourceException, error);
        }
        return true;
    }

    private void RestorePreview(Slot slot)
    {
        if (slot.Published || slot.Window?.Previewing != true) return;
        try { slot.Window.RestorePreview(); }
        catch (Exception error)
        {
            if (slot.Failure == null) Fail(slot, error);
            Stop(slot.Failure!, error);
        }
    }

    private void Validate()
    {
        int firstRemoval = _batch.Count;
        for (int i = 0; i < _batch.Count; i++)
        {
            var slot = _batch[i];
            if (slot.Failure != null) continue;
            if (slot.Window is { } request)
            {
                if (request.Revoked || slot.Token.IsCancellationRequested) continue;
                if (!request.Valid) Fail(slot, new ObjectDisposedException("Window"));
                else if (firstRemoval == _batch.Count && request.MayRemove) firstRemoval = i;
            }
            else if (slot.Current is not { } old || !Available(slot.Tabs, old, slot.Target))
                Fail(slot, new ObjectDisposedException(slot.Target.Name));
        }

        foreach (var slot in _batch)
            if (slot.Failure == null && !slot.Token.IsCancellationRequested &&
                slot.Window is { Owner: ModalContainerNode owner, Action: WindowAction.Open } && !CanPublishDialog(owner))
                Fail(slot, new InvalidOperationException("Cannot publish a dialog in an inactive container."));

        // Diagnostics can expire a covered dialog. Resolve removals afterwards,
        // retaining batch order while only the blocked requests wait for rollback.
        int count = firstRemoval;
        for (int i = firstRemoval; i < _batch.Count; i++)
        {
            var slot = _batch[i];
            if (slot.Failure == null && slot.Window is { MayRemove: true } request && !slot.Token.IsCancellationRequested)
            {
                try
                {
                    if (request.CheckRemovals() is { } pending)
                    {
                        request.WaitingForRemoval = true;
                        WaitForChild(slot, pending);
                        continue;
                    }
                }
                catch (Exception error) { Fail(slot, error); }
            }
            if (count != i) _batch[count] = slot;
            count++;
        }
        if (count != _batch.Count) _batch.RemoveRange(count, _batch.Count - count);

        RevalidateClosures();
        // Check cancellation after all potentially reentrant validation diagnostics.
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            if (slot.Window?.Revoked == true) slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException());
            else if (slot.Token.IsCancellationRequested)
                slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(slot.Token));
        }
    }

    private void StageChanges()
    {
        _changes.Clear();
        _modalChanges.Clear();
        _inputChange = null;
        _registeredInput = null;
        _previousOwner = _nextOwner = ui.InputOwnerNode;
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            if (slot.Window?.Owner is ModalContainerNode)
            {
                _modalChanges.Add(slot);
                if (slot.Key == ui.PendingModal || slot.Key == _previousOwner?.Parent) _inputChange = slot;
            }
            else if (ui.HasModals && slot.Window is { Owner: PanelContainerNode } panel &&
                (panel.ClosingAll || slot.Current is { ChildrenCore.Count: > 0 } current && current.LocallyVisible != (panel.Next != null)))
                _inputChange ??= slot;
        }
        if (ui.IsModalInputBlocked)
            foreach (var queue in _registeredBatch)
                if (queue.Ready && queue.CommitFailure == null && !queue.MixedClear &&
                    queue.Owner is ModalContainerNode { OwnsInputBlock: true })
                    _registeredInput = queue;
        if (_registeredInput != null)
            _nextOwner = _registeredInput.Entering ?? ui.ResolveModalInput(this);
        else if (_inputChange != null)
            _nextOwner = ui.PendingModal != null ? ProjectedTop(ui.PendingModal) : ui.ResolveModalInput(this);
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            slot.ChangeStart = _changes.Count;
            if (slot.Window is { } request)
            {
                slot.Target = request.Next!;
                if (request.Owner is ModalContainerNode || request.ClosingAll)
                {
                    StageBatch(slot, request);
                    slot.ChangeEnd = _changes.Count;
                    continue;
                }
                var old = slot.Current;
                if (old == request.Next || old?.IsVisible != true) old = null;
                if (old is PageView exiting) StageChildren(slot, exiting, false, false);
                var change = new Change(slot, request.Owner, old, request.Next, request.Reason, _nextOwner);
                _changes.Add(change);
                if (change.Enter != null) StageChildren(slot, request.Next!, true, change.Active);
            }
            else if (slot.Current != slot.Target)
                _changes.Add(new Change(slot, slot.Tabs, slot.Current, slot.Target, LifecycleReason.Switch, _nextOwner));
            slot.ChangeEnd = _changes.Count;
        }
    }

    private void StageChildren(Slot slot, PageView page, bool enter, bool active)
    {
        if (page.Groups == null) return;
        foreach (var group in page.Groups)
        {
            var child = enter ? slot.Window!.Selection(group) : group.Selected?.View;
            if (child == null) continue;
            if (!enter) StageChildren(slot, child, false, false);
            var change = new Change(slot, group, enter ? null : child, enter ? child : null,
                LifecycleReason.Ancestor, _nextOwner, nested: true, active);
            _changes.Add(change);
            if (enter) StageChildren(slot, child, true, change.Active);
        }
    }

    private void WriteValue(UINode node, bool input, bool previous, bool value)
    {
        if (previous == value || node.Element == null) return;
        var write = new Write(node.Element, input, previous);
        _writes.Add(write);
        write.Apply(false);
    }

    private void Raise(IUIElement element)
    {
        var write = new Write(element, false, false, element.CaptureOrder());
        _writes.Add(write);
        write.Apply(false);
    }

    private void RaiseOpening(Slot slot)
    {
        var request = slot.Window!;
        // A previewed opening keeps its place through publication.
        if (request.Opening!.Order != 0) return;
        if (request.Opening.Backdrop is { } mask) Raise(mask);
        Raise(request.Next!.Element!);
        if (request.Owner is PanelContainerNode panel)
        {
            if (slot.Order > _lastPanelOrder) _lastPanelOrder = slot.Order;
            else RaiseLaterPanels(panel, slot.Order);
        }
        request.Opening.Order = slot.Order;
    }

    private void RaiseLaterPanels(PanelContainerNode panel, long order)
    {
        // Only out-of-order arrivals need to merge committed and entering panels.
        var history = panel.Openings;
        for (int i = history.Count - 1; i >= 0 && history[i].Order > order; i--)
            _laterPanels.Add(history[i]);
        foreach (var queue in _queues.Values)
            if (queue.Head.Window is { NewOpening: true, Opening: { } opening } later &&
                later.Owner == panel && opening.Order > order)
                _laterPanels.Add(opening);
        try
        {
            _laterPanels.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            foreach (var later in _laterPanels) Raise(later.Instance!.Element!);
        }
        finally { _laterPanels.Clear(); }
    }

    internal void PreviewOpening(WindowRequest request)
    {
        // Roll back a failed write immediately. Do not retain native indices across
        // frames. Hiding and releasing an aborted opening preserves surviving order.
        try { RaiseOpening(_queues[request.Key].Head); }
        catch (Exception error)
        {
            RollbackWrites(error);
            throw;
        }
        finally { _writes.Clear(); }
    }

    private ExceptionDispatchInfo RollbackWrites(Exception error, int writeStart = 0, int moveStart = 0)
    {
        var failure = ExceptionDispatchInfo.Capture(error);
        ui.Report(error, "Display write");
        // Restore the original mounts before using captured sibling indices.
        for (int i = _cacheMoves.Count - 1; i >= moveStart; i--)
        {
            var move = _cacheMoves[i];
            try
            {
                move.Display.Reparent(move.Parent);
                move.Display.RestoreOrder(move.Order);
            }
            catch (Exception secondary) { Stop(failure, secondary); }
        }
        _cacheMoves.RemoveRange(moveStart, _cacheMoves.Count - moveStart);
        for (int i = _writes.Count - 1; i >= writeStart; i--)
        {
            try { _writes[i].Apply(true); }
            catch (Exception secondary) { Stop(failure, secondary); }
        }
        _writes.RemoveRange(writeStart, _writes.Count - writeStart);
        return failure;
    }

    internal void MoveToCache(UINode? view)
    {
        if (view is not { State: NodeState.Ready, CacheMode: NodeCacheMode.KeepAlive,
            Element: IUIElementHierarchy display }) return;
        var mount = ui.CacheRoot.CacheMount(display);
        _cacheMoves.Add((display, view.Parent!.Element, display.CaptureOrder()));
        display.Reparent(mount);
    }

    private void WriteChanges(Slot slot)
    {
        if (slot.Key is ModalContainerNode) WriteModal(slot);
        var ownerChange = _inputChange?.Key is ModalContainerNode;
        if (slot == _inputChange && (_previousOwner != _nextOwner || ownerChange &&
            (ui.PendingModal != null || slot.Window!.Action != WindowAction.Expire || _previousOwner?.InputUnlocked == false)))
            StageInput(ui.Root, true, ownerChange || ui.PendingModal == null);

        for (int i = slot.ChangeStart; i < slot.ChangeEnd; i++)
        {
            var change = _changes[i];
            if (change.Old != null)
            {
                WriteValue(change.Old, false, change.WasVisible, false);
                foreach (var child in change.Old.ChildrenCore)
                    StageInput(child, false, false, visible: false);
            }
            if (change.Next == null) continue;
            if (!change.Nested && slot.Window is { NewOpening: true }) RaiseOpening(slot);
            var target = change.Next;
            if (slot.Window?.Previewing != true)
                WriteValue(target, false, target.IsVisible, change.Visible);
            var enabled = target.ButtonLocks == 0 && change.Active &&
                (change.Nested ? slot.Enabled : CanEnable(target.Parent!));
            if (!change.Nested) slot.Enabled = enabled;
            WriteValue(target, true, false, enabled);
            foreach (var child in target.ChildrenCore)
                StageInput(child, change.Active, enabled, enabled, change.Visible);
        }
    }

    private void ApplyOperation(Slot? slot, ContainerOperations? queue)
    {
        int writeStart = _writes.Count;
        int moveStart = _cacheMoves.Count;
        int activationStart = _activation.Count;
        try
        {
            if (slot != null) WriteChanges(slot);
            if (queue != null) WriteRegistered(queue);
            slot?.Window?.MoveCachedDisplays(this);
            queue?.MoveCachedDisplays(this);
        }
        catch (Exception error)
        {
            var failure = RollbackWrites(error, writeStart, moveStart);
            _activation.RemoveRange(activationStart, _activation.Count - activationStart);
            if (slot != null) slot.Failure = failure;
            if (queue != null) queue.CommitFailure = failure;
        }
    }

    private void Commit()
    {
        // Background input depends on the final modal owner. Resolve that operation
        // before staging any dependent writes. A rejection recomputes the owner
        // against surviving requests without reopening the cancellation boundary.
        StageChanges();
        if (_registeredInput is { } queue && _stop == null)
        {
            ApplyOperation(null, queue);
            if (queue.CommitFailure != null && _stop == null)
            {
                try { ((ModalContainerNode)queue.Owner).ReleaseInputBlock(); }
                catch (Exception secondary) { Stop(queue.CommitFailure, secondary); }
                StageChanges();
            }
        }
        while (_inputChange is { } owner && _stop == null)
        {
            ApplyOperation(owner, (owner.Result as MixedClear)?.Joint.Queue);
            if (owner.Failure == null || _stop != null) break;
            if (owner.Key == ui.PendingModal)
            {
                ui.PendingModal = null;
                try { ui.Root.ApplyInput(); }
                catch (Exception secondary) { Stop(owner.Failure, secondary); }
            }
            StageChanges();
        }

        // Both queues are in acceptance order. A mixed clear contributes one
        // operation encompassing both presentations and all of its cache moves.
        int registered = 0;
        foreach (var slot in _batch)
        {
            ApplyRegisteredBefore(ref registered, slot.Order);
            if (_stop != null) break;
            if (slot.Failure == null && slot != _inputChange)
                ApplyOperation(slot, (slot.Result as MixedClear)?.Joint.Queue);
        }
        ApplyRegisteredBefore(ref registered, long.MaxValue);
        if (_stop != null)
        {
            RollbackWrites(_stop.SourceException);
            foreach (var slot in _batch)
                slot.Failure ??= _stop;
            foreach (var registeredQueue in _registeredBatch)
                if (registeredQueue.Ready) registeredQueue.CommitFailure ??= _stop;
        }
        _cacheMoves.Clear();
        _writes.Clear();
        _changes.RemoveAll(static change => change.Slot.Failure != null);

        foreach (var change in _changes)
        {
            var slot = change.Slot;
            if (change.Nested)
            {
                change.Old?.PublishPageState(true, false, false);
                change.Next?.PublishPageState(true, change.Visible, change.Active);
                continue;
            }
            change.Old?.PublishPageState(false, false, false);
            change.Old?.ProtectInput(false);
            change.Next?.PublishPageState(true, change.Visible, change.Active);
            change.Next?.ProtectInput(false);
            if (change.Removal) continue;
            slot.Published = true;
            if (slot.Window != null)
            {
                slot.Window.Publish(slot.Order);
                if (slot.Window.Removed != null)
                {
                    foreach (var entry in slot.Window.Removed)
                        _releasing.Add(entry, slot);
                }
            }
            else slot.Tabs.PublishSelection(slot.Target);
            if (slot.Key is ModalContainerNode) PublishModal(slot);
        }
        if (_changes.Count != 0 && _inputChange != null)
        {
            ui.InputOwnerNode = _nextOwner;
            foreach (var change in _activation)
                change.Node.PublishedActive = change.Active;
        }
    }

    private void Dequeue(Slot slot)
    {
        if (slot.Next == null)
            _queues.Remove(slot.Key);
        else
        {
            slot.Next.Previous = null;
            _queues[slot.Key] = (slot.Next, _queues[slot.Key].Tail);
            Schedule(slot.Next);
            slot.Next = null;
        }
        if (slot.Window?.Owner is PanelContainerNode panel)
            WakePanel(panel, slot.Window.ClosingAll);
    }

    private void ReleaseHeads()
    {
        foreach (var slot in _batch)
        {
            // A native enable or a sibling notification may synchronously read Parameters.
            if (!slot.Published && slot.Window is { NewOpening: false } request) request.RollbackArguments();
            RestorePreview(slot);
            slot.Enabled = false;
            slot.Registration.Dispose();
            var key = slot.Key;
            if (slot.Failure != null && slot.Next?.Window is { Returning: true }) CancelQueued(slot.Next);
            Dequeue(slot);
            if (key == ui.PendingModal)
            {
                ui.PendingModal = null;
                try { ui.Root.ApplyInput(); }
                catch (Exception error) { Stop(slot.Failure!, error); }
            }
            if (!slot.Published && slot.Protected != null)
            {
                if (slot.Window is { ClosingAll: true, Owner: PanelContainerNode, Removed: { } panels })
                {
                    foreach (var panel in panels)
                        if (panel.Instance?.LocallyVisible == true) RestoreInput(slot, panel.Instance);
                }
                else RestoreInput(slot, slot.Protected);
            }
        }
        if (_stop != null) DrainQueues(_stop);
    }

    private void RestoreInput(Slot slot, UINode node)
    {
        if (node.State != NodeState.Ready) return;
        node.ProtectInput(false);
        try { node.ApplyInput(); }
        catch (Exception error)
        {
            if (slot.Failure == null) Fail(slot, error);
            Stop(slot.Failure!, error);
        }
    }

    private void DrainQueues(ExceptionDispatchInfo failure)
    {
        // No later structural frame is needed to drain even unready queues.
        _ready.Clear();
        foreach (var pending in _pending)
        {
            pending.Failure = failure;
            pending.Window?.Dialog?.Finish(failure, _delivery);
            pending.Window = null;
            _finished.Add(pending);
        }
        _pending.Clear();
        foreach (var queue in _queues.Values)
        {
            for (var slot = queue.Head; slot != null; slot = slot.Next)
            {
                slot.Registration.Dispose();
                slot.Previous = null;
                slot.Runnable = false;
                slot.Waiting = Wait.None;
                slot.Abandoned = true;
                slot.Failure ??= failure;
                _batch.Add(slot);
            }
        }
        _queues.Clear();
    }

    private void Notify()
    {
        // Every slot has published its snapshot before an immediate binding can run.
        foreach (var change in _changes)
            if (!change.Nested) change.Old?.NotifyPresentation(subtree: true);
        foreach (var slot in _batch)
        {
            if (!slot.Published || slot.Window?.Removed is not { } removed) continue;
            for (int i = 0; i < removed.Count; i++)
                removed[i].Instance!.NotifyPresentation(dormant: true, subtree: true);
        }
        foreach (var slot in _batch)
            if (slot.Published) slot.Window?.NotifyArguments();
        foreach (var change in _changes)
            if (!change.Nested && change.Enter != null) change.Next?.NotifyPresentation(subtree: true);
        foreach (var change in _changes)
        {
            if (change.Slot == _inputChange && !change.Nested && !change.Removal) NotifyModal(change.Slot);
            change.Old?.DispatchPageState(change.Exit!, false, change.WasVisible, change.WasActive);
            if (change.Enter != null) change.Next!.DispatchPageState(change.Enter, true, change.Visible, change.Active);
        }
        foreach (var change in _changes)
        {
            NotifyRegistered(change.Slot.Order);
            change.Old?.DispatchPageExit(change.Exit!);
            if (!change.Nested && !change.Removal) change.Slot.Window?.NotifyClose();
            if (change.Enter != null)
            {
                change.Next!.DispatchPageEnter(change.Enter);
            }
        }
        _activation.Clear();
        _modalChanges.Clear();
        _inputChange = null;
        _previousOwner = _nextOwner = null;
        _changes.Clear();
    }

    private void Cleanup()
    {
        foreach (var slot in _batch)
        {
            slot.Next = null;
            var cleanup = slot.Cleanup;
            slot.Cleanup = null;
            if (slot.Window != null)
            {
                if (slot.Abandoned)
                {
                    if (slot.Window.Playing && !FinishPlayback(slot)) continue;
                    RestorePreview(slot);
                    slot.Waiting = Wait.None;
                }
                try
                {
                    var release = slot.Window.Cleanup(slot.Published, slot.Published ? null : FailedDialogClose(slot));
                    if (release.IsCompleted) release.GetAwaiter().GetResult();
                    else
                    {
                        slot.Waiting = Wait.Cleanup;
                        ObserveCleanup(release.AsTask(), new Receipt(this, slot.Index, slot.Order, Wait.Cleanup));
                    }
                }
                catch (Exception error)
                {
                    slot.Waiting = Wait.None;
                    Fail(slot, error);
                }
            }
            else if (cleanup != null) BeginWait(slot, Wait.Cleanup, cleanup);
            if (slot.Waiting == Wait.None) _finished.Add(slot);
        }
        _batch.Clear();
    }

    private void ObserveCleanup(Task cleanup, Receipt receipt)
    {
        ((IUIFrameHost)ui.Host).Observe(cleanup, () =>
        {
            Exception? failure = null;
            try { cleanup.GetAwaiter().GetResult(); }
            catch (Exception error) { failure = error; }
            receipt.Complete(failure);
        });
    }

    private void Deliver()
    {
        foreach (var (call, error) in _withdrawn)
            call.Finish(error);
        _withdrawn.Clear();
        foreach (var slot in _finished)
        {
            if (slot.Window?.Owner is ModalContainerNode)
                slot.Window.DeliverModal(slot.Published, slot.Failure, _delivery);
            if (slot.Published && slot.Window?.Removed is { } removed)
            {
                foreach (var entry in removed)
                    _releasing.Remove(entry);
            }
            FinishClosures(slot);
            if (!slot.Result.IsCompleted)
            {
                slot.Result.Finish(slot.Failure);
                _delivery.Add(slot.Result);
            }
            Recycle(slot);
        }
        _finished.Clear();
        foreach (var result in _delivery)
            result.Resume(ui);
        _delivery.Clear();
    }

    private void Fail(Slot slot, Exception error)
    {
        ui.Report(error, "UI operation");
        if (slot.Failure == null) slot.Failure = ExceptionDispatchInfo.Capture(error);
        else UIFailure.AddSecondary(slot.Failure.SourceException, error);
    }

    private void Stop(ExceptionDispatchInfo failure, Exception secondary)
    {
        _stop ??= failure;
        UIFailure.AddSecondary(failure.SourceException, secondary);
        ui.Report(secondary, "Display restoration");
    }
}
