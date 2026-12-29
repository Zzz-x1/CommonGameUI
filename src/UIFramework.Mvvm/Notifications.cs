using System.ComponentModel;
using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

public static class MvvmNotifications
{
    internal sealed class IndexedChange : PropertyChangedEventArgs
    {
        internal readonly int Id;
        internal readonly int[] Dependents;

        internal IndexedChange(int id, MvvmMember member) : base(member.Name)
        {
            Id = id;
            Dependents = member.Dependents;
        }
    }

    private static class Table<T>
    {
        internal static IndexedChange[]? Changes;
    }

    // A single model can notify several runtimes. New subscriptions must be newer
    // than the snapshot taken before any of its PropertyChanged handlers ran.
    private static long _lastSubscription;
    internal static long LastSubscription => Volatile.Read(ref _lastSubscription);
    internal static long NextSubscription()
    {
        return Interlocked.Increment(ref _lastSubscription);
    }

    // One setter can reach the same binding via different models. Track only runtimes
    // actually reached by this synchronous notification, and release them before returning.
    [ThreadStatic] private static bool _collecting;
    [ThreadStatic] private static List<MvvmRuntime>? _touched;
    [ThreadStatic] private static List<IMvvmDependencies>? _reconnect;
    [ThreadStatic] private static (long? Snapshot, bool Forwarding) _delivery;

    private static long Snapshot => _delivery is { Forwarding: true, Snapshot: { } version }
        ? version : LastSubscription;

    // A dependency continues its source notification. A setter in user code starts a new one.
    internal static void Forward(IMvvmObject owner, string member)
    {
        _delivery.Forwarding = true;
        try { owner.NotifyChanged(member); }
        finally { _delivery.Forwarding = false; }
    }

    // Keep the current notification snapshot valid until all of its callbacks have run.
    internal static bool DeferReconnect(IMvvmObject owner)
    {
        if (!_collecting) return false;
        (_reconnect ??= new()).Add((IMvvmDependencies)owner);
        return true;
    }

    private static int Begin()
    {
        if (_collecting) return -1;
        _collecting = true;
        return _touched?.Count ?? 0;
    }

    // A single edit can set several properties observed by independent contexts on this thread.
    internal static int BeginEdit(MvvmRuntime runtime)
    {
        int start = Begin();
        Touch(runtime);
        return start;
    }

    internal static void EndEdit(int start, Exception? first)
    {
        Complete(start, ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal static void Touch(MvvmRuntime runtime)
    {
        if (!_collecting || runtime.InNotification) return;
        (_touched ??= new()).Add(runtime);
        runtime.InNotification = true;
        runtime.EnterInput();
    }

    /// <summary>Notify bindings of a FieldNotify property and its declared dependants without calling its setter.</summary>
    public static void NotifyChanged<TVm>(this TVm vm, string propertyName) where TVm : class
    {
        if (vm == null) throw new ArgumentNullException(nameof(vm));
        if (vm is not IMvvmObject model)
            throw new InvalidOperationException($"Cannot notify '{propertyName}' on {vm.GetType().FullName}: the object does not implement IMvvmObject.");
        model.NotifyChanged(propertyName);
    }

    private static Delegate[]? SnapshotOf(PropertyChangedEventHandler? handlers)
    {
        if (handlers?.Target is MvvmRuntime.ModelWatch watch && ReferenceEquals(handlers, watch.Handler))
            return watch.Single ??= [watch.Handler];
        return handlers?.GetInvocationList();
    }

    public static void Subscribe(IMvvmObject owner, ref PropertyChangedEventHandler? handlers, ref Delegate[]? listeners, PropertyChangedEventHandler? value)
    {
        if (value?.Target is MvvmRuntime.ModelWatch watch &&
            ReferenceEquals(value, watch.Handler) && ReferenceEquals(owner, watch.Model))
            watch.Versioned = true;
        handlers += value;
        listeners = SnapshotOf(handlers);
        if (owner is IMvvmDependencies dependencies)
        {
            try { dependencies.ObserveDependencies(); }
            catch (Exception error)
            {
                try { Unsubscribe(owner, ref handlers, ref listeners, value); }
                catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
                throw;
            }
        }
    }

    public static void Unsubscribe(IMvvmObject owner, ref PropertyChangedEventHandler? handlers, ref Delegate[]? listeners, PropertyChangedEventHandler? value)
    {
        handlers -= value;
        listeners = SnapshotOf(handlers);
        if (owner is IMvvmDependencies dependencies)
            dependencies.ObserveDependencies();
    }

    public static bool Different<T>(T previous, T current)
    {
        return !EqualityComparer<T>.Default.Equals(previous, current);
    }

    // Read through the woven dispatch only on failure. A setter may have committed before throwing.
    public static void SetterFailed<T>(IMvvmObject owner, string property, T previous, Exception original)
    {
        try
        {
            var current = (T)owner.Read(property)!;
            if (previous is IMvvmObject || current is IMvvmObject
                ? !ReferenceEquals(previous, current) : Different(previous, current))
                owner.NotifyChanged(property);
        }
        catch (Exception error) { UIFailure.AddSecondary(original, error); }
    }

    public static void Raise(PropertyChangedEventHandler? handlers, object owner, string property)
    {
        if (handlers == null) return;
        Exception? first = null;
        Deliver(handlers.GetInvocationList(), owner, new PropertyChangedEventArgs(property), Snapshot, ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    // The concrete woven type fixes the order of Describe(), including inherited members.
    public static void RaiseIndexed<T>(Delegate[]? listeners, IMvvmObject owner, int id)
    {
        if (listeners == null) return;
        var changes = Table<T>.Changes ??= BuildTable(owner);
        var source = changes[id];
        var snapshot = Snapshot;
        Exception? first = null;
        int start = source.Dependents.Length != 0 || listeners.Length > 1 ? Begin() : -1;
        try
        {
            Deliver(listeners, owner, source, snapshot, ref first);
            foreach (var dependent in source.Dependents)
                Deliver(listeners, owner, changes[dependent], snapshot, ref first);
        }
        finally
        {
            Complete(start, ref first);
        }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal static void Replace(Delegate[] listeners, WindowViewBase? window = null)
    {
        int start = Begin();
        Exception? first = null;
        try
        {
            foreach (Action<WindowViewBase?> notify in listeners)
                try { notify(window); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
        finally
        {
            Complete(start, ref first);
        }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    private static void Complete(int start, ref Exception? first)
    {
        if (start < 0) return;
        _collecting = false;
        if (_reconnect is { } pending)
        {
            _reconnect = null;
            foreach (var owner in pending)
                try { owner.ObserveDependencies(); }
                catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
        if (_touched == null) return;
        // Draining may start a new notification. Its touched range follows ours.
        var end = _touched.Count;
        for (int i = start; i < end; i++)
        {
            var runtime = _touched[i];
            runtime.InNotification = false;
            try { runtime.ExitInput(); }
            catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
        _touched.RemoveRange(start, end - start);
    }

    private static IndexedChange[] BuildTable(IMvvmObject owner)
    {
        var members = owner.Describe();
        var changes = new IndexedChange[members.Length];
        for (int i = 0; i < members.Length; i++)
            changes[i] = new IndexedChange(i, members[i]);
        return changes;
    }

    private static void Deliver(Delegate[] listeners, object owner, PropertyChangedEventArgs args, long snapshot, ref Exception? first)
    {
        var outer = _delivery;
        _delivery = (snapshot, false);
        try
        {
            foreach (PropertyChangedEventHandler listener in listeners)
            {
                try
                {
                    if (listener.Target is MvvmRuntime.ModelWatch watch) watch.Deliver(owner, args, snapshot);
                    else listener(owner, args);
                }
                catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            }
        }
        finally { _delivery = outer; }
    }
}
