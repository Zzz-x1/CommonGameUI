namespace UIFramework.Mvvm;

public static class BinderExtensions
{
    public static Binder GetBinder(this IUINode view)
    {
        return new Binder(MvvmExtensions.Scope(view.Node));
    }
}

public readonly struct Binder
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
        return _scope.Connect([source.Name], timing, binding =>
        {
            var value = source.Read(binding);
            if (binding.Ready) handler(target, value);
        });
    }

    public IDisposable Apply<TTarget, TA, A, TB, B>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, Action<TTarget, A, B> handler,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
        where TTarget : class where TA : class where TB : class
    {
        return _scope.Connect([first.Name, second.Name], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding);
            if (binding.Ready) handler(target, a, b);
        });
    }

    public IDisposable Apply<TTarget, TA, A, TB, B, TC, C>(TTarget target, PropertyRef<TA, A> first,
        PropertyRef<TB, B> second, PropertyRef<TC, C> third, Action<TTarget, A, B, C> handler,
        BindingUpdateTiming timing = BindingUpdateTiming.EndOfFrame)
        where TTarget : class where TA : class where TB : class where TC : class
    {
        return _scope.Connect([first.Name, second.Name, third.Name], timing, binding =>
        {
            var a = first.Read(binding);
            var b = second.Read(binding);
            var c = third.Read(binding);
            if (binding.Ready) handler(target, a, b, c);
        });
    }

    public IDisposable Command<T>(ICommandTarget target, CommandRef<T> command, object? parameter = null)
        where T : class
    {
        return _scope.Connect([command.Name], BindingUpdateTiming.Immediate, binding =>
        {
            var owner = command.Path.Resolve(binding);
            if (binding.Ready) binding.UpdateCommand(owner, command.Name, parameter, command.Path.Resolve);
        }, target);
    }
}
