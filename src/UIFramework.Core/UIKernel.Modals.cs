namespace UIFramework;

internal sealed partial class UIKernel
{
    private readonly List<ModalContainerNode> _promote = new();
    private readonly List<(UINode Node, bool Active)> _activation = new();
    private readonly List<Slot> _modalChanges = new();
    private Slot? _inputChange;
    private ContainerOperations? _registeredInput;
    private UINode? _previousOwner, _nextOwner;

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
        // The other API may already have a later open waiting for this clear.
        if (slot.Window!.ClosingAll) return;
        var opening = slot.Window.Action == WindowAction.Open;
        modal.VerifyModal(opening);
        if (!opening || modal.Top != null || ui.PendingModal != null) return;
        ui.PendingModal = modal;
        BlockBackground(ui.Root);
    }

    private bool CanPublishDialog(ModalContainerNode owner)
    {
        if (!owner.IsActive) return false;
        // A parent may still be visible in the committed tree while this
        // same batch is hiding it, replacing it or removing it.
        for (UINode? parent = owner; parent != null; parent = parent.Parent)
        {
            if (ContainerOperations.Departing(parent)) return false;
            if (parent is not PageView) continue;
            foreach (var slot in _batch)
                if (slot.Failure == null && !slot.Token.IsCancellationRequested &&
                    slot.Window is { Owner: not ModalContainerNode } request &&
                    request.Leaves(parent)) return false;
        }
        return true;
    }

    private static void BlockBackground(UINode node)
    {
        if (!node.CanActivate || !node.InputUnlocked) return;
        node.Element?.SetInteractive(false);
        foreach (var child in node.ChildrenCore)
            BlockBackground(child);
    }

    private bool CanEnable(UINode node)
    {
        for (var parent = node; parent != null; parent = parent.Parent)
        {
            if (!parent.CanActivate || !UIContext.AllowsInput(parent, _nextOwner)) return false;
            if (parent.InputUnlocked || parent == ui.Root && _registeredInput != null) continue;
            if (parent is not ContainerNode { Queue.Ready: true, ButtonLocks: 0 }) return false;
        }
        return _inputChange?.Key is ModalContainerNode || ui.PendingModal == null;
    }

    private Slot? ModalChange(ModalContainerNode modal)
    {
        foreach (var slot in _modalChanges)
            if (slot.Key == modal && slot.Failure == null) return slot;
        return null;
    }

    // Resolve retained dialogs against the pending panel visibility without
    // mutating any node before the batch's native writes have succeeded.
    internal UINode? ProjectedTop(ModalContainerNode modal)
    {
        if (_registeredInput?.Owner == modal) return _registeredInput.Entering;
        var change = ModalChange(modal);
        var top = change != null ? change.Window!.Next : modal.Current?.Node;
        if (top?.State != NodeState.Ready || change == null && !top.LocallyVisible) return null;
        for (UINode? node = modal; node != null; node = node.Parent)
        {
            var visible = node.LocallyVisible;
            if (node.Parent is PanelContainerNode)
            {
                foreach (var slot in _batch)
                {
                    if (slot.Failure != null || slot.Window?.Owner != node.Parent) continue;
                    if (slot.Window.Leaves(node)) visible = false;
                    else if (slot.Window.Next == node) visible = true;
                }
            }
            if (!visible) return null;
        }
        return top;
    }

    private void StageBatch(Slot slot, WindowRequest request)
    {
        if (request.Removed != null)
        {
            foreach (var removed in request.Removed)
            {
                var view = removed.Instance!;
                if (request.Owner is not ModalContainerNode && !view.LocallyVisible) continue;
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
                if (entry.Instance == _previousOwner) WriteBackdrop(entry.Backdrop, true, true);
                if (entry.Instance!.IsVisible) WriteBackdrop(entry.Backdrop, false, true);
            }
        }
        if (prior != next)
        {
            if (prior?.Backdrop != null && prior.Instance == _previousOwner &&
                (request.NewOpening || prior.Backdrop == next?.Backdrop))
                WriteBackdrop(prior.Backdrop, true, true);
            if (next?.Backdrop is { } backdrop)
            {
                if (!request.NewOpening) Raise(backdrop);
                else if (!request.Previewing && backdrop != prior?.Backdrop) WriteBackdrop(backdrop, false, false);
                if (_nextOwner == next.Instance) WriteBackdrop(backdrop, true, false);
                if (!request.NewOpening) Raise(next.Instance!.Element!);
            }
        }
    }

    // A page owns its ordinary descendants. Embedded tabs and other scheduled
    // pages have separate change records. Only a modal change visits the root.
    private void StageInput(UINode node, bool active, bool enabled, bool ancestorEnabled = false, bool? visible = null)
    {
        if (!node.LocallyVisible || node == _registeredInput?.Owner || node is EmbeddedTabs && visible.HasValue) return;
        foreach (var change in _changes)
            if (change.Old == node || change.Next == node) return;
        if (visible.HasValue) WriteValue(node, false, node.IsVisible, visible.Value);
        active &= node.LocallyActive && UIContext.AllowsInput(node, _nextOwner);
        var changeSlot = node.Parent is ModalContainerNode parent ? ModalChange(parent) : null;
        enabled &= active && (node == changeSlot?.Window?.Next
            ? node.ButtonLocks == 0 && changeSlot.Window.Destination?.Dialog?.Settled != true
            : node.InputUnlocked || node == ui.Root && _registeredInput != null);
        if (node is ModalContainerNode retained && retained.CurrentBackdrop is { } mask &&
            (ModalChange(retained) is not { } update || update.Window!.Next == retained.Current?.Node))
        {
            var owned = retained == _previousOwner?.Parent;
            if (owned != (retained == _nextOwner?.Parent)) WriteBackdrop(mask, true, owned);
        }
        if (_inputChange != null && node.PublishedActive != active) _activation.Add((node, active));
        // Enabling a native parent may also enable a locked child (Godot).
        var previous = node.CanRouteInput;
        if (ancestorEnabled && !previous && !enabled) node.Element?.SetInteractive(false);
        else WriteValue(node, true, previous, enabled);
        if (node.Element != null) ancestorEnabled = enabled && (ancestorEnabled || !previous);
        foreach (var child in node.ChildrenCore)
            StageInput(child, active, enabled, ancestorEnabled, visible);
    }

    private void PublishModal(Slot slot)
    {
        var modal = (ModalContainerNode)slot.Key;
        if (slot == _inputChange) ui.PendingModal = null;
        if (slot.Window!.NewOpening && modal.Openings.Count == 1 && slot.Window.Removed == null) ui.TrackModal(modal, true);
        if (modal.Top == null) ui.TrackModal(modal, false);
        if (_previousOwner?.Parent == modal) _previousOwner.ProtectInput(false);
        slot.Window.Next?.ProtectInput(slot.Window.Destination?.Dialog?.Settled == true);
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
