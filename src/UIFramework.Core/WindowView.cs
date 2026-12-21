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

public abstract partial class PageView : UINode
{
    private List<Action>? _unbind;
    internal WindowRequest? Preparing;
    internal abstract WindowViewBase Window { get; }

    private IWindowButton Button(string path)
    {
        VerifyAccess();
        if (Element is not IWindowElement display) throw new InvalidOperationException("Expected a native page.");
        return display.GetButton(path);
    }

    protected void BindClick(string path, Action callback)
    {
        BindClick(Button(path), callback);
    }

    protected void BindClick(string path, Func<UIOperation> callback, PageView? protect = null)
    {
        BindClick(Button(path), callback, protect);
    }

    protected void BindClick(string path, Func<Task> callback, PageView? protect = null)
    {
        BindClick(Button(path), callback, protect);
    }

    protected void BindClick(IWindowButton button, Action callback)
    {
        Bind(button, callback, null, null, null);
    }

    protected void BindClick(IWindowButton button, Func<UIOperation> callback, PageView? protect = null)
    {
        Bind(button, null, callback, null, protect);
    }

    protected void BindClick(IWindowButton button, Func<Task> callback, PageView? protect = null)
    {
        Bind(button, null, null, callback, protect);
    }

    private void Bind(IWindowButton button, Action? sync, Func<UIOperation>? operation, Func<Task>? task, PageView? protect)
    {
        if (State != NodeState.Initializing) throw new InvalidOperationException("Bind buttons in OnCreate.");
        if (protect != null && protect != this) throw new ArgumentException("Protect the current page.", nameof(protect));
        bool pending = false;
        void Gate(bool busy)
        {
            if (protect == null)
            {
                if (State == NodeState.Ready) (button as IWindowButtonGate)?.Protect(busy);
                return;
            }
            ButtonLocks += busy ? 1 : -1;
            if (State == NodeState.Ready && (busy || IsInteractive)) Element?.SetInteractive(!busy);
        }

        void Finish(Action read)
        {
            VerifyAccess();
            try { read(); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Context.Report(error, "Page button"); }
            finally
            {
                pending = false;
                try { Gate(false); }
                catch (Exception error) { Context.Report(error, "Button protection"); }
                Window.ReleaseCallback();
            }
        }

        void Click()
        {
            VerifyAccess();
            if (pending || State != NodeState.Ready || !IsInteractive) return;
            try
            {
                if (sync != null)
                {
                    sync();
                    return;
                }
                pending = true;
                Window.Callbacks++;
                Gate(true);
                if (operation != null)
                {
                    var result = operation();
                    result.OnCompleted(() => Finish(result.GetResult));
                }
                else
                {
                    var result = task!();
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
                if (pending) Finish(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw());
                else Context.Report(error, "Page button");
            }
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
    internal int Callbacks;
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
        self.Channel!.Owner.VerifyOpening(self, closing: true);
        return Context.Kernel.Close(self, default);
    }

    internal void Begin(WindowRef opening)
    {
        _self = opening;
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
                owner.RemoveOpening(opening);
                // An ordinary return already removed its entries during publication.
                // Native loss instead needs a frame to reveal the surviving top.
                if (wasTop && owner is StackContainerNode stack && stack.Top != null &&
                    stack.State == NodeState.Ready && Context.Root.State == NodeState.Ready && !Context.Kernel.Stopped)
                    Context.Kernel.Enqueue(new WindowRequest(stack, WindowAction.Restore), new UIOperation(), default);
            }
            opening.Published = false;
            End(published);
            opening.Detach();
        }
    }
}

public abstract class WindowView : WindowViewBase
{
}

public abstract class WindowView<TArgs> : WindowViewBase, IParameterizedNode<TArgs>
{
    private TArgs _previous = default!;
    public TArgs Parameters { get { VerifyAccess(); return field; } private set; } = default!;

    internal void SetArgs(TArgs args)
    {
        _previous = Parameters;
        Parameters = args;
        OnSetArgs(args);
    }

    internal override void FinishArgs(bool success)
    {
        if (!success) Parameters = _previous;
        _previous = default!;
    }

    protected virtual void OnSetArgs(TArgs args)
    {
    }
}
