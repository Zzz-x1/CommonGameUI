using System.Runtime.ExceptionServices;

namespace UIFramework;

internal sealed partial class UIKernel
{
    // Each caller keeps its own result. The queue head owns playback and the
    // ordered chain of compatible requests, including a return's direct closes.
    private sealed class CloseRequest(WindowRef target, CancellationToken token, IUITransition? transition) : UIOperation
    {
        internal WindowRef? Target = target;
        internal CancellationToken Token = token;
        internal IUITransition? Transition = transition;
        internal CancellationTokenRegistration Registration;
        internal CloseRequest? Next;
    }

    private readonly Dictionary<WindowRef, Slot> _releasing = new();
    private readonly List<(CloseRequest Call, ExceptionDispatchInfo? Failure)> _withdrawn = new();

    internal UIOperation Target(ContainerNode owner, WindowRef window, WindowAction action,
        CancellationToken token, IUITransition? transition)
    {
        UIOperation result = action == WindowAction.Close || action == WindowAction.PopTo && owner is ModalContainerNode
            ? new CloseRequest(window, token, transition) : new UIOperation();
        Enqueue(new WindowRequest(owner, window, action) { Transition = transition }, result, token);
        return result;
    }

    internal void AdmitDialogClose(ModalContainerNode modal, WindowRef window)
    {
        // An expiry can rediscover the same top dialog while waiting for children.
        // Only an unconditional close already in the queue guarantees its removal.
        if (_queues.TryGetValue(modal, out var queue))
        {
            // The cancellation is settled even if a covered expiry still has
            // child writers. A queued programmatic close has no such effect.
            if (queue.Head.Window?.Action == WindowAction.Expire && queue.Head.Protected == null && modal.Top == window)
            {
                try { ProtectInput(queue.Head, window.Instance!); }
                catch (Exception error) { Fail(queue.Head, error); }
            }
            for (var slot = queue.Head; slot != null; slot = slot.Next)
            {
                if (slot.Window?.Action != WindowAction.Close) continue;
                for (var call = slot.Closures; call != null; call = call.Next)
                    if (call.Target == window && !call.Token.CanBeCanceled) return;
            }
        }
        AdmitWindow(new WindowRequest(modal, window, WindowAction.Close), new CloseRequest(window, default, null), default);
    }

    private static bool ContainsClose(Slot slot, UIOperation result)
    {
        for (var request = slot.Closures; request != null; request = request.Next)
            if (request == result) return true;
        return false;
    }

    private static WindowRef? FailedDialogClose(Slot slot)
    {
        // A dialog-owned close can join a return. The return's target is the
        // surviving destination, never the dialog that requested removal.
        for (var call = slot.Closures; call != null; call = call.Next)
        {
            if (slot.Window!.Action == WindowAction.PopTo && call.Target == slot.Window.Opening) continue;
            if (!call.Token.CanBeCanceled && call.Target is { Published: true, Dialog.Settled: true })
                return call.Target;
        }
        return null;
    }

    private void WatchClose(Slot slot, CloseRequest request)
    {
        if (!request.Token.CanBeCanceled || request.Token.IsCancellationRequested) return;
        var wake = new Receipt(this, slot.Index, slot.Order, Wait.Cancellation);
        request.Registration = ((IUIFrameHost)ui.Host).RegisterCancellation(request.Token, wake.Wake);
    }

    private bool Join(Slot slot, CloseRequest close)
    {
        var request = slot.Window!;
        var target = close.Target!;
        if (request.Action != WindowAction.Close || target.Owner != request.Owner.OpeningOwner) return false;
        Slot? owner;
        if (close.Token.IsCancellationRequested)
        {
            FinishClose(close, ExceptionDispatchInfo.Capture(new OperationCanceledException(close.Token)));
            Recycle(slot);
            return true;
        }
        if (target.Closed)
        {
            if (!_releasing.TryGetValue(target, out owner))
            {
                FinishClose(close, null);
                Recycle(slot);
                return true;
            }
        }
        else
        {
            if (!target.Published || !_queues.TryGetValue(request.Key, out var queue)) return false;
            owner = queue.Tail;
            if (owner.Closures == null || owner.Failure != null || owner.Token.IsCancellationRequested ||
                owner.Window is not { Opening: { } opening } head) return false;
            if (head.Action == WindowAction.PopTo)
            {
                if (target.Order <= opening.Order) return false;
            }
            else if (target != opening) return false;
            WatchClose(owner, close);
        }
        AppendClosures(owner, slot);
        return true;
    }

    private void AppendClosures(Slot owner, Slot slot)
    {
        if (owner.LastClosure == null) owner.Closures = slot.Closures;
        else owner.LastClosure.Next = slot.Closures;
        owner.LastClosure = slot.LastClosure;
        Recycle(slot);
    }

    // A preceding navigation may have removed this target while it was queued.
    private void JoinRetired(Slot slot)
    {
        var request = slot.Window!;
        if (!_releasing.TryGetValue(request.Opening!, out var owner))
        {
            _finished.Add(slot);
            return;
        }
        if (request.Owner is ModalContainerNode) request.DeliverModal(false, null, _delivery);
        AppendClosures(owner, slot);
    }

    // Returns true when the execution itself must wake. Individual withdrawals
    // on a still-valid range only need their own result delivered.
    private bool ResolveClosures(Slot slot)
    {
        if (slot.Failure != null || slot.Token.IsCancellationRequested) return false;
        var request = slot.Window!;
        CloseRequest? previous = null;
        for (var call = slot.Closures; call != null;)
        {
            var next = call.Next;
            if (call.Token.IsCancellationRequested)
            {
                if (previous == null && next == null)
                {
                    // Keep the last caller until the writer has stopped and rollback is complete.
                    slot.Token = call.Token;
                    slot.Retarget = null;
                    return true;
                }
                if (previous == null) slot.Closures = next;
                else previous.Next = next;
                if (next == null) slot.LastClosure = previous;
                FinishClose(call, ExceptionDispatchInfo.Capture(new OperationCanceledException(call.Token)));
            }
            else previous = call;
            call = next;
        }

        if (slot.Previous != null || request.Action != WindowAction.PopTo || slot.Result == slot.Closures) return false;

        // The return was withdrawn. Only a contiguous suffix of live, explicit
        // targets may be removed. Never close an unrelated window above a target.
        var history = request.Owner.Openings;
        int keep = history.Count;
        while (keep > 0 && ContainsTarget(slot.Closures, history[keep - 1]))
            keep--;
        if (keep == history.Count)
        {
            Fail(slot, new InvalidOperationException("Only the top opening can close itself."));
            slot.Retarget = null;
            return true;
        }
        previous = null;
        for (var call = slot.Closures; call != null;)
        {
            var next = call.Next;
            if (!call.Target!.Published || call.Target.Order < history[keep].Order)
            {
                if (previous == null) slot.Closures = next;
                else previous.Next = next;
                if (next == null) slot.LastClosure = previous;
                var error = new InvalidOperationException("Only the top opening can close itself.");
                ui.Report(error, "Close modal");
                FinishClose(call, ExceptionDispatchInfo.Capture(error));
            }
            else previous = call;
            call = next;
        }
        if (keep != 0 && history[keep - 1] == request.Opening && slot.Retarget == null) return false;
        if (keep != 0 && history[keep - 1] == slot.Retarget?.Opening) return true;
        var replacement = keep == 0
            ? new WindowRequest(request.Owner, request.Owner.Top!, WindowAction.Close)
            : new WindowRequest(request.Owner, history[keep - 1], WindowAction.PopTo);
        replacement.Transition = slot.Closures!.Transition;
        if (slot.Started) slot.Retarget = replacement;
        else slot.Window = replacement;
        return true;
    }

    private static bool ContainsTarget(CloseRequest? call, WindowRef target)
    {
        for (; call != null; call = call.Next)
            if (call.Target == target) return true;
        return false;
    }

    private void Retarget(Slot slot)
    {
        RestorePreview(slot);
        // A modal return only prepared an existing view. Its writers are
        // already stopped and it owns no new window or resource to release.
        slot.Window!.EndPreparation(false);
        slot.Window = slot.Retarget;
        slot.Retarget = null;
    }

    private void RevalidateClosures()
    {
        int count = 0;
        for (int i = 0; i < _batch.Count; i++)
        {
            var slot = _batch[i];
            if (slot.Closures != null && ResolveClosures(slot) && slot.Retarget != null)
            {
                Schedule(slot);
                continue;
            }
            if (slot.Result is MixedClear clear && !JoinRegistered(slot, clear.Joint)) continue;
            _batch[count++] = slot;
        }
        _batch.RemoveRange(count, _batch.Count - count);
    }

    private void FinishClose(CloseRequest request, ExceptionDispatchInfo? failure, bool delivering = false)
    {
        request.Registration.Dispose();
        request.Registration = default;
        request.Token = default;
        request.Transition = null;
        request.Target = null;
        request.Next = null;
        if (delivering) request.Finish(failure);
        else _withdrawn.Add((request, failure));
        _delivery.Add(request);
    }

    private void FinishClosures(Slot slot)
    {
        while (slot.Closures != null)
        {
            var request = slot.Closures;
            slot.Closures = request.Next;
            FinishClose(request, slot.Failure, delivering: true);
        }
    }
}
