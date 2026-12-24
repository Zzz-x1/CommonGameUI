using System.ComponentModel;

namespace UIFramework.Mvvm;

/// <summary>Implemented by the Weaver for models declaring cross-model dependencies.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IMvvmDependencies
{
    void ObserveDependencies(bool active);
    bool DependsOn(IMvvmObject model);
}

/// <summary>One link per observed path segment. The root is dispatched directly by woven setters.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DependencyPath
{
    private readonly IMvvmObject _owner;
    private readonly string _target;
    private readonly string[] _members;
    private readonly int _index;
    private IMvvmObject? _source;
    private DependencyPath? _child;

    private DependencyPath(IMvvmObject owner, string target, string[] members, int index)
    {
        _owner = owner;
        _target = target;
        _members = members;
        _index = index;
    }

    public static void Connect(ref DependencyPath? link, IMvvmObject owner, string target, string path, bool active)
    {
        if (!active)
        {
            link?.Detach();
            link = null;
            return;
        }
        Attach(ref link, owner, target, link?._members ?? path.Split('.'), 1, owner);
    }

    // A different instance gets a new callback identity, even on A -> B -> A.
    private static void Attach(ref DependencyPath? link, IMvvmObject owner, string target,
        string[] members, int index, IMvvmObject parent)
    {
        var source = (IMvvmObject?)parent.Read(members[index - 1]);
        if (ReferenceEquals(source, link?._source)) return;
        link?.Detach();
        link = null;
        if (source == null) return;
        if (ReferenceEquals(source, owner) || source is IMvvmDependencies dependencies && dependencies.DependsOn(owner))
            throw new InvalidOperationException("Circular dependency while observing " + target);
        var next = new DependencyPath(owner, target, members, index) { _source = source };
        // Adding the first listener can synchronously connect the source's own paths.
        link = next;
        try
        {
            next.ConnectChild(source);
            source.PropertyChanged += next.Changed;
        }
        catch
        {
            link = null;
            next.Detach();
            throw;
        }
    }

    public static bool Reaches(DependencyPath? link, IMvvmObject model)
    {
        for (; link != null; link = link._child)
        {
            if (ReferenceEquals(link._source, model) ||
                link._source is IMvvmDependencies dependencies && dependencies.DependsOn(model))
                return true;
        }
        return false;
    }

    private void ConnectChild(IMvvmObject source)
    {
        if (_index + 1 < _members.Length)
            Attach(ref _child, _owner, _target, _members, _index + 1, source);
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (_source == null || !ReferenceEquals(sender, _source) || args.PropertyName != _members[_index]) return;
        ConnectChild(_source);
        _owner.NotifyChanged(_target);
    }

    private void Detach()
    {
        _child?.Detach();
        _child = null;
        var source = _source;
        _source = null;
        if (source != null) source.PropertyChanged -= Changed;
    }
}
