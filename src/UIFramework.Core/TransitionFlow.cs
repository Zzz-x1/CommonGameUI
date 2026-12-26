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
                    () => Transitions.Resolve(ui.DefaultEffect(container, context.Node), context),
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
            if (Node.TransitionState is not { Stage: TransitionStage.Playing } state)
                throw new InvalidOperationException("Progress can only be reported during playback.");
            if (value < state.Progress)
                throw new InvalidOperationException("Transition progress cannot move backwards.");
            if (value != state.Progress) Publish(TransitionStage.Playing, value);
        }

        internal async Task PlayAsync(CancellationToken token)
        {
            if (_run == null || token.IsCancellationRequested) return;
            try
            {
                var playback = _run.PlayAsync(token) ?? throw new InvalidOperationException("Transition returned no task.");
                await new UIContext.CleanupTask(Node.Context.Host, playback);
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
            Publish(stage, stage == TransitionStage.Completed ? 1 : Node.TransitionState?.Progress ?? 0);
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
        bool raiseSource = exit != null && enter != null && sourceOrder != targetOrder
            ? sourceOrder > targetOrder
            : direction == TransitionDirection.Backward;
        var raised = (raiseSource ? exit : enter)?.Node;
        bool stackReturn = container is StackContainerNode && direction == TransitionDirection.Backward;
        object? order = null;
        int? front = null;
        void Restore(Exception? primary)
        {
            Exception? failure = primary;
            void Attempt(Action action)
            {
                try { action(); }
                catch (Exception error)
                {
                    container.BlockOperations(error);
                    container.Context.Report(error, "Restore transition order");
                    if (failure == null) failure = error;
                    else if (!ReferenceEquals(error, failure)) UIFailure.AddSecondary(failure, error);
                }
            }

            // A lost intermediate page may shift the raised source before
            // logical disposal finishes. Measure it before project cleanup.
            var original = order;
            order = null;
            if (original is int position && front is int before && raised?.State == NodeState.Ready)
                Attempt(() => original = position + (int)raised.Element!.CaptureOrder() - before);
            outgoing?.Cleanup();
            incoming?.Cleanup();
            // Only restore the element we moved. Other siblings may have gone away.
            if (original != null && (!stackReturn || raised?.State == NodeState.Ready))
                Attempt(() => raised!.Element!.RestoreOrder(original));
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
            if (exit != null)
            {
                await exit.Node.Node.PrepareExitAsync(exit, token);
                await container.ResumeOnFrame();
                token.ThrowIfCancellationRequested();
            }
            if (enter != null)
            {
                await enter.Node.Node.PrepareEnterAsync(enter, token);
                await container.ResumeOnFrame();
                token.ThrowIfCancellationRequested();
            }
            if (!playAnimation)
            {
                enter?.Node.Node.StageVisibility(true);
                if (container.Queue?.JointPending != true) exit?.Node.Node.StageVisibility(false);
                if (accompanyingAnimation != null)
                {
                    await new UIContext.CleanupTask(container.Context.Host, accompanyingAnimation(token));
                    await container.ResumeOnFrame();
                }
                token.ThrowIfCancellationRequested();
                return;
            }

            outgoing?.Create();
            token.ThrowIfCancellationRequested();
            incoming?.Create();
            token.ThrowIfCancellationRequested();
            incoming?.Node.StageVisibility(true);
            if (raised?.Element is { } element)
            {
                order = element.CaptureOrder();
                element.BringToFront();
                if (stackReturn && raiseSource && raised.State == NodeState.Ready && order is int)
                    front = (int)element.CaptureOrder();
            }

            token.ThrowIfCancellationRequested();
            outgoing?.Start();
            token.ThrowIfCancellationRequested();
            incoming?.Start();
            // PrepareChangeAsync already links the participants' lifetimes. A failed
            // animation never cancels that token or another animation's writer.
            var leaving = outgoing?.PlayAsync(token) ?? Task.CompletedTask;
            var arriving = incoming?.PlayAsync(token) ?? Task.CompletedTask;
            await Task.WhenAll(leaving, arriving, AccompanyAsync());
            await container.ResumeOnFrame();
            token.ThrowIfCancellationRequested();
            if (container.Queue?.JointPending != true) outgoing?.Node.StageVisibility(false);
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
            try { await new UIContext.CleanupTask(container.Context.Host, accompanyingAnimation(token)); }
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
