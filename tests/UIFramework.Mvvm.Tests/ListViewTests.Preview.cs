using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    private sealed class Offers : WindowView<OfferArgs>
    {
        internal readonly List<int> Ids = new();
        internal readonly List<int> Balances = new();
        internal readonly View View = new();

        protected override void OnCreate()
        {
            var args = this.ArgsSource();
            this.GetBinder().Apply(Balances, args.Player.Gold, static (values, gold) => values.Add(gold));
            this.GetBinder().Items(View, args.Player.Items, static item => item.Amount, (row, source) =>
                row.GetBinder().Apply(Ids, args.ItemId, source.AsSource().Gold,
                    static (ids, id, gold) => ids.Add(id + gold)));
        }
    }

    [Fact]
    public async Task LastVisibleRowReceiptUsesCurrentValuesWithoutFlushingOtherViews()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Offers");
        var page = new Offers();
        var player = new PlayerVm { Gold = 10 };
        player.Items.Add(new PlayerVm { Gold = 100 });
        player.Items.Add(new PlayerVm { Gold = 200, Amount = 1 });
        var gate = new TaskCompletionSource<bool>();
        page.View.Gates.Enqueue(Completed());
        page.View.Gates.Enqueue(gate);
        var outside = new List<int>();
        panels.GetBinder().Apply(outside, player.AsSource().Gold, static (values, gold) => values.Add(gold));
        var open = panels.OpenAsync(new Window<Offers, OfferArgs>("Offers", () => page),
            new OfferArgs(player, player, 1), transition: Transitions.Async(_ =>
            {
                Assert.Equal(new[] { 10, 11 }, page.Balances);
                Assert.Contains(102, page.Ids);
                Assert.Equal(10, Assert.Single(outside));
                return Task.CompletedTask;
            }));
        host.Tick();
        player.Gold++;
        player.Items[0].Gold++;
        gate.SetResult(true);
        host.Tick();
        open.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(new[] { 10, 11 }, outside);
        Assert.Equal(outside, page.Balances);
        Assert.Equal(3, page.Ids.Count);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task VisibleRowReadsParentArgumentsOnFirstSampleAndCachedReopen()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Offers");
        var page = new Offers();
        var definition = new Window<Offers, OfferArgs>("Offers", () => page, cacheMode: NodeCacheMode.KeepAlive);
        for (int id = 1; id <= 2; id++)
        {
            var player = new PlayerVm();
            player.Items.Add(new PlayerVm { Gold = 100 });
            var open = panels.OpenAsync(definition, new OfferArgs(player, player, id), transition: Transitions.Async(_ =>
            {
                Assert.Equal(id, page.Ids.Count);
                Assert.Equal(100 + id, page.Ids.Last());
                return Task.CompletedTask;
            }));
            host.Tick();
            var close = panels.CloseAsync(open.GetResult());
            host.Tick();
            close.GetResult();
        }
        Assert.Equal(new[] { 101, 102 }, page.Ids);
        Assert.Equal(1, page.View.Created);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task AnimatedOpeningHonorsRowBudgetAndWaitsOnlyForVisibleRows()
    {
        var host = new ManualHost();
        var page = new WindowShop();
        // A pixel of layout movement must not spend a second budget on the same rows.
        var display = new OpeningPresentationTests.Display { Layout = () => page.View.ViewportSize = 19 };
        var ui = new UIContext(host, display, host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var view = page.View;
        var data = Data(4);
        view.Inputs = true;
        view.Layout = new(100, 10, buffer: 1, budget: 1);
        var visible = new TaskCompletionSource<bool>();
        var buffer = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(Completed());
        view.Gates.Enqueue(visible);
        view.Gates.Enqueue(buffer);
        int played = 0;
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), data,
            transition: Transitions.Async(_ =>
            {
                played++;
                var row = view.Get(1);
                Assert.Equal(1, row.Count);
                row.Click();
                row.Edit!(99);
                Assert.Equal(2, page.Fixed.Setup);
                return Task.CompletedTask;
            }));
        host.Tick();
        Assert.Equal(0, view.Created);
        page.Gate.SetResult(true);
        host.Tick();
        Assert.Equal(0, played);
        Assert.Equal(1, view.Created);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(2, view.Created);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(3, view.Created);
        host.Tick();
        Assert.Equal(0, played);
        visible.SetResult(true);
        host.Tick();
        open.GetResult();
        Assert.Equal(1, played);
        Assert.Equal(2, view.Setup);
        Assert.Equal((0, 1), (data.Items[1].Clicks, data.Items[1].Count));
        view.Get(1).Click();
        Assert.Equal(1, data.Items[1].Clicks);
        buffer.SetResult(true);
        Assert.Equal(3, view.Setup);
        Assert.Empty(host.Errors);
        await ui.DisposeAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public async Task AnimatedOpeningMeasuresAfterLayoutAndAcceptsACollapsedViewport(int height)
    {
        var host = new ManualHost();
        var page = new WindowShop();
        page.Gate.SetResult(true);
        page.View.ViewportSize = 0;
        var display = new OpeningPresentationTests.Display { Layout = () => page.View.ViewportSize = height };
        await using var ui = new UIContext(host, display, host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        int rows = -1;
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), Data(3),
            transition: Transitions.Async(_ =>
            {
                rows = page.View.Setup;
                return Task.CompletedTask;
            }));
        host.Tick();
        open.GetResult();
        Assert.Equal(height / 10, rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AbortedOpeningReleasesLateRowsWithoutRendering(bool cancel)
    {
        var host = new ManualHost();
        var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new WindowShop();
        page.Gate.SetResult(true);
        var late = new TaskCompletionSource<IUINode>();
        page.Fixed.ViewportSize = 10;
        page.Fixed.PendingRow = late.Task;
        var row = new Card();
        await row.AttachAsync(ui.Root, "NativeRow");
        var pending = new TaskCompletionSource<bool>();
        page.View.Gates.Enqueue(pending);
        using var stop = new CancellationTokenSource();
        var played = false;
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), Data(1),
            stop.Token, Transitions.Async(_ =>
            {
                played = true;
                return Task.CompletedTask;
            }));
        host.Tick();
        Assert.False(open.IsCompleted);
        Assert.Equal(1, page.Fixed.Created);
        if (cancel) stop.Cancel();
        else pending.SetException(page.View.Error);
        host.Tick();
        if (cancel) Assert.Throws<OperationCanceledException>(() => open.GetResult());
        else Assert.Same(page.View.Error, Assert.Throws<IOException>(() => open.GetResult()));
        if (cancel) pending.SetCanceled();
        late.SetResult(row);
        host.Tick();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(NodeState.Disposed, row.State);
        Assert.Equal(0, page.Fixed.Setup);
        Assert.False(played);
        await ui.DisposeAsync();
    }

    [Fact]
    public async Task VisibleCreationFailureOnLaterBudgetFailsTheOpening()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new WindowShop();
        page.Gate.SetResult(true);
        page.View.Layout = new(100, 10, budget: 1);
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), Data(2),
            transition: Transitions.Async(_ => throw new InvalidOperationException("Unexpected animation")));
        host.Tick();
        Assert.Equal(1, page.View.Setup);
        page.View.Failures = 1;
        ui.GetMvvm().FlushBindings();
        host.Tick();
        Assert.Same(page.View.Error, Assert.Throws<IOException>(() => open.GetResult()));
    }

    private sealed class Cover : WindowView
    {
    }

    [Fact]
    public async Task ReturningToHiddenListDrawsDirtyRowsBeforePlaybackAndRetainsRowsOnAbort()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var shop = new WindowShop();
        shop.Gate.SetResult(true);
        var data = Data(2);
        var first = pages.PushAsync(new Window<WindowShop, Catalog>("Shop", () => shop), data);
        host.Tick();
        first.GetResult();
        ui.GetMvvm().FlushBindings();
        var row = shop.View.Get(1);
        var cover = pages.PushAsync(new Window<Cover>("Cover"));
        host.Tick();
        cover.GetResult();
        data.Items[1].Count = 9;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(1, row.Count);
        using var stop = new CancellationTokenSource();
        int sampled = -1;
        var back = pages.PopAsync(stop.Token, Transitions.Async(_ =>
        {
            sampled = row.Count;
            stop.Cancel();
            return Task.CompletedTask;
        }));
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(back.GetResult);
        Assert.Equal(9, sampled);
        Assert.False(shop.IsVisible);
        Assert.True(row.Ready);
        data.Items[1].Count = 10;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(9, row.Count);
        back = pages.PopAsync(transition: Transitions.Async(_ =>
        {
            sampled = row.Count;
            return Task.CompletedTask;
        }));
        host.Tick();
        back.GetResult();
        Assert.Equal(10, sampled);
        Assert.Same(row, shop.View.Get(1));
        Assert.Equal(3, row.Writes);
        Assert.Equal(1, shop.View.Get(0).Writes);
    }

    [Fact]
    public async Task RetryingReturnRedrawsRetainedRowAfterItsUpdateFailedWhileWaitingForAnotherRow()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var shop = new WindowShop();
        shop.Gate.SetResult(true);
        shop.View.ViewportSize = 10;
        var data = Data(2);
        var first = pages.PushAsync(new Window<WindowShop, Catalog>("Shop", () => shop), data);
        host.Tick();
        first.GetResult();
        ui.GetMvvm().FlushBindings();
        var row = shop.View.Get(0);
        var error = new IOException("Row update failed");
        bool fail = false;
        int shown = -1;
        row.GetBinder().Apply(row, data.Items[0].AsSource().Count, (_, count) =>
        {
            if (fail) throw error;
            shown = count;
        });
        Assert.Equal(0, shown);
        var cover = pages.PushAsync(new Window<Cover>("Cover"));
        host.Tick();
        cover.GetResult();

        var gate = new TaskCompletionSource<bool>();
        shop.View.Gates.Enqueue(gate);
        shop.View.ViewportSize = 20;
        var back = pages.PopAsync(transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        Assert.False(back.IsCompleted);
        fail = true;
        data.Items[0].Count = 42;
        gate.SetResult(true);
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(back.GetResult));
        Assert.False(shop.IsVisible);
        fail = false;
        int sampled = -1;
        back = pages.PopAsync(transition: Transitions.Async(_ =>
        {
            sampled = shown;
            return Task.CompletedTask;
        }));
        host.Tick();
        back.GetResult();
        Assert.Same(row, shop.View.Get(0));
        Assert.Equal(42, sampled);
    }

    [Fact]
    public async Task ReturningToHiddenListRefreshesPathBindingOnRetainedRowBeforePlayback()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var shop = new WindowShop();
        shop.Gate.SetResult(true);
        var data = Data(1);
        var first = pages.PushAsync(new Window<WindowShop, Catalog>("Shop", () => shop), data);
        host.Tick();
        first.GetResult();
        ui.GetMvvm().FlushBindings();
        var row = shop.View.Get(0);
        int shown = -1;
        row.SetViewModel("Item", data.Items[0]);
        row.Bind<int>("Item.Count", count => shown = count);
        var cover = pages.PushAsync(new Window<Cover>("Cover"));
        host.Tick();
        cover.GetResult();
        data.Items[0].Count = 42;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(0, shown);
        int sampled = -1;
        var back = pages.PopAsync(transition: Transitions.Async(_ =>
        {
            sampled = shown;
            return Task.CompletedTask;
        }));
        host.Tick();
        back.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Same(row, shop.View.Get(0));
        Assert.Equal((42, 42), (sampled, shown));
    }

    [Fact]
    public async Task GrowingViewportDoesNotSpendAnotherCreationBudgetDuringLayout()
    {
        var host = new ManualHost();
        var shop = new WindowShop();
        shop.Gate.SetResult(true);
        shop.View.ViewportSize = 10;
        shop.View.Layout = new(100, 10, budget: 1);
        var display = new OpeningPresentationTests.Display { Layout = () => shop.View.ViewportSize = 20 };
        await using var ui = new UIContext(host, display, host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => shop), Data(2),
            transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        Assert.Equal(1, shop.View.Created);
        ui.GetMvvm().FlushBindings();
        host.Tick();
        open.GetResult();
        Assert.Equal(2, shop.View.Created);
    }
}
