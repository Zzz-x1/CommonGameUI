namespace UIFramework;

public interface ITransitionTiming
{
    float DurationSeconds { get; }
}

internal readonly struct PlaybackHandle
{
    internal readonly TransitionSystem? Owner;
    internal readonly int Slot;
    internal readonly long Generation;

    internal PlaybackHandle(TransitionSystem owner, int slot, long generation)
    {
        Owner = owner;
        Slot = slot;
        Generation = generation;
    }

    internal bool Stop()
    {
        return Owner != null && Owner.Stop(this);
    }

    internal bool Release()
    {
        return Owner != null && Owner.Release(this);
    }
}

internal abstract class ProgressEffect : TransitionRecipe
{
    internal abstract PlaybackHandle Reserve(WindowRequest request);
}

/// <summary>Shared by views in one UI context. The kernel advances each active system once per frame.</summary>
public abstract class TransitionSystem
{
    internal int ActiveCount { get; private protected set; }
    internal abstract bool Activate(PlaybackHandle handle, in TransitionContext context);
    internal abstract bool Stop(PlaybackHandle handle);
    internal abstract bool Release(PlaybackHandle handle);
    internal abstract void Advance(float deltaSeconds);
}

/// <summary>Keep controls in the per-playback state. References to rows are valid only during a callback.</summary>
public abstract class TransitionSystem<TState, TArgs> : TransitionSystem
    where TState : struct
    where TArgs : struct, ITransitionTiming
{
    private sealed class Binding : ProgressEffect
    {
        private readonly TransitionSystem<TState, TArgs> _system;
        private readonly TArgs _args;

        internal Binding(TransitionSystem<TState, TArgs> system, in TArgs args)
        {
            _system = system;
            _args = args;
        }

        internal override PlaybackHandle Reserve(WindowRequest request)
        {
            return _system.Reserve(request, in _args);
        }
    }

    private struct Playback
    {
        internal TState State;
        internal TArgs Args;
        internal WindowRequest Request;
        internal int Slot;
        internal float Elapsed, Duration;
        internal bool Prepared;
    }

    private struct Slot
    {
        internal long Generation;
        internal int RowOrNextFree;
    }

    // Only the active prefix is sampled. Stopped rows wait for the whole group's cleanup.
    private Playback[] _rows = Array.Empty<Playback>();
    private Slot[] _slots = Array.Empty<Slot>();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private int _free = -1;
    private long _generation;
    private bool _dispatching;
    internal int Count { get; private set; }

    public virtual void Prepare(in TransitionContext context, ref TState state, in TArgs args)
    {
    }

    public virtual float Evaluate(float progress, in TArgs args)
    {
        return progress;
    }

    public abstract void Process(float progress, ref TState state, in TArgs args);

    public virtual void Cleanup(ref TState state, in TArgs args)
    {
    }

    public IUITransition WithArgs(in TArgs args)
    {
        return new Binding(this, in args);
    }

    private void VerifyMutation()
    {
        if (Environment.CurrentManagedThreadId != _thread)
            throw new InvalidOperationException("Use the owning UI thread.");
        if (_dispatching)
            throw new InvalidOperationException("Cannot modify playback storage inside a transition callback.");
    }

    private PlaybackHandle Reserve(WindowRequest request, in TArgs args)
    {
        VerifyMutation();
        if (Count != 0 && _rows[0].Request.Owner.Context != request.Owner.Context)
            throw new InvalidOperationException("Use one transition system per UI context.");
        if (Count == _rows.Length)
        {
            int size = Count == 0 ? 4 : checked(Count * 2);
            Array.Resize(ref _rows, size);
            Array.Resize(ref _slots, size);
        }
        int id = _free < 0 ? Count : _free;
        ref Slot slot = ref _slots[id];
        if (_free >= 0) _free = slot.RowOrNextFree;
        slot.RowOrNextFree = Count;
        slot.Generation = ++_generation;
        _rows[Count++] = new Playback { Slot = id, Request = request, Args = args };
        return new PlaybackHandle(this, id, slot.Generation);
    }

    private int Lookup(PlaybackHandle handle)
    {
        VerifyMutation();
        if (handle.Owner != this) return -1;
        ref Slot slot = ref _slots[handle.Slot];
        return slot.Generation == handle.Generation ? slot.RowOrNextFree : -1;
    }

    private void Swap(int a, int b)
    {
        if (a == b) return;
        Playback temp = _rows[a];
        _rows[a] = _rows[b];
        _rows[b] = temp;
        _slots[_rows[a].Slot].RowOrNextFree = a;
        _slots[_rows[b].Slot].RowOrNextFree = b;
    }

    internal sealed override bool Activate(PlaybackHandle handle, in TransitionContext context)
    {
        int index = Lookup(handle);
        if (index < 0 || _rows[index].Prepared) return false;
        ref Playback row = ref _rows[index];
        _dispatching = true;
        try
        {
            row.Duration = row.Args.DurationSeconds;
            if (!(row.Duration >= 0) || float.IsInfinity(row.Duration))
                throw new ArgumentOutOfRangeException(nameof(ITransitionTiming.DurationSeconds));
            row.Prepared = true;
            Prepare(in context, ref row.State, in row.Args);
            if (row.Request.PlaybackCancelled) return false;
            Process(Evaluate(row.Duration == 0 ? 1 : 0, in row.Args), ref row.State, in row.Args);
            if (row.Duration == 0) return false;
        }
        finally { _dispatching = false; }
        Swap(index, ActiveCount++);
        return true;
    }

    internal sealed override bool Stop(PlaybackHandle handle)
    {
        int index = Lookup(handle);
        if (index < 0 || index >= ActiveCount) return false;
        Swap(index, --ActiveCount);
        return true;
    }

    internal sealed override void Advance(float deltaSeconds)
    {
        VerifyMutation();
        _dispatching = true;
        try
        {
            int index = 0;
            while (index < ActiveCount)
            {
                ref Playback row = ref _rows[index];
                var request = row.Request;
                Exception? failure = null;
                if (!request.PlaybackCancelled)
                {
                    row.Elapsed += deltaSeconds;
                    bool complete = row.Elapsed >= row.Duration;
                    try
                    {
                        float progress = complete ? 1 : row.Elapsed / row.Duration;
                        Process(Evaluate(progress, in row.Args), ref row.State, in row.Args);
                    }
                    catch (Exception error) { failure = error; }
                    if (!complete && failure == null)
                    {
                        index++;
                        continue;
                    }
                }
                Swap(index, --ActiveCount);
                request.ProgressEnded(failure);
                // The row moved into this index has not been sampled yet.
            }
        }
        finally { _dispatching = false; }
    }

    internal sealed override bool Release(PlaybackHandle handle)
    {
        int index = Lookup(handle);
        if (index < ActiveCount) return false;
        ref Playback row = ref _rows[index];
        _dispatching = true;
        try
        {
            if (row.Prepared) Cleanup(ref row.State, in row.Args);
        }
        finally
        {
            _dispatching = false;
            int last = --Count;
            if (index != last)
            {
                _rows[index] = _rows[last];
                _slots[_rows[index].Slot].RowOrNextFree = index;
            }
            _rows[last] = default;
            _slots[handle.Slot] = new Slot { RowOrNextFree = _free };
            _free = handle.Slot;
        }
        return true;
    }
}
