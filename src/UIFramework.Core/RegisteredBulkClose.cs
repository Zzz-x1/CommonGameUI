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
                    await panels.ClearPanelsAsync(cancellation);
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
}

public partial class PanelContainerNode
{
    internal async Task ClearPanelsAsync(CancellationToken token)
    {
        var removed = _windows.Values.Reverse().ToArray();
        if (removed.Length != 0) await Operations.StopChildrenAsync(removed[0].Node, removed);

        // Each visible panel exits once. Only the top one plays an effect.
        LifecycleContext? exit = null;
        List<LifecycleContext>? others = null;
        foreach (var entry in removed)
        {
            if (!entry.Shown || entry.Ended) continue;
            var context = Describe(entry.Node, LifecycleReason.Close, entry.Node, null);
            if (exit == null) exit = context;
            else
            {
                (others ??= new()).Add(context);
                await new UIContext.CleanupTask(Context.Host, entry.Node.PrepareExitAsync(context, token));
                await ResumeOnFrame();
                token.ThrowIfCancellationRequested();
            }
        }
        await PrepareChangeAsync(exit, null, token, playAnimation: true);
        _windows.Clear();
        _single.Clear();

        Exception? failure = null;
        try
        {
            foreach (var entry in removed)
            {
                if (entry.Ended) continue;
                MarkClosed(entry.Node);
                if (entry.Node != exit?.Node.Node) ApplyPresentation(entry.Node);
            }
            if (exit != null)
            {
                CompleteChange(exit, exit.Node.Node, exit, null, null);
                await WaitForNotificationAsync();
                if (others != null)
                    foreach (var other in others)
                        other.Node.Node.NotifyExited(other);
            }
            else await Operations.ReadyToNotify();
        }
        catch (Exception error) { failure = error; }
        foreach (var entry in removed)
        {
            if (entry.Node.State != NodeState.Ready) continue;
            try { await new UIContext.CleanupTask(Context.Host, ReleaseClosedAsync(entry.Node)); }
            catch (Exception error)
            {
                if (failure == null) failure = error;
                else UIFailure.AddSecondary(failure, error);
            }
        }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

public partial class StackContainerNode
{
    internal Task ClearHistoryAsync(CancellationToken token)
    {
        return _history.Count == 0 ? Operations.ReadyToCommit(lifetime: token) : ReturnCoreAsync(-1, true, token);
    }
}

public partial class ModalContainerNode
{
    internal Task ClearDialogsAsync(CancellationToken token)
    {
        return _modals.Count == 0 ? Operations.ReadyToCommit(lifetime: token) : CloseRangeAsync(0, LifecycleReason.Close, true, token);
    }
}
