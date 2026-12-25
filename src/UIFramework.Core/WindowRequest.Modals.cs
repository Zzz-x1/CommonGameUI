using System.Runtime.ExceptionServices;

namespace UIFramework;

internal sealed partial class WindowRequest
{
    internal DialogSession? Dialog;
    internal IReadOnlyList<WindowRef>? Removed => _removed;
    internal WindowRef? Destination;
    private Task<IUIBackdrop>? _backdrop;
    internal bool WaitingForExpiredPages;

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

    // Select removals and revoke their writers from the same expiry read.
    // A later cancellation belongs to the next host receipt.
    internal UIOperation? ResolveModal()
    {
        var history = Owner.Openings;
        int keep = history.Count - (_removed?.Count ?? 0);
        UIOperation? pending = null;
        List<WindowRef>? expired = null;
        WindowRef? destination = null;
        bool again;
        do
        {
            again = false;
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var entry = history[i];
                if (entry.Dialog?.Expired == true)
                {
                    // A covered expiry must leave the top to its own close. If the
                    // covering view was lost, promote the pending expiry to a close.
                    if (Action == WindowAction.Expire && entry == Owner.Top)
                    {
                        if (entry.Dialog.Cancelled && entry.Closing == null)
                            _ = Context.Kernel.Close(entry, default);
                        destination = entry;
                        continue;
                    }
                    pending = Context.Kernel.CancelPages(entry.Instance!, out bool revoked) ?? pending;
                    // Cancellation callbacks may expire a dialog already visited.
                    again |= revoked;
                    if (pending == null && i < keep) (expired ??= new()).Add(entry);
                }
                else if (i < keep) destination ??= entry;
            }
        } while (again);
        if (pending != null) return pending;
        if (expired != null)
        {
            if (_removed == null) _removed = expired;
            else _removed.AddRange(expired);
        }
        Destination = NewOpening ? Opening : destination;
        Next = Destination?.Instance;
        return null;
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
        modal.CheckQueue();
    }
}
