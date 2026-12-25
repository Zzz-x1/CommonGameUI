using System.Runtime.ExceptionServices;

namespace UIFramework;

internal static class TransitionFlow
{
    internal static async Task PrepareAsync(ContainerNode container, LifecycleContext? exit,
        LifecycleContext? enter, TransitionDirection direction, bool playAnimation, CancellationToken token,
        Func<CancellationToken, Task>? accompanyingAnimation = null)
    {
        var context = container.Context;
        // Freeze recipes before business preparation; execution state is created afterwards.
        var exitContext = exit == null ? null : new TransitionContext(exit, false, direction);
        var enterContext = enter == null ? null : new TransitionContext(enter, true, direction);
        var items = new[] { exitContext, enterContext }.Where(item => item != null).Cast<TransitionContext>().ToArray();
        var sourceOrder = exit?.Node.TransitionOrder ?? 0;
        var targetOrder = enter?.Node.TransitionOrder ?? 0;
        bool raiseSource = exit != null && enter != null && sourceOrder != targetOrder
            ? sourceOrder > targetOrder
            : direction == TransitionDirection.Backward;
        var raised = (raiseSource ? exit : enter)?.Node;
        bool stackReturn = container is StackContainerNode && direction == TransitionDirection.Backward;
        int? front = null;
        IUITransition Resolve(TransitionContext item) => context.Query(
            () => Transitions.Resolve(context.DefaultEffect(container, item.Node), item),
            $"Select transition {item.Node.GetType().Name}/{item.Node.Name} ({item.Node.Id}) {item.Phase}");
        var runs = new List<IUITransitionRun>();
        var orders = new List<(IUIElement Element, object Order)>();
        var restoreCount = 0;
        void Finish(TransitionStage stage, Exception? primary)
        {
            Exception? failure = primary;
            foreach (var item in items)
            {
                item.SetProgressReporter(null);
                try
                {
                    item.Node.Node.PublishTransition(item, stage, stage == TransitionStage.Completed ? 1 : item.Node.TransitionState?.Progress ?? 0);
                }
                catch (Exception ex)
                {
                    context.Report(ex, "Finish transition notification");
                    if (failure == null) failure = ex; else if (!ReferenceEquals(ex, failure)) UIFailure.AddSecondary(failure, ex);
                }
            }
            if (primary == null && failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        void Restore(Exception? primary)
        {
            Exception? failure = primary;
            void Attempt(Action action)
            {
                try { action(); }
                catch (Exception ex)
                {
                    container.BlockOperations(primary ?? ex);
                    context.Report(ex, "Restore transition presentation");
                    if (failure == null) failure = ex; else if (!ReferenceEquals(ex, failure)) UIFailure.AddSecondary(failure, ex);
                }
            }
            // A native sibling may be gone before its disposal removes the logical entry.
            // Measure the shift before the effect removes its own temporary visuals.
            int shift = 0;
            if (front is int before && raised?.State == NodeState.Ready)
                Attempt(() => shift = (int)raised.Element!.CaptureOrder() - before);
            front = null;
            while (restoreCount < runs.Count) Attempt(runs[restoreCount++].Restore);
            foreach (var order in orders)
            {
                if (stackReturn && raised?.State != NodeState.Ready) continue;
                var position = shift == 0 ? order.Order : (int)order.Order + shift;
                Attempt(() => order.Element.RestoreOrder(position));
            }
            orders.Clear();
            if (primary == null && failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        var participants = items.Select(item => item.Node.Node).Distinct().ToArray();
        foreach (var participant in participants) participant.BeginTransition();
        try
        {
            foreach (var item in items)
            {
                item.SetProgressReporter(null);
                item.Node.Node.PublishTransition(item, TransitionStage.Preparing, 0);
            }
            var exitRecipe = playAnimation && exitContext != null ? Resolve(exitContext) : null;
            var enterRecipe = playAnimation && enterContext != null ? Resolve(enterContext) : null;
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
                exit?.Node.Node.StageVisibility(false);
                if (accompanyingAnimation != null)
                {
                    await accompanyingAnimation(token);
                    await container.ResumeOnFrame();
                }
                token.ThrowIfCancellationRequested();
                Finish(TransitionStage.Completed, null);
                return;
            }
            foreach (var node in new[] { exit?.Node, enter?.Node })
            {
                if (stackReturn && node != raised) continue;
                if (node?.Element is not { } element) continue;
                orders.Add((element, element.CaptureOrder()));
            }
            if (exit != null) runs.Add(exitRecipe!.Create(exitContext!)
                ?? throw new InvalidOperationException("Transition factory returned null."));
            if (enter != null)
            {
                runs.Add(enterRecipe!.Create(enterContext!)
                    ?? throw new InvalidOperationException("Transition factory returned null."));
                enter.Node.Node.StageVisibility(true);
            }
            raised?.Element?.BringToFront();
            if (stackReturn && raiseSource && raised?.State == NodeState.Ready && orders.Count != 0 && orders[0].Order is int)
                front = (int)raised.Element!.CaptureOrder();

            foreach (var item in items)
            {
                item.SetProgressReporter(progress =>
                {
                    if (item.Node.TransitionState is not { Stage: TransitionStage.Playing } state)
                        throw new InvalidOperationException("Progress can only be reported during playback.");
                    if (progress < state.Progress)
                        throw new InvalidOperationException("Transition progress cannot move backwards.");
                    if (progress != state.Progress) item.Node.Node.PublishTransition(item, TransitionStage.Playing, progress);
                });
                item.Node.Node.PublishTransition(item, TransitionStage.Playing, 0);
            }

            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(items.Select(item => item.Node.Lifetime).Append(token).ToArray());
            Exception? first = null;
            async Task Play(Func<CancellationToken, Task> play)
            {
                try { await play(cancel.Token); }
                catch (OperationCanceledException) when (stackReturn && cancel.IsCancellationRequested &&
                    exit?.Node.State == NodeState.Disposing)
                {
                    // A lost source stops its playback. Recheck cancellation after all runs settle.
                }
                catch (Exception ex)
                {
                    context.Report(ex, "Play transition");
                    if (Interlocked.CompareExchange(ref first, ex, null) == null)
                    {
                        await context.CleanupAsync(ex, () => { cancel.Cancel(); return Task.CompletedTask; });
                    }
                    else UIFailure.AddSecondary(first!, ex);
                }
            }
            // Play observes synchronous throws as well as every asynchronous failure.
            var playback = runs.Select(run => Play(run.PlayAsync)).ToList();
            if (accompanyingAnimation != null) playback.Add(Play(accompanyingAnimation));
            await Task.WhenAll(playback);
            await container.ResumeOnFrame();
            if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
            cancel.Token.ThrowIfCancellationRequested();
            exit?.Node.Node.StageVisibility(false);
            Restore(null);
            Finish(TransitionStage.Completed, null);
        }
        catch (Exception ex)
        {
            Restore(ex);
            Finish(ex is OperationCanceledException ? TransitionStage.Canceled : TransitionStage.Failed, ex);
            throw;
        }
        finally
        {
            foreach (var participant in participants) participant.EndTransition();
        }
    }
}
