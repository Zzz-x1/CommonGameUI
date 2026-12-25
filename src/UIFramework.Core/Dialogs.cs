using System.Runtime.ExceptionServices;

namespace UIFramework;

public sealed class Window<TView, TArgs, TResult>(string resource, Func<TView>? factory = null,
    WindowInstanceMode windowMode = WindowInstanceMode.Single, NodeCacheMode cacheMode = NodeCacheMode.None)
    where TView : Dialog<TArgs, TResult>, new()
{
    public string Resource { get; } = resource;
    public WindowInstanceMode WindowMode { get; } = windowMode;
    public NodeCacheMode CacheMode { get; } = cacheMode;
    internal readonly Func<TView> Create = factory ?? (static () => new TView());
}

public abstract class Dialog<TResult> : Dialog<ValueTuple, TResult>
{
}

public abstract class Dialog<TArgs, TResult> : ParameterizedWindow<TArgs>
{
    protected void Complete(TResult answer)
    {
        if (Accept() is { } session)
        {
            ((UIOperation<TResult>)session.Result).Result = answer;
            session.Answered = true;
            _ = CloseSelfAsync();
        }
    }

    protected void Cancel()
    {
        if (Accept() is { } session)
        {
            session.Cancelled = true;
            _ = CloseSelfAsync();
        }
    }

    private DialogSession? Accept()
    {
        VerifyAccess();
        // The running callback may itself own the page-wide button protection.
        if (!CanAnswer || Self.Dialog is not { } session || session.Settled) return null;
        if (!session.Token.IsCancellationRequested) return session;
        session.Cancelled = true;
        _ = CloseSelfAsync();
        return null;
    }
}

// The opening owns the answer. Neither a covered view nor a queued invitation
// needs a structural slot while it waits for the player.
internal sealed class DialogSession(ModalContainerNode owner, UIOperation result, CancellationToken token)
{
    internal readonly ModalContainerNode Owner = owner;
    internal readonly UIOperation Result = result;
    internal readonly CancellationToken Token = token;
    internal CancellationTokenRegistration Registration;
    internal LinkedListNode<DialogSession>? Pending;
    internal Action? Start;
    internal Type? Reservation;
    internal WindowRef? Opening;
    internal bool Answered, Cancelled;
    internal bool Settled => Answered || Cancelled || Result.IsCompleted;
    internal bool Expired => !Answered && (Cancelled || Token.IsCancellationRequested);

    internal void Finish(ExceptionDispatchInfo? failure, List<UIOperation>? delivery)
    {
        if (Result.IsCompleted) return;
        Registration.Dispose();
        Owner.ReleaseQuestion(this);
        Start = null;
        if (Opening != null) Opening.Dialog = null;
        Opening = null;
        if (failure == null && !Answered)
            failure = ExceptionDispatchInfo.Capture(new OperationCanceledException(Token));
        Result.Finish(failure);
        if (delivery == null) Result.Resume();
        else delivery.Add(Result);
    }
}

public partial class ModalContainerNode
{
    private LinkedList<DialogSession>? _pending;
    private HashSet<Type>? _questions;
    internal int Outstanding;
    internal bool Recheck;
    internal IUIBackdropFactory? Factory => _backdropDisabled ? null : _backdropFactory ?? Context.DefaultBackdropFactory;

    internal void VerifyModal(bool opening)
    {
        if (_modals.Count != 0 || HasPendingOperations)
            throw new InvalidOperationException("This container is already using registered modals.");
        if (!opening) return;
        if (Context.IsModalInputBlocked || Context.PendingModal != null && Context.PendingModal != this ||
            Context.InputOwnerNode != null && Context.InputOwnerNode.Parent != this)
            throw new InvalidOperationException("Another modal container owns input or is preparing a modal operation.");
        VerifyActiveForOpen();
    }

    internal void VerifyActiveForOpen()
    {
        if (!IsActive)
            throw new InvalidOperationException("Cannot open a dialog in an inactive container.");
    }

    public UIOperation<WindowRef<TView>> OpenAsync<TView>(Window<TView> window,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : WindowView, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return OpenWindow(window.Resource, window.Create, null, window.WindowMode, window.CacheMode, cancellationToken, transition);
    }

    public UIOperation<WindowRef<TView>> OpenAsync<TView, TArgs>(Window<TView, TArgs> window, TArgs args,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : WindowView<TArgs>, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return OpenWindow(window.Resource, window.Create, view => view.SetArgs(args), window.WindowMode, window.CacheMode, cancellationToken, transition);
    }

    public UIOperation CloseAsync(WindowRef window, CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        VerifyOpening(window, closing: true);
        return Context.Kernel.Close(window, cancellationToken, transition);
    }

    public UIOperation CloseToAsync(WindowRef window, CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        return Target(window, WindowAction.PopTo, cancellationToken, transition);
    }

    public UIOperation CloseCurrentAsync(CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        VerifyWindowHost();
        var result = new UIOperation();
        Context.Kernel.Enqueue(new WindowRequest(this) { Transition = transition }, result, cancellationToken);
        return result;
    }

    public bool RequestDismiss(DismissSource source)
    {
        VerifyAccess();
        if (Top?.Instance is not { } view) return Context.PendingModal == this;
        if (Context.InputOwnerNode != view) return false;
        if (view.IsInteractive && Top.Dialog?.Settled != true) view.Dismiss?.Invoke(source);
        return true;
    }

    public UIOperation<TResult> ShowDialogAsync<TView, TResult>(Window<TView, ValueTuple, TResult> window,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : Dialog<TResult>, new()
    {
        return Ask(window, default, cancellationToken, false, transition);
    }

    public UIOperation<TResult> EnqueueDialogAsync<TView, TResult>(Window<TView, ValueTuple, TResult> window,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : Dialog<TResult>, new()
    {
        return Ask(window, default, cancellationToken, true, transition);
    }

    public UIOperation<TResult> ShowDialogAsync<TView, TArgs, TResult>(Window<TView, TArgs, TResult> window,
        TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : Dialog<TArgs, TResult>, new()
    {
        return Ask(window, args, cancellationToken, false, transition);
    }

    public UIOperation<TResult> EnqueueDialogAsync<TView, TArgs, TResult>(Window<TView, TArgs, TResult> window,
        TArgs args, CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : Dialog<TArgs, TResult>, new()
    {
        return Ask(window, args, cancellationToken, true, transition);
    }

    private UIOperation<TResult> Ask<TView, TArgs, TResult>(Window<TView, TArgs, TResult> window,
        TArgs args, CancellationToken token, bool enqueue, IUITransition? transition) where TView : Dialog<TArgs, TResult>, new()
    {
        VerifyWindowHost();
        if (window == null) throw new ArgumentNullException(nameof(window));
        var result = new UIOperation<TResult>();
        var session = new DialogSession(this, result, token);
        if (token.IsCancellationRequested)
        {
            session.Finish(null, null);
            return result;
        }
        void Open()
        {
            if (window.WindowMode == WindowInstanceMode.Single)
            {
                if (!(_questions ??= new()).Add(typeof(TView)))
                {
                    var error = new InvalidOperationException("This single dialog already has a question.");
                    Context.Report(error, "Duplicate question");
                    session.Finish(ExceptionDispatchInfo.Capture(error), null);
                    return;
                }
                session.Reservation = typeof(TView);
            }
            try
            {
                OpenWindow(window.Resource, window.Create, view => view.SetArgs(args), window.WindowMode,
                    window.CacheMode, token, transition, session);
            }
            catch
            {
                ReleaseQuestion(session);
                throw;
            }
        }
        if (enqueue && (Outstanding != 0 || Top != null || _pending?.Count > 0 || Context.Kernel.Delivering))
        {
            session.Start = Open;
            session.Pending = (_pending ??= new()).AddLast(session);
            Context.Kernel.Watch(session);
            CheckQueue();
        }
        else Open();
        return result;
    }

    internal void ReleaseQuestion(DialogSession session)
    {
        if (session.Reservation == null) return;
        _questions!.Remove(session.Reservation);
        session.Reservation = null;
    }

    internal bool WaitingForIdle(UIOperation result)
    {
        if (_pending == null) return false;
        foreach (var pending in _pending)
            if (pending.Result == result) return true;
        return false;
    }

    internal void CheckQueue()
    {
        if (_pending?.Count > 0 && !Recheck && Outstanding == 0 && Top == null)
            Context.Kernel.Recheck(this);
    }

    internal void Promote(List<UIOperation> delivery)
    {
        Recheck = false;
        while (Outstanding == 0 && Top == null && _pending?.First is { } node)
        {
            var session = node.Value;
            _pending.RemoveFirst();
            session.Pending = null;
            if (session.Token.IsCancellationRequested)
            {
                session.Finish(null, delivery);
                continue;
            }
            var start = session.Start!;
            session.Start = null;
            try { start(); }
            catch (Exception error)
            {
                Context.Report(error, "Start queued dialog");
                session.Finish(ExceptionDispatchInfo.Capture(error), delivery);
                continue;
            }
            break;
        }
    }

    internal void CancelRequest(DialogSession session, List<UIOperation> delivery)
    {
        if (session.Settled) return;
        if (session.Pending != null)
        {
            _pending!.Remove(session.Pending);
            session.Pending = null;
            session.Finish(null, delivery);
            CheckQueue();
        }
        else if (session.Opening is { Published: true } opening && State == NodeState.Ready)
        {
            session.Cancelled = true;
            if (opening == Top) _ = Context.Kernel.Close(opening, default);
            else
            {
                // The modal queue may still be playing the upper window's transition.
                Context.Kernel.CancelPages(opening.Instance!);
                Context.Kernel.Enqueue(new WindowRequest(this, WindowAction.Expire), new UIOperation(), default);
            }
        }
    }

    internal void Lost(WindowRef opening)
    {
        RemoveOpening(opening);
        if (Top == null) Context.TrackModal(this, false);
        else if (BackdropMode == ModalBackdropMode.Shared)
        {
            opening.Backdrop = null;
            if (State == NodeState.Ready && Top.Instance!.IsVisible)
            {
                Top.Backdrop?.BringToFront();
                Top.Instance.Element!.BringToFront();
            }
        }
    }

    protected override Task OnDisposeAsync()
    {
        while (_pending?.First is { } node)
        {
            _pending.RemoveFirst();
            node.Value.Pending = null;
            node.Value.Finish(ExceptionDispatchInfo.Capture(new ObjectDisposedException(Name)), null);
        }
        return base.OnDisposeAsync();
    }
}
