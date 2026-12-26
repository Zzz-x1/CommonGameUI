using System.Runtime.ExceptionServices;

namespace UIFramework;

public partial class PanelContainerNode
{
    public UIOperation CloseAllAsync()
    {
        return CloseAll();
    }
}

public partial class StackContainerNode
{
    public UIOperation CloseAllAsync()
    {
        return CloseAll();
    }
}

public partial class ModalContainerNode
{
    public UIOperation CloseAllAsync()
    {
        return CloseAll();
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
    internal UIOperation CloseAll()
    {
        VerifyWindowHost();
        var kernel = Context.Kernel;
        if (!UsesRegisteredWindows) return kernel.CloseAll(this);
        if (Top == null && !kernel.HasWindowRequests(this)) return CloseAllRegistered();

        var joint = new JointClose(Operations);
        var registered = CloseAllRegistered(joint);
        var typed = kernel.CloseAll(this, joint);
        joint.Observe(registered);
        joint.Observe(typed);
        return joint.Result;
    }
}

// A single clear can have both typed and registered targets. Only those
// two parts of the clear share a commit and report a single outcome.
internal sealed class JointClose(ContainerOperations queue)
{
    private readonly CancellationTokenSource _stop = new();
    private int _remaining = 2;
    internal readonly UIOperation Result = new(), Prepared = new();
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
            Result.Resume(Queue.Owner.Context);
        });
    }
}
