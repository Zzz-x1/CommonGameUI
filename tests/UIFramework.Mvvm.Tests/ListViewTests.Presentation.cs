using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    private sealed class GoldPage : WindowView<PlayerVm>
    {
        internal int Drawn;
        internal bool Fail;
        protected override void OnCreate()
        {
            this.GetBinder().Apply(this, this.ArgsSource().Gold, static (card, gold) =>
            {
                if (card.Fail) throw new IOException("display failed");
                card.Drawn = gold;
            });
        }
    }

    [Fact]
    public async Task FailedHiddenPageRefreshRetainsItsChangeForRetry()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var gold = new PlayerVm { Gold = 3 };
        var first = pages.PushAsync(new Window<GoldPage, PlayerVm>("Shop"), gold);
        host.Tick();
        var shop = first.GetResult().View;
        Assert.Equal(3, shop.Drawn);
        var cover = pages.PushAsync(new Window<Cover>("Cover"));
        host.Tick();
        cover.GetResult();
        gold.Gold = 8;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(3, shop.Drawn);
        shop.Fail = true;
        var back = pages.PopAsync(transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        Assert.Throws<IOException>(back.GetResult);
        shop.Fail = false;
        int sampled = -1;
        back = pages.PopAsync(transition: Transitions.Async(_ =>
        {
            sampled = shop.Drawn;
            return Task.CompletedTask;
        }));
        host.Tick();
        back.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Equal((8, 8), (sampled, shop.Drawn));
    }

    [Theory]
    [InlineData("none", 0)]
    [InlineData("selected", 1)]
    [InlineData("pair", 1)]
    [InlineData("selected-pair", 2)]
    public async Task SelectedNoneCommitsWithoutPreparingRows(string route, int expectedSelections)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new WindowShop();
        page.Gate.SetResult(true);
        var row = new TaskCompletionSource<bool>();
        page.View.Gates.Enqueue(row);
        var selections = 0;
        var selected = Transitions.Select(_ =>
        {
            selections++;
            return Transitions.None;
        });
        var pair = Transitions.Pair(selected, Transitions.None);
        var effect = route switch
        {
            "none" => Transitions.None,
            "selected" => selected,
            "pair" => pair,
            _ => Transitions.Select(_ =>
            {
                selections++;
                return pair;
            })
        };
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), Data(1), transition: effect);
        host.Tick();
        var early = (open.IsCompleted, page.View.Created);
        row.SetResult(true);
        host.Tick();
        open.GetResult();
        Assert.Equal((true, 0), early);
        Assert.Equal(expectedSelections, selections);
    }

    [Fact]
    public async Task SelectOnceBeforeWaitingForRowsButPrepareSegmentsAfterLayout()
    {
        var host = new ManualHost();
        var page = new WindowShop();
        var trace = new List<string>();
        var display = new OpeningPresentationTests.Display { Layout = () => trace.Add("layout") };
        await using var ui = new UIContext(host, display, host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var row = new TaskCompletionSource<bool>();
        page.View.Gates.Enqueue(row);
        var effect = Transitions.Select(_ =>
        {
            trace.Add("select");
            return Transitions.Group(enter: Transitions.Select(_ =>
            {
                Assert.Equal(1, page.View.Setup);
                Assert.Equal("layout", trace.Last());
                trace.Add("enter");
                return Transitions.Async(_ =>
                {
                    trace.Add("play");
                    return Task.CompletedTask;
                });
            }));
        });
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), Data(1), transition: effect);
        host.Tick();
        Assert.Empty(trace);
        page.Gate.SetResult(true);
        host.Tick();
        var first = trace.ToArray();
        row.SetResult(true);
        host.Tick();
        open.GetResult();
        Assert.Equal(new[] { "select", "layout" }, first);
        Assert.Equal(new[] { "select", "layout", "layout", "enter", "play" }, trace);
    }

    [Fact]
    public async Task HiddenPanelOnlyRefreshesAffectedBindings()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var view = new PlayerPage();
        var def = new Window<PlayerPage, PlayerVm>("Shop", () => view);
        view.Gate.SetResult(4);
        view.Selected.Value = new PlayerVm { Gold = 5 };
        var first = panels.OpenAsync(def, new PlayerVm { Gold = 3 });
        host.Tick();
        var hide = panels.HideAsync(first.GetResult());
        host.Tick();
        hide.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Equal((1, 1, 1), (view.Fixed.Count, view.Selection.Count, view.Direct.Count));
        var again = panels.OpenAsync(def, new PlayerVm { Gold = 8 }, transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        again.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(new[] { 3, 8 }, view.Direct);
        Assert.Equal((1, 1), (view.Fixed.Count, view.Selection.Count));
    }
}
