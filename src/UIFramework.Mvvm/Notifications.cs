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

    // One setter can reach the same binding via different models. Track only runtimes
    // actually reached by this synchronous notification, and release them before returning.
    [ThreadStatic] private static bool _collecting;
    [ThreadStatic] private static List<MvvmRuntime>? _touched;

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

    public static void Subscribe(IMvvmObject owner, ref PropertyChangedEventHandler? handlers, ref Delegate[]? listeners, PropertyChangedEventHandler? value)
    {
        if (handlers == null && value != null && owner is IMvvmDependencies dependencies)
        {
            handlers = value;
            try { dependencies.ObserveDependencies(true); }
            catch (Exception error)
            {
                handlers = null;
                try { dependencies.ObserveDependencies(false); }
                catch (Exception cleanup) { UIFailure.AddSecondary(error, cleanup); }
                throw;
            }
        }
        else handlers += value;
        listeners = handlers?.GetInvocationList();
    }

    public static void Unsubscribe(IMvvmObject owner, ref PropertyChangedEventHandler? handlers, ref Delegate[]? listeners, PropertyChangedEventHandler? value)
    {
        handlers -= value;
        listeners = handlers?.GetInvocationList();
        if (handlers == null && owner is IMvvmDependencies dependencies)
            dependencies.ObserveDependencies(false);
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
        Deliver(handlers.GetInvocationList(), owner, new PropertyChangedEventArgs(property), ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    // The concrete woven type fixes the order of Describe(), including inherited members.
    public static void RaiseIndexed<T>(Delegate[]? listeners, IMvvmObject owner, int id)
    {
        if (listeners == null) return;
        var changes = Table<T>.Changes ??= BuildTable(owner);
        var source = changes[id];
        Exception? first = null;
        bool outer = !_collecting && (source.Dependents.Length != 0 || listeners.Length > 1);
        int start = _touched?.Count ?? 0;
        if (outer) _collecting = true;
        try
        {
            Deliver(listeners, owner, source, ref first);
            foreach (var dependent in source.Dependents)
                Deliver(listeners, owner, changes[dependent], ref first);
        }
        finally
        {
            if (outer) Complete(start, ref first);
        }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    internal static void Replace(Delegate[] listeners, WindowViewBase? window = null)
    {
        bool outer = !_collecting;
        int start = _touched?.Count ?? 0;
        _collecting = true;
        Exception? first = null;
        try
        {
            foreach (Action<WindowViewBase?> notify in listeners)
                try { notify(window); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
        finally
        {
            if (outer) Complete(start, ref first);
        }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    private static void Complete(int start, ref Exception? first)
    {
        _collecting = false;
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

    private static void Deliver(Delegate[] listeners, object owner, PropertyChangedEventArgs args, ref Exception? first)
    {
        foreach (PropertyChangedEventHandler listener in listeners)
        {
            try { listener(owner, args); }
            catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
        }
    }
}
