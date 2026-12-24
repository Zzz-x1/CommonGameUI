using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class BindingPauseTests
{
    private class WarmInputTab : TabView
    {
        internal readonly PlayerVm Player = new() { Gold = 123 };
        internal int InitialGold => Target.Value;
        private readonly Target Target = new();
        private readonly Target Draft = new() { Value = 77 };

        protected override void OnCreate()
        {
            this.SetViewModel("Player", Player);
            this.Bind("Player.Gold", Target, BindingMode.OneTime);
            this.Bind("Player.Amount", Draft, BindingMode.OneWayToViewModel);
        }
    }

    private sealed class WarmTestShop : WindowView
    {
        internal EmbeddedTabs Tabs = null!;
        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Home");
            Tabs.BindView<WarmInputTab>("Offers");
            Tabs.Prewarm("Offers");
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
    public async Task PrewarmedTabSynchronizesEachDirectionOnceOnFirstDisplay(bool reopen)
    {
        var host = new ManualHost();
        var loader = new TypedSourceTests.Loader();
        await using var ui = new UIContext(host, loader, host);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(1);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var shop = new WarmTestShop();
        var definition = new Window<WarmTestShop>("Shop", () => shop, cacheMode: NodeCacheMode.KeepAlive);
        var open = panel.OpenAsync(definition);
        host.Tick();
        var window = open.GetResult();
        host.Tick();
        var offer = (WarmInputTab)shop.Tabs.GetChild("Offers");
        Assert.Equal((0, 0), (offer.InitialGold, offer.Player.Amount));
        if (reopen)
        {
            var close = panel.CloseAsync(window);
            host.Tick();
            close.GetResult();
            var again = panel.OpenAsync(definition);
            host.Tick();
            again.GetResult();
            host.Tick();
        }
        var select = shop.Tabs.SwitchAsync("Offers");
        host.Tick();
        select.GetResult();
        Assert.Same(offer, shop.Tabs.GetChild("Offers"));
        Assert.Equal((123, 77), (offer.InitialGold, offer.Player.Amount));
        offer.Player.Amount = 58;
        offer.Player.Gold = 999;
        var home = shop.Tabs.SwitchAsync("Home");
        host.Tick();
        home.GetResult();
        var showAgain = shop.Tabs.SwitchAsync("Offers");
        host.Tick();
        showAgain.GetResult();
        Assert.Equal((123, 58), (offer.InitialGold, offer.Player.Amount));
    }
}
