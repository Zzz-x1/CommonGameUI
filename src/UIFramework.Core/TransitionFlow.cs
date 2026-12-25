using System.Runtime.ExceptionServices;

namespace UIFramework;

internal static class TransitionFlow
{
    private sealed class Segment(TransitionContext context)
    {
        private IUITransition? _recipe;
        private IUITransitionRun? _run;
        private bool _failed;
        internal UINode Node => context.Node.Node;

        private void Fail(Exception error, string stage)
        {
            _failed = true;
            Node.Context.Report(error, stage);
        }

        private void Publish(TransitionStage stage, float progress)
        {
            try { Node.PublishTransition(context, stage, progress); }
            catch (Exception error) { Node.Context.Report(error, "Transition observer"); }
        }

        internal void Begin()
        {
            context.SetProgressReporter(null);
            Publish(TransitionStage.Preparing, 0);
        }

        internal void Select(ContainerNode container)
        {
            var ui = container.Context;
            try
            {
                _recipe = ui.Query(
                    () => Transitions.Resolve(context.Node.Transition ?? container.ChildTransition ?? ui.DefaultTransition, context),
                    $"Select transition {context.Node.GetType().Name}/{context.Node.Name} ({context.Node.Id}) {context.Phase}");
            }
            catch (Exception error) { Fail(error, "Select transition"); }
        }

        internal void Create()
        {
            if (_recipe == null) return;
            try
            {
                _run = _recipe.Create(context)
                    ?? throw new InvalidOperationException("Transition factory returned null.");
            }
            catch (Exception error) { Fail(error, "Create transition"); }
        }

        internal void Start()
        {
            if (_run == null) return;
            context.SetProgressReporter(Progress);
            Publish(TransitionStage.Playing, 0);
        }

        private void Progress(float value)
        {
            if (Node.TransitionState?.Stage != TransitionStage.Playing)
                throw new InvalidOperationException("Progress can only be reported during playback.");
            if (value < Node.TransitionProgress)
                throw new InvalidOperationException("Transition progress cannot move backwards.");
            if (value != Node.TransitionProgress) Publish(TransitionStage.Playing, value);
        }

        internal async Task PlayAsync(CancellationToken token)
        {
            if (_run == null || token.IsCancellationRequested) return;
            try
            {
                await (_run.PlayAsync(token) ?? throw new InvalidOperationException("Transition returned no task."));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error) { Fail(error, "Play transition"); }
            finally { context.SetProgressReporter(null); }
        }

        internal void Cleanup()
        {
            var run = _run;
            _run = null;
            try { run?.Restore(); }
            catch (Exception error) { Fail(error, "Clean up transition"); }
        }

        internal void Finish(TransitionStage stage)
        {
            context.SetProgressReporter(null);
            if (_failed && stage == TransitionStage.Completed) stage = TransitionStage.Failed;
            Publish(stage, stage == TransitionStage.Completed ? 1 : Node.TransitionProgress);
        }
    }

    internal static async Task PrepareAsync(ContainerNode container, LifecycleContext? exit,
        LifecycleContext? enter, TransitionDirection direction, bool playAnimation, CancellationTokenSource lifetime,
        Func<CancellationToken, Task>? accompanyingAnimation, Action? recoverAnimation)
    {
        var token = lifetime.Token;
        var outgoing = exit == null ? null : new Segment(new TransitionContext(exit, false, direction));
        var incoming = enter == null ? null : new Segment(new TransitionContext(enter, true, direction));
        var sourceOrder = exit?.Node.TransitionOrder ?? 0;
        var targetOrder = enter?.Node.TransitionOrder ?? 0;
        var orders = new List<(IUIElement Element, object Order)>();
        void Restore(Exception? primary)
        {
            outgoing?.Cleanup();
            incoming?.Cleanup();
            Exception? failure = primary;
            foreach (var order in orders)
            {
                try { order.Element.RestoreOrder(order.Order); }
                catch (Exception error)
                {
                    container.BlockOperations(primary ?? error);
                    container.Context.Report(error, "Restore transition order");
                    if (failure == null) failure = error;
                    else if (!ReferenceEquals(error, failure)) UIFailure.AddSecondary(failure, error);
                }
            }
            orders.Clear();
            if (primary == null && failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        var stage = TransitionStage.Completed;
        outgoing?.Node.BeginTransition();
        incoming?.Node.BeginTransition();
        try
        {
            outgoing?.Begin();
            incoming?.Begin();
            token.ThrowIfCancellationRequested();
            // Freeze both recipes before business preparation. Create runs afterwards.
            if (playAnimation)
            {
                outgoing?.Select(container);
                token.ThrowIfCancellationRequested();
                incoming?.Select(container);
            }
            token.ThrowIfCancellationRequested();
            if (exit != null) await exit.Node.Node.PrepareExitAsync(exit, token);
            if (enter != null) await enter.Node.Node.PrepareEnterAsync(enter, token);
            token.ThrowIfCancellationRequested();
            if (!playAnimation)
            {
                enter?.Node.Node.StageVisibility(true);
                exit?.Node.Node.StageVisibility(false);
                if (accompanyingAnimation != null) await accompanyingAnimation(token);
                token.ThrowIfCancellationRequested();
                return;
            }

            if (exit?.Node.Element is { } source) orders.Add((source, source.CaptureOrder()));
            if (enter?.Node.Element is { } target) orders.Add((target, target.CaptureOrder()));
            outgoing?.Create();
            token.ThrowIfCancellationRequested();
            incoming?.Create();
            token.ThrowIfCancellationRequested();
            incoming?.Node.StageVisibility(true);
            if (exit != null && enter != null && sourceOrder != targetOrder)
            {
                if (sourceOrder > targetOrder) exit.Node.Element?.BringToFront();
                else enter.Node.Element?.BringToFront();
            }
            else if (direction == TransitionDirection.Backward) exit?.Node.Element?.BringToFront();
            else enter?.Node.Element?.BringToFront();

            token.ThrowIfCancellationRequested();
            outgoing?.Start();
            token.ThrowIfCancellationRequested();
            incoming?.Start();
            // PrepareChangeAsync already links the participants' lifetimes. A failed
            // animation never cancels that token or another animation's writer.
            var leaving = outgoing?.PlayAsync(token) ?? Task.CompletedTask;
            var arriving = incoming?.PlayAsync(token) ?? Task.CompletedTask;
            await Task.WhenAll(leaving, arriving, AccompanyAsync());
            token.ThrowIfCancellationRequested();
            outgoing?.Node.StageVisibility(false);
            Restore(null);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            stage = error is OperationCanceledException ? TransitionStage.Canceled : TransitionStage.Failed;
            Restore(error);
            throw;
        }
        finally
        {
            outgoing?.Finish(stage);
            incoming?.Finish(stage);
            outgoing?.Node.EndTransition();
            incoming?.Node.EndTransition();
        }

        async Task AccompanyAsync()
        {
            if (accompanyingAnimation == null || token.IsCancellationRequested) return;
            try { await accompanyingAnimation(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                container.Context.Report(error, "Play accompanying animation");
                token.ThrowIfCancellationRequested();
                // A backdrop may be partially visible. If establishing its required
                // state fails, stop the window writer before rolling back.
                try { recoverAnimation?.Invoke(); }
                catch (Exception failure)
                {
                    await container.Context.CleanupAsync(failure, () =>
                    {
                        lifetime.Cancel();
                        return Task.CompletedTask;
                    });
                    throw;
                }
            }
        }
    }
}
