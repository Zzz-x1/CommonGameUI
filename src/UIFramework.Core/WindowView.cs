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

public abstract class WindowViewBase : UINode
{
    private WindowRef? _self;
    private bool _ending;
    private CancellationTokenSource? _lifetime;
    private List<Action>? _unbind;
    internal WindowRequest? Preparing;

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

    protected void BindClick(string path, Func<UIOperation> callback)
    {
        if (Element is not IWindowElement display) throw new InvalidOperationException("Expected a native window root.");
        BindClick(display.GetButton(path), callback);
    }

    protected void BindClick(IWindowButton button, Func<UIOperation> callback)
    {
        if (State != NodeState.Initializing) throw new InvalidOperationException("Bind buttons in OnCreate.");
        UIOperation? pending = null;
        void Click()
        {
            VerifyAccess();
            if (!IsInteractive || pending is { IsCompleted: false }) return;
            try
            {
                var result = pending = callback();
                result.OnCompleted(() =>
                {
                    try { result.GetResult(); }
                    catch (Exception error) { Context.Report(error, "Window button"); }
                    finally { pending = null; }
                });
            }
            catch (Exception error) { Context.Report(error, "Window button"); }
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

    protected sealed override Task OnInitializeAsync(CancellationToken token)
    {
        if (Element is IWindowElement display) display.BindWindowLifetime(this);
        OnCreate();
        return Task.CompletedTask;
    }

    internal void Begin(WindowRef opening)
    {
        _self = opening;
    }

    internal void Open()
    {
        OnOpen();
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
        if (notify)
        {
            try { OnClose(); }
            catch (Exception error) { Context.Report(error, "Window close"); }
        }
        _lifetime?.Dispose();
        _lifetime = null;
        _self = null;
        _ending = false;
    }

    protected sealed override Task OnDisposeAsync()
    {
        if (_self is { } opening)
        {
            var published = opening.Published;
            if (published) opening.Channel!.Owner.RemoveOpening(opening);
            opening.Published = false;
            End(published);
            opening.Detach();
        }
        if (_unbind != null)
        {
            foreach (var remove in _unbind)
                remove();
            _unbind.Clear();
        }
        return Task.CompletedTask;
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
