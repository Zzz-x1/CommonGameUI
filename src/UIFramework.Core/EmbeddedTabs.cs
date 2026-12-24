namespace UIFramework;

/// <summary>Existing display children. Each element is borrowed from its window.</summary>
public interface IEmbeddedPages
{
    IEnumerable<KeyValuePair<string, IWindowElement>> Pages(string path);
}

public abstract partial class PageView
{
    internal List<EmbeddedTabs>? Groups;

    protected EmbeddedTabs BindTabs(string path, string initial)
    {
        if (State != NodeState.Initializing || Element is not IEmbeddedPages display)
            throw new InvalidOperationException("Bind native pages in OnCreate.");
        if (Groups?.Exists(group => group.Path == path) == true)
            throw new InvalidOperationException($"Already bound '{path}'.");
        var tabs = new EmbeddedTabs(this, path, display.Pages(path), initial);
        (Groups ??= new()).Add(tabs);
        return tabs;
    }

    internal void EndPages()
    {
        if (Groups == null) return;
        foreach (var tabs in Groups)
            tabs.End();
    }

    internal void StartWarmup()
    {
        if (Groups == null) return;
        foreach (var tabs in Groups)
            tabs.StartWarmup();
    }
}

/// <summary>A borrowed child of the parent window. Override only the callbacks needed by this page.</summary>
public class TabView : PageView
{
    internal override WindowViewBase Window => RootWindow;
    internal WindowViewBase RootWindow = null!;
    internal bool Opened;

    internal override void DisposeOpening()
    {
        if (!Opened) return;
        Opened = false;
        EndPages();
        NotifyClosed();
    }
}

public sealed class EmbeddedTabs : ContainerNode
{
    internal sealed class Page(EmbeddedTabs group, string name, IWindowElement display, int index)
    {
        internal readonly EmbeddedTabs Group = group;
        internal readonly string Name = name;
        internal readonly int Index = index;
        internal readonly IWindowElement Display = display;
        internal Func<TabView>? Create;
        internal TabView? View;
        internal bool Warm;
        internal WindowRequest? Warming;
        internal UIOperation? Result;
    }

    private readonly Dictionary<string, Page> _pages = new(StringComparer.Ordinal);
    internal readonly PageView ParentView;
    internal readonly Page Initial;
    internal readonly string Path;
    internal Page? Selected;

    internal EmbeddedTabs(PageView parent, string path, IEnumerable<KeyValuePair<string, IWindowElement>> pages, string initial)
    {
        ParentView = parent;
        Path = path;
        foreach (var pair in pages)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || _pages.ContainsKey(pair.Key))
                throw new InvalidOperationException($"Expected unique page names under '{path}', found '{pair.Key}'.");
            _pages.Add(pair.Key, new Page(this, pair.Key, pair.Value, _pages.Count));
        }
        Initial = Find(initial);
        foreach (var page in _pages.Values)
        {
            page.Display.SetVisible(false);
            page.Display.SetInteractive(false);
        }
    }

    private Page Find(string name)
    {
        ParentView.VerifyAccess();
        return _pages.TryGetValue(name, out var page) ? page
            : throw new KeyNotFoundException($"No page named '{name}' under '{Path}'.");
    }

    public string? CurrentName
    {
        get
        {
            ParentView.VerifyAccess();
            return Selected?.Name;
        }
    }

    public void BindView<TView>(string name) where TView : TabView, new()
    {
        var page = Find(name);
        if (ParentView.State != NodeState.Initializing || page.Create != null)
            throw new InvalidOperationException($"Bind '{name}' once during OnCreate.");
        page.Create = static () => new TView();
    }

    public void Prewarm(string name)
    {
        var page = Find(name);
        if (ParentView.State != NodeState.Initializing) throw new InvalidOperationException("Declare prewarming in OnCreate.");
        page.Warm = true;
    }

    public UIOperation SwitchAsync(string name, CancellationToken cancellationToken = default,
        IUITransition? transition = null, Func<object?>? origin = null)
    {
        return Select(Find(name), cancellationToken, transition, origin);
    }

    public UIOperation HideAsync(CancellationToken cancellationToken = default, IUITransition? transition = null)
    {
        return Select(null, cancellationToken, transition, null);
    }

    private UIOperation Select(Page? page, CancellationToken token, IUITransition? transition, Func<object?>? origin)
    {
        VerifyWindowHost();
        if (!IsVisible || ParentView.Window.Self.Closing != null || Context.Kernel.IsExiting(ParentView))
            throw new InvalidOperationException("Only an open, visible page can switch tabs.");
        var result = new UIOperation();
        Context.Kernel.Enqueue(new WindowRequest(this, page, warm: false)
            { Transition = transition, Origin = origin }, result, token);
        return result;
    }

    internal void StartWarmup()
    {
        foreach (var page in _pages.Values)
        {
            if (!page.Warm || page.Warming != null || page.View?.Opened == true || !IsVisible) continue;
            page.Result = new UIOperation();
            page.Warming = new WindowRequest(this, page, warm: true);
            Context.Kernel.Enqueue(page.Warming, page.Result, default);
        }
    }

    internal void End()
    {
        foreach (var page in _pages.Values)
        {
            page.Warming = null;
            page.Result = null;
            if (page.View is not { } view) continue;
            view.PublishPageState(false, false, false);
            view.DisposeOpening();
        }
        Selected = null;
    }

    protected override bool IsPresented(UINode child)
    {
        return Selected?.View == child;
    }
}
