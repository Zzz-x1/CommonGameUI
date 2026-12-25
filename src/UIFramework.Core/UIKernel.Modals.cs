namespace UIFramework;

internal sealed partial class UIKernel
{
    private readonly List<ModalContainerNode> _promote = new();
    private readonly List<(UINode Node, bool Active)> _activation = new();
    private Slot? _modal, _inputChange;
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
            modal.VerifyActiveForOpen();
            if (modal.Top != null || ui.PendingModal != null) return;
            ui.PendingModal = modal;
            BlockBackground(ui.Root);
        }
        catch (Exception error) { Fail(slot, error); }
    }

    private static void BlockBackground(UINode node)
    {
        if (!node.CanActivate || !node.InputUnlocked) return;
        node.Element?.SetInteractive(false);
        foreach (var child in node.ChildrenCore)
            BlockBackground(child);
    }

    private static bool CanEnable(UINode node)
    {
        for (var parent = node; parent != null; parent = parent.Parent)
            if (!parent.InputUnlocked || !parent.CanActivate) return false;
        return true;
    }

    // Resolve retained dialogs against the pending panel visibility without
    // mutating any node before the batch's native writes have succeeded.
    internal UINode? ProjectedTop(ModalContainerNode modal)
    {
        var changing = modal == _modal?.Key;
        var top = changing ? _modal!.Window!.Next : modal.Current?.Node;
        if (top?.State != NodeState.Ready || !changing && !top.LocallyVisible) return null;
        for (UINode? node = modal; node != null; node = node.Parent)
        {
            var visible = node.LocallyVisible;
            if (node.Parent is PanelContainerNode)
            {
                foreach (var slot in _batch)
                {
                    if (slot.Failure != null || slot.Window?.Owner != node.Parent) continue;
                    if (slot.Current == node || slot.Window.Next == node) visible = slot.Window.Next == node;
                }
            }
            if (!visible) return null;
        }
        return top;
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
            if (prior?.Backdrop != null && (request.NewOpening || prior.Backdrop == next?.Backdrop))
                WriteBackdrop(prior.Backdrop, true, true);
            if (next?.Backdrop is { } backdrop)
            {
                if (!request.NewOpening) Raise(backdrop);
                else if (!request.Previewing && backdrop != prior?.Backdrop) WriteBackdrop(backdrop, false, false);
                if (_nextOwner == next.Instance) WriteBackdrop(backdrop, true, false);
                if (!request.NewOpening) Raise(next.Instance!.Element!);
            }
        }
        if (_previousOwner != _nextOwner || ui.PendingModal != null || request.Action != WindowAction.Expire || prior?.Instance?.InputUnlocked == false)
            StageInput(ui.Root, true, !WaitingForFirst(slot));
    }

    // Only a change of modal ownership can affect otherwise untouched branches.
    // Never rewrite a node whose visibility is already part of the batch.
    private void StageInput(UINode node, bool active, bool enabled, bool ancestorEnabled = false)
    {
        if (!node.LocallyVisible) return;
        foreach (var change in _changes)
            if (change.Old == node || change.Next == node) return;
        active &= node.LocallyActive && UIContext.AllowsInput(node, _nextOwner);
        enabled &= active && (node == _modal?.Window?.Next ? node.ButtonLocks == 0 && !_modal.ProtectNext : node.InputUnlocked);
        if (node is ModalContainerNode retained && retained != _modal?.Key && retained.CurrentBackdrop is { } mask)
        {
            var owned = retained == _previousOwner?.Parent;
            if (owned != (retained == _nextOwner?.Parent)) WriteBackdrop(mask, true, owned);
        }
        if (node.PublishedActive != active) _activation.Add((node, active));
        // Enabling a native parent may also enable a locked child (Godot).
        var previous = node.CanRouteInput;
        if (ancestorEnabled && !previous && !enabled) node.Element?.SetInteractive(false);
        else WriteValue(node, true, previous, enabled);
        if (node.Element != null) ancestorEnabled = enabled && (ancestorEnabled || !previous);
        foreach (var child in node.ChildrenCore)
            StageInput(child, active, enabled, ancestorEnabled);
    }

    private bool WaitingForFirst(Slot slot)
    {
        return _nextOwner == null && slot.ProtectNext;
    }

    private void PublishModal(Slot slot)
    {
        var modal = (ModalContainerNode)slot.Key;
        ui.PendingModal = WaitingForFirst(slot) ? modal : null;
        if (slot.Window!.NewOpening && modal.Openings.Count == 1) ui.TrackModal(modal, true);
        if (modal.Top == null) ui.TrackModal(modal, false);
        if (_previousOwner?.Parent == modal) _previousOwner.ProtectInput(false);
        slot.Window.Next?.ProtectInput(slot.ProtectNext);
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
    }
}
