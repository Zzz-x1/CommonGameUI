namespace UIFramework;

public static class UINodeExtensions
{
    /// <summary>Close the opening captured now, following its cache policy.</summary>
    public static UIOperation CloseAsync(this IUINode node, bool playAnimation = true,
        CancellationToken cancellationToken = default)
    {
        var state = (node ?? throw new ArgumentNullException(nameof(node))).Node;
        if (state is WindowViewBase view)
            return view.Self.CloseAsync(cancellationToken, playAnimation ? null : Transitions.None);
        if (state.Presentation is { } session && session.Owner.TryGetTarget(out var owner))
        {
            return owner switch
            {
                PanelContainerNode panel => panel.CloseRegistered(node, playAnimation, cancellationToken),
                StackContainerNode stack => stack.CloseRegistered(node, playAnimation, cancellationToken),
                ModalContainerNode modal => modal.CloseRegistered(node, playAnimation, cancellationToken),
                _ => throw new InvalidOperationException("The owning container does not support closing individual windows.")
            };
        }
        throw new InvalidOperationException("Expected a window opened by a panel, stack or modal container.");
    }

    public static UIOperation HideAsync(this IUINode node, bool playAnimation = true,
        CancellationToken cancellationToken = default)
    {
        return ChangeVisibility(node, false, playAnimation, cancellationToken);
    }

    public static UIOperation ShowAsync(this IUINode node, bool playAnimation = true,
        CancellationToken cancellationToken = default)
    {
        return ChangeVisibility(node, true, playAnimation, cancellationToken);
    }

    private static UIOperation ChangeVisibility(IUINode node, bool visible, bool playAnimation, CancellationToken token)
    {
        var state = (node ?? throw new ArgumentNullException(nameof(node))).Node;
        if (state is WindowViewBase view)
        {
            var transition = playAnimation ? null : Transitions.None;
            return visible ? view.Self.ShowAsync(token, transition) : view.Self.HideAsync(token, transition);
        }
        if (state.Presentation is { } session && session.Owner.TryGetTarget(out var owner) && owner is PanelContainerNode panel)
            return visible ? panel.ShowRegistered(node, playAnimation, token) : panel.HideRegistered(node, playAnimation, token);
        return state.Context.Kernel.ChangeNode(state, visible, token);
    }

    /// <summary>Release an independently owned node and its subtree without caching it.</summary>
    public static UIOperation DestroyAsync(this IUINode node, CancellationToken cancellationToken = default)
    {
        var state = (node ?? throw new ArgumentNullException(nameof(node))).Node;
        return state.Context.Kernel.ChangeNode(state, null, cancellationToken);
    }

    /// <summary>Wait for the current opening to close, including its exit and cleanup.</summary>
    public static Task WaitForCloseAsync(this IUINode node, CancellationToken cancellationToken = default)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        var state = node.Node;
        try
        {
            state.Context.Host.VerifyAccess();
            cancellationToken.ThrowIfCancellationRequested();
            var session = state.Presentation
                ?? throw new InvalidOperationException("WaitForCloseAsync requires a window opened by Panel, Stack or Modal.");
            for (var frame = UINode.CurrentOperation; frame != null; frame = frame.Previous)
            {
                if (!frame.Active) continue;
                for (var ancestor = state; ancestor != null; ancestor = ancestor.Parent)
                    if (ReferenceEquals(ancestor, frame.Node))
                        throw new InvalidOperationException("Cannot wait for a window to close from its own or an ancestor's active lifecycle.");
                for (var ancestor = frame.Node; ancestor != null; ancestor = ancestor.Parent)
                    if (ReferenceEquals(ancestor, state))
                        throw new InvalidOperationException("Cannot wait for a window to close from a descendant's active lifecycle.");
            }
            return session.WaitForCloseAsync(cancellationToken);
        }
        catch (Exception error) when (!UIFailure.IsCancellation(error, cancellationToken))
        {
            state.ReportFailure(error, $"Wait for close {node.Name}");
            throw;
        }
    }
}
