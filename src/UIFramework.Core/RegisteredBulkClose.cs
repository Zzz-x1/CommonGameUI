using System.Runtime.ExceptionServices;

namespace UIFramework;

public abstract partial class ContainerNode
{
    internal bool UsesRegisteredWindows => HasPendingOperations ||
        ChildrenCore.Any(child => child.Presentation is { Ended: false });

    private protected Task<T> OperateOpenAsync<T>(string operation, Func<CancellationToken, Task<T>> action,
        CancellationToken token, Action? beforeLock = null)
    {
        return Operations.Enqueue(operation, ct => ExecuteOperationAsync(operation, action, ct, beforeLock, false),
            token, false, intent: ContainerOperations.Intent.Open);
    }

    internal UIOperation CloseAllRegistered(CancellationToken token, JointClose? joint = null)
    {
        return Operations.EnqueueOperation("CloseAll", ct => ExecuteOperationAsync("CloseAll", async cancellation =>
        {
            switch (this)
            {
                case PanelContainerNode panels:
                    await panels.ReplacePanelsAsync(null, true, cancellation);
                    break;
                case StackContainerNode stack:
                    await stack.ClearHistoryAsync(cancellation);
                    break;
                case ModalContainerNode modals:
                    await modals.ClearDialogsAsync(cancellation);
                    break;
            }
            return true;
        }, ct, null, false), token, intent: ContainerOperations.Intent.CloseAll, joint: joint);
    }

    private protected async Task FinishBatchAsync(PresentationSession[] removed, LifecycleContext? exit,
        LifecycleContext? enter, List<LifecycleContext>? otherExits = null)
    {
        Exception? failure = null;
        void Record(Exception error)
        {
            if (failure == null) failure = error;
            else UIFailure.AddSecondary(failure, error);
        }

        try
        {
            foreach (var entry in removed)
            {
                if (entry.Ended) continue;
                MarkClosed(entry.Node);
                if (entry.Node != exit?.Node.Node) ApplyPresentation(entry.Node);
            }
            if (enter != null || exit != null)
            {
                CompleteChange(enter ?? exit!, exit?.Node.Node, exit, enter?.Node.Node, enter);
                await WaitForNotificationAsync();
                if (otherExits != null)
                    foreach (var other in otherExits)
                        other.Node.Node.NotifyExited(other);
            }
            else await Operations.ReadyToNotify();
        }
        catch (Exception error) { Record(error); }
        foreach (var entry in removed)
        {
            if (entry.Node.State != NodeState.Ready) continue;
            try { await new UIContext.CleanupTask(Context.Host, ReleaseClosedAsync(entry.Node)); }
            catch (Exception error) { Record(error); }
            if (this is ModalContainerNode modal)
            {
                try { await new UIContext.CleanupTask(Context.Host, modal.ReleaseRemovedBackdrop(entry)); }
                catch (Exception error) { Record(error); }
            }
        }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

public partial class PanelContainerNode
{
    internal async Task ReplacePanelsAsync(UINode? target, bool playAnimation, CancellationToken token,
        WindowInstanceMode mode = WindowInstanceMode.Single)
    {
        var removed = _windows.Values.Reverse().ToArray();
        LifecycleContext? exit = null;
        LifecycleContext? enter;
        List<LifecycleContext>? others = null;
        try
        {
            if (removed.Length != 0) await Operations.StopChildrenAsync(removed[0].Node, removed);
            // Each shown panel exits once. The topmost visible one participates
            // in the replacement transition, with all panels publishing together.
            foreach (var entry in removed)
            {
                if (!entry.Shown || entry.Ended) continue;
                var context = Describe(entry.Node, LifecycleReason.Close, entry.Node, target);
                if (exit == null) exit = context;
                else
                {
                    (others ??= new()).Add(context);
                    await new UIContext.CleanupTask(Context.Host, entry.Node.PrepareExitAsync(context, token));
                    await ResumeOnFrame();
                    token.ThrowIfCancellationRequested();
                }
            }
            enter = target == null ? null : Describe(target, LifecycleReason.Open, exit?.Node.Node, target);
            await PrepareChangeAsync(exit, enter, token, playAnimation);
        }
        catch (Exception error)
        {
            if (target != null) await Context.CleanupAsync(error, () => target.DisposeAsync().AsTask());
            throw;
        }
        _windows.Clear();
        _single.Clear();
        if (target != null)
        {
            _windows.Add(target, (WindowRecord)target.Presentation!);
            if (mode == WindowInstanceMode.Single) _single.Add(target.RegisteredType!, target);
        }
        await FinishBatchAsync(removed, exit, enter, others);
    }
}

public partial class StackContainerNode
{
    internal Task ClearHistoryAsync(CancellationToken token)
    {
        return _history.Count == 0 ? Task.CompletedTask : ReturnCoreAsync(-1, true, token);
    }

    private async Task ReplaceStackAsync(UINode target, bool playAnimation, CancellationToken token)
    {
        var removed = _history.AsEnumerable().Reverse().ToArray();
        var previous = CurrentNode;
        var exit = previous == null ? null : Describe(previous, LifecycleReason.Close, previous, target);
        var enter = Describe(target, LifecycleReason.Push, previous, target);
        try
        {
            await PrepareChangeAsync(exit, enter, token, playAnimation, TransitionDirection.Forward, null, null, removed);
        }
        catch (Exception error)
        {
            await Context.CleanupAsync(error, () => target.DisposeAsync().AsTask());
            throw;
        }
        _history.Clear();
        _history.Add(target.Presentation!);
        await FinishBatchAsync(removed, exit, enter);
    }
}

public partial class ModalContainerNode
{
    internal Task ClearDialogsAsync(CancellationToken token)
    {
        return _modals.Count == 0 ? Task.CompletedTask : CloseRangeAsync(0, LifecycleReason.Close, true, token);
    }

    internal Task ReleaseRemovedBackdrop(PresentationSession entry)
    {
        return ReleaseBackdropAsync((ModalRecord)entry);
    }
}
