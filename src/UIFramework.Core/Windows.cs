namespace UIFramework;

public sealed class Window<TView>(string resource, Func<TView>? factory = null,
    WindowInstanceMode windowMode = WindowInstanceMode.Single, NodeCacheMode cacheMode = NodeCacheMode.None)
    where TView : WindowView, new()
{
    public string Resource { get; } = resource;
    public WindowInstanceMode WindowMode { get; } = windowMode;
    public NodeCacheMode CacheMode { get; } = cacheMode;
    internal readonly Func<TView> Create = factory ?? (static () => new TView());
}

public sealed class Window<TView, TArgs>(string resource, Func<TView>? factory = null,
    WindowInstanceMode windowMode = WindowInstanceMode.Single, NodeCacheMode cacheMode = NodeCacheMode.None)
    where TView : WindowView<TArgs>, new()
{
    public string Resource { get; } = resource;
    public WindowInstanceMode WindowMode { get; } = windowMode;
    public NodeCacheMode CacheMode { get; } = cacheMode;
    internal readonly Func<TView> Create = factory ?? (static () => new TView());
}

/// <summary>Identity of one opening. Closing invalidates access even if the definition opens again.</summary>
public abstract class WindowRef
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    internal WindowChannel? Channel;
    internal WindowViewBase? Instance;
    internal readonly Guid OwnerId;
    internal bool Closed;
    internal DialogSession? Dialog;
    internal IUIBackdrop? Backdrop;
    internal bool Published;
    internal long Order;
    internal WindowRef? From;
    internal IUITransition? ReturnTransition;

    internal WindowRef(WindowChannel channel, WindowViewBase view)
    {
        OwnerId = channel.Owner.Id;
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
        From = null;
        ReturnTransition = null;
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

internal sealed class WindowChannel(ContainerNode owner, Type type, NodeCacheMode cache)
{
    internal readonly ContainerNode Owner = owner;
    internal readonly Type ViewType = type;
    internal readonly NodeCacheMode Cache = cache;
    internal WindowRef? Current;
}

public abstract partial class ContainerNode
{
    private IUITransition? _defaultTransition;
    public IUITransition? DefaultTransition
    {
        get { VerifyAccess(); return _defaultTransition; }
        set
        {
            try
            {
                VerifyAccess();
                if (State != NodeState.Detached)
                {
                    Context.VerifyMutation();
                    if (HasPendingOperations) throw new InvalidOperationException("Cannot configure a busy container.");
                }
                _defaultTransition = value;
            }
            catch (Exception error) { ReportFailure(error, "Configure default transition"); throw; }
        }
    }

    // Singles reserve their channel even while loading. Each multiple gets its own FIFO.
    private Dictionary<Type, (WindowInstanceMode Mode, WindowChannel? Single)>? _definitions;
    private List<WindowRef>? _openings;
    internal List<WindowRef> Openings => _openings ??= new();
    internal WindowRef? Top => _openings is { Count: > 0 } ? _openings[_openings.Count - 1] : null;

    internal void VerifyWindowHost()
    {
        Context.VerifyStructure();
        if (Context.Host is not IUIFrameHost) throw new InvalidOperationException("Window operations require a frame host.");
    }

    internal WindowChannel ResolveChannel(WindowChannel channel, WindowInstanceMode mode)
    {
        _definitions ??= new();
        if (!_definitions.TryGetValue(channel.ViewType, out var definition))
        {
            _definitions.Add(channel.ViewType, (mode, mode == WindowInstanceMode.Single ? channel : null));
            return channel;
        }
        if (definition.Mode != mode || definition.Single != null && definition.Single.Cache != channel.Cache)
            throw new InvalidOperationException("Use consistent instance and cache options for the same view type.");
        return definition.Single ?? channel;
    }

    internal UIOperation<WindowRef<T>> OpenWindow<T>(string resource, Func<T> create, Action<T>? setArgs,
        WindowInstanceMode mode, NodeCacheMode cache, CancellationToken token, IUITransition? transition,
        DialogSession? dialog = null) where T : WindowViewBase
    {
        VerifyWindowHost();
        if (string.IsNullOrWhiteSpace(resource)) throw new ArgumentException("A resource path is required.");
        var channel = new WindowChannel(this, typeof(T), cache);
        var result = new UIOperation<WindowRef<T>>();
        var request = new WindowRequest(channel, mode, resource, (resolved, view) => new WindowRef<T>(resolved, (T?)view ?? create()),
            reference =>
            {
                result.Result = (WindowRef<T>)reference;
                setArgs?.Invoke((T)reference.Instance!);
            }, setArgs != null) { Dialog = dialog, Transition = transition };
        Context.Kernel.Enqueue(request, result, token);
        return result;
    }

    internal UIOperation Target(WindowRef window, WindowAction action, CancellationToken token, IUITransition? transition)
    {
        VerifyWindowHost();
        if (window == null) throw new ArgumentNullException(nameof(window));
        window.VerifyAccess();
        return Context.Kernel.Target(this, window, action, token, transition);
    }

    internal WindowViewBase? TakeWindow(WindowChannel channel)
    {
        if (channel.Cache == NodeCacheMode.None || !_cache.TryGetValue(channel.ViewType, out var node)) return null;
        _cache.Remove(channel.ViewType);
        var view = (WindowViewBase)node;
        if (view.Callbacks != 0)
        {
            _ = view.Evict();
            return null;
        }
        view.Cached = false;
        view.CacheReuse = true;
        return view;
    }

    internal ValueTask Retire(WindowRef opening)
    {
        var view = opening.Instance!;
        if (opening.Channel!.Cache == NodeCacheMode.None || State != NodeState.Ready)
            return view.DisposeAsync();
        var type = opening.Channel.ViewType;
        _cache.TryGetValue(type, out var previous);
        view.Cached = true;
        _cache[type] = view;
        return previous is WindowViewBase old ? old.Evict() : default;
    }

    internal void RemoveOpening(WindowRef opening)
    {
        if (opening.Dialog is { } dialog) dialog.Owner.ReleaseQuestion(dialog);
        Openings.Remove(opening);
        opening.Channel!.Current = null;
        opening.Published = false;
    }
}

public partial class PanelContainerNode
{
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
        return Target(window, WindowAction.Close, cancellationToken, transition);
    }

    public UIOperation HideAsync(WindowRef window, CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        return Target(window, WindowAction.Hide, cancellationToken, transition);
    }

    public UIOperation ShowAsync(WindowRef window, CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        return Target(window, WindowAction.Show, cancellationToken, transition);
    }
}

public partial class StackContainerNode
{
    public UIOperation<WindowRef<TView>> PushAsync<TView>(Window<TView> window,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : WindowView, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return OpenWindow(window.Resource, window.Create, null, window.WindowMode, window.CacheMode, cancellationToken, transition);
    }

    public UIOperation<WindowRef<TView>> PushAsync<TView, TArgs>(Window<TView, TArgs> window, TArgs args,
        CancellationToken cancellationToken = default, IUITransition? transition = null) where TView : WindowView<TArgs>, new()
    {
        VerifyAccess();
        if (window == null) throw new ArgumentNullException(nameof(window));
        return OpenWindow(window.Resource, window.Create, view => view.SetArgs(args), window.WindowMode, window.CacheMode, cancellationToken, transition);
    }

    public UIOperation PopAsync(CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        VerifyWindowHost();
        var result = new UIOperation();
        Context.Kernel.Enqueue(new WindowRequest(this) { Transition = transition }, result, cancellationToken);
        return result;
    }

    public UIOperation PopToAsync(WindowRef window, CancellationToken cancellationToken = default,
        IUITransition? transition = null)
    {
        return Target(window, WindowAction.PopTo, cancellationToken, transition);
    }
}
