using System.Runtime.ExceptionServices;

namespace UIFramework;

public partial class PanelContainerNode
{
    public UIOperation CloseAllAsync(CancellationToken cancellationToken = default)
    {
        return CloseAll(cancellationToken);
    }
}

public partial class StackContainerNode
{
    public UIOperation CloseAllAsync(CancellationToken cancellationToken = default)
    {
        return CloseAll(cancellationToken);
    }
}

public partial class ModalContainerNode
{
    public UIOperation CloseAllAsync(CancellationToken cancellationToken = default)
    {
        return CloseAll(cancellationToken);
    }

    internal void CancelInvitations(List<UIOperation> delivery)
    {
        while (_pending?.First is { } first)
        {
            _pending.RemoveFirst();
            first.Value.Pending = null;
            first.Value.Finish(null, delivery);
        }
    }
}

public abstract partial class ContainerNode
{
    internal UIOperation CloseAll(CancellationToken token)
    {
        VerifyWindowHost();
        var kernel = Context.Kernel;
        if (!UsesRegisteredWindows) return kernel.CloseAll(this, token);
        if (Top == null && !kernel.HasWindowRequests(this)) return CloseAllRegistered(token);

        var joint = new JointClose(Operations, token);
        var registered = CloseAllRegistered(joint.Token, joint);
        var typed = kernel.CloseAll(this, joint.Token, joint);
        joint.Observe(registered);
        joint.Observe(typed);
        return joint.Result;
    }
}

// Only mixed containers need to rendezvous across the two existing queues.
// A failed participant wakes the other even if it is still loading.
internal sealed class JointClose(ContainerOperations queue, CancellationToken token,
    UIOperation? result = null, CancellationToken replacement = default)
{
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(token, replacement);
    private int _remaining = 2;
    internal readonly UIOperation Result = result ?? new(), Prepared = new();
    internal readonly ContainerOperations Queue = queue;
    internal CancellationToken Token => _stop.Token;
    internal ExceptionDispatchInfo? Failure;
    internal bool Joined;

    internal void Fail(Exception error)
    {
        if (Failure != null)
        {
            if (error != Failure.SourceException && error is not OperationCanceledException)
                UIFailure.AddSecondary(Failure.SourceException, error);
            return;
        }
        Failure = ExceptionDispatchInfo.Capture(error);
        _stop.Cancel();
    }

    internal void Observe(UIOperation operation)
    {
        operation.OnCompleted(() =>
        {
            try { operation.GetResult(); }
            catch (Exception error) { Fail(error); }
            if (--_remaining != 0) return;
            _stop.Dispose();
            Result.Finish(Failure);
            Result.Resume();
        });
    }
}
