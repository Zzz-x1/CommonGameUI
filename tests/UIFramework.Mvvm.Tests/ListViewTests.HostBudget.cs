using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    private sealed class Market : WindowView
    {
        internal EmbeddedTabs Tabs = null!;

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Home");
            Tabs.Prewarm("Offers");
        }
    }

    [Fact]
    public async Task ZeroBudgetDefersOnlyBuffersWhenBindingBeforeTheFirstTick()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.Zero;
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var shelf = new UINode();
        await shelf.AttachAsync(ui.Root, "Shelf", initiallyVisible: true);
        var view = new View { Layout = new(100, 10, buffer: 1), ViewportSize = 10 };
        using var binding = view.Bind(shelf, Data(2));
        Assert.Equal(1, view.Created);
        Assert.True(view.TryGetItemView(0, out _));
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        host.Tick();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(2, view.Created);
    }

    [Fact]
    public async Task DisposingBeforeTheListFlushReleasesTheOtherContextsWarmup()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Market");
        var open = panel.OpenAsync(new Window<Market>("Shop"));
        host.Tick();
        var tabs = open.GetResult().View.Tabs;

        var other = new UIContext(host, new TypedSourceTests.Loader(), host);
        var shelf = new UINode();
        await shelf.AttachAsync(other.Root, "Shelf", initiallyVisible: true);
        var view = new View { ViewportSize = 0 };
        view.Bind(shelf, Data(2));
        view.ViewportSize = 10;
        view.State.Invalidate();
        host.Tick();
        Assert.Single(tabs.Children);
        await other.DisposeAsync();
        Assert.Equal(0, view.Created);
        Assert.Equal(2, tabs.Children.Count);
    }

    [Fact]
    public async Task BufferCreationCannotReenterTheSameFlush()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var shelf = new UINode();
        await shelf.AttachAsync(ui.Root, "Shelf", initiallyVisible: true);
        var view = new View { Layout = new(100, 10, buffer: 1), ViewportSize = 0 };
        var runtime = ui.GetMvvm();
        Exception? error = null;
        view.Creating = id =>
        {
            if (id == 2) error = Record.Exception(runtime.FlushBindings);
        };
        using var binding = view.Bind(shelf, Data(2));
        view.ViewportSize = 10;
        view.State.Invalidate();
        host.Tick();
        runtime.FlushBindings();
        Assert.Equal(2, view.Created);
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothVisibleListsPrecedeBuffersAndTabWarmup(bool exhaust, bool separateRuntime)
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Market");
        var open = panel.OpenAsync(new Window<Market>("Shop"));
        host.Tick();
        var tabs = open.GetResult().View.Tabs;
        var calls = new List<string>();

        View Inventory(string name)
        {
            var view = new View { Layout = new(100, 10, buffer: 1), ViewportSize = 0 };
            view.Creating = id =>
            {
                if (tabs.Children.Count == 2) calls.Add("warm");
                calls.Add(name + id);
                if (exhaust && id == 1) host.Clock.PrewarmBudget = TimeSpan.Zero;
            };
            return view;
        }

        var bag = Inventory("bag");
        var shop = Inventory("shop");
        await using var other = new UIContext(host, new TypedSourceTests.Loader(), host);
        if (!separateRuntime) other.ShareMvvm(ui);
        var shelf = new UINode();
        await shelf.AttachAsync(other.Root, "Shelf", initiallyVisible: true);
        var driver = new MvvmFrameDriver();
        driver.Attach(ui.GetMvvm());
        driver.Attach(other.GetMvvm());
        using var first = bag.Bind(panel, Data(5));
        using var second = shop.Bind(shelf, Data(5));
        bag.ViewportSize = shop.ViewportSize = 10;
        bag.State.Invalidate();
        shop.State.Invalidate();
        host.Tick();
        driver.Tick();
        Assert.Equal(exhaust ? ["bag1", "shop1"] : new[] { "bag1", "shop1", "bag2", "shop2" }, calls);
        Assert.Equal(exhaust ? 1 : 2, tabs.Children.Count);
        if (!exhaust) return;
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        host.Tick();
        driver.Tick();
        Assert.Equal(new[] { "bag1", "shop1", "bag2", "shop2" }, calls);
        Assert.Equal(2, tabs.Children.Count);
    }
}
