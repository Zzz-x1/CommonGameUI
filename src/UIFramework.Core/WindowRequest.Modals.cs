using System.Runtime.ExceptionServices;

namespace UIFramework;

internal sealed partial class WindowRequest
{
    internal DialogSession? Dialog;
    internal IReadOnlyList<WindowRef>? Removed => _removed;
    internal WindowRef? Destination;
    internal object? Focus;
    private Task<IUIBackdrop>? _backdrop;

    private bool PrepareBackdrop(ModalContainerNode modal, CancellationToken token)
    {
        var opening = Opening!;
        if (modal.BackdropMode == ModalBackdropMode.Shared && modal.Top?.Backdrop is { } shared)
        {
            opening.Backdrop = shared;
            return true;
        }
        if (modal.Factory == null) return true;
        if (_backdrop == null)
        {
            _backdrop = modal.Factory.CreateAsync(modal.Element, modal.DismissBackdrop, LoadToken);
            Observe(_backdrop);
            Check(token);
            if (_pending != 0) return false;
        }
        opening.Backdrop!.SetInteractive(false);
        opening.Backdrop.SetVisible(false);
        return true;
    }

    // Final validation may discover that the recovery target expired while the
    // upper modal was preparing to leave. Skip it without an intermediate enter.
    internal void ResolveModal()
    {
        var history = Owner.Openings;
        int keep = history.Count - (_removed?.Count ?? 0);
        for (int i = keep - 1; i >= 0; i--)
        {
            var entry = history[i];
            if (entry.Dialog?.Expired == true)
            {
                entry.Dialog.Cancelled = true;
                (_removed ??= new()).Add(entry);
            }
            else Destination ??= entry;
        }
        if (NewOpening)
        {
            Destination = Opening;
            Opening!.PriorFocus = Focus;
        }
        else if (_removed != null)
        {
            foreach (var removed in _removed)
            {
                if (removed == Owner.Top || Destination == null || removed.Order > Destination.Order)
                    Focus = removed.PriorFocus;
            }
        }
        Next = Destination?.Instance;
    }

    private void TransferFocus(WindowRef entry)
    {
        var history = Owner.Openings;
        int index = history.IndexOf(entry);
        if (index + 1 < history.Count) history[index + 1].PriorFocus = entry.PriorFocus;
        else if (NewOpening) Opening!.PriorFocus = entry.PriorFocus;
        entry.PriorFocus = null;
        if (((ModalContainerNode)Owner).BackdropMode == ModalBackdropMode.Shared &&
            (Destination != null || index != 0)) entry.Backdrop = null;
    }

    internal static ValueTask ReleaseBackdrop(WindowRef entry)
    {
        var backdrop = entry.Backdrop;
        entry.Backdrop = null;
        return backdrop?.DisposeAsync() ?? default;
    }

    private async ValueTask AbortModal()
    {
        Exception? failure = null;
        try { await View!.DisposeAsync(); }
        catch (Exception error) { failure = error; }
        if (Opening!.Backdrop != Owner.Top?.Backdrop)
        {
            try { await ReleaseBackdrop(Opening); }
            catch (Exception error) when (failure != null) { UIFailure.AddSecondary(failure, error); }
        }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal void DeliverModal(bool published, ExceptionDispatchInfo? failure, List<UIOperation> delivery)
    {
        var modal = (ModalContainerNode)Owner;
        if (!published) Dialog?.Finish(failure, delivery);
        if (_removed != null)
        {
            foreach (var entry in _removed)
                if (published || entry.Dialog?.Settled == true) entry.Dialog?.Finish(failure, delivery);
        }

        modal.Outstanding--;
        modal.CheckQueue();
    }
}
