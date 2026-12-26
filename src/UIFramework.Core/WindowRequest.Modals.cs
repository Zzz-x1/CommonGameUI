using System.Runtime.ExceptionServices;

namespace UIFramework;

internal sealed partial class WindowRequest
{
    internal DialogSession? Dialog;
    internal WindowRef? Destination;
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
            Task<IUIBackdrop>? created = null;
            Task Dismiss()
            {
                if (created?.Status == TaskStatus.RanToCompletion && modal.CurrentBackdrop == created.Result) modal.RequestDismiss(DismissSource.Backdrop);
                return Task.CompletedTask;
            }
            _backdrop = created = modal.Factory.CreateAsync(modal.Element, Dismiss, LoadToken);
            Observe(_backdrop);
            Check(token);
            if (_pending != 0) return false;
        }
        opening.Backdrop!.SetInteractive(false);
        opening.Backdrop.SetVisible(false);
        return true;
    }

    // Explicit returns already own the suffix. Only the surviving prefix can
    // contribute additional settled dialogs or a destination.
    private WindowRef? ResolveModal(int returning)
    {
        var history = Owner.Openings;
        WindowRef? destination = null;
        for (int i = history.Count - returning - 1; i >= 0; i--)
        {
            var entry = history[i];
            if (entry.Dialog?.PendingRemoval != true)
            {
                destination ??= entry;
                continue;
            }
            // A covered expiry must leave the top to its own close. If the
            // covering view was lost, promote the pending expiry to a close.
            if (Action == WindowAction.Expire && entry == Owner.Top)
            {
                if (entry.Dialog.Cancelled)
                    Context.Kernel.AdmitDialogClose(entry.Dialog.Owner, entry);
                destination = entry;
                continue;
            }
            (_removed ??= new()).Add(entry);
        }
        return NewOpening ? Opening : destination;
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
        // A rolled-back return leaves covered dialogs to their own expiry request.
        if (_removed != null && (published || Action == WindowAction.Expire))
        {
            foreach (var entry in _removed)
                entry.Dialog?.Finish(failure, delivery);
        }

        modal.Outstanding--;
        if (ClosingAll && modal.Queue is { IsBusy: true } queue) Context.Kernel.WakeRegistered(queue);
        modal.CheckQueue();
    }
}
