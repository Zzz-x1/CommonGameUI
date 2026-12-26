namespace UIFramework;

internal sealed partial class UIKernel
{
    private sealed class MixedClear(JointClose joint) : UIOperation
    {
        internal readonly JointClose Joint = joint;
    }

    internal UIOperation CloseAll(ContainerNode owner, CancellationToken token, JointClose? joint = null)
    {
        var result = joint == null ? new UIOperation() : new MixedClear(joint);
        Enqueue(new WindowRequest(owner, WindowAction.CloseAll), result, token);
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

    // Only one API can own a modal stack at a time. Let an earlier clear
    // retire that stack before checking the next opening's ownership.
    internal bool HasEarlierClear(ModalContainerNode modal, long order)
    {
        if (!_queues.TryGetValue(modal, out var queue)) return false;
        for (var slot = queue.Head; slot != null && slot.Order < order; slot = slot.Next)
            if (slot.Window!.ClosingAll) return true;
        return false;
    }

    internal void WakeModalOpen(ModalContainerNode modal)
    {
        if (_queues.TryGetValue(modal, out var queue) && !queue.Head.Started &&
            queue.Head.Window!.Action == WindowAction.Open) Schedule(queue.Head);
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
