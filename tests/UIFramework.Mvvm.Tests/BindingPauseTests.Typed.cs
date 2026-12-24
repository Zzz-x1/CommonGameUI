using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class BindingPauseTests
{
    [ViewModel]
    public sealed class ShopDisplayVm
    {
        [FieldNotify] public int Buy { get; set; }
    }

    [Fact]
    public async Task PausingDisplayPropertyLeavesAnotherModelsCommandActive()
    {
        await using var ui = Context();
        var view = await Node(ui);
        var player = new PlayerVm { Gold = 150 };
        var display = new ShopDisplayVm();
        var button = new Button();
        view.GetBinder().Command(button, player.AsSource().Buy);
        view.GetBinder().Apply(view, display.AsSource().Buy, static (_, _) => { });
        view.PauseBinding(nameof(display.Buy));
        button.Click();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(50, player.Gold);
    }

    [Fact]
    public async Task NestedTypedPropertyCanBePausedByCompletePath()
    {
        await using var ui = Context();
        var view = await Node(ui);
        var player = new PlayerVm { Gold = 150, Selected = new PlayerVm() };
        var own = new Target();
        var selected = new Target();
        view.GetBinder().Apply(own, player.AsSource().Gold, static (target, value) => target.Value = value);
        view.GetBinder().Apply(selected, player.AsSource().Selected.Gold, static (target, value) => target.Value = value);
        Assert.Throws<InvalidOperationException>(() => view.PauseBinding("Gold"));
        view.PauseBinding("Selected.Gold");
        player.Gold = 10;
        player.Selected.Gold = 11;
        ui.GetMvvm().FlushBindings();
        Assert.Equal((10, 0), (own.Value, selected.Value));
        view.ResumeBinding("Selected.Gold");
        Assert.Equal(11, selected.Value);
    }

    [Fact]
    public async Task TypedBindingsNeedAnUnambiguousRoot()
    {
        await using var ui = Context();
        var view = await Node(ui);
        var player = new PlayerVm { Gold = 1 };
        var selection = new BindingSource<PlayerVm> { Value = player };
        var first = new Target();
        var second = new Target();
        view.GetBinder().Apply(first, player.AsSource().Gold, static (target, value) => target.Value = value);
        view.GetBinder().Apply(second, player.AsSource().Gold, static (target, value) => target.Value = value);
        using (view.GetBinder().Apply(view, selection.AsSource().Gold, static (_, _) => { }))
            Assert.Throws<InvalidOperationException>(() => view.PauseBinding("Gold"));
        view.PauseBinding("Gold");
        player.Gold = 11;
        ui.GetMvvm().FlushBindings();
        Assert.Equal((1, 1), (first.Value, second.Value));
        view.ResumeBinding("Gold");
        Assert.Equal((11, 11), (first.Value, second.Value));
    }

    [Fact]
    public async Task TypedArgumentPathsDistinguishIdenticalOwners()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var player = new PlayerVm { Gold = 1 };
        var open = panel.OpenAsync(new Window<OfferView, OfferArgs>("Offer"), new OfferArgs(player, player, 1));
        host.Tick();
        var view = open.GetResult().View;
        var target = new Target();
        var preview = new Target();
        view.GetBinder().Apply(target, view.ArgsSource().Player.Gold, static (control, value) => control.Value = value);
        view.GetBinder().Apply(preview, view.ArgsSource().Preview.Gold, static (control, value) => control.Value = value);
        view.PauseBinding("Player.Gold");
        player.Gold = 2;
        ui.GetMvvm().FlushBindings();
        Assert.Equal((1, 2), (target.Value, preview.Value));
    }

    [Fact]
    public async Task IndependentRuntimesDisplayOnlyTheFinalValuesOfOneEdit()
    {
        await using var ui = Context();
        await using var ui2 = Context();
        var view = await Node(ui);
        var view2 = await Node(ui2);
        var player = new PlayerVm { Gold = 1, Amount = 8 };
        var outputs = new List<(int, int)>();
        Action<int>? push = null;
        view2.GetBinder().Apply(outputs, player.AsSource().Gold, player.AsSource().Amount,
            static (target, a, b) => target.Add((a, b)), BindingUpdateTiming.Immediate);
        view.GetBinder().TwoWay(view, player.AsSource().Gold,
            static (_, _) => { },
            (UINode n, Action<int> edit) =>
            {
                push = edit;
                return () => push = null;
            }, static (PlayerVm owner, int val) =>
            {
                owner.Gold = val;
                owner.Amount = val * 2;
            });
        push!(10);
        Assert.Equal(new[] { (1, 8), (10, 20) }, outputs);
    }
}
