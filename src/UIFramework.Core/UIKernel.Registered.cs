using System.Runtime.ExceptionServices;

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

    partial void WriteRegistered()
    {
        // Visibility is already staged by TransitionFlow. The last write enables
        // input, so record it in the same undo buffer as typed windows.
        foreach (var queue in _registeredBatch)
        {
            if (!queue.CanEnable) continue;
            if (queue.Owner is not PanelContainerNode || queue.Entering != null)
                WriteValue(queue.Owner, true, false, true);
            if (queue.Entering is { InputUnlocked: true } target)
                WriteValue(target, true, false, true);
        }
    }

    partial void CommitRegistered(ExceptionDispatchInfo? failure)
    {
        foreach (var queue in _registeredBatch)
            queue.Publish(failure);
        foreach (var queue in _registeredBatch)
            queue.Notify();
        _registeredBatch.Clear();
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
