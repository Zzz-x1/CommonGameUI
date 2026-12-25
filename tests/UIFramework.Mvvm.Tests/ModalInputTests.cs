using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class ModalInputTests
{
    private sealed class Button : ICommandTarget
    {
        public event Action? Invoked;
        public Action<int>? Edit;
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

    private static Button BindControls(UINode owner, PlayerVm player)
    {
        var button = new Button();
        var binder = owner.GetBinder();
        binder.Command(button, player.AsSource().Buy);
        binder.TwoWay(button, player.AsSource().Gold, static (_, _) => { }, static (control, write) =>
        {
            control.Edit = write;
            return () => control.Edit = null;
        });
        return button;
    }

    [Fact]
    public async Task DefaultHiddenNodeRejectsCommandsAndEdits()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var owner = new UINode();
        await owner.AttachAsync(ui.Root, "Shop");
        var player = new PlayerVm { Gold = 300 };
        var controls = BindControls(owner, player);
        Assert.False(owner.IsVisible);
        Assert.False(owner.IsInteractive);
        controls.Click();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(300, player.Gold);
        controls.Edit!(42);
        Assert.Equal(300, player.Gold);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedDialogAcceptsCommandsAndEditsWhileItsPanelRejectsBoth(bool child)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var open = panels.OpenAsync(new Window<WarningView>("Shop"));
        host.Tick();
        var panel = open.GetResult().View;
        var modal = new ModalContainerNode();
        modal.DisableBackdrop();
        await modal.AttachAsync(panel, "Dialogs");
        var shop = new PlayerVm { Gold = 300 };
        var background = BindControls(panel, shop);
        var click = background.Click;
        var edit = background.Edit!;
        edit(400);
        Assert.Equal(400, shop.Gold);

        var confirm = modal.OpenAsync(new Window<ConfirmView>("Confirm"));
        host.Tick();
        var dialog = confirm.GetResult();
        var buyer = new PlayerVm { Gold = 300 };
        UINode target = dialog.View;
        if (child)
        {
            target = new UINode();
            await target.AttachAsync(dialog.View, "Controls", initiallyVisible: true);
        }
        var foreground = BindControls(target, buyer);
        Assert.Same(dialog.View, ui.InputOwner);
        Assert.False(panel.IsInteractive);
        Assert.True(dialog.View.IsInteractive);
        click();
        foreground.Click();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal((400, 200), (shop.Gold, buyer.Gold));
        edit(42);
        foreground.Edit!(55);
        Assert.Equal((400, 55), (shop.Gold, buyer.Gold));

        var play = new TaskCompletionSource();
        var close = modal.CloseAsync(dialog, transition: Transitions.Async(_ => play.Task));
        Assert.True(target.IsInteractive);
        host.Tick();
        try
        {
            Assert.False(target.IsInteractive);
            foreground.Click();
            foreground.Edit!(75);
            await ui.WhenMvvmIdleAsync();
            Assert.Equal(55, buyer.Gold);
        }
        finally
        {
            play.SetResult();
        }
        host.Tick();
        close.GetResult();
        Assert.True(panel.IsInteractive);
        edit(500);
        Assert.Equal(500, shop.Gold);
        click();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(400, shop.Gold);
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
        var play = new TaskCompletionSource();
        var cover = pages.PushAsync(new Window<WarningView>("Cover"), transition: Transitions.Async(_ => play.Task));
        Assert.True(owner.IsInteractive);
        try
        {
            host.Tick();
            Assert.False(owner.IsInteractive);
            click();
            await ui.WhenMvvmIdleAsync();
            int afterBuy = player.Gold;
            edit(99);
            Assert.Equal((300, 300), (afterBuy, player.Gold));
        }
        finally
        {
            play.SetResult();
        }
        host.Tick();
        cover.GetResult();
        var back = pages.PopAsync();
        host.Tick();
        back.GetResult();
        edit(250);
        Assert.Equal(250, player.Gold);
    }

    [Fact]
    public async Task PanelEditWorksUntilCloseStartsAndAgainAfterTheLastRequestIsCanceled()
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
        using var cancel = new CancellationTokenSource();
        var play = new TaskCompletionSource();
        var close = panels.CloseAsync(offer, cancel.Token, Transitions.Async(_ => play.Task));
        edit!(150);
        Assert.Equal(150, player.Gold);
        host.Tick();
        try
        {
            edit(99);
            Assert.Equal(150, player.Gold);
        }
        finally
        {
            cancel.Cancel();
            play.SetResult();
        }
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(close.GetResult);
        edit(75);
        Assert.Equal(75, player.Gold);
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
        Assert.True(dialog.View.IsInteractive);
        host.Tick();
        Assert.False(dialog.View.IsInteractive);
        change(99);
        Assert.Equal(150, player.Gold);
        var closeSecond = modal.CloseAsync(second.GetResult());
        host.Tick();
        closeSecond.GetResult();
        var play = new TaskCompletionSource();
        var closeFirst = modal.CloseAsync(dialog, transition: Transitions.Async(_ => play.Task));
        Assert.True(dialog.View.IsInteractive);
        host.Tick();
        try
        {
            change(42);
            Assert.Equal(150, player.Gold);
        }
        finally
        {
            play.SetResult();
        }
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
        lateEdit(250);
        Assert.Equal(250, player.Gold);
        host.Tick();
        var dialog = confirm.GetResult();
        Assert.False(view.IsInteractive);
        Assert.True(view.IsVisible);
        click();
        await ui.WhenMvvmIdleAsync();
        int afterBuy = player.Gold;
        lateEdit(42);
        Assert.Equal((250, 250), (afterBuy, player.Gold));
        var close = modal.CloseAsync(dialog);
        host.Tick();
        close.GetResult();
        lateEdit(75);
        Assert.Equal(75, player.Gold);
    }
}
