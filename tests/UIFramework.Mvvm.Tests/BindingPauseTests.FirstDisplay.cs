using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class BindingPauseTests
{
    private sealed class InputTab : TabView
    {
        internal readonly PlayerVm Player = new();
        internal readonly TaskCompletionSource<int> Data = new();
        internal int InitialGold => Target.Value;
        private readonly Target Target = new();
        private readonly Target Draft = new() { Value = 77 };

        protected override void OnCreate()
        {
            this.SetViewModel("Player", Player);
            this.Bind("Player.Gold", Target, BindingMode.OneTime);
            this.Bind("Player.Amount", Draft, BindingMode.OneWayToViewModel);
        }

        protected override void OnOpen()
        {
            Prepare(_ => Data.Task, gold => Player.Gold = gold);
        }
    }

    private sealed class TestShop : WindowView
    {
        internal EmbeddedTabs Tabs = null!;
        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Home");
            Tabs.BindView<InputTab>("Offers");
        }
    }

    private sealed class DraftWindow : WindowView
    {
        internal readonly PlayerVm Player = new();
        private readonly Target _draft = new() { Value = 77 };

        protected override void OnCreate()
        {
            this.SetViewModel("Player", Player);
            this.Bind("Player.Amount", _draft, BindingMode.OneWayToViewModel);
        }
    }

    [Fact]
    public async Task NewWindowWritesTheInitialDraftToTheViewModel()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var open = panel.OpenAsync(new Window<DraftWindow>("Draft"));
        host.Tick();
        var view = open.GetResult().View;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(77, view.Player.Amount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LazyTabSynchronizesEachDirectionOnceOnFirstDisplay(bool reopen)
    {
        var host = new ManualHost();
        var loader = new TypedSourceTests.Loader();
        await using var ui = new UIContext(host, loader, host);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(1);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var shop = new TestShop();
        var definition = new Window<TestShop>("Shop", () => shop, cacheMode: NodeCacheMode.KeepAlive);
        var open = panel.OpenAsync(definition);
        host.Tick();
        var window = open.GetResult();
        host.Tick();
        Assert.Single(shop.Tabs.Children);
        if (reopen)
        {
            var close = panel.CloseAsync(window);
            host.Tick();
            close.GetResult();
            var again = panel.OpenAsync(definition);
            host.Tick();
            Assert.Same(shop, again.GetResult().View);
            host.Tick();
            Assert.Single(shop.Tabs.Children);
        }
        var select = shop.Tabs.SwitchAsync("Offers");
        host.Tick();
        var offer = Assert.IsType<InputTab>(shop.Tabs.GetChild("Offers"));
        ui.GetMvvm().FlushBindings();
        Assert.False(select.IsCompleted);
        Assert.Equal((0, 0), (offer.InitialGold, offer.Player.Amount));
        offer.Data.SetResult(123);
        host.Tick();
        select.GetResult();
        Assert.Equal((123, 77), (offer.InitialGold, offer.Player.Amount));
        offer.Player.Amount = 58;
        offer.Player.Gold = 999;
        var home = shop.Tabs.SwitchAsync("Home");
        host.Tick();
        home.GetResult();
        var showAgain = shop.Tabs.SwitchAsync("Offers");
        host.Tick();
        showAgain.GetResult();
        Assert.Same(offer, shop.Tabs.GetChild("Offers"));
        Assert.Equal((123, 58), (offer.InitialGold, offer.Player.Amount));
    }
}
