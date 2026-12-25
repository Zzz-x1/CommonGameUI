using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class BindingPauseTests
{
    [Fact]
    public async Task OrderIsDeclarationOrderAndReusedSlotsIgnoreStaleTickets()
    {
        await using var ui = Context();
        var node = await Node(ui);
        var vm = new PlayerVm();
        node.SetViewModel("Cart", vm);
        var writes = new List<int>();
        IDisposable? second = null;
        node.Bind<int>("Cart.Gold", value =>
        {
            if (value != 1) return;
            writes.Add(1);
            second!.Dispose();
            node.Bind<int>("Cart.Amount", amount => writes.Add(amount));
            vm.Amount = 3;
        });
        second = node.Bind<int>("Cart.Amount", _ => writes.Add(-1));
        writes.Clear();
        vm.Amount = 2;
        vm.Gold = 1;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(new[] { 1, 2 }, writes);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(new[] { 1, 2, 3 }, writes);
    }

    [Fact]
    public async Task ImmediateReentryRunsInRoundsAndRejectsCycles()
    {
        await using var ui = Context();
        var node = await Node(ui);
        var vm = new PlayerVm();
        node.SetViewModel("Cart", vm);
        var writes = new List<int>();
        bool loop = false;
        node.Bind<int>("Cart.Gold", value =>
        {
            writes.Add(value);
            if (value == 1 || loop) vm.Gold++;
        }, timing: BindingUpdateTiming.Immediate);
        vm.Gold = 1;
        Assert.Equal(new[] { 0, 1, 2 }, writes);
        loop = true;
        Assert.Throws<InvalidOperationException>(() => vm.Gold = 3);
        loop = false;
        vm.Gold = 0;
        Assert.Equal(0, writes.Last());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacementDetachesEveryOldSourceBeforeTheFirstImmediateCallback(bool useArgs)
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var window = new Window<OfferView, OfferArgs>("Offer");
        var old = new PlayerVm { Gold = 1 };
        var next = new PlayerVm { Gold = 2 };
        var open = panel.OpenAsync(window, new OfferArgs(old, old, 1));
        host.Tick();
        var view = open.GetResult().View;
        var selected = new BindingSource<PlayerVm> { Value = old };
        var gold = useArgs ? view.ArgsSource().Player.Gold : selected.AsSource().Gold;
        var bind = view.GetBinder();
        var writes = new List<int>();
        bind.Apply(old, gold, static (previous, value) =>
        {
            if (value == 2) previous.Gold = 0;
        }, BindingUpdateTiming.Immediate);
        bind.Apply(writes, gold, static (list, value) => list.Add(value), BindingUpdateTiming.Immediate);
        if (useArgs)
        {
            var update = panel.OpenAsync(window, new OfferArgs(next, next, 2));
            host.Tick();
            update.GetResult();
        }
        else selected.Value = next;
        Assert.Equal(new[] { 1, 2 }, writes);
    }

    [Theory]
    [InlineData(BindingMode.OneTime)]
    [InlineData(BindingMode.OneWayToViewModel)]
    public Task WakePreservesOneTimeDisplayAndInputOnlyDraft(BindingMode mode)
    {
        return FrameTest.Run(async () =>
        {
            await using var ui = Context();
            ui.Register(() => new UINode(), cacheMode: NodeCacheMode.KeepAlive);
            var windows = new PanelContainerNode();
            await windows.AttachAsync(ui.Root, "Windows");
            var page = await windows.OpenAsync<UINode>();
            var cart = new PlayerVm { Amount = 7 };
            var target = new Target { Value = 7 };
            page.SetViewModel("Cart", cart);
            page.Bind("Cart.Amount", target, mode);
            await windows.CloseAsync(page);
            cart.Amount = 42;
            await windows.OpenAsync<UINode>();
            Assert.Equal(7, target.Value);
            Assert.Equal(42, cart.Amount);
            target.Edit(17);
            Assert.Equal(mode == BindingMode.OneTime ? 42 : 17, cart.Amount);
        });
    }
}
