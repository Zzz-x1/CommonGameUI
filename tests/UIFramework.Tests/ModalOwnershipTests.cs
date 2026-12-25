using Xunit;

namespace UIFramework.Tests;

public class ModalOwnershipTests
{
    private sealed class Window : UINode { }
    private sealed class PausableWindow : UINode
    {
        public readonly TaskCompletionSource Exiting = new();
        protected override Task OnExitingAsync(LifecycleContext context, CancellationToken token)
        {
            Exiting.SetResult();
            return Task.Delay(Timeout.Infinite, token);
        }
    }

    private static UIContext Create(out TestHost host)
    {
        host = new TestHost();
        var ui = new UIContext(host, host, host);
        ui.Register(() => new Window(), "window", WindowInstanceMode.Multiple);
        return ui;
    }

    private static async Task<T> Attach<T>(IUINode owner) where T : UINode, new()
    {
        var container = new T();
        await container.AttachAsync(owner, typeof(T).Name);
        return container;
    }

    [Fact] public Task ShowingRetainedPanelDoesNotDisplaceAnotherVisibleModal() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out var host);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<Window>();
        var lobby = await panels.OpenAsync<Window>();
        var shopModals = await Attach<ModalContainerNode>(shop);
        var confirm = await shopModals.OpenAsync<Window>();
        var global = await Attach<ModalContainerNode>(ui.Root);
        await panels.HideAsync(shop);
        Assert.False(confirm.IsVisible);
        Assert.Null(ui.InputOwner);
        Assert.True(lobby.IsInteractive);
        var reconnect = await global.OpenAsync<Window>();
        await panels.ShowAsync(shop);
        Assert.Same(reconnect, ui.InputOwner);
        Assert.Same(reconnect.Element, host.Focus);
        Assert.True(confirm.IsVisible);
        Assert.False(confirm.IsInteractive);
        await global.CloseAsync(reconnect);
        Assert.Same(confirm, ui.InputOwner);
        Assert.Same(confirm.Element, host.Focus);
        Assert.True(confirm.IsInteractive);
    });

    [Fact] public Task ClosingHiddenTopNeverStealsFocusAndRestoresItsPreviousModalOnShow() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out var host);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<Window>();
        var modals = await Attach<ModalContainerNode>(shop);
        var lower = await modals.OpenAsync<Window>();
        var upper = await modals.OpenAsync<Window>();
        await panels.HideAsync(shop);
        var other = await Attach<ModalContainerNode>(ui.Root);
        var reconnect = await other.OpenAsync<Window>();
        await modals.CloseAsync(upper);
        Assert.Same(reconnect, ui.InputOwner);
        Assert.Same(reconnect.Element, host.Focus);
        await other.CloseAsync(reconnect);
        Assert.Null(ui.InputOwner);
        await panels.ShowAsync(shop);
        Assert.Same(lower, ui.InputOwner);
        Assert.True(lower.IsInteractive);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RetainedRegisteredDialogEndsWithoutDisturbingReconnect(bool cancel, bool covered) => FrameTest.Run(async () =>
    {
        await using var ui = Create(out var host);
        ui.Register(() => new BoolDialog(), "Confirm");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<Window>();
        var modals = await Attach<ModalContainerNode>(shop);
        using var token = new CancellationTokenSource();
        var answer = modals.ShowDialogAsync<BoolDialog, bool>(cancellationToken: token.Token);
        FrameTest.Tick();
        var confirm = Assert.IsType<BoolDialog>(modals.Current);
        var cover = covered ? await modals.OpenAsync<Window>() : null;
        await panels.HideAsync(shop);
        var system = await Attach<ModalContainerNode>(ui.Root);
        var reconnect = await system.OpenAsync<Window>();
        var focus = host.Focus = new MemoryFocus(reconnect.Element!);

        if (cancel) token.Cancel();
        else await modals.CloseAsync(confirm);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        Assert.Equal(NodeState.Disposed, confirm.State);
        Assert.Same(cover, modals.Current);
        if (cover != null)
        {
            Assert.False(cover.IsInteractive);
            await modals.CloseAsync(cover);
        }
        Assert.Null(modals.Current);
        Assert.Same(reconnect, ui.InputOwner);
        Assert.True(reconnect.IsInteractive);
        Assert.Same(focus, host.Focus);
        Assert.Empty(host.Errors);
    });

    [Fact]
    public Task ExplicitCloseStillRequiresTheTopRegisteredModal() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out _);
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var lower = await modals.OpenAsync<Window>();
        var top = await modals.OpenAsync<Window>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => modals.CloseAsync(lower));
        Assert.Same(top, ui.InputOwner);
        await modals.CloseAsync(top);
        Assert.Same(lower, modals.Current);
    });

    [Fact]
    public Task RetainedRegisteredBackdropCannotDismissOrBlockReconnect() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out var host);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<Window>();
        var modals = await Attach<ModalContainerNode>(shop);
        var confirm = await modals.OpenAsync<Window>();
        confirm.DismissRequested = _ => throw new InvalidOperationException("Wrong owner.");
        await panels.HideAsync(shop);
        var system = await Attach<ModalContainerNode>(ui.Root);
        var reconnect = await system.OpenAsync<Window>();
        await panels.ShowAsync(shop);
        Assert.False(await modals.RequestDismissAsync());
        var gate = new TaskCompletionSource<bool>();
        confirm.Transition = Transitions.Async(_ => gate.Task);
        var close = modals.CloseAsync(confirm);
        FrameTest.Tick();
        try
        {
            Assert.False(close.IsCompleted);
            Assert.Same(reconnect, ui.InputOwner);
            Assert.Same(reconnect.Element, host.Focus);
            Assert.True(reconnect.IsInteractive);
            Assert.True(Assert.IsType<MemoryElement>(reconnect.Element).Interactive);
        }
        finally
        {
            gate.SetResult(true);
            await close;
        }
        Assert.Same(reconnect, ui.InputOwner);
        Assert.Empty(host.Errors);
    });

    [Fact] public Task StackCoverAndReturnAndTabHideAndSwitchFollowCommittedVisibility() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out _);
        var pages = await Attach<StackContainerNode>(ui.Root);
        var shop = await pages.PushAsync<Window>();
        var tabs = await Attach<TabContainerNode>(shop);
        var offers = new Window(); var history = new Window();
        await tabs.BindAsync("Offers", offers);
        await tabs.BindAsync("History", history);
        var modals = await Attach<ModalContainerNode>(offers);
        await Assert.ThrowsAsync<InvalidOperationException>(() => modals.OpenAsync<Window>());
        Assert.Null(ui.InputOwner);
        Assert.Null(modals.Current);
        await tabs.SwitchAsync("Offers");
        var confirm = await modals.OpenAsync<Window>();
        Assert.Same(confirm, ui.InputOwner);
        await tabs.SwitchAsync("History"); Assert.Null(ui.InputOwner); Assert.True(history.IsInteractive);
        await tabs.SwitchAsync("Offers"); Assert.Same(confirm, ui.InputOwner);
        var details = await pages.PushAsync<Window>();
        Assert.Null(ui.InputOwner); Assert.True(details.IsInteractive);
        await pages.PopAsync(playAnimation: true); Assert.Same(confirm, ui.InputOwner);
        await tabs.HideAsync(); Assert.Null(ui.InputOwner);
    });

    [Fact]
    public Task HidingRegisteredPanelOnlyLocksItsOwnSubtreeUntilCancellation() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out _);
        ui.Register(() => new PausableWindow());
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<PausableWindow>();
        var lobby = await panels.OpenAsync<Window>();
        using var cancel = new CancellationTokenSource();
        var hide = panels.HideAsync(shop, cancellationToken: cancel.Token);
        await shop.Exiting.Task;
        var locked = !shop.IsInteractive;
        var available = lobby.IsInteractive && Assert.IsType<MemoryElement>(lobby.Element).Interactive;
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hide);
        Assert.True(locked);
        Assert.True(available);
        Assert.True(shop.IsInteractive);
        Assert.True(lobby.IsInteractive);
    });

    [Fact] public Task CancelingParentHideRetainsModalAndFocus() => FrameTest.Run(async () =>
    {
        await using var ui = Create(out var host);
        ui.Register(() => new PausableWindow());
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<PausableWindow>();
        var modals = await Attach<ModalContainerNode>(shop);
        var confirm = await modals.OpenAsync<Window>();
        using var cancel = new CancellationTokenSource();
        var hide = panels.HideAsync(shop, cancellationToken: cancel.Token);
        await shop.Exiting.Task;
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hide);
        Assert.Same(confirm, ui.InputOwner);
        Assert.True(confirm.IsInteractive);
        Assert.Same(confirm.Element, host.Focus);
    });
}
