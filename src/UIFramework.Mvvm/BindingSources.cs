namespace UIFramework.Mvvm;

internal interface IReplaceableSource
{
    event Action Changed;
}

public sealed class BindingSource<TVm> : IReplaceableSource where TVm : class
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private TVm? _value;
    private event Action? Changed;

    event Action IReplaceableSource.Changed
    {
        add { VerifyAccess(); Changed += value; }
        remove { VerifyAccess(); Changed -= value; }
    }

    public TVm? Value
    {
        get { VerifyAccess(); return _value; }
        set
        {
            VerifyAccess();
            if (ReferenceEquals(_value, value)) return;
            _value = value;
            if (Changed == null) return;
            Exception? first = null;
            foreach (Action notify in Changed.GetInvocationList())
            {
                try { notify(); }
                catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    private void VerifyAccess()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Use the source's UI thread.");
    }
}

/// <summary>Projects struct members for generated window bindings at read time.</summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class ArgumentSelector
{
    public static TValue Read<TArgs, TValue>(WindowView<TArgs> view, Func<TArgs, TValue> select)
        where TArgs : struct
    {
        return select(view.CommittedParameters);
    }
}

/// <summary>Generated paths resolve owners only when a binding reads its inputs.</summary>
public readonly struct SourcePath<T> where T : class
{
    internal readonly Func<BindingScope.TypedConnection?, T?> Resolve;

    private SourcePath(Func<BindingScope.TypedConnection?, T?> resolve)
    {
        Resolve = resolve;
    }

    public static SourcePath<T> Fixed(T value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return new(_ => value);
    }

    public static SourcePath<T> Replaceable(BindingSource<T> source)
    {
        return new(binding =>
        {
            var value = source.Value;
            binding?.WatchRoot(source, value != null);
            return value;
        });
    }

    public static SourcePath<T> Arguments(WindowView<T> view)
    {
        return new(binding => binding?.WatchWindow(view) != false ? view.CommittedParameters : null);
    }

    public static SourcePath<WindowView<TArgs>> Window<TArgs>(WindowView<TArgs> view)
    {
        return new(binding => binding?.WatchWindow(view) != false ? view : null);
    }

    public SourcePath<TChild> Child<TChild>(string name, Func<T, TChild?> read) where TChild : class
    {
        var parent = Resolve;
        return new(binding =>
        {
            var owner = parent(binding);
            if (owner == null) return null;
            binding?.WatchProperty(owner, name, typeof(TChild), parent, branch: true);
            return read(owner);
        });
    }

    public PropertyRef<T, TValue> Property<TValue>(string name, Func<T, TValue> read)
    {
        return new(this, name, read);
    }

    public CommandRef<T> Command(string name)
    {
        return new(this, name);
    }
}

public readonly struct CommandRef<T> where T : class
{
    internal readonly SourcePath<T> Path;
    internal readonly string Name;

    internal CommandRef(SourcePath<T> path, string name)
    {
        Path = path;
        Name = name;
    }
}

public readonly struct PropertyRef<TOwner, TValue> where TOwner : class
{
    private readonly SourcePath<TOwner> _path;
    private readonly Func<TOwner, TValue> _read;
    private readonly bool _hasFallback;
    private readonly TValue _fallback;
    internal readonly string Name;

    internal PropertyRef(SourcePath<TOwner> path, string name, Func<TOwner, TValue> read,
        bool hasFallback = false, TValue fallback = default!)
    {
        _path = path;
        Name = name;
        _read = read;
        _hasFallback = hasFallback;
        _fallback = fallback;
    }

    public PropertyRef<TOwner, TValue> WhenNull(TValue fallback)
    {
        return new(_path, Name, _read, true, fallback);
    }

    internal TValue Read(BindingScope.TypedConnection binding)
    {
        var owner = _path.Resolve(binding);
        if (owner == null)
        {
            if (!binding.Ready || _hasFallback) return _fallback;
            throw new InvalidOperationException("Null binding path: " + Name);
        }
        binding.WatchProperty(owner, Name, typeof(TValue), _path.Resolve);
        return _read(owner);
    }
}
