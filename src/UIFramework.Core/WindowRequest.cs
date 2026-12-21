namespace UIFramework;

// One record per request, including parameter updates that reuse the opening.
// A loader has no right to apply data just because its opening is still current.
internal sealed class WindowRequest
{
    internal readonly WindowChannel Channel;
    internal readonly bool Closing;
    internal WindowRef? Opening;
    internal WindowViewBase? View;
    internal bool NewOpening;
    private readonly string? _path;
    private readonly Func<WindowRef>? _factory;
    private readonly Action<WindowRef>? _configure;
    private CancellationTokenSource? _preparation;
    private List<Action>? _apply;
    private IUIResource? _resource;
    private bool _configured, _ended;
    private int _pending;
    private UIKernel.Receipt _wake;
    private Exception? _failure;

    internal WindowRequest(WindowChannel channel, string resource, Func<WindowRef> factory, Action<WindowRef> configure)
    {
        Channel = channel;
        _path = resource;
        _factory = factory;
        _configure = configure;
    }

    internal WindowRequest(WindowRef window)
    {
        Channel = window.Channel!;
        Opening = window;
        View = window.Instance;
        Closing = true;
    }

    private UIContext Context => Channel.Panel.Context;
    private CancellationToken LoadToken => (_preparation ??= new CancellationTokenSource()).Token;

    internal void Register<T>(Func<CancellationToken, Task<T>> load, Action<T> apply)
    {
        var task = load(LoadToken) ?? throw new InvalidOperationException("Prepare returned no task.");
        Observe(task);
        (_apply ??= new()).Add(() => apply(task.GetAwaiter().GetResult()));
    }

    private void Observe(Task task, bool resource = false)
    {
        if (task.IsCompleted)
        {
            Read(task, resource);
            return;
        }
        _pending++;
        ((IUIFrameHost)Context.Host).Observe(task, () =>
        {
            Context.Host.VerifyAccess();
            Read(task, resource);
            if (--_pending == 0 || _failure != null)
            {
                if (!_ended) _wake.Complete(_failure);
            }
        });
    }

    private void Read(Task task, bool resource)
    {
        try
        {
            if (!resource) task.GetAwaiter().GetResult();
            else
            {
                var loaded = ((Task<IUIResource>)task).GetAwaiter().GetResult()
                    ?? throw new InvalidOperationException("Loader returned no resource.");
                if (_ended) loaded.Dispose();
                else _resource = loaded;
            }
        }
        catch (Exception error)
        {
            if (_ended && error is OperationCanceledException) return;
            if (_failure == null) _failure = error;
            else UIFailure.AddSecondary(_failure, error);
            Context.Report(error, "Window preparation");
        }
    }

    private void Check(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_failure).Throw();
        if (!Valid) throw new ObjectDisposedException("Window");
    }

    internal bool Valid => Context.Root.State == NodeState.Ready && Channel.Panel.State == NodeState.Ready &&
        (Opening == null || View is { State: NodeState.Ready } && Opening.Instance == View &&
        (NewOpening ? Channel.Current == null : Channel.Current == Opening));

    internal bool Advance(UIKernel.Receipt wake, CancellationToken token)
    {
        _wake = wake;
        if (Closing)
        {
            Check(token);
            return true;
        }
        if (Opening == null)
        {
            Check(token);
            if (Channel.Current is { } current)
            {
                Opening = current;
                View = current.Instance;
            }
            else
            {
                if (_resource == null)
                {
                    Observe(Context.Loader.LoadAsync(_path!, LoadToken), resource: true);
                    Check(token);
                    if (_pending != 0) return false;
                }
                Opening = _factory!();
                var view = Opening.Instance ?? throw new InvalidOperationException("Factory returned no view.");
                if (view.State != NodeState.Detached) throw new InvalidOperationException("Expected a fresh view.");
                View = view;
                NewOpening = true;
                var element = _resource!.Instantiate(Channel.Panel.Element);
                view.ResourceLease = new UIResourceLease(Context, _resource, _resource.Dispose);
                _resource = null;
                Observe(view.AttachAsync(Channel.Panel, _path!, element, LoadToken, initiallyVisible: false));
                if (_pending != 0) return false;
                Check(token);

            }
        }
        Check(token);
        if (!_configured)
        {
            if (NewOpening) View!.Begin(Opening);
            _configured = true;
            View!.Preparing = this;
            try
            {
                _configure!(Opening);
                if (NewOpening) View.Open();
            }
            finally { View.Preparing = null; }
        }
        Check(token);
        if (_pending != 0) return false;
        if (_apply != null)
        {
            foreach (var apply in _apply)
            {
                Check(token);
                apply();
            }
        }
        return true;
    }

    internal void Publish()
    {
        if (Closing)
        {
            Channel.Current = null;
            Opening!.Published = false;
        }
        else
        {
            Channel.Current = Opening;
            Opening!.Published = true;
            View!.FinishArgs(true);
        }
    }

    internal ValueTask Cleanup(bool published)
    {
        _ended = true;
        _wake = default;
        _apply = null;
        if (!published && _configured) View!.FinishArgs(false);
        if (!published && NewOpening) View!.End(false);
        if (!published && NewOpening) Opening!.Detach();
        if (_preparation != null)
        {
            if (!published)
            {
                try { _preparation.Cancel(); }
                catch (Exception error) { Context.Report(error, "Cancel window preparation"); }
            }
            _preparation.Dispose();
        }
        _resource?.Dispose();
        return (Closing ? published : !published && NewOpening) && View!.State != NodeState.Detached
            ? View.DisposeAsync() : default;
    }
}
