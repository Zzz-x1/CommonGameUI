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
    public async Task DisposingBeforeTheListFlushReleasesTheClockForAnotherContextsBuffers()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var bag = new UINode();
        await bag.AttachAsync(ui.Root, "Bag", initiallyVisible: true);
        var other = new UIContext(host, new TypedSourceTests.Loader(), host);
        var shelf = new UINode();
        await shelf.AttachAsync(other.Root, "Shelf", initiallyVisible: true);
        var view = new View { ViewportSize = 0 };
        view.Bind(shelf, Data(2));
        view.ViewportSize = 10;
        view.State.Invalidate();
        host.Tick();
        await other.DisposeAsync();
        Assert.Equal(0, view.Created);

        var active = new View { Layout = new(100, 10, buffer: 1), ViewportSize = 10 };
        using var binding = active.Bind(bag, Data(2));
        Assert.Equal(2, active.Created);
    }

    [Fact]
    public async Task ExhaustingTimeDuringBufferCreationCountsOneOverrunAndResumesNextFrame()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var shelf = new UINode();
        await shelf.AttachAsync(ui.Root, "Shelf", initiallyVisible: true);
        var view = new View { Layout = new(100, 10, buffer: 2), ViewportSize = 0 };
        view.Creating = id =>
        {
            if (id == 2) host.Clock.PrewarmBudget = TimeSpan.Zero;
        };
        using var binding = view.Bind(shelf, Data(3));
        view.ViewportSize = 10;
        view.State.Invalidate();
        host.Tick();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(2, view.Created);
        Assert.Equal(1, host.Clock.PrewarmOverruns);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        host.Tick();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(3, view.Created);
        Assert.Equal(1, host.Clock.PrewarmOverruns);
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

    [Fact]
    public async Task SharedHostRejectsNestedFlushesAndAdvancesTheNextFrame()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        await using var first = new UIContext(host, new TypedSourceTests.Loader(), host);
        await using var second = new UIContext(host, new TypedSourceTests.Loader(), host);
        var bag = new UINode();
        var shop = new UINode();
        await bag.AttachAsync(first.Root, "Bag", initiallyVisible: true);
        await shop.AttachAsync(second.Root, "Shop", initiallyVisible: true);
        var driver = new MvvmFrameDriver();
        driver.Attach(first.GetMvvm());
        driver.Attach(second.GetMvvm());
        var list = new View { Layout = new(100, 10, buffer: 1), ViewportSize = 0 };
        Exception? nestedBuffer = null, nestedControl = null;
        list.Creating = id =>
        {
            if (id == 2) nestedBuffer = Record.Exception(second.GetMvvm().FlushBindings);
        };
        using var inventory = new View().Bind(bag, Data(1));
        using var offers = list.Bind(shop, Data(2));
        var player = new PlayerVm();
        using var label = shop.GetBinder().Apply(shop, player.AsSource().Gold, (_, gold) =>
        {
            if (gold == 5) nestedControl = Record.Exception(driver.Tick);
        });
        player.Gold = 5;
        list.ViewportSize = 10;
        list.State.Invalidate();
        host.Tick();
        driver.Tick();
        host.Tick();
        driver.Tick();
        Assert.IsType<InvalidOperationException>(nestedBuffer);
        Assert.IsType<InvalidOperationException>(nestedControl);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task BothVisibleListsPrecedeBuffersAndLeaveOtherTabsUncreated(bool exhaust, bool separateRuntime, bool late)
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
                calls.Add(name + id);
                if (exhaust && id == 1) host.Clock.PrewarmBudget = TimeSpan.FromTicks(1);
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
        if (late) host.Tick();
        bag.ViewportSize = shop.ViewportSize = 10;
        bag.State.Invalidate();
        shop.State.Invalidate();
        if (!late) host.Tick();
        driver.Tick();
        Assert.Equal(exhaust ? ["bag1", "shop1"] : new[] { "bag1", "shop1", "bag2", "shop2" }, calls);
        Assert.Single(tabs.Children);
        if (!exhaust) return;
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        host.Tick();
        driver.Tick();
        Assert.Equal(new[] { "bag1", "shop1", "bag2", "shop2" }, calls);
        Assert.Single(tabs.Children);
    }
}
