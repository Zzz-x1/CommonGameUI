using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class ModalInputTests
{
    private sealed class Button : ICommandTarget
    {
        public event Action? Invoked;
        public Action Click => Invoked!;
        public void SetEnabled(bool value)
        {
        }
        public void Dispose()
        {
        }
    }
    private sealed class ConfirmView : WindowView
    {
    }

    private sealed class WarningView : WindowView
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StackPushBlocksLatePurchaseAndEditUntilThePageReturns(bool child)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var player = new PlayerVm { Gold = 300 };
        var open = pages.PushAsync(new Window<OfferView, OfferArgs>("Offer"), new OfferArgs(player, player, 1));
        host.Tick();
        var view = open.GetResult().View;
        UINode owner = view;
        if (child)
        {
            owner = new UINode();
            await owner.AttachAsync(view, "Controls", initiallyVisible: true);
        }
        var button = new Button();
        owner.GetBinder().Command(button, view.ArgsSource().Player.Buy);
        Action<int>? change = null;
        owner.GetBinder().TwoWay(button, view.ArgsSource().Player.Gold, static (_, _) => { }, (_, edit) =>
        {
            change = edit;
            return () => change = null;
        });
        var click = button.Click;
        var edit = change!;
        var cover = pages.PushAsync(new Window<WarningView>("Cover"));
        Assert.False(owner.IsInteractive);
        click();
        await ui.WhenMvvmIdleAsync();
        int afterBuy = player.Gold;
        edit(99);
        Assert.Equal((300, 300), (afterBuy, player.Gold));
        host.Tick();
        cover.GetResult();
        var back = pages.PopAsync();
        host.Tick();
        back.GetResult();
        edit(250);
        Assert.Equal(250, player.Gold);
    }

    [Fact]
    public async Task ClosingPanelRejectsAnEditEvenWithPublishedArguments()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Shop");
        var player = new PlayerVm { Gold = 300 };
        var open = panels.OpenAsync(new Window<OfferView, OfferArgs>("Offer"), new OfferArgs(player, player, 1));
        host.Tick();
        var offer = open.GetResult();
        Action<int>? edit = null;
        offer.View.GetBinder().TwoWay(player, offer.View.ArgsSource().Player.Gold, static (_, _) => { }, (_, write) =>
        {
            edit = write;
            return () => edit = null;
        });
        var close = panels.CloseAsync(offer);
        edit!(99);
        host.Tick();
        close.GetResult();
        Assert.Equal(300, player.Gold);
    }

    [Fact]
    public async Task ProtectedDialogCannotAcceptEditsWhileAnotherOpensOrItCloses()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var modal = new ModalContainerNode();
        modal.DisableBackdrop();
        await modal.AttachAsync(ui.Root, "Dialogs");
        var first = modal.OpenAsync(new Window<ConfirmView>("First"));
        host.Tick();
        var dialog = first.GetResult();
        var player = new PlayerVm { Gold = 300 };
        Action<int>? change = null;
        dialog.View.GetBinder().TwoWay(player, player.AsSource().Gold, static (_, _) => { }, (_, edit) =>
        {
            change = edit;
            return () => change = null;
        });
        change!(150);
        Assert.Equal(150, player.Gold);
        var second = modal.OpenAsync(new Window<WarningView>("Second"));
        Assert.False(dialog.View.IsInteractive);
        change(99);
        Assert.Equal(150, player.Gold);
        host.Tick();
        var closeSecond = modal.CloseAsync(second.GetResult());
        host.Tick();
        closeSecond.GetResult();
        var closeFirst = modal.CloseAsync(dialog);
        change(42);
        Assert.Equal(150, player.Gold);
        host.Tick();
        closeFirst.GetResult();
    }

    [Fact]
    public async Task ModalBlocksLateCommandAndInput()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var modal = new ModalContainerNode();
        modal.DisableBackdrop();
        await modal.AttachAsync(ui.Root, "Dialogs");
        var player = new PlayerVm { Gold = 300 };
        var open = panel.OpenAsync(new Window<OfferView, OfferArgs>("Offer"), new OfferArgs(player, player, 1));
        host.Tick();
        var view = open.GetResult().View;
        var button = new Button();
        view.GetBinder().Command(button, view.ArgsSource().Player.Buy);
        Action<int>? change = null;
        view.GetBinder().TwoWay(button, view.ArgsSource().Player.Gold, static (_, _) => { }, (_, edit) =>
        {
            change = edit;
            return () => change = null;
        });
        var click = button.Click;
        var lateEdit = change!;
        var confirm = modal.OpenAsync(new Window<ConfirmView>("Confirm"));
        lateEdit(99);
        Assert.Equal(300, player.Gold);
        host.Tick();
        var dialog = confirm.GetResult();
        Assert.False(view.IsInteractive);
        Assert.True(view.IsVisible);
        click();
        await ui.WhenMvvmIdleAsync();
        int afterBuy = player.Gold;
        lateEdit(42);
        Assert.Equal((300, 300), (afterBuy, player.Gold));
        var close = modal.CloseAsync(dialog);
        host.Tick();
        close.GetResult();
        lateEdit(75);
        Assert.Equal(75, player.Gold);
    }
}
