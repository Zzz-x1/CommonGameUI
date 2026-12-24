using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

public sealed partial class MvvmRuntime
{
    private struct Slot
    {
        internal BindingScope.PropertyConnection? Binding;
        internal long Version;
        internal int Next;
    }

    private readonly struct Ticket(int index, long version, long order) : IComparable<Ticket>
    {
        internal readonly int Index = index;
        internal readonly long Version = version;
        private readonly long Order = order;

        public int CompareTo(Ticket other)
        {
            return Order.CompareTo(other.Order);
        }
    }

    private sealed class Batch
    {
        internal List<Ticket> Pending = new();
        internal List<Ticket> Current = new();
        internal bool Running;
    }

    private readonly Batch _immediate = new();
    private readonly Batch _lists = new();
    private readonly List<UIFrameClock> _clocks = new();
    private readonly Batch _frame = new();
    private Slot[] _slots = Array.Empty<Slot>();
    private int _free = -1;
    private int _used;
    private int _depth;
    private long _order;

    internal long NextOrder()
    {
        return ++_order;
    }

    internal void EnterInput()
    {
        _depth++;
    }

    internal void ExitInput(Exception? first = null)
    {
        if (--_depth == 0) Drain(ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal void Schedule(BindingScope.PropertyConnection binding, bool immediate)
    {
        if (_dispose != null || binding.Pending >= 0) return;
        int index = _free;
        if (index >= 0) _free = _slots[index].Next;
        else
        {
            if (_used == _slots.Length) Array.Resize(ref _slots, Math.Max(8, _used * 2));
            index = _used++;
        }
        binding.Pending = index;
        ref var slot = ref _slots[index];
        slot.Binding = binding;
        var list = (immediate ? _immediate : binding.List != null ? _lists : _frame).Pending;
        // Bound stale work even if bindings are repeatedly created and removed between ticks.
        if (list.Count >= 2 * _slots.Length)
        {
            int kept = 0;
            for (int i = 0; i < list.Count; i++)
                if (Valid(list[i])) list[kept++] = list[i];
            list.RemoveRange(kept, list.Count - kept);
        }
        list.Add(new Ticket(index, slot.Version, binding.Order));
        if (!immediate || _depth != 0) return;
        Exception? first = null;
        Drain(ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal void Cancel(int index)
    {
        if (index < 0) return;
        ref var slot = ref _slots[index];
        slot.Binding!.Pending = -1;
        slot.Binding = null;
        slot.Version++;
        slot.Next = _free;
        _free = index;
    }

    private bool Valid(Ticket ticket)
    {
        return _slots[ticket.Index].Version == ticket.Version;
    }

    private void ClearQueues()
    {
        foreach (var ticket in _immediate.Pending)
            if (Valid(ticket)) Cancel(ticket.Index);
        foreach (var ticket in _frame.Pending)
            if (Valid(ticket)) Cancel(ticket.Index);
        _immediate.Pending.Clear();
        foreach (var ticket in _lists.Pending)
            if (Valid(ticket)) Cancel(ticket.Index);
        _lists.Pending.Clear();
        _frame.Pending.Clear();
        // Disposing between the structural tick and draw must release this runtime's turn.
        if (!_lists.Running && _clocks.Count != 0) Deliver(_lists, ref _idleFailure);
    }

    private void Drain(ref Exception? first)
    {
        if (_immediate.Running) return;
        for (int round = 0; _immediate.Pending.Count != 0; round++)
        {
            if (round == 128)
            {
                foreach (var ticket in _immediate.Pending)
                    if (Valid(ticket)) Cancel(ticket.Index);
                _immediate.Pending.Clear();
                var error = new InvalidOperationException("Immediate bindings did not stabilize in 128 rounds.");
                Report(error, "MVVM feedback cycle");
                Failure(ref first, error);
                return;
            }
            Deliver(_immediate, ref first);
        }
    }

    private void Deliver(Batch batch, ref Exception? first)
    {
        (batch.Current, batch.Pending) = (batch.Pending, batch.Current);
        batch.Running = true;
        try
        {
            if (batch == _lists)
                foreach (var clock in _clocks) clock.BeginPresentation();
            if (batch.Current.Count > 1) batch.Current.Sort();
            foreach (var ticket in batch.Current)
            {
                if (!Valid(ticket)) continue;
                var binding = _slots[ticket.Index].Binding!;
                // Until this point subsequent writes still belong to this visit.
                Cancel(ticket.Index);
                try { binding.Refresh(); }
                catch (Exception error) { binding.Report(error); Failure(ref first, error); }
            }
        }
        finally
        {
            batch.Current.Clear();
            if (batch == _lists)
            {
                foreach (var clock in _clocks)
                    try { clock.EndPresentation(); }
                    catch (Exception error) { Failure(ref first, error); }
                _clocks.Clear();
            }
            batch.Running = false;
        }
    }

    internal void BeforeWarmup(UIFrameClock clock)
    {
        if (_lists.Pending.Count == 0 || _clocks.Contains(clock)) return;
        _clocks.Add(clock);
        clock.AwaitPresentation();
    }

    /// <summary>Present pending property bindings once at the host's UI frame boundary.</summary>
    public void FlushBindings()
    {
        if (_frame.Running || _lists.Running) throw new InvalidOperationException("Cannot reenter the MVVM frame flush.");
        if (_depth != 0) return;
        Exception? first = null;
        // Reassign rows and cancel obsolete tickets before presenting their controls.
        if (_lists.Pending.Count != 0) Deliver(_lists, ref first);
        if (_frame.Pending.Count != 0) Deliver(_frame, ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }
}

internal sealed partial class BindingScope
{
    internal readonly struct BindingMember(string path, object? root = null)
    {
        internal readonly string Path = path;
        internal readonly object? Root = root;

        public override string ToString()
        {
            return Path;
        }
    }

    internal abstract class PropertyConnection : IDisposable, ILifetimeBinding
    {
        protected readonly BindingScope Scope;
        protected readonly BindingUpdateTiming Timing;
        private bool _hiddenDirty;
        protected bool NeedsRefresh => _hiddenDirty || Pending >= 0;
        protected bool Updating;
        internal readonly long Order;
        internal int Pending = -1;
        internal BindingMember[] Sources { get; }
        internal bool Disposed { get; private set; }
        internal virtual IListBinding? List => null;
        internal bool Paused { get; set; }
        protected bool Active => !Disposed && !Paused && Scope._dispose == null && !Scope.Dormant;

        protected PropertyConnection(BindingScope scope, BindingMember[] sources, BindingUpdateTiming timing)
        {
            Scope = scope;
            Sources = sources;
            Timing = timing;
            Order = scope._runtime.NextOrder();
        }

        protected void ValidateTiming()
        {
            if (Timing != BindingUpdateTiming.Immediate && Timing != BindingUpdateTiming.EndOfFrame)
                throw new ArgumentOutOfRangeException("timing", Timing, "Unknown binding update timing.");
        }

        protected void RequestRefresh()
        {
            Request(Timing == BindingUpdateTiming.Immediate);
        }

        protected void Request(bool immediate)
        {
            if (!Active) return;
            Scope.Node.Context.Host.VerifyAccess();
            if (Scope.Hidden) _hiddenDirty = true;
            else Scope._runtime.Schedule(this, immediate);
        }

        // Outside entry preparation a hidden row still needs its list to verify the assignment.
        private bool RefreshImmediately => List == null && (Scope.ListRow == null || Scope.Previewing);

        public void Show()
        {
            if (!NeedsRefresh) return;
            CancelPending();
            Request(RefreshImmediately);
        }

        public void Sleep()
        {
            CancelPending();
            if (!Disposed) Suspend();
        }

        public void Wake()
        {
            if (Disposed) return;
            Resume();
            if (RefreshOnWake) Request(RefreshImmediately);
        }

        protected virtual bool RefreshOnWake => true;

        protected virtual void Suspend()
        { }
        protected virtual void Resume()
        { }

        internal void CancelPending()
        {
            _hiddenDirty = false;
            Scope._runtime.Cancel(Pending);
        }

        internal void RefreshNow()
        {
            CancelPending();
            Refresh();
        }

        internal void Refresh()
        {
            if (!Active || Updating) return;
            if (Scope.Hidden) { _hiddenDirty = true; return; }
            Scope._runtime.EnterInput();
            Updating = true;
            Exception? first = null;
            try
            {
                Scope.Node.Context.Host.VerifyAccess();
                ApplyCurrent();
            }
            catch (Exception error)
            {
                // A failed presentation is retried only when explicitly shown again.
                if (Scope.Previewing) _hiddenDirty = true;
                first = error;
            }
            finally
            {
                Updating = false;
                Scope._runtime.ExitInput(first);
            }
        }

        internal void Report(Exception error)
        {
            Scope._runtime.Report(error, $"MVVM binding {Scope.Node.Name}: {string.Join(", ", Sources)}");
        }

        protected abstract void ApplyCurrent();
        protected abstract void Disconnect();
        public void Dispose()
        {
            if (Disposed) return;
            Disposed = true;
            CancelPending();
            if (Scope._dispose == null) Scope._bindings.Remove(this);
            Disconnect();
        }
    }
}
