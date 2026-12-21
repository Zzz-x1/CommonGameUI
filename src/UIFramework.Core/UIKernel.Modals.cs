namespace UIFramework;

internal sealed partial class UIKernel
{
    private readonly List<ModalContainerNode> _promote = new();
    private readonly List<(UINode Node, bool Active)> _activation = new();
    private Slot? _modal;
    private UINode? _previousOwner, _nextOwner;
    internal bool Delivering { get; private set; }

    internal void Recheck(ModalContainerNode modal)
    {
        modal.Recheck = true;
        _promote.Add(modal);
    }

    private void Promote()
    {
        int count = _promote.Count;
        for (int i = 0; i < count; i++)
        {
            var modal = _promote[i];
            if (modal.State == NodeState.Ready && ui.Root.State == NodeState.Ready && !Stopped)
                modal.Promote(_delivery);
        }
        if (count != 0) _promote.RemoveRange(0, count);
    }

    internal void Watch(DialogSession session)
    {
        if (!session.Token.CanBeCanceled || session.Registration != default) return;
        session.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(session.Token, () =>
        {
            ui.Host.VerifyAccess();
            if (!session.Settled && ui.Root.State == NodeState.Ready)
                _incoming.Add((0, 0, Wait.None, null, session));
        });
    }

    private void ReserveModal(Slot slot, ModalContainerNode modal)
    {
        modal.Outstanding++;
        if (slot.Token.IsCancellationRequested) return;
        try
        {
            modal.VerifyModal();
            if (slot.Window!.Action != WindowAction.Open) return;
            slot.Window.Focus = ui.CaptureModalFocus(ui.Host.CaptureFocus());
            if (modal.Top != null || ui.PendingModal != null) return;
            ui.PendingModal = modal;
            GateBackground(ui.Root, false);
        }
        catch (Exception error) { Fail(slot, error); }
    }

    private static void GateBackground(UINode node, bool enable)
    {
        if (!node.CanActivate || !node.InputUnlocked) return;
        node.Element?.SetInteractive(enable);
        foreach (var child in node.ChildrenCore)
            GateBackground(child, enable);
    }

    private static bool CanEnable(UINode node)
    {
        for (var parent = node; parent != null; parent = parent.Parent)
            if (!parent.InputUnlocked || !parent.CanActivate) return false;
        return true;
    }

    private void StageModal(Slot slot, WindowRequest request)
    {
        if (request.Removed != null)
        {
            foreach (var removed in request.Removed)
            {
                var view = removed.Instance!;
                StageChildren(slot, view, false, false);
                _changes.Add(new Change(slot, request.Owner, view, null, LifecycleReason.Close, _nextOwner, removal: true));
            }
        }
        // Publish history once, even for a return that removes several entries.
        var change = new Change(slot, request.Owner, null, request.NewOpening ? request.Next : null, request.Reason, _nextOwner);
        _changes.Add(change);
        if (change.Enter != null) StageChildren(slot, request.Next!, true, change.Active);
    }

    private void WriteBackdrop(IUIBackdrop backdrop, bool input, bool previous)
    {
        var write = new Write(backdrop, input, previous);
        _writes.Add(write);
        write.Apply(false);
    }

    private void WriteModal(Slot slot)
    {
        var request = slot.Window!;
        var modal = (ModalContainerNode)slot.Key;
        var prior = modal.Top;
        var next = request.Destination;
        if (request.Removed != null)
        {
            foreach (var entry in request.Removed)
            {
                if (entry.Backdrop == null) continue;
                if (modal.BackdropMode == ModalBackdropMode.Shared && (next != null || entry != prior)) continue;
                if (entry == prior) WriteBackdrop(entry.Backdrop, true, true);
                WriteBackdrop(entry.Backdrop, false, true);
            }
        }
        if (prior != next)
        {
            if (prior?.Backdrop != null && request.Removed?.Contains(prior) != true)
                WriteBackdrop(prior.Backdrop, true, true);
            if (next?.Backdrop is { } backdrop)
            {
                if (backdrop == prior?.Backdrop && request.Removed?.Contains(prior) == true)
                    WriteBackdrop(backdrop, true, true);
                if (request.NewOpening && backdrop != prior?.Backdrop) WriteBackdrop(backdrop, false, false);
                Raise(backdrop);
                WriteBackdrop(backdrop, true, false);
                if (!request.NewOpening) Raise(next.Instance!.Element!);
            }
        }
        if (_previousOwner != _nextOwner || ui.PendingModal != null || request.Action != WindowAction.Expire)
            StageInput(ui.Root, true, !WaitingForFirst(slot), slot);
    }

    // Only a change of modal ownership can affect otherwise untouched branches.
    // Never rewrite a node whose visibility is already part of the batch.
    private void StageInput(UINode node, bool active, bool enabled, Slot slot)
    {
        if (!node.CommittedVisible) return;
        foreach (var change in _changes)
            if (change.Old == node || change.Next == node) return;
        active &= node.CanActivate && UIContext.AllowsInput(node, _nextOwner);
        enabled &= active && (node == _nextOwner ? node.ButtonLocks == 0 && !slot.ProtectNext : node.InputUnlocked);
        if (node.PublishedActive != active) _activation.Add((node, active));
        WriteValue(node, true, node.IsInteractive, enabled);
        foreach (var child in node.ChildrenCore)
            StageInput(child, active, enabled, slot);
    }

    private bool WaitingForFirst(Slot slot)
    {
        return _nextOwner == null && slot.ProtectNext;
    }

    private void PublishModal(Slot slot)
    {
        var modal = (ModalContainerNode)slot.Key;
        ui.PendingModal = WaitingForFirst(slot) ? modal : null;
        if (_previousOwner == null && _nextOwner != null) ui.TrackModal(modal, true);
        if (_previousOwner != null && _nextOwner == null) ui.TrackModal(modal, false);
        ui.InputOwnerNode = _nextOwner;
        _previousOwner?.ProtectInput(false);
        _nextOwner?.ProtectInput(slot.ProtectNext);
        foreach (var change in _activation)
            change.Node.PublishedActive = change.Active;
        if (slot.Window!.Dialog != null) Watch(slot.Window.Dialog);
    }

    private void NotifyModal(Slot slot)
    {
        var request = slot.Window!;
        foreach (var change in _activation)
        {
            var operation = new LifecycleContext(change.Node, request.Owner, request.Reason, _previousOwner, _nextOwner);
            change.Node.DispatchPageState(operation, change.Active, false, true);
        }
        if (_previousOwner == _nextOwner) return;
        try
        {
            ui.RestoreModalFocus(_previousOwner, _nextOwner, request.NewOpening ? null : (ModalContainerNode)request.Owner, request.Focus);
        }
        catch (Exception error) { ui.Report(error, "Modal focus"); }
    }
}
