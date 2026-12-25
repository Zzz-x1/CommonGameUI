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

    private sealed class CloseOperation : UIOperation
    {
        internal List<CloseWait>? Waits;
    }

    private sealed class CloseWait(CloseOperation owner, CancellationToken token) : UIOperation
    {
        internal CloseOperation? Owner = owner;
        internal CancellationToken Token = token;
        internal CancellationTokenRegistration Registration;
    }

    private sealed class Slot(int index)
    {
        internal readonly int Index = index;
        // The monotonically increasing acceptance order also identifies this slot generation.
        internal long Order;
        internal object Key = null!;
        internal WindowRequest? Window;
        internal TabContainerNode Tabs => (TabContainerNode)Key;
        internal UINode? Current => Window == null ? Tabs.Current?.Node : Window.Current;
        internal UINode Target = null!;
        internal UIOperation Result = null!;
        internal Slot? Previous, Next;
        internal Wait Waiting;
        internal CancellationToken Token;
        internal CancellationTokenRegistration Registration;
        internal Action<Receipt>? Cleanup;
        internal ExceptionDispatchInfo? Failure;
        internal bool Runnable, Published, Enabled, Abandoned;
        internal bool ProtectNext
        {
            get
            {
                var next = Next;
                while (next?.Window?.Action == WindowAction.Expire) next = next.Next;
                return next != null;
            }
        }

        internal void Clear()
        {
            Key = null!;
            Window = null;
            Target = null!;
            Result = null!;
            Previous = Next = null;
            Token = default;
            Registration = default;
            Cleanup = null;
            Failure = null;
            Published = Enabled = Abandoned = false;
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
    private List<Slot> _ready = new(), _batch = new();
    private List<Slot> _warm = new();
    private readonly List<TransitionSystem> _systems = new();
    private readonly List<Change> _changes = new();
    private readonly List<Write> _writes = new();
    private readonly List<WindowRef> _laterPanels = new();
    private readonly List<Slot> _finished = new();
    private readonly List<UIOperation> _delivery = new();
    private long _order, _lastPanelOrder;
    private bool _running;
    private int _accepting;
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

        _accepting++;
        try
        {
            var slot = Accept(tabs, old, new UIOperation(), token);
            slot.Target = target;
            slot.Cleanup = cleanup;
            if (prepare != null && slot.Failure == null && !token.IsCancellationRequested)
                BeginWait(slot, Wait.Preparation, prepare);
            Schedule(slot);
            return slot.Result;
        }
        finally
        {
            _accepting--;
            if (_shutdown != null) DrainShutdown();
        }
    }

    internal void Enqueue(WindowRequest request, UIOperation result, CancellationToken token)
    {
        ui.Host.VerifyAccess();
        _accepting++;
        try
        {
            var slot = Accept(request.Key, request.Action == WindowAction.Expire ? null : request.Current, result, token);
            slot.Window = request;
            if (request.Owner is ModalContainerNode modal) ReserveModal(slot, modal);
            if (slot.Previous == null && slot.Failure == null && !token.IsCancellationRequested) request.RevokeChildren();
            if (slot.Previous != null && token.CanBeCanceled)
            {
                var cancel = new Receipt(this, slot.Index, slot.Order, Wait.Cancellation);
                slot.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(token, cancel.Wake);
            }
            Schedule(slot);
        }
        finally
        {
            _accepting--;
            if (_shutdown != null) DrainShutdown();
        }
    }

    internal bool DependsOn(UIOperation result, WindowRequest source)
    {
        if (result.IsCompleted) return false;
        if (source.Owner is ModalContainerNode modal && modal.WaitingForIdle(result)) return true;
        if (result is CloseWait { Owner: { } close }) result = close;
        foreach (var queue in _queues.Values)
        {
            for (var slot = queue.Head; slot != null; slot = slot.Next)
            {
                if (slot.Result != result && slot.Window?.Dialog?.Result != result) continue;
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

    internal UIOperation Close(WindowRef window, CancellationToken token, IUITransition? transition = null)
    {
        ui.Host.VerifyAccess();
        if (token.IsCancellationRequested)
        {
            var cancelled = new UIOperation();
            cancelled.Finish(ExceptionDispatchInfo.Capture(new OperationCanceledException(token)));
            return cancelled;
        }
        var operation = (CloseOperation?)window.Closing ?? new CloseOperation();
        if (window.Closing == null)
        {
            window.Closing = operation;
            Enqueue(new WindowRequest(window) { Transition = transition }, operation, default);
        }
        return !token.CanBeCanceled ? operation : Join(operation, token);
    }

    private UIOperation Join(CloseOperation operation, CancellationToken token)
    {
        var wait = new CloseWait(operation, token);
        (operation.Waits ??= new()).Add(wait);
        wait.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(token, () =>
        {
            ui.Host.VerifyAccess();
            if (wait.IsCompleted) return;
            _incoming.Add((0, 0, Wait.None, null, wait));
            if (_shutdown != null) DrainShutdown();
        });
        return wait;
    }

    private void FinishWait(CloseWait wait, ExceptionDispatchInfo? failure)
    {
        wait.Registration.Dispose();
        wait.Registration = default;
        if (wait.Token.IsCancellationRequested)
            failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(wait.Token));
        wait.Owner = null;
        wait.Token = default;
        wait.Finish(failure);
        _delivery.Add(wait);
    }

    private Slot Accept(object key, UINode? old, UIOperation result, CancellationToken token)
    {
        var slot = _free.Count == 0 ? new Slot(_slots.Count) : _free.Pop();
        if (slot.Index == _slots.Count) _slots.Add(slot);
        slot.Order = ++_order;
        slot.Result = result;
        slot.Key = key;
        slot.Token = token;
        if (_queues.TryGetValue(key, out var queue))
        {
            slot.Previous = queue.Tail;
            queue.Tail.Next = slot;
            _queues[key] = (queue.Head, slot);
            // An adapter may enqueue a successor while the new page is being enabled.
            if (queue.Head.Enabled && !queue.Head.Published)
            {
                queue.Head.Enabled = false;
                queue.Head.Target.Element!.SetInteractive(false);
            }
        }
        else
        {
            _queues.Add(key, (slot, slot));
            if (old == null) return slot;
            var disable = old.CanRouteInput;
            old.ProtectInput(true);
            if (disable && old.Element != null)
            {
                try { old.Element.SetInteractive(false); }
                catch (Exception error) { Fail(slot, error); }
            }
        }

        return slot;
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
        object key = page.Parent is StackContainerNode or ModalContainerNode ? page.Parent : page.Window.Self.Channel!;
        return _queues.TryGetValue(key, out var window) && window.Head.Window?.IsExiting(page) == true;
    }

    internal UIOperation? CancelPages(PageView parent)
    {
        if (parent.Groups == null) return null;
        UIOperation? pending = null;
        List<WindowRequest>? cancel = null;
        foreach (var queue in _queues.Values)
        {
            if (queue.Head.Window?.BelongsTo(parent) != true) continue;
            var first = !queue.Head.Window.Revoked;
            // Cancelling preparation can expire another page. Recheck the batch after
            // the first cancellation, then wait only for writers still rolling back.
            if (first || queue.Head.Window.Playing || queue.Head.Window.Previewing)
                pending = queue.Head.Result;
            if (first) (cancel ??= new()).Add(queue.Head.Window);
            for (var slot = queue.Head; slot != null; slot = slot.Next)
                slot.Window!.Revoked = true;
            if (!first || queue.Head.Waiting is not (Wait.Preparation or Wait.Playback)) continue;
            if (queue.Head.Waiting == Wait.Preparation) queue.Head.Waiting = Wait.None;
            Schedule(queue.Head);
        }
        // Token callbacks can enqueue other work. Mark every affected request first.
        if (cancel != null)
        {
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
        if (node is WindowViewBase window) CancelPages(window);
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

    internal void Prewarm(UIFrameClock clock)
    {
        if (_warm.Count == 0 || ui.Root.State != NodeState.Ready) return;
        _running = true;
        try
        {
            (_warm, _batch) = (_batch, _warm);
            PrepareHeads(clock);
            if (_shutdown != null) return;
            // Hidden preparation only. It cannot change a committed selection or issue notifications.
            foreach (var slot in _batch)
            {
                if (slot.Failure != null) continue;
                var request = slot.Window!;
                if (request.Revoked) slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException());
                else if (!request.Valid) Fail(slot, new ObjectDisposedException("Window"));
                else
                {
                    request.Publish(slot.Order);
                    slot.Published = true;
                }
            }
            ReleaseHeads();
            Cleanup();
            Deliver();
        }
        finally
        {
            _running = false;
            if (_shutdown != null) DrainShutdown();
        }
    }

    internal void Advance(Action? refresh = null, float deltaSeconds = 0)
    {
        ui.Host.VerifyAccess();
        if (ui.Root.State != NodeState.Ready) return;
        if (_running || _accepting != 0) throw new InvalidOperationException("Recursive frame advancement.");
        _running = true;
        try
        {
            Collect();
            if (_shutdown != null) return;
            (_ready, _batch) = (_batch, _ready);
            if (_systems.Count != 0) Sample(deltaSeconds);
            if (_batch.Count != 0)
            {
                PrepareHeads();
                if (_shutdown != null) return;
                Publishing = true;
                Validate();
                if (_changes.Count != 0) Commit();
                ReleaseHeads();
                Notify();
                Publishing = false;
                Cleanup();
            }
            Deliver();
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
        if (_running || _accepting != 0) return;
        _running = true;
        try
        {
            if (_queues.Count != 0)
            {
                DrainQueues(ExceptionDispatchInfo.Capture(new ObjectDisposedException(nameof(UIContext))));
                Cleanup();
            }

            // The frame pump may already have stopped. Only cleanup can still complete.
            // A synchronous cleanup or resumed waiter can finish another pending cleanup.
            do
            {
                if (_incoming.Count != 0) Collect();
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
        // A sibling can complete a writer inline during startup or cancellation,
        // before FinishPlayback has installed the wait. Collect still checks it.
        if (wait != Wait.Cancellation && slot.Waiting != wait &&
            !(wait == Wait.Playback && slot.Window?.Playing == true)) return;
        _incoming.Add((index, generation, wait, error, null));
        if (_shutdown != null) DrainShutdown();
    }

    private void Collect()
    {
        (_incoming, _collected) = (_collected, _incoming);
        foreach (var item in _collected)
        {
            if (item.Cancel is DialogSession session)
            {
                if (_shutdown == null) session.Owner.CancelRequest(session, _delivery);
                continue;
            }
            if (item.Cancel is CloseWait wait)
            {
                if (wait.Owner?.Waits?.Remove(wait) == true) FinishWait(wait, null);
                continue;
            }
            var slot = _slots[item.Index];
            if (slot.Order != item.Order) continue;
            if (item.Wait == Wait.Cancellation)
            {
                if (slot.Abandoned) continue;
                if (slot.Previous != null) CancelQueued(slot);
                else if (slot.Waiting is Wait.Preparation or Wait.Playback) Schedule(slot);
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

    private void PrepareHeads(UIFrameClock? budget = null)
    {
        if (_batch.Count > 1)
            _batch.Sort(static (a, b) =>
            {
                var background = (a.Window?.Warm == true).CompareTo(b.Window?.Warm == true);
                return background == 0 ? a.Order.CompareTo(b.Order) : background;
            });
        bool background = false;
        int count = 0;
        for (int i = 0; i < _batch.Count; i++)
        {
            if (_shutdown != null || _stop != null) break;
            var slot = _batch[i];
            slot.Runnable = false;
            slot.Waiting = Wait.None;
            if (slot.Window is { Playing: true })
            {
                if (!FinishPlayback(slot)) continue;
            }
            else if (slot.Window is { WaitingForExpiredPages: false } request && slot.Failure == null && !slot.Token.IsCancellationRequested)
            {
                try
                {
                    if (request.Revoked)
                    {
                        slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException());
                        _batch[count++] = slot;
                        continue;
                    }
                    background |= request.Warm;
                    if (request.Warm && !request.Demanded && budget == null)
                    {
                        slot.Runnable = true;
                        _warm.Add(slot);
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
                        if (request.BudgetPaused)
                        {
                            Schedule(slot);
                            continue;
                        }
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
            if (slot.Window?.Owner is ModalContainerNode && slot.Failure == null) _modalChanges.Add(slot);
            _batch[count++] = slot;
        }
        _batch.RemoveRange(count, _batch.Count - count);
        // A failed preview rollback stops publication. ReleaseHeads drains all queues on stop.
        if (_shutdown != null || _stop != null)
        {
            _batch.Clear();
            return;
        }
        // A covered dialog can expire during any preparation in this batch.
        // Wait for its writers before publication without replaying the upper window's exit.
        for (int i = _modalChanges.Count - 1; i >= 0; i--)
        {
            var modal = _modalChanges[i];
            if (modal.Token.IsCancellationRequested || modal.Window!.RevokeExpiredPages() is not { } pending) continue;
            _modalChanges.RemoveAt(i);
            _batch.Remove(modal);
            modal.Window.WaitingForExpiredPages = true;
            WaitForChild(modal, pending);
        }
        if (background && _batch.Count > 1) _batch.Sort(static (a, b) => a.Order.CompareTo(b.Order));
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
        if (!request.TryFinishPlayback(slot.Token, slot.Abandoned, out var error))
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
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            if (slot.Window is { } request)
            {
                if (request.Revoked) slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException());
                else if (!slot.Token.IsCancellationRequested && !request.Valid) Fail(slot, new ObjectDisposedException("Window"));
            }
            else if (slot.Current is not { } old || !Available(slot.Tabs, old, slot.Target))
                Fail(slot, new ObjectDisposedException(slot.Target.Name));
        }

        _previousOwner = _nextOwner = ui.InputOwnerNode;
        // Check cancellation after all potentially reentrant validation diagnostics.
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            if (slot.Token.IsCancellationRequested)
                slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(slot.Token));
            else if (slot.Window is { Owner: ModalContainerNode } modal)
            {
                modal.ResolveModal();
                if (slot.Key == ui.PendingModal || slot.Key == _previousOwner?.Parent) _inputChange = slot;
            }
            else if (ui.HasModals && slot.Window is { Owner: PanelContainerNode } panel &&
                slot.Current is { ChildrenCore.Count: > 0 } current && current.LocallyVisible != (panel.Next != null))
                _inputChange ??= slot;
        }
        if (_inputChange != null)
            _nextOwner = ui.PendingModal != null ? ProjectedTop(ui.PendingModal) : ui.ResolveModalInput(this);
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            if (slot.Window is { } request)
            {
                slot.Target = request.Next!;
                if (request.Owner is ModalContainerNode)
                {
                    StageModal(slot, request);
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

    private ExceptionDispatchInfo RollbackWrites(Exception error)
    {
        var failure = ExceptionDispatchInfo.Capture(error);
        ui.Report(error, "Display write");
        for (int i = _writes.Count - 1; i >= 0; i--)
        {
            try { _writes[i].Apply(true); }
            catch (Exception secondary) { Stop(failure, secondary); }
        }
        return failure;
    }

    private void Commit()
    {
        // Cancellation is closed for the entire validated batch.
        try
        {
            foreach (var modal in _modalChanges)
                if (modal.Failure == null) WriteModal(modal);
            var ownerChange = _inputChange?.Key is ModalContainerNode;
            if (_previousOwner != _nextOwner || ownerChange &&
                (ui.PendingModal != null || _inputChange!.Window!.Action != WindowAction.Expire || _previousOwner?.InputUnlocked == false))
                StageInput(ui.Root, true, ownerChange ? !WaitingForFirst(_inputChange!) : ui.PendingModal == null);
            foreach (var change in _changes)
            {
                var slot = change.Slot;
                if (change.Old != null)
                {
                    WriteValue(change.Old, false, change.WasVisible, false);
                    if (_inputChange != null && change.Old.Parent is PanelContainerNode)
                        foreach (var child in change.Old.ChildrenCore)
                            StageInput(child, false, false);
                }
                if (change.Next == null) continue;
                if (!change.Nested && slot.Window is { NewOpening: true }) RaiseOpening(slot);
                var target = change.Next;
                if (slot.Window?.Previewing != true)
                    WriteValue(target, false, target.IsVisible, change.Visible);
                var enabled = !slot.ProtectNext && target.ButtonLocks == 0 && change.Active &&
                    (change.Nested ? slot.Enabled : !ownerChange && _previousOwner == _nextOwner
                        ? target.Parent!.CanRouteInput : CanEnable(target.Parent!)) &&
                    target.Element != null;
                if (!change.Nested) slot.Enabled = enabled;
                WriteValue(target, true, false, enabled);
                if (_inputChange != null && target.Parent is PanelContainerNode)
                    foreach (var child in target.ChildrenCore)
                        StageInput(child, change.Active, enabled, enabled);
            }
        }
        catch (Exception error)
        {
            var failure = RollbackWrites(error);
            foreach (var change in _changes)
                change.Slot.Failure = failure;
            _changes.Clear();
        }
        _writes.Clear();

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
            change.Next?.ProtectInput(slot.ProtectNext);
            if (change.Removal) continue;
            slot.Published = true;
            if (slot.Window != null) slot.Window.Publish(slot.Order);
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
            if (slot.Next != null)
            {
                slot.Next.Previous = null;
                _queues[key] = (slot.Next, _queues[key].Tail);
                Schedule(slot.Next);
                slot.Next = null;
            }
            else
            {
                _queues.Remove(key);
                if (key == ui.PendingModal)
                {
                    ui.PendingModal = null;
                    try { ui.Root.ApplyInput(); }
                    catch (Exception error) { Stop(slot.Failure!, error); }
                }
                if (!slot.Published &&
                    slot.Current is { State: NodeState.Ready } old)
                {
                    old.ProtectInput(false);
                    try
                    {
                        old.ApplyInput();
                    }
                    catch (Exception error)
                    {
                        if (slot.Failure == null) Fail(slot, error);
                        Stop(slot.Failure!, error);
                    }
                }
            }
        }
        if (_stop != null) DrainQueues(_stop);
    }

    private void DrainQueues(ExceptionDispatchInfo failure)
    {
        // No later structural frame is needed to drain even unready queues.
        _ready.Clear();
        _warm.Clear();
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
            change.Old?.DispatchPageExit(change.Exit!);
            if (!change.Nested && !change.Removal) change.Slot.Window?.NotifyClose();
            if (change.Enter != null)
            {
                change.Next!.DispatchPageEnter(change.Enter);
                if (change.Next is PageView view) view.StartWarmup();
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
                    var release = slot.Window.Cleanup(slot.Published);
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
        foreach (var slot in _finished)
        {
            if (slot.Window?.Owner is ModalContainerNode)
                slot.Window.DeliverModal(slot.Published, slot.Failure, _delivery);
            if (slot.Result is CloseOperation close)
            {
                var opening = slot.Window!.Opening!;
                opening.Closing = null;
                if (slot.Published) opening.Detach();
                if (close.Waits != null)
                {
                    foreach (var wait in close.Waits)
                        FinishWait(wait, slot.Failure);
                    close.Waits = null;
                }
            }
            slot.Result.Finish(slot.Failure);
            _delivery.Add(slot.Result);
            slot.Clear();
            _free.Push(slot);
        }
        _finished.Clear();
        Delivering = true;
        try
        {
            foreach (var result in _delivery)
                result.Resume();
            _delivery.Clear();
            if (_promote.Count != 0)
            {
                Promote();
                foreach (var result in _delivery)
                    result.Resume();
                _delivery.Clear();
            }
        }
        finally { Delivering = false; }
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
