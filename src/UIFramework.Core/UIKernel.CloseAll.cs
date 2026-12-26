namespace UIFramework;

internal sealed partial class UIKernel
{
    private sealed class CloseAllOperation : UIOperation
    {
        internal JointClose? Joint;
        internal UIOperation? Replacement;
        internal CancellationTokenSource? Linked;
    }

    internal UIOperation CloseAll(ContainerNode owner, CancellationToken token, JointClose? joint = null)
    {
        var result = new CloseAllOperation { Joint = joint };
        Enqueue(new WindowRequest(owner, WindowAction.CloseAll) { ClosingAll = true }, result, token);
        return result;
    }

    private bool JoinRegistered(Slot slot, JointClose joint)
    {
        if (slot.Failure != null) joint.Fail(slot.Failure.SourceException);
        else if (slot.Window!.Revoked || slot.Token.IsCancellationRequested)
            joint.Fail(new OperationCanceledException(slot.Token));
        else if (!joint.Prepared.IsCompleted)
        {
            slot.Window.WaitingForRemoval = true;
            WaitForChild(slot, joint.Prepared);
            return false;
        }
        if (joint.Prepared.IsCompleted)
        {
            if (joint.Queue.JointCanceled && joint.Failure == null) joint.Fail(new OperationCanceledException());
            // A queue that prepared in an earlier frame is asleep until its partner joins.
            if (!_registeredBatch.Contains(joint.Queue)) _registeredBatch.Add(joint.Queue);
        }
        slot.Failure ??= joint.Failure;
        joint.Joined = true;
        return true;
    }

    internal bool HasWindowRequests(ContainerNode owner)
    {
        foreach (var slot in _pending)
            if (slot.Window?.Owner == owner) return true;
        foreach (var queue in _queues.Values)
            if (queue.Head.Window?.Owner == owner) return true;
        return false;
    }

    // A panel with only one kind of window initially queued just one close.
    // When the other API supplies the replacement, keep the original caller's
    // result and let the two actual requests rendezvous at the commit barrier.
    private static void PairAcrossQueues(Slot typed, ContainerOperations.Request registered)
    {
        var opening = typed.Window!.Action == WindowAction.Open;
        var joint = new JointClose(typed.Window.Owner.Queue!, typed.Token,
            opening ? registered.Result : typed.Result, registered.Token);
        registered.Joint = joint;
        registered.Token = typed.Token = joint.Token;
        typed.Window.ClosingAll = true;
        typed.Result = new CloseAllOperation { Joint = joint, Replacement = opening ? typed.Result : null };
        registered.Result = new UIOperation();
        joint.Observe(typed.Result);
        joint.Observe(registered.Result);
    }

    internal void PairRegisteredClose(ContainerOperations queue, ContainerOperations.Request close, long before)
    {
        foreach (var next in _pending)
        {
            if (next.Order >= before) break;
            if (next.Window?.Owner != queue.Owner || next.Order < close.Order) continue;
            if (next.Window.Action == WindowAction.Open) PairAcrossQueues(next, close);
            break;
        }
    }

    // A direct replacement in this intake owns one preparation, commit and
    // cleanup. Both callers observe the same outcome, including rollback.
    private bool PairReplacement(int index, Slot slot)
    {
        var close = (CloseAllOperation)slot.Result;
        var registered = close.Joint == null && slot.Window!.Owner is PanelContainerNode panel &&
            panel.Queue?.FirstCollected is { Kind: ContainerOperations.Intent.Open, BatchClose: null } open &&
            open.Order > slot.Order ? open : null;
        for (int i = index + 1; i < _requests.Count; i++)
        {
            var next = _requests[i];
            if (next.Window?.Owner != slot.Window!.Owner) continue;
            if (registered != null && registered.Order < next.Order) break;
            if (next.Window.Action != WindowAction.Open || next.Window.Dialog != null) return false;
            if (!next.Token.CanBeCanceled) next.Token = slot.Token;
            else if (slot.Token.CanBeCanceled && slot.Token != next.Token)
            {
                close.Linked = CancellationTokenSource.CreateLinkedTokenSource(slot.Token, next.Token);
                next.Token = close.Linked.Token;
            }
            next.Window.ClosingAll = true;
            close.Replacement = next.Result;
            next.Result = close;
            Recycle(slot);
            return true;
        }
        if (registered != null) PairAcrossQueues(slot, registered);
        return false;
    }

    private void SupersedeOpens(ContainerNode owner)
    {
        if (owner is ModalContainerNode modal) modal.CancelInvitations(_delivery);
        List<Slot>? queued = null;
        foreach (var queue in _queues.Values)
        {
            var head = queue.Head;
            if (head.Window?.Owner != owner) continue;
            if (head.Window.Action == WindowAction.Open)
            {
                head.Window.Revoked = true;
                if (head.Waiting == Wait.Preparation) head.Waiting = Wait.None;
                Schedule(head);
            }
            for (var slot = head.Next; slot != null; slot = slot.Next)
                if (slot.Window!.Action == WindowAction.Open) (queued ??= new()).Add(slot);
        }
        if (queued != null)
            foreach (var slot in queued)
                CancelQueued(slot);
    }

    // Normal Panel requests run independently. Only a pending CloseAll
    // separates older heads from later ones across those channels.
    private bool BlockedByPanelOrder(Slot slot, PanelContainerNode panel)
    {
        if (!_queues.TryGetValue(panel, out var batch)) return false;
        if (slot != batch.Head) return slot.Order > batch.Head.Order;
        foreach (var queue in _queues.Values)
            if (queue.Head.Window?.Owner == panel && queue.Head.Order < slot.Order) return true;
        return false;
    }

    private void WakePanel(PanelContainerNode panel, bool closedAll)
    {
        if (closedAll)
        {
            foreach (var queue in _queues.Values)
                if (queue.Head.Window?.Owner == panel) Schedule(queue.Head);
        }
        else if (_queues.TryGetValue(panel, out var batch)) Schedule(batch.Head);
    }
}
