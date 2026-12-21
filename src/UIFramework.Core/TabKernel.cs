using System.Runtime.ExceptionServices;

namespace UIFramework;

// Only the adapter registers callbacks on tokens that may be cancelled by workers.
// The supplied wake action must run on the UI thread.
internal interface ITabCancellationHost
{
    CancellationTokenRegistration RegisterCancellation(CancellationToken token, Action wake);
}

// Only prepared, independent embedded leaf pages participate in this first driver.
// The host owns frame advancement and hands off all external signals before calling Core.
internal sealed class TabKernel(UIContext ui)
{
    internal enum Wait { None, Preparation, Cleanup, Cancellation }

    internal readonly struct Receipt(TabKernel kernel, int index, long generation, Wait wait)
    {
        internal void Complete(Exception? error = null)
        {
            kernel.Receive(index, generation, wait, error);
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
        internal TabContainerNode Tabs = null!;
        internal UINode Target = null!;
        internal UIOperation Result = null!;
        internal Slot? Next;
        internal Wait Waiting;
        internal CancellationToken Token;
        internal CancellationTokenRegistration Registration;
        internal Action<Receipt>? Cleanup;
        internal ExceptionDispatchInfo? Failure;
        internal bool Runnable, Published, Enabled;

        internal void Clear()
        {
            Tabs = null!;
            Target = null!;
            Result = null!;
            Next = null;
            Token = default;
            Registration = default;
            Cleanup = null;
            Failure = null;
            Published = Enabled = false;
            Order = 0;
        }
    }

    private readonly struct Change(Slot slot, UINode old)
    {
        internal readonly Slot Slot = slot;
        internal readonly UINode Old = old;
        internal readonly bool WasVisible = old.IsVisible;
        internal readonly bool WasActive = old.IsActive;
        internal readonly bool Visible = slot.Tabs.IsVisible;
        internal readonly bool Active = slot.Tabs.IsActive && slot.Tabs.Context.AllowsInput(slot.Target);
        internal readonly LifecycleContext Exit = new(old, slot.Tabs, LifecycleReason.Switch, old, slot.Target);
        internal readonly LifecycleContext Enter = new(slot.Target, slot.Tabs, LifecycleReason.Switch, old, slot.Target);
    }

    private readonly struct Write(IUIElement element, bool input, bool previous)
    {
        internal void Apply(bool restore)
        {
            var value = restore ? previous : !previous;
            if (input) element.SetInteractive(value);
            else element.SetVisible(value);
        }
    }

    private List<(int Index, long Order, Wait Wait, Exception? Error)> _incoming = new(), _collected = new();
    private readonly List<Slot> _slots = new();
    private readonly Stack<Slot> _free = new();
    private readonly Dictionary<TabContainerNode, (Slot Head, Slot Tail)> _queues = new();
    private List<Slot> _ready = new(), _batch = new();
    private readonly List<Change> _changes = new();
    private readonly List<Write> _writes = new();
    private readonly List<Slot> _finished = new();
    private readonly List<UIOperation> _delivery = new();
    private long _order;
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
        if (prepare != null && token.CanBeCanceled && ui.Host is not ITabCancellationHost)
            throw new InvalidOperationException("Suspended cancellation requires a UI host handoff.");
        var target = tabs.PreparedPage(name);
        if (tabs.Context != ui || tabs.HasPendingOperations || tabs.Current?.Node is not { } old ||
            !Available(tabs, old, target))
            throw new InvalidOperationException("Expected prepared embedded tabs in this context.");

        _accepting++;
        try { return Accept(tabs, old, target, token, prepare, cleanup); }
        finally
        {
            _accepting--;
            if (_shutdown != null) DrainShutdown();
        }
    }

    private UIOperation Accept(TabContainerNode tabs, UINode old, UINode target, CancellationToken token,
        Action<Receipt>? prepare, Action<Receipt>? cleanup)
    {
        var slot = _free.Count == 0 ? new Slot(_slots.Count) : _free.Pop();
        if (slot.Index == _slots.Count) _slots.Add(slot);
        slot.Order = ++_order;
        slot.Result = new UIOperation();
        slot.Tabs = tabs;
        slot.Target = target;
        slot.Token = token;
        slot.Cleanup = cleanup;
        if (_queues.TryGetValue(tabs, out var queue))
        {
            queue.Tail.Next = slot;
            _queues[tabs] = (queue.Head, slot);
            // An adapter may enqueue a successor while the new page is being enabled.
            if (queue.Head.Enabled && !queue.Head.Published)
            {
                queue.Head.Enabled = false;
                queue.Head.Target.Element!.SetInteractive(false);
            }
        }
        else
        {
            _queues.Add(tabs, (slot, slot));
            var disable = old.IsInteractive;
            old.ProtectTab(true);
            if (disable && old.Element != null)
            {
                try { old.Element.SetInteractive(false); }
                catch (Exception error) { Fail(slot, error); }
            }
        }

        if (prepare != null && slot.Failure == null && !token.IsCancellationRequested)
            BeginWait(slot, Wait.Preparation, prepare);
        Schedule(slot);
        return slot.Result;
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
                slot.Registration = ((ITabCancellationHost)ui.Host).RegisterCancellation(slot.Token, wake.Wake);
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
        if (slot.Runnable || _queues[slot.Tabs].Head != slot) return;
        if (slot.Waiting == Wait.Preparation && !slot.Token.IsCancellationRequested && !Stopped &&
            slot.Target.State == NodeState.Ready && slot.Tabs.Current != null) return;
        slot.Runnable = true;
        _ready.Add(slot);
    }

    internal void Invalidate(UINode node)
    {
        ui.Host.VerifyAccess();
        if (node.Parent is TabContainerNode tabs && _queues.TryGetValue(tabs, out var queue) &&
            (queue.Head.Target == node || tabs.Current?.Node == node) && queue.Head.Waiting == Wait.Preparation)
        {
            queue.Head.Waiting = Wait.None;
            Schedule(queue.Head);
        }
    }

    internal void Advance(Action? refresh = null)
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
            if (_batch.Count != 0)
            {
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
        var expected = wait == Wait.Cancellation ? Wait.Preparation : wait;
        if (slot.Order != generation || slot.Waiting != expected) return;
        _incoming.Add((index, generation, wait, error));
        if (_shutdown != null) DrainShutdown();
    }

    private void Collect()
    {
        (_incoming, _collected) = (_collected, _incoming);
        foreach (var item in _collected)
        {
            var slot = _slots[item.Index];
            if (slot.Order != item.Order) continue;
            if (item.Wait == Wait.Cancellation)
            {
                if (slot.Waiting == Wait.Preparation) Schedule(slot);
                continue;
            }
            if (slot.Waiting != item.Wait) continue;
            slot.Waiting = Wait.None;
            if (item.Error != null) Fail(slot, item.Error);
            if (item.Wait == Wait.Cleanup) _finished.Add(slot);
            else Schedule(slot);
        }
        _collected.Clear();
    }

    private void Validate()
    {
        if (_batch.Count > 1)
            _batch.Sort(static (a, b) => a.Order.CompareTo(b.Order));
        foreach (var slot in _batch)
        {
            slot.Runnable = false;
            slot.Waiting = Wait.None;
            var old = slot.Tabs.Current?.Node;
            if (slot.Failure != null) continue;
            if (old == null || !Available(slot.Tabs, old, slot.Target))
                Fail(slot, new ObjectDisposedException(slot.Target.Name));
        }

        // Check cancellation after all potentially reentrant validation diagnostics.
        foreach (var slot in _batch)
        {
            if (slot.Failure != null) continue;
            var old = slot.Tabs.Current!.Node;
            if (slot.Token.IsCancellationRequested)
                slot.Failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(slot.Token));
            else if (old != slot.Target)
                _changes.Add(new Change(slot, old));
        }
    }

    private void WriteValue(UINode node, bool input, bool previous, bool value)
    {
        if (previous == value || node.Element == null) return;
        var write = new Write(node.Element, input, previous);
        _writes.Add(write);
        write.Apply(false);
    }

    private void Commit()
    {
        // Cancellation is closed for the entire validated batch.
        try
        {
            foreach (var change in _changes)
            {
                var slot = change.Slot;
                WriteValue(change.Old, false, change.WasVisible, false);
                WriteValue(slot.Target, false, false, change.Visible);
                slot.Enabled = slot.Next == null && change.Active && slot.Tabs.IsInteractive && slot.Target.Element != null;
                WriteValue(slot.Target, true, false, slot.Enabled);
            }
        }
        catch (Exception error)
        {
            var failure = ExceptionDispatchInfo.Capture(error);
            ui.Report(error, "Tab display write");
            for (int i = _writes.Count - 1; i >= 0; i--)
            {
                try { _writes[i].Apply(true); }
                catch (Exception secondary) { Stop(failure, secondary); }
            }
            foreach (var change in _changes)
                change.Slot.Failure = failure;
            _changes.Clear();
        }
        _writes.Clear();

        foreach (var change in _changes)
        {
            var slot = change.Slot;
            change.Old.PublishTabState(false, false, false);
            change.Old.ProtectTab(false);
            slot.Target.PublishTabState(true, change.Visible, change.Active);
            slot.Target.ProtectTab(slot.Next != null);
            slot.Published = true;
            slot.Tabs.PublishSelection(slot.Target);
        }
    }

    private void ReleaseHeads()
    {
        foreach (var slot in _batch)
        {
            slot.Enabled = false;
            slot.Registration.Dispose();
            var tabs = slot.Tabs;
            if (slot.Next != null)
            {
                _queues[tabs] = (slot.Next, _queues[tabs].Tail);
                Schedule(slot.Next);
                slot.Next = null;
            }
            else
            {
                _queues.Remove(tabs);
                if (!slot.Published &&
                    tabs.Current?.Node is { State: NodeState.Ready } old)
                {
                    old.ProtectTab(false);
                    try
                    {
                        if (old.IsInteractive) old.Element?.SetInteractive(true);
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
        foreach (var queue in _queues.Values)
        {
            for (var slot = queue.Head; slot != null; slot = slot.Next)
            {
                slot.Registration.Dispose();
                slot.Runnable = false;
                slot.Waiting = Wait.None;
                slot.Failure ??= failure;
                _batch.Add(slot);
            }
        }
        _queues.Clear();
    }

    private void Notify()
    {
        foreach (var change in _changes)
        {
            change.Old.DispatchTabState(change.Exit, false, change.WasVisible, change.WasActive);
            change.Slot.Target.DispatchTabState(change.Enter, true, change.Visible, change.Active);
        }
        foreach (var change in _changes)
        {
            change.Old.DispatchTabExit(change.Exit);
            change.Slot.Target.DispatchTabEnter(change.Enter);
        }
        _changes.Clear();
    }

    private void Cleanup()
    {
        foreach (var slot in _batch)
        {
            slot.Next = null;
            var cleanup = slot.Cleanup;
            slot.Cleanup = null;
            if (cleanup != null) BeginWait(slot, Wait.Cleanup, cleanup);
            if (slot.Waiting == Wait.None) _finished.Add(slot);
        }
        _batch.Clear();
    }

    private void Deliver()
    {
        foreach (var slot in _finished)
        {
            slot.Result.Finish(slot.Failure);
            _delivery.Add(slot.Result);
            slot.Clear();
            _free.Push(slot);
        }
        _finished.Clear();
        foreach (var result in _delivery)
            result.Resume();
        _delivery.Clear();
    }

    private void Fail(Slot slot, Exception error)
    {
        ui.Report(error, "Tab operation");
        if (slot.Failure == null) slot.Failure = ExceptionDispatchInfo.Capture(error);
        else UIFailure.AddSecondary(slot.Failure.SourceException, error);
    }

    private void Stop(ExceptionDispatchInfo failure, Exception secondary)
    {
        _stop ??= failure;
        UIFailure.AddSecondary(failure.SourceException, secondary);
        ui.Report(secondary, "Tab restoration");
    }
}
