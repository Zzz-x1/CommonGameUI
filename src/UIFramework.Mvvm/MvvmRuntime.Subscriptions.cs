using System.ComponentModel;

namespace UIFramework.Mvvm;

public sealed partial class MvvmRuntime
{
    internal sealed class ModelWatch
    {
        internal readonly MvvmRuntime Runtime;
        internal IMvvmObject Model = null!;
        internal readonly PropertyChangedEventHandler Handler;
        internal readonly int[] Heads;
        internal Delegate[]? Single;
        internal int Count;
        internal bool Versioned;

        internal ModelWatch(MvvmRuntime runtime, int members)
        {
            Runtime = runtime;
            Handler = Changed;
            Heads = new int[members];
        }

        internal bool Observes(string name)
        {
            if (Count == 0) return false;
            var member = Runtime.Plans.Members(Model)[name];
            if (Heads[member.Id] != 0) return true;
            foreach (int dependent in member.Dependents)
                if (Heads[dependent] != 0) return true;
            return false;
        }

        internal void Changed(object? sender, PropertyChangedEventArgs args)
        {
            // Generated sources enter Deliver with their original subscription snapshot.
            if (!Versioned) Deliver(sender, args, MvvmNotifications.LastSubscription);
        }

        internal void Deliver(object? sender, PropertyChangedEventArgs args, long snapshot)
        {
            if (Count == 0 || !ReferenceEquals(sender, Model)) return;
            if (args is MvvmNotifications.IndexedChange change)
                Runtime.Dispatch(Heads[change.Id], snapshot);
            else if (string.IsNullOrEmpty(args.PropertyName))
                Runtime.Dispatch(Heads, snapshot);
            else if (Runtime.Plans.Members(Model).TryGetValue(args.PropertyName!, out var member))
                Runtime.Dispatch(Heads[member.Id], snapshot);
        }
    }

    private struct Edge
    {
        internal ModelWatch Owner;
        internal Action Changed;
        internal long Version;
        internal int Member, Previous, Next;
    }

    // Index zero is the null link for heads, neighbours and the free list.
    private readonly Dictionary<IMvvmObject, ModelWatch> _watches = new(ReferenceComparer.Instance);
    // A generated handler must never be transferred to an ordinary event source.
    private readonly Dictionary<Type, Stack<ModelWatch>> _idleWatches = new();
    private readonly List<int> _dispatch = new();
    private Edge[] _edges = Array.Empty<Edge>();
    private int _freeEdge, _lastEdge;
    internal bool InNotification;
    internal int SubscriptionCount { get; private set; }

    internal int Subscribe(IMvvmObject model, string name, Action changed)
    {
        var members = Plans.Members(model);
        var id = members[name].Id;
        if (!_watches.TryGetValue(model, out var watch))
        {
            watch = _idleWatches.TryGetValue(model.GetType(), out var pool) && pool.Count > 0
                ? pool.Pop() : new ModelWatch(this, members.Count);
            watch.Model = model;
            _watches.Add(model, watch);
        }
        var index = _freeEdge;
        if (index == 0)
        {
            index = ++_lastEdge;
            if (index >= _edges.Length) Array.Resize(ref _edges, index * 2);
        }
        else _freeEdge = _edges[index].Next;

        ref var edge = ref _edges[index];
        edge.Version = MvvmNotifications.NextSubscription();
        edge.Owner = watch;
        edge.Member = id;
        edge.Changed = changed;
        edge.Next = watch.Heads[id];
        if (edge.Next != 0) _edges[edge.Next].Previous = index;
        watch.Heads[id] = index;
        watch.Count++;
        SubscriptionCount++;
        try
        {
            if (watch.Count == 1) model.PropertyChanged += watch.Handler;
            else if (edge.Next == 0 && model is IMvvmDependencies dependencies)
                dependencies.ObserveDependencies();
        }
        catch (Exception error)
        {
            try { Unsubscribe(index); }
            catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
            throw;
        }
        return index;
    }

    internal void Unsubscribe(int index)
    {
        if (index == 0) return;
        SubscriptionCount--;
        ref var edge = ref _edges[index];
        var watch = edge.Owner;
        bool lastMemberEdge = edge.Previous == 0 && edge.Next == 0;
        if (edge.Previous == 0) watch.Heads[edge.Member] = edge.Next;
        else _edges[edge.Previous].Next = edge.Next;
        if (edge.Next != 0) _edges[edge.Next].Previous = edge.Previous;
        edge = new Edge { Next = _freeEdge };
        _freeEdge = index;
        if (--watch.Count == 0)
        {
            var model = watch.Model;
            _watches.Remove(model);
            try { model.PropertyChanged -= watch.Handler; }
            finally { watch.Model = null!; }
            // Last unlink cleared all heads. A failed detach never reaches the pool.
            if (watch.Versioned && _dispose == null)
            {
                var type = model.GetType();
                if (!_idleWatches.TryGetValue(type, out var pool))
                    _idleWatches.Add(type, pool = new());
                pool.Push(watch);
            }
        }
        else if (lastMemberEdge && watch.Model is IMvvmDependencies dependencies)
            dependencies.ObserveDependencies();
    }

    internal void NotifyCommand(IMvvmObject model, string name)
    {
        if (_watches.TryGetValue(model, out var watch))
            Dispatch(watch.Heads[Plans.Member(model, name, MvvmMemberKind.Command).Id], MvvmNotifications.LastSubscription);
    }

    private void Collect(int head)
    {
        for (var index = head; index != 0; index = _edges[index].Next)
            _dispatch.Add(index);
    }

    private void Dispatch(int[] heads, long snapshot)
    {
        var start = _dispatch.Count;
        foreach (var head in heads)
            Collect(head);
        Deliver(start, snapshot);
    }

    private void Dispatch(int head, long snapshot)
    {
        if (head == 0) return;
        var start = _dispatch.Count;
        Collect(head);
        Deliver(start, snapshot);
    }

    private void Deliver(int start, long snapshot)
    {
        // Callbacks can replace sources, recycle edges and synchronously append another range.
        var end = _dispatch.Count;
        MvvmNotifications.Touch(this);
        EnterInput();
        Exception? first = null;
        for (var i = start; i < end; i++)
        {
            ref var edge = ref _edges[_dispatch[i]];
            if (edge.Version == 0 || edge.Version > snapshot) continue;
            try { edge.Changed(); }
            catch (Exception error) { Failure(ref first, error); }
        }
        _dispatch.RemoveRange(start, end - start);
        ExitInput(first);
    }
}
