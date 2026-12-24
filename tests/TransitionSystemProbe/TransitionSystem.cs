#nullable enable
using System;

namespace TransitionSystemProbe
{
    // The scheduler stores value handles, never an array index or a ref to a row.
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

        internal bool Prepare(in TransitionContext context, float durationSeconds)
        {
            return Owner != null && Owner.Activate(this, in context, durationSeconds);
        }

        internal bool Stop()
        {
            return Owner != null && Owner.Stop(this);
        }

        internal bool FinishGroup()
        {
            return Owner != null && Owner.Release(this);
        }
    }

    // The kernel can advance a heterogeneous list of systems once per frame.
    public abstract class TransitionSystem
    {
        internal abstract bool Activate(PlaybackHandle handle, in TransitionContext context, float seconds);
        internal abstract bool Stop(PlaybackHandle handle);
        internal abstract bool Release(PlaybackHandle handle);
        internal abstract void Advance(float deltaSeconds, Action<PlaybackHandle, Exception?> report);
    }

    public readonly struct BoundTransition<TState, TArgs>
        where TState : struct
        where TArgs : struct
    {
        private readonly TransitionSystem<TState, TArgs> _system;
        private readonly TArgs _args;

        internal BoundTransition(TransitionSystem<TState, TArgs> system, in TArgs args)
        {
            _system = system;
            _args = args;
        }

        internal PlaybackHandle Reserve()
        {
            return _system.Reserve(in _args);
        }
    }

    // Use one system instance per UI context. Never retain a byref after a callback.
    public abstract class TransitionSystem<TState, TArgs> : TransitionSystem
        where TState : struct
        where TArgs : struct
    {
        private struct Playback
        {
            internal TState State;
            internal TArgs Args;
            internal int Slot;
            internal float Elapsed;
            internal float Duration;
            internal bool Prepared;
        }

        private struct Slot
        {
            internal long Generation;
            internal int RowOrNextFree;
        }

        // [0, ActiveCount) sampled; [ActiveCount, Count) reserved or awaiting group cleanup.
        private Playback[] _rows = Array.Empty<Playback>();
        private Slot[] _slots = Array.Empty<Slot>();
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private int _free = -1;
        private long _generation;
        private bool _dispatching;

        internal int ActiveCount { get; private set; }
        internal int Count { get; private set; }

        public virtual void Prepare(in TransitionContext context, ref TState state, in TArgs args)
        {
        }

        public abstract void Process(float progress, ref TState state, in TArgs args);

        public virtual void Cleanup(ref TState state, in TArgs args)
        {
        }

        public BoundTransition<TState, TArgs> WithArgs(in TArgs args)
        {
            return new BoundTransition<TState, TArgs>(this, in args);
        }

        private void VerifyMutation()
        {
            if (Environment.CurrentManagedThreadId != _thread)
                throw new InvalidOperationException("Use the owning UI thread.");
            if (_dispatching)
                throw new InvalidOperationException("Enqueue changes for the next kernel boundary.");
        }

        internal PlaybackHandle Reserve(in TArgs args)
        {
            VerifyMutation();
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
            _rows[Count++] = new Playback { Slot = id, Args = args };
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

        // The group owner records the handle before calling Prepare. Partial preparation
        // still requires Cleanup; a reservation canceled before Prepare does not.
        internal sealed override bool Activate(PlaybackHandle handle, in TransitionContext context, float seconds)
        {
            int i = Lookup(handle);
            if (i < 0 || _rows[i].Prepared) return false;
            if (!(seconds >= 0) || float.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            ref Playback row = ref _rows[i];
            row.Prepared = true;
            row.Duration = seconds;
            _dispatching = true;
            try
            {
                Prepare(in context, ref row.State, in row.Args);
            }
            finally
            {
                _dispatching = false;
            }
            Swap(i, ActiveCount++);
            return true;
        }

        internal sealed override bool Stop(PlaybackHandle handle)
        {
            int i = Lookup(handle);
            if (i < 0 || i >= ActiveCount) return false;
            Swap(i, --ActiveCount);
            return true;
        }

        // The host supplies elapsed time. The report callback only records a receipt.
        internal sealed override void Advance(float deltaSeconds, Action<PlaybackHandle, Exception?> report)
        {
            VerifyMutation();
            if (!(deltaSeconds >= 0) || float.IsInfinity(deltaSeconds))
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            _dispatching = true;
            try
            {
                int i = 0;
                while (i < ActiveCount)
                {
                    ref Playback row = ref _rows[i];
                    row.Elapsed += deltaSeconds;
                    bool complete = row.Elapsed >= row.Duration;
                    float progress = complete ? 1f : row.Elapsed / row.Duration;
                    Exception? failure = null;
                    try
                    {
                        Process(progress, ref row.State, in row.Args);
                    }
                    catch (Exception error)
                    {
                        failure = error;
                    }

                    if (!complete && failure == null)
                    {
                        i++;
                        continue;
                    }

                    int id = row.Slot;
                    Swap(i, --ActiveCount);
                    report(new PlaybackHandle(this, id, _slots[id].Generation), failure);
                    // The moved row at i has not been sampled yet.
                }
            }
            finally
            {
                _dispatching = false;
            }
        }

        // Only the owner of the entire group may release stopped segments.
        internal sealed override bool Release(PlaybackHandle handle)
        {
            int i = Lookup(handle);
            if (i < ActiveCount) return false; // Also rejects missing and stale handles (-1).
            ref Playback row = ref _rows[i];
            _dispatching = true;
            try
            {
                if (row.Prepared) Cleanup(ref row.State, in row.Args);
            }
            finally
            {
                _dispatching = false;
                int last = --Count;
                if (i != last)
                {
                    _rows[i] = _rows[last];
                    _slots[_rows[i].Slot].RowOrNextFree = i;
                }
                _rows[last] = default;
                _slots[handle.Slot] = new Slot { RowOrNextFree = _free };
                _free = handle.Slot;
            }
            return true;
        }
    }
}
