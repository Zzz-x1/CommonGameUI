namespace UIFramework.Mvvm;

internal interface IReplaceableSource
{
    event Action<WindowViewBase?> Changed;
}

public sealed class BindingSource<TVm> : IReplaceableSource where TVm : class
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private TVm? _value;
    private Action<WindowViewBase?>? _changed;
    private Delegate[]? _listeners;

    event Action<WindowViewBase?> IReplaceableSource.Changed
    {
        add
        {
            VerifyAccess();
            _changed += value;
            _listeners = null;
        }
        remove
        {
            VerifyAccess();
            _changed -= value;
            _listeners = null;
        }
    }

    public TVm? Value
    {
        get { VerifyAccess(); return _value; }
        set
        {
            VerifyAccess();
            if (ReferenceEquals(_value, value)) return;
            _value = value;
            if (_changed == null) return;
            MvvmNotifications.Replace(_listeners ??= _changed.GetInvocationList());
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
    public static SourcePath<TChild> Child<TArgs, TChild>(SourcePath<WindowView<TArgs>> path, string name,
        Func<TArgs, TChild?> select) where TArgs : struct where TChild : class
    {
        return new(path.Root, name, binding =>
        {
            var view = path.Resolve(binding);
            if (view == null) return null;
            return select(ReferenceEquals(view, binding?.Candidate) ? view.Parameters : view.CommittedParameters);
        });
    }

    public static PropertyRef<WindowView<TArgs>, TValue> Property<TArgs, TValue>(
        SourcePath<WindowView<TArgs>> path, string name, Func<WindowView<TArgs>, TValue> committed,
        Func<WindowView<TArgs>, TValue> candidate) where TArgs : struct
    {
        return new(path, name, committed, null, candidate);
    }

    public static TValue Read<TArgs, TValue>(WindowView<TArgs> view, Func<TArgs, TValue> select)
        where TArgs : struct
    {
        return select(view.CommittedParameters);
    }
}

/// <summary>Generated paths resolve owners only when a binding reads its inputs.</summary>
public readonly struct SourcePath<T> where T : class
{
    internal readonly object Root;
    private readonly string? _prefix;
    internal readonly Func<BindingScope.TypedConnection?, T?> Resolve;

    internal SourcePath(object root, string? prefix, Func<BindingScope.TypedConnection?, T?> resolve)
    {
        Root = root;
        _prefix = prefix;
        Resolve = resolve;
    }

    internal string MemberPath(string name)
    {
        return _prefix == null ? name : _prefix + "." + name;
    }

    public static SourcePath<T> Fixed(T value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        return new(value, null, _ => value);
    }

    public static SourcePath<T> Replaceable(BindingSource<T> source)
    {
        return new(source, null, binding =>
        {
            var value = source.Value;
            binding?.WatchRoot(source, value != null);
            return value;
        });
    }

    public static SourcePath<T> Arguments(WindowView<T> view)
    {
        return new(view, null, binding =>
        {
            if (binding?.WatchWindow(view) == false) return null;
            return ReferenceEquals(view, binding?.Candidate) ? view.Parameters : view.CommittedParameters;
        });
    }

    public static SourcePath<WindowView<TArgs>> Window<TArgs>(WindowView<TArgs> view)
    {
        return new(view, null, binding => binding?.WatchWindow(view) != false ? view : null);
    }

    public SourcePath<TChild> Child<TChild>(string name, Func<T, TChild?> read) where TChild : class
    {
        var parent = Resolve;
        return new(Root, MemberPath(name), binding =>
        {
            var owner = parent(binding);
            if (owner == null) return null;
            binding?.WatchProperty(owner, name, typeof(TChild), parent, branch: true);
            return read(owner);
        });
    }

    public PropertyRef<T, TValue> Property<TValue>(string name, Func<T, TValue> read,
        Action<T, TValue>? write = null)
    {
        return new(this, name, read, write);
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

// Lives only on the stack during one apply. A typed identity delegate reuses a
// matching value across different generic inputs without boxing value types.
internal readonly struct Reading<T>(object? owner, string name, T value)
{
    private static readonly Func<T, T> Identity = static item => item;
    internal readonly T Value = value;

    internal bool TryReuse<U>(object model, string member, out U result)
    {
        if (ReferenceEquals(owner, model) && name == member && Identity is Func<T, U> copy)
        {
            result = copy(Value);
            return true;
        }
        result = default!;
        return false;
    }
}

public readonly struct PropertyRef<TOwner, TValue> where TOwner : class
{
    private readonly SourcePath<TOwner> _path;
    private readonly Func<TOwner, TValue> _read;
    private readonly Func<TOwner, TValue>? _candidate;
    internal readonly Action<TOwner, TValue>? Write;
    private readonly bool _hasFallback;
    private readonly TValue _fallback;
    internal readonly string Name;
    internal BindingScope.BindingMember Member => new(_path.MemberPath(Name), _path.Root);

    internal PropertyRef(SourcePath<TOwner> path, string name, Func<TOwner, TValue> read,
        Action<TOwner, TValue>? write, Func<TOwner, TValue>? candidate = null, bool hasFallback = false, TValue fallback = default!)
    {
        _path = path;
        Name = name;
        _read = read;
        _candidate = candidate;
        Write = write;
        _hasFallback = hasFallback;
        _fallback = fallback;
    }

    public PropertyRef<TOwner, TValue> WhenNull(TValue fallback)
    {
        return new(_path, Name, _read, Write, _candidate, true, fallback);
    }

    internal TOwner Owner()
    {
        return _path.Resolve(null) ?? throw new InvalidOperationException("Null binding path: " + Name);
    }

    internal Reading<TValue> Read(BindingScope.TypedConnection binding)
    {
        return Read<TValue, TValue>(binding, default, default);
    }

    internal Reading<TValue> Read<A>(BindingScope.TypedConnection binding, in Reading<A> first)
    {
        return Read<A, A>(binding, first, default);
    }

    internal Reading<TValue> Read<A, B>(BindingScope.TypedConnection binding, in Reading<A> first, in Reading<B> second)
    {
        var owner = _path.Resolve(binding);
        if (owner == null)
        {
            if (!binding.Ready || _hasFallback) return new(null, Name, _fallback);
            throw new InvalidOperationException("Null binding path: " + Name);
        }
        binding.WatchProperty(owner, Name, typeof(TValue), _path.Resolve);
        if (!first.TryReuse(owner, Name, out TValue value) && !second.TryReuse(owner, Name, out value))
            value = _candidate != null && ReferenceEquals(binding.Candidate, owner) ? _candidate(owner) : _read(owner);
        return new(owner, Name, value);
    }
}
