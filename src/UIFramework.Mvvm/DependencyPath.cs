using System.ComponentModel;

namespace UIFramework.Mvvm;

/// <summary>Implemented by the Weaver for models declaring cross-model dependencies.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IMvvmDependencies
{
    void ObserveDependencies();
    bool DependsOn(DependencyPath pending, DependencyPath via);
}

/// <summary>One link per observed path segment. The root is dispatched directly by woven setters.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DependencyPath
{
    private readonly IMvvmObject _owner;
    private readonly string _target;
    private readonly string[] _members;
    private readonly int _index;
    private readonly MvvmRuntime? _runtime;
    private int _edge;
    private IMvvmObject? _source;
    private DependencyPath? _child;

    private DependencyPath(IMvvmObject owner, string target, string[] members, int index, MvvmRuntime? runtime)
    {
        _owner = owner;
        _target = target;
        _members = members;
        _index = index;
        _runtime = runtime;
    }

    public static void Connect(ref DependencyPath? link, IMvvmObject owner, string target, string path,
        Delegate[]? listeners, bool rootChanged)
    {
        if (!Observed(listeners, target, out var runtime))
        {
            link?.Detach();
            link = null;
            return;
        }
        if (link != null && !rootChanged && (link._runtime == runtime || MvvmNotifications.DeferReconnect(owner))) return;
        var members = link?._members ?? runtime?.Plans.Path(path) ?? path.Split('.');
        Attach(ref link, owner, target, members, 1, owner, runtime);
    }

    private static bool Observed(Delegate[]? listeners, string target, out MvvmRuntime? runtime)
    {
        runtime = null;
        if (listeners == null) return false;
        // One interested runtime is enough. Notifying the owner reaches every observer.
        bool direct = false;
        foreach (var listener in listeners)
        {
            if (listener.Target is not MvvmRuntime.ModelWatch watch) direct = true;
            else if (watch.Observes(target))
            {
                runtime = watch.Runtime;
                return true;
            }
        }
        return direct;
    }

    // A different instance gets a new callback identity, even on A -> B -> A.
    private static void Attach(ref DependencyPath? link, IMvvmObject owner, string target,
        string[] members, int index, IMvvmObject parent, MvvmRuntime? runtime)
    {
        var source = (IMvvmObject?)parent.Read(members[index - 1]);
        if (ReferenceEquals(source, link?._source) && link?._runtime == runtime) return;
        link?.Detach();
        link = null;
        if (source == null) return;
        var next = new DependencyPath(owner, target, members, index, runtime) { _source = source };
        if (next.FormsCycle(next))
            throw new InvalidOperationException("Circular dependency while observing " + target);
        // Adding the first listener can synchronously connect the source's own paths.
        link = next;
        try
        {
            next.ConnectChild(source);
            if (runtime == null) source.PropertyChanged += next.Changed;
            else next._edge = runtime.Subscribe(source, members[index], next.Notify);
        }
        catch
        {
            link = null;
            next.Detach();
            throw;
        }
    }

    private bool Observes(string target)
    {
        if (_runtime == null) return true;
        var members = _runtime.Plans.Members(_source!);
        var source = members[target];
        var watched = members[_members[_index]].Id;
        return source.Id == watched || Array.IndexOf(source.Dependents, watched) >= 0;
    }

    private bool FormsCycle(DependencyPath pending)
    {
        return ReferenceEquals(_source, pending._owner) && Observes(pending._target) ||
            _source is IMvvmDependencies dependencies && dependencies.DependsOn(pending, this);
    }

    public static bool Reaches(DependencyPath? link, DependencyPath pending, DependencyPath via)
    {
        if (link == null || !via.Observes(link._target)) return false;
        for (; link != null; link = link._child)
        {
            if (link.FormsCycle(pending)) return true;
        }
        return false;
    }

    private void ConnectChild(IMvvmObject source)
    {
        if (_index + 1 < _members.Length)
            Attach(ref _child, _owner, _target, _members, _index + 1, source, _runtime);
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (_source == null || !ReferenceEquals(sender, _source) || args.PropertyName != _members[_index]) return;
        Notify();
    }

    private void Notify()
    {
        ConnectChild(_source!);
        MvvmNotifications.Forward(_owner, _target);
    }

    private void Detach()
    {
        if (_source == null) return;
        _child?.Detach();
        _child = null;
        var source = _source;
        _source = null;
        if (_runtime != null) _runtime.Unsubscribe(_edge);
        else source.PropertyChanged -= Changed;
    }
}
