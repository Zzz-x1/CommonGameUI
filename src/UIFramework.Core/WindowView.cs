namespace UIFramework;

/// <summary>Native window roots observe destruction before preparing content.</summary>
public interface IWindowElement : IUIElement
{
    void BindWindowLifetime(WindowViewBase view);
    IWindowButton GetButton(string path);
}

public interface IWindowButton
{
    event Action Clicked;
}

/// <summary>Optional native input gate that leaves business-controlled availability intact.</summary>
public interface IWindowButtonGate : IWindowButton
{
    void Protect(bool blocked);
}

public enum DismissSource { Escape, Backdrop }

public interface IInputProtection { }

/// <summary>Mutual exclusion for bindings on a single page, including synchronous reentry.</summary>
public sealed class InputGroup : IInputProtection
{
    internal readonly PageView Owner;
    internal readonly List<IWindowButtonGate> Buttons = new();
    internal bool Busy;

    internal InputGroup(PageView owner)
    {
        Owner = owner;
    }
}

internal interface IPagePresentation
{
    void Prepare(WindowViewBase? candidate);
    void RefreshPending();
    void Measure(WindowRequest request);
    void Finish(bool published);
}

public abstract partial class PageView : UINode, IInputProtection
{
    private List<Action>? _unbind;
    internal WindowRequest? Preparing;
    internal IPagePresentation? OpeningBindings;
    internal abstract WindowViewBase Window { get; }

    private IWindowButton Button(string path)
    {
        VerifyAccess();
        if (Element is not IWindowElement display) throw new InvalidOperationException("Expected a native page.");
        return display.GetButton(path);
    }

    protected InputGroup CreateInputGroup()
    {
        if (State != NodeState.Initializing) throw new InvalidOperationException("Create input groups in OnCreate.");
        return new InputGroup(this);
    }

    protected void BindClick(string path, Action callback, IInputProtection? protect = null)
    {
        BindClick(Button(path), callback, protect);
    }

    protected void BindClick(string path, Func<UIOperation> callback, IInputProtection? protect = null)
    {
        BindClick(Button(path), callback, protect);
    }

    protected void BindClick(string path, Func<Task> callback, IInputProtection? protect = null)
    {
        BindClick(Button(path), callback, protect);
    }

    protected void BindClick(IWindowButton button, Action callback, IInputProtection? protect = null)
    {
        Bind(button, _ => callback(), null, null, protect);
    }

    protected void BindClick(IWindowButton button, Func<UIOperation> callback, IInputProtection? protect = null)
    {
        Bind(button, null, callback, null, protect);
    }

    protected void BindClick(IWindowButton button, Func<Task> callback, IInputProtection? protect = null)
    {
        Bind(button, null, null, _ => callback(), protect);
    }

    private protected void Bind(IWindowButton? button, Action<DismissSource>? sync, Func<UIOperation>? operation,
        Func<DismissSource, Task>? task, IInputProtection? protect)
    {
        if (State != NodeState.Initializing) throw new InvalidOperationException("Bind inputs in OnCreate.");
        var group = protect as InputGroup;
        if (protect != null && protect != this && group?.Owner != this)
            throw new ArgumentException("Protection must belong to this page.", nameof(protect));
        if (button is IWindowButtonGate gate) group?.Buttons.Add(gate);
        bool pending = false;

        void Protect(IWindowButtonGate target, bool busy)
        {
            try { target.Protect(busy); }
            catch (Exception error) { Context.Report(error, "Button protection"); }
        }

        void Gate(bool busy)
        {
            if (group != null)
            {
                if (State == NodeState.Ready)
                {
                    foreach (var target in group.Buttons)
                        Protect(target, busy);
                }
            }
            else if (protect == this)
            {
                ButtonLocks += busy ? 1 : -1;
                if (State != NodeState.Ready) return;
                if (busy) Element?.SetInteractive(false);
                else if (CanRouteInput) ApplyInput();
            }
            else if (button is IWindowButtonGate target && State == NodeState.Ready) Protect(target, busy);
        }

        void Finish(Action? read = null)
        {
            VerifyAccess();
            try { read?.Invoke(); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Context.Report(error, "Page input"); }
            finally
            {
                try { Gate(false); }
                catch (Exception error) { Context.Report(error, "Input protection"); }
                pending = false;
                if (group != null) group.Busy = false;
                Window.ReleaseCallback();
            }
        }

        void Invoke(DismissSource source)
        {
            VerifyAccess();
            if (pending || group?.Busy == true || State != NodeState.Ready || !IsInteractive) return;
            pending = true;
            if (group != null) group.Busy = true;
            Window.Callbacks++;
            try
            {
                Gate(true);
                if (sync != null)
                {
                    sync(source);
                    Finish();
                }
                else if (operation != null)
                {
                    var result = operation();
                    result.OnCompleted(() => Finish(result.GetResult));
                }
                else
                {
                    var result = task!(source);
                    void Done()
                    {
                        Finish(result.GetAwaiter().GetResult);
                    }
                    if (result.IsCompleted) Done();
                    else ((IUIFrameHost)Context.Host).Observe(result, Done);
                }
            }
            catch (Exception error)
            {
                if (error is not OperationCanceledException) Context.Report(error, "Page input");
                if (pending) Finish();
            }
        }

        if (button == null)
        {
            if (Window.Dismiss != null) throw new InvalidOperationException("Only one dismiss binding is allowed.");
            Window.Dismiss = Invoke;
            return;
        }
        void Click()
        {
            Invoke(default);
        }
        button.Clicked += Click;
        (_unbind ??= new()).Add(() => button.Clicked -= Click);
    }

    protected void Prepare<T>(Func<CancellationToken, Task<T>> load, Action<T> apply)
    {
        VerifyAccess();
        (Preparing ?? throw new InvalidOperationException("Register preparation in OnSetArgs or OnOpen."))
            .Register(load, apply);
    }

    protected virtual void OnCreate()
    {
    }

    protected virtual void OnOpen()
    {
    }

    protected virtual void OnClose()
    {
    }

    protected sealed override async Task OnInitializeAsync(CancellationToken token)
    {
        if (this is WindowViewBase window && Element is IWindowElement display) display.BindWindowLifetime(window);
        OnCreate();
        if (Groups != null)
        {
            foreach (var tabs in Groups)
                await tabs.AttachAsync(this, tabs.Path, cancellationToken: token, initiallyVisible: true);
        }
    }

    internal void Open()
    {
        OnOpen();
    }

    internal void NotifyClosed()
    {
        try { OnClose(); }
        catch (Exception error) { Context.Report(error, "Page close"); }
    }

    internal abstract void DisposeOpening();

    protected sealed override Task OnDisposeAsync()
    {
        DisposeOpening();
        if (_unbind != null)
        {
            foreach (var remove in _unbind)
                remove();
            _unbind.Clear();
        }
        return Task.CompletedTask;
    }
}

public abstract class WindowViewBase : PageView
{
    internal override WindowViewBase Window => this;
    internal WindowRef? LostModal;
    internal int Callbacks;
    internal Action<DismissSource>? Dismiss;

    protected void BindDismiss(Action<DismissSource> callback, IInputProtection? protect = null)
    {
        Bind(null, callback, null, null, protect);
    }

    protected void BindDismiss(Func<DismissSource, Task> callback, IInputProtection? protect = null)
    {
        Bind(null, null, null, callback, protect);
    }

    private bool _retired;

    internal ValueTask Evict()
    {
        if (Callbacks == 0) return DisposeAsync();
        _retired = true;
        return default;
    }

    internal void ReleaseCallback()
    {
        if (--Callbacks != 0 || !_retired || State != NodeState.Ready) return;
        var release = DisposeAsync().AsTask();
        void Observe()
        {
            try { release.GetAwaiter().GetResult(); }
            catch (Exception error) { Context.Report(error, "Retired window"); }
        }
        if (release.IsCompleted) Observe();
        else ((IUIFrameHost)Context.Host).Observe(release, Observe);
    }

    private WindowRef? _self;
    private bool _ending;
    private CancellationTokenSource? _lifetime;

    public WindowRef Self
    {
        get
        {
            VerifyAccess();
            return _self ?? throw new InvalidOperationException("The view has no opening.");
        }
    }

    public CancellationToken OpenLifetime
    {
        get
        {
            _ = Self;
            if (_ending && _lifetime == null) return new CancellationToken(true);
            return (_lifetime ??= new CancellationTokenSource()).Token;
        }
    }

    protected UIOperation CloseSelfAsync()
    {
        var self = Self;
        return self.Channel!.Owner.Target(self, WindowAction.Close, default, null);
    }

    internal void Begin(WindowRef opening)
    {
        _self = opening;
    }

    internal event Action? ArgumentsCommitted;
    internal bool HasCommittedArguments { get; private protected set; }

    internal void NotifyArguments()
    {
        if (ArgumentsCommitted == null) return;
        foreach (Action notify in ArgumentsCommitted.GetInvocationList())
        {
            try { notify(); }
            catch (Exception error) { Context.Report(error, "Window argument notification"); }
        }
    }

    internal virtual void FinishArgs(bool success)
    {
    }

    internal void End(bool notify)
    {
        if (_self == null) return;
        _ending = true;
        try { _lifetime?.Cancel(); }
        catch (Exception error) { Context.Report(error, "Window lifetime"); }
        EndPages();
        if (notify) NotifyClosed();
        _lifetime?.Dispose();
        _lifetime = null;
        _self = null;
        _ending = false;
    }

    internal override void DisposeOpening()
    {
        if (_self is { } opening)
        {
            var published = opening.Published;
            if (published)
            {
                var owner = opening.Channel!.Owner;
                var wasTop = owner.Top == opening;
                if (owner is ModalContainerNode modal)
                {
                    LostModal = opening;
                    modal.Lost(opening);
                }
                else owner.RemoveOpening(opening);
                // An ordinary return already removed its entries during publication.
                // Native loss instead needs a frame to reveal the surviving top.
                if (wasTop && owner is StackContainerNode stack && stack.Top != null &&
                    stack.State == NodeState.Ready && Context.Root.State == NodeState.Ready && !Context.Kernel.Stopped)
                    Context.Kernel.Enqueue(new WindowRequest(stack, WindowAction.Restore), new UIOperation(), default);
            }
            opening.Published = false;
            // PopTo can unpublish this opening while an extension is still disposing it.
            End(published || opening.Closed);
            opening.Detach();
        }
    }
}

public abstract class WindowView : WindowViewBase
{
}

public abstract class WindowView<TArgs> : ParameterizedWindow<TArgs>
{
}

public abstract class ParameterizedWindow<TArgs> : WindowViewBase, IParameterizedNode<TArgs>
{
    internal TArgs CommittedParameters { get { VerifyAccess(); return field; } private set; } = default!;

    /// <summary>The candidate during preparation. Failed deliveries restore the previous value.</summary>
    public TArgs Parameters { get { VerifyAccess(); return field; } private set; } = default!;

    internal void SetArgs(TArgs args)
    {
        Parameters = args;
        OnSetArgs(args);
    }

    internal override void FinishArgs(bool success)
    {
        if (success)
        {
            CommittedParameters = Parameters;
            HasCommittedArguments = true;
        }
        else Parameters = CommittedParameters;
    }

    protected virtual void OnSetArgs(TArgs args)
    {
    }
}
