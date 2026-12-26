using System.Runtime.ExceptionServices;

namespace UIFramework;

internal sealed partial class UIKernel
{
    private readonly struct NodeCommand(UINode node, bool? visible)
    {
        internal readonly bool? Visible = visible;
        internal readonly bool Cached = node.IsCached;
        internal readonly object? Opening = FindOpening(node);
        internal readonly UINode.OperationFrame? Caller = UINode.CurrentOperation;

        internal static object? FindOpening(UINode? node)
        {
            for (; node != null; node = node.Parent)
            {
                if (node is WindowViewBase view) return view.Opening;
                if (node.Presentation != null) return node.Presentation;
            }
            return null;
        }
    }

    internal UIOperation ChangeNode(UINode node, bool? visible, CancellationToken token)
    {
        ui.Host.VerifyAccess();
        ui.VerifyStructure();
        if (ui.Host is not IUIFrameHost) throw new InvalidOperationException("Node operations require a frame host.");
        var slot = Rent(new UIOperation(), token);
        // Container content has its own queue. The container itself is a distinct node target.
        slot.Key = node.Id;
        slot.Target = node;
        slot.Node = new NodeCommand(node, visible);
        _pending.Add(slot);
        return slot.Result;
    }

    private void RunNode(Slot slot, NodeCommand command)
    {
        Dequeue(slot);
        slot.Registration.Dispose();
        var node = slot.Target;
        try
        {
            slot.Token.ThrowIfCancellationRequested();
            if (node == ui.Root || node == ui.CacheRoot)
                throw new InvalidOperationException("A context owns its roots.");
            // Reuse takes the view out of the cache before an asynchronous
            // backdrop is ready and before the new Self can be assigned.
            if (node.State is not (NodeState.Disposing or NodeState.Disposed) &&
                (node.IsCached != command.Cached || NodeCommand.FindOpening(node) != command.Opening))
                throw new InvalidOperationException("The target opening has expired.");
            if (command.Visible is { } visible) SetNodeVisibility(node, visible);
            else
            {
                for (var frame = command.Caller; frame != null; frame = frame.Previous)
                    if (frame.Active && UIContext.IsWithin(frame.Node, node))
                        throw new InvalidOperationException("Cannot destroy the owner of an active lifecycle from that callback.");
                var release = node.DisposeAsync();
                if (!release.IsCompleted)
                {
                    slot.Waiting = Wait.Cleanup;
                    ObserveCleanup(release.AsTask(), new Receipt(this, slot.Index, slot.Order, Wait.Cleanup));
                    return;
                }
                release.GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException error)
        {
            slot.Failure = ExceptionDispatchInfo.Capture(error);
        }
        catch (Exception error) { Fail(slot, error); }
        _finished.Add(slot);
    }

    private void SetNodeVisibility(UINode node, bool visible)
    {
        if (node.Parent is TabContainerNode or EmbeddedTabs)
            throw new InvalidOperationException("Tab pages are controlled by their group. Use tabs.SwitchAsync(name) or tabs.HideAsync().");
        if (node.State != NodeState.Ready || node.IsCached || node.Presentation != null)
            throw new InvalidOperationException("This node cannot change its visibility independently.");
        if (node.LocallyVisible == visible) return;
        bool changedOwner;
        try
        {
            node.SetLocalState(visible, visible);
            changedOwner = ui.ReconcileModalInput();
        }
        catch (Exception error)
        {
            try
            {
                node.SetLocalState(!visible, !visible);
                ui.ReconcileModalInput();
            }
            catch (Exception restore) { Stop(ExceptionDispatchInfo.Capture(error), restore); }
            throw;
        }
        var reason = visible ? LifecycleReason.Show : LifecycleReason.Hide;
        ui.PublishChanges(new LifecycleContext(node, node.Parent as ContainerNode, reason),
            subtree: changedOwner ? null : node);
    }
}
