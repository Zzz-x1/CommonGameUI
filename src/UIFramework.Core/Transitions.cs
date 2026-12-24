namespace UIFramework;

/// <summary>Optional native layout pass after applying content and exposing a provisional target.</summary>
public interface ITransitionLayout
{
    void PrepareLayout();
}

internal abstract class TransitionRecipe : IUITransition
{
    IUITransitionRun IUITransition.Create(TransitionContext context)
    {
        throw new InvalidOperationException("This recipe requires a typed window or embedded tab.");
    }
}

public static class Transitions
{
    internal sealed class Paired : TransitionRecipe
    {
        internal readonly IUITransition Open, Close;

        internal Paired(IUITransition open, IUITransition close)
        {
            Open = Direction(open, nameof(open));
            Close = Direction(close, nameof(close));
        }

        internal static IUITransition Direction(IUITransition effect, string name)
        {
            if (effect == null) throw new ArgumentNullException(name);
            if (effect is Paired) throw new ArgumentException("A transition direction cannot contain another pair.", name);
            return effect;
        }
    }

    internal sealed class Grouped : TransitionRecipe
    {
        internal readonly IUITransition? Exit, Enter, Shared;

        internal Grouped(IUITransition? exit, IUITransition? enter, IUITransition? shared)
        {
            ValidateSegment(exit, nameof(exit));
            ValidateSegment(enter, nameof(enter));
            ValidateSegment(shared, nameof(shared));
            Exit = exit;
            Enter = enter;
            Shared = shared;
        }

        internal static void ValidateSegment(IUITransition? effect, string name)
        {
            if (effect is Grouped or Paired)
                throw new ArgumentException("A transition segment must be a single effect.", name);
        }
    }

    private sealed class AsyncEffect : IUITransition
    {
        private readonly Func<TransitionContext, Task> _play;
        private readonly Action<TransitionContext>? _cleanup;

        internal AsyncEffect(Func<TransitionContext, Task> play, Action<TransitionContext>? cleanup)
        {
            _play = play ?? throw new ArgumentNullException(nameof(play));
            _cleanup = cleanup;
        }

        public IUITransitionRun Create(TransitionContext context)
        {
            return new AsyncRun(_play, _cleanup, context);
        }
    }

    private sealed class AsyncRun : IUITransitionRun
    {
        private readonly Func<TransitionContext, Task> _play;
        private readonly Action<TransitionContext>? _cleanup;
        private readonly TransitionContext _context;

        internal AsyncRun(Func<TransitionContext, Task> play, Action<TransitionContext>? cleanup, TransitionContext context)
        {
            _play = play;
            _cleanup = cleanup;
            _context = context;
        }

        public Task PlayAsync(CancellationToken cancellationToken)
        {
            _context.CancellationToken = cancellationToken;
            return _play(_context);
        }

        public void Restore()
        {
            _cleanup?.Invoke(_context);
        }
    }

    internal sealed class SelectedTransition(Func<TransitionContext, IUITransition> select) : IUITransition
    {
        internal IUITransition Select(TransitionContext context)
        {
            return select(context);
        }

        public IUITransitionRun Create(TransitionContext context)
        {
            return context.Node.Context.Query(() => Resolve(this, context).Create(context),
                $"Create selected transition {context.Node.Name} ({context.Node.Id})");
        }
    }

    public static IUITransition None { get; } = new InstantTransition();

    public static IUITransition Pair(IUITransition open, IUITransition close)
    {
        return new Paired(open, close);
    }

    public static IUITransition Group(IUITransition? exit = null, IUITransition? enter = null, IUITransition? shared = null)
    {
        return new Grouped(exit, enter, shared);
    }

    /// <summary>Complete play only after the last write. Cleanup runs after every segment has stopped.</summary>
    public static IUITransition Async(Func<TransitionContext, Task> play, Action<TransitionContext>? cleanup = null)
    {
        return new AsyncEffect(play, cleanup);
    }

    public static IUITransition Select(Func<TransitionContext, IUITransition> select)
    {
        try { return new SelectedTransition(select ?? throw new ArgumentNullException(nameof(select))); }
        catch (Exception ex) { new ConsoleUILog().Exception(ex, "Configure transition selector"); throw; }
    }

    internal static IUITransition Resolve(IUITransition recipe, TransitionContext context)
    {
        if (recipe is not SelectedTransition) return recipe;
        var visited = new HashSet<SelectedTransition>();
        while (recipe is SelectedTransition selected)
        {
            if (!visited.Add(selected)) throw new InvalidOperationException("Transition selection contains a cycle.");
            recipe = selected.Select(context) ?? throw new InvalidOperationException("Transition selector returned null.");
        }
        return recipe;
    }
}
