namespace UIFramework;

/// <summary>One window per view type in each Panel.</summary>
public sealed class Window<TView>(string resource, Func<TView>? factory = null)
    where TView : WindowView, new()
{
    public string Resource { get; } = resource;
    internal readonly Func<TView> Create = factory ?? (static () => new TView());
}

public sealed class Window<TView, TArgs>(string resource, Func<TView>? factory = null)
    where TView : WindowView<TArgs>, new()
{
    public string Resource { get; } = resource;
    internal readonly Func<TView> Create = factory ?? (static () => new TView());
}

/// <summary>Identity of one opening. Closing invalidates access even if the definition opens again.</summary>
public abstract class WindowRef
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    internal WindowChannel? Channel;
    internal WindowViewBase? Instance;
    internal UIOperation? Closing;
    internal bool Published;

    internal WindowRef(WindowChannel channel, WindowViewBase view)
    {
        Channel = channel;
        Instance = view;
    }

    internal void VerifyAccess()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Window reference accessed outside its UI thread.");
    }

    internal void Detach()
    {
        Published = false;
        Instance = null;
        Channel = null;
    }
}

public sealed class WindowRef<TView> : WindowRef where TView : WindowViewBase
{
    internal WindowRef(WindowChannel channel, TView view) : base(channel, view)
    {
    }

    public TView View
    {
        get
        {
            VerifyAccess();
            if (!Published || Instance is not TView { State: NodeState.Ready } view)
                throw new InvalidOperationException("Window is not open.");
            return view;
        }
    }
}

internal sealed class WindowChannel(PanelContainerNode panel, Type viewType)
{
    internal readonly PanelContainerNode Panel = panel;
    internal readonly Type ViewType = viewType;
    internal WindowRef? Current;
}

public partial class PanelContainerNode
{
    private readonly Dictionary<Type, WindowChannel> _definitions = new();

    public UIOperation<WindowRef<TView>> OpenAsync<TView>(Window<TView> window,
        CancellationToken cancellationToken = default) where TView : WindowView, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return Open(window.Resource, window.Create, null, cancellationToken);
    }

    public UIOperation<WindowRef<TView>> OpenAsync<TView, TArgs>(Window<TView, TArgs> window, TArgs args,
        CancellationToken cancellationToken = default) where TView : WindowView<TArgs>, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return Open(window.Resource, window.Create, view => view.SetArgs(args), cancellationToken);
    }

    private UIOperation<WindowRef<T>> Open<T>(string resource, Func<T> create,
        Action<T>? setArgs, CancellationToken token) where T : WindowViewBase
    {
        Context.VerifyStructure();
        if (Context.Host is not IUIFrameHost) throw new InvalidOperationException("Window operations require a frame host.");
        if (State != NodeState.Ready) throw new ObjectDisposedException(Name);
        if (string.IsNullOrWhiteSpace(resource)) throw new ArgumentException("A resource path is required.");
        if (!_definitions.TryGetValue(typeof(T), out var channel))
            _definitions.Add(typeof(T), channel = new WindowChannel(this, typeof(T)));
        var result = new UIOperation<WindowRef<T>>();
        var request = new WindowRequest(channel, resource, () => new WindowRef<T>(channel, create()),
            reference =>
            {
                result.Result = (WindowRef<T>)reference;
                setArgs?.Invoke((T)reference.Instance!);
            });
        Context.Kernel.Enqueue(request, result, token);
        return result;
    }

    public UIOperation CloseAsync(WindowRef window, CancellationToken cancellationToken = default)
    {
        Context.VerifyStructure();
        if (window == null) throw new ArgumentNullException(nameof(window));
        window.VerifyAccess();
        if (window.Channel is not { } channel || channel.Panel != this || State != NodeState.Ready)
            throw new InvalidOperationException("This opening does not belong to the Panel.");
        if (!window.Published && window.Closing == null)
            throw new InvalidOperationException("Only a committed window can close.");
        return Context.Kernel.Close(window, cancellationToken);
    }

    internal void Forget(WindowChannel channel)
    {
        _definitions.Remove(channel.ViewType);
    }
}
