namespace UIFramework;

// Registered containers keep their Task-based preparation hooks. Only the kernel
// admits work, releases prepared changes and delivers the caller's result.
internal sealed partial class UIKernel
{
    private List<ContainerOperations> _registeredReady = new();
    private List<ContainerOperations> _registeredBatch = new();
    private readonly Queue<ContainerOperations.Request> _registeredResults = new();
    private readonly HashSet<ContainerOperations> _registered = new();
    private bool _registeredStopped;
    private int _registeredIndex, _prepareIndex;

    internal long NextRegisteredOrder()
    {
        return ++_order;
    }

    internal void WakeRegistered(ContainerOperations queue)
    {
        ui.Host.VerifyAccess();
        if (_registeredStopped || !queue.IsBusy) return;
        _registered.Add(queue);
        if (queue.Scheduled) return;
        queue.Scheduled = true;
        _registeredReady.Add(queue);
    }

    internal void RetireRegistered(ContainerOperations queue)
    {
        _registered.Remove(queue);
    }

    internal void CompleteRegistered(ContainerOperations.Request request)
    {
        if (_registeredStopped) request.Deliver(ui);
        else _registeredResults.Enqueue(request);
    }

    partial void CollectRegistered()
    {
        (_registeredBatch, _registeredReady) = (_registeredReady, _registeredBatch);
        foreach (var queue in _registeredBatch)
            queue.Collect();
        _registeredIndex = _prepareIndex = 0;
        if (_registeredBatch.Count > 1)
            _registeredBatch.Sort(static (a, b) => a.Order.CompareTo(b.Order));
    }

    partial void AdvanceRegistered(long before)
    {
        while (_registeredIndex < _registeredBatch.Count && _registeredBatch[_registeredIndex].Order < before)
            _registeredBatch[_registeredIndex++].Advance();
    }

    partial void PrepareRegistered(long before)
    {
        while (_prepareIndex < _registeredBatch.Count && _registeredBatch[_prepareIndex].Order < before)
            _registeredBatch[_prepareIndex++].Prepare();
    }

    partial void ValidateRegistered()
    {
        foreach (var queue in _registeredBatch)
            queue.Validate();
    }

    private void ApplyRegisteredBefore(ref int index, long before)
    {
        while (_stop == null && index < _registeredBatch.Count && _registeredBatch[index].Order < before)
        {
            var queue = _registeredBatch[index++];
            if (queue.Ready && !queue.MixedClear && queue != _registeredInput && queue.CommitFailure == null)
                ApplyOperation(null, queue);
        }
    }

    private void WriteRegistered(ContainerOperations queue)
    {
        if (!queue.Ready) return;
        var owner = queue.Owner;
        // A scoped panel exit protects just the outgoing window. Its siblings
        // were never locked. Clear may still have several visible panels.
        if (queue.Removed != null)
        {
            foreach (var entry in queue.Removed)
                if (!entry.Ended && entry.Node.IsVisible)
                    WriteValue(entry.Node, false, true, false);
        }
        if (owner.ExitingPanel) return;

        bool enabled = owner.CanActivate && owner.ButtonLocks == 0 && owner.Presentation is not { Exiting: true } &&
            UIContext.AllowsInput(owner, _nextOwner) && CanEnable(owner.Parent!);
        if (queue == _registeredInput) StageInput(ui.Root, true, true);
        if (owner is ModalContainerNode dialogs && queue.Entering is { } destination)
        {
            if (queue.Leaving == null && !CanPublishDialog(dialogs))
                throw new InvalidOperationException("Cannot publish a dialog in an inactive container.");
            if (ModalContainerNode.BackdropFor(destination) is { } backdrop)
            {
                if (queue.Leaving != null && dialogs.BackdropMode == ModalBackdropMode.Shared) Raise(backdrop);
                if (enabled) WriteBackdrop(backdrop, true, false);
            }
            if (destination.Element != null) Raise(destination.Element);
        }
        WriteValue(owner, true, false, enabled);
        foreach (var child in owner.ChildrenCore)
        {
            if (!child.IsVisible || child == queue.Leaving) continue;
            if (owner is ModalContainerNode && child != queue.Entering) continue;
            if (owner is PanelContainerNode && queue.Removed != null && child.Presentation != null) continue;
            var activate = enabled && (child == queue.Entering || child.LocallyActive) &&
                UIContext.AllowsInput(child, _nextOwner) && child.InputUnlocked;
            WriteValue(child, true, false, activate);
            foreach (var nested in child.ChildrenCore)
                StageInput(nested, activate, activate, activate);
        }
    }

    partial void CommitRegistered()
    {
        foreach (var queue in _registeredBatch)
            queue.Publish();
        _registeredIndex = 0;
    }

    private void NotifyRegistered(long before)
    {
        while (_registeredIndex < _registeredBatch.Count && _registeredBatch[_registeredIndex].Order < before)
        {
            // Registered callbacks resume the container's operation driver,
            // which also runs the post-commit cleanup.
            bool publishing = Publishing;
            Publishing = false;
            try { _registeredBatch[_registeredIndex++].Notify(); }
            finally { Publishing = publishing; }
        }
    }

    partial void DeliverRegistered()
    {
        // A continuation may dispose the context and drain the remaining results.
        while (_registeredResults.Count != 0)
            _registeredResults.Dequeue().Deliver(ui);
    }

    partial void ShutdownRegistered()
    {
        _registeredStopped = true;
        foreach (var queue in _registered.ToArray())
            queue.Shutdown();
        _registeredReady.Clear();
        DeliverRegistered();
    }
}
