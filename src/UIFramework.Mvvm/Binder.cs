namespace UIFramework.Mvvm;

public static class BinderExtensions
{
    public static Binder GetBinder(this IUINode view)
    {
        return new Binder(MvvmExtensions.Scope(view.Node));
    }
}

public readonly partial struct Binder
{
    private readonly BindingScope _scope;

    internal Binder(BindingScope scope)
    {
        _scope = scope;
    }

    public IDisposable Apply<TTarget, TOwner, TValue>(TTarget target, PropertyRef<TOwner, TValue> source,
        Action<TTarget, TValue> handler, BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
        where TTarget : class where TOwner : class
    {
        return _scope.Connect([source.Member], timing, binding =>
        {
            var value = source.Read(binding).Value;
            if (binding.Ready) handler(target, value);
        });
    }

    public IDisposable Apply<TTarget, TA, A, TB, B>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, Action<TTarget, A, B> handler,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
        where TTarget : class where TA : class where TB : class
    {
        return _scope.Connect([first.Member, second.Member], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding, a);
            if (binding.Ready) handler(target, a.Value, b.Value);
        });
    }

    public IDisposable Apply<TTarget, TA, A, TB, B, TC, C>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, PropertyRef<TC, C> third, Action<TTarget, A, B, C> handler,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
        where TTarget : class where TA : class where TB : class where TC : class
    {
        return _scope.Connect([first.Member, second.Member, third.Member], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding, a);
            var c = third.Read(binding, a, b);
            if (binding.Ready) handler(target, a.Value, b.Value, c.Value);
        });
    }

    public IDisposable TwoWay<TTarget, TOwner, TValue>(TTarget target, PropertyRef<TOwner, TValue> source,
        Action<TTarget, TValue> apply, Func<TTarget, Action<TValue>, Action> subscribe,
        BindingUpdateTiming timing = BindingUpdateTiming.Immediate)
        where TTarget : class where TOwner : class
    {
        var write = source.Write ?? throw new InvalidOperationException("Read-only binding source: " + source.Name);
        return TwoWay(target, source, apply, subscribe, write, timing);
    }

    public IDisposable TwoWay<TTarget, TOwner, TValue, TEdit>(TTarget target, PropertyRef<TOwner, TValue> source,
        Action<TTarget, TValue> apply, Func<TTarget, Action<TEdit>, Action> subscribe,
        Action<TOwner, TEdit> commit, BindingUpdateTiming timing = BindingUpdateTiming.Immediate)
        where TTarget : class where TOwner : class
    {
        Action<TEdit> write = edit => commit(source.Owner(), edit);
        return _scope.Connect([source.Member], timing, binding =>
        {
            var value = source.Read(binding).Value;
            if (!binding.Ready) return;
            apply(target, value);
            binding.EnsureInput(target, subscribe, write);
        });
    }

    public IDisposable TwoWay<TTarget, TA, A, TB, B, TEdit>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, Action<TTarget, A, B> apply, Func<TTarget, Action<TEdit>, Action> subscribe,
        Action<TA, TB, TEdit> commit, BindingUpdateTiming timing = BindingUpdateTiming.Immediate)
        where TTarget : class where TA : class where TB : class
    {
        Action<TEdit> write = edit => commit(first.Owner(), second.Owner(), edit);
        return _scope.Connect([first.Member, second.Member], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding, a);
            if (!binding.Ready) return;
            apply(target, a.Value, b.Value);
            binding.EnsureInput(target, subscribe, write);
        });
    }

    public IDisposable TwoWay<TTarget, TA, A, TB, B, TC, C, TEdit>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, PropertyRef<TC, C> third, Action<TTarget, A, B, C> apply,
        Func<TTarget, Action<TEdit>, Action> subscribe, Action<TA, TB, TC, TEdit> commit,
        BindingUpdateTiming timing = BindingUpdateTiming.Immediate)
        where TTarget : class where TA : class where TB : class where TC : class
    {
        Action<TEdit> write = edit => commit(first.Owner(), second.Owner(), third.Owner(), edit);
        return _scope.Connect([first.Member, second.Member, third.Member], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding, a);
            var c = third.Read(binding, a, b);
            if (!binding.Ready) return;
            apply(target, a.Value, b.Value, c.Value);
            binding.EnsureInput(target, subscribe, write);
        });
    }

    public IDisposable Command<T>(ICommandTarget target, CommandRef<T> command, object? parameter = null)
        where T : class
    {
        return _scope.Connect([new(command.Name)], BindingUpdateTiming.Immediate, binding =>
        {
            var owner = command.Path.Resolve(binding);
            if (binding.Ready) binding.UpdateCommand(owner, command.Name, parameter, command.Path.Resolve);
        }, target);
    }
}
