using Xunit;

namespace UIFramework.Tests;

public sealed class CloseAllTests
{
    private sealed class Menu : WindowView
    {
        internal int Closes, Activations, Exits;
        internal Action? Closed;

        protected override void OnActivated(StateChangeContext context)
        {
            Activations++;
        }

        protected override void OnExited(LifecycleContext context)
        {
            Exits++;
        }

        protected override void OnClose()
        {
            Closes++;
            Closed?.Invoke();
        }
    }

    private sealed class Other : WindowView
    {
    }

    private sealed class Failure : WindowView
    {
        internal Exception? Error;

        protected override void OnOpen()
        {
            ((MemoryElement)Element!).EnableFailure = Error;
        }
    }

    private sealed class Invite : Dialog<bool>
    {
        internal int Closes;

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Loading : IUIResourceLoader
    {
        internal readonly TestHost Ready = new();
        internal readonly TaskCompletionSource<IUIResource> Delayed = new();
        internal CancellationToken Request;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            if (resource != "Delayed") return Ready.LoadAsync(resource, token);
            Request = token;
            return Delayed.Task;
        }
    }

    private readonly ManualHost host = new();
    private readonly Loading loader = new();
    private readonly Window<Menu> menu = new("Menu", windowMode: WindowInstanceMode.Multiple);
    private readonly Window<Menu> delayed = new("Delayed", windowMode: WindowInstanceMode.Multiple);
    private readonly Window<Invite, ValueTuple, bool> invite = new("Invite");
    private readonly PanelContainerNode panels = new();
    private readonly StackContainerNode stack = new();
    private readonly ModalContainerNode modals = new();
    private readonly CounterView hud = new();
    private readonly MemoryElement hudDisplay = new();

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, loader, host);
        await hud.AttachAsync(ui.Root, "HUD", hudDisplay, initiallyVisible: true);
        await panels.AttachAsync(ui.Root, "Screens", new MemoryElement());
        await stack.AttachAsync(ui.Root, "Stack", new MemoryElement());
        await modals.AttachAsync(ui.Root, "Overlays", new MemoryElement());
        return ui;
    }

    private T Commit<T>(UIOperation<T> operation)
    {
        host.Tick();
        return operation.GetResult();
    }

    [Fact]
    public async Task EmptyContainersStayAvailable()
    {
        await using var ui = await Create();
        UIOperation screens = panels.CloseAllAsync();
        var history = stack.CloseAllAsync();
        var dialogs = modals.CloseAllAsync();
        Assert.False(screens.IsCompleted || history.IsCompleted || dialogs.IsCompleted);
        host.Tick();
        screens.GetResult();
        history.GetResult();
        dialogs.GetResult();
        Assert.True(Commit(panels.OpenAsync(menu)).View.IsInteractive);
        Assert.True(Commit(stack.PushAsync(menu)).View.IsInteractive);
        Assert.True(Commit(modals.OpenAsync(menu)).View.IsInteractive);
    }

    [Fact]
    public async Task ModalReplacementCommitsOnceWithoutReactivatingCoveredWindowsOrHud()
    {
        await using var ui = await Create();
        var room = Commit(panels.OpenAsync(menu));
        var bottom = Commit(modals.OpenAsync(menu)).View;
        var answer = modals.ShowDialogAsync(invite);
        host.Tick();
        var question = Assert.IsType<Invite>(modals.Current);
        var queued = modals.EnqueueDialogAsync(invite);
        host.Tick();
        var top = Commit(modals.OpenAsync(menu)).View;
        int activated = hud.Activated;
        var notifications = new List<IUINode?>();
        top.Closed = bottom.Closed = () => notifications.Add(ui.InputOwner);
        hudDisplay.EnableFailure = new Exception("HUD regained input during replacement.");
        var close = modals.CloseAllAsync();
        var result = modals.OpenAsync(delayed);
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => queued.GetResult());
        Assert.False(close.IsCompleted || result.IsCompleted || answer.IsCompleted);
        Assert.Same(top, modals.Current);
        Assert.False(top.IsInteractive || bottom.IsInteractive || hud.IsInteractive);
        loader.Delayed.SetResult(new MemoryResource(loader.Ready));
        host.Tick();
        close.GetResult();
        var replacement = result.GetResult().View;
        Assert.ThrowsAny<OperationCanceledException>(() => answer.GetResult());
        Assert.Equal(new IUINode?[] { replacement, replacement }, notifications);
        Assert.Equal(1, bottom.Activations);
        Assert.Equal(1, bottom.Closes);
        Assert.Equal(1, top.Closes);
        Assert.Equal(1, question.Closes);
        Assert.Same(replacement, ui.InputOwner);
        Assert.True(replacement.IsInteractive && room.View.IsVisible && hud.IsVisible);
        Assert.Equal(activated, hud.Activated);
        Assert.False(hudDisplay.Interactive || room.View.IsInteractive);
        hudDisplay.EnableFailure = null;
        var finish = modals.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        host.Tick();
        Assert.Null(ui.InputOwner);
        Assert.Null(modals.Current);
        Assert.True(hud.IsInteractive && room.View.IsInteractive);
        Assert.Equal(1, replacement.Closes);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task StackReplacementUsesFreshIdentityAndNeverResumesCoveredPage()
    {
        await using var ui = await Create();
        var definition = new Window<Menu>("Menu");
        var original = Commit(stack.PushAsync(definition));
        var first = original.View;
        var second = Commit(stack.PushAsync(new Window<Other>("Second"))).View;
        var clear = stack.CloseAllAsync();
        var unrelated = panels.OpenAsync(menu);
        var replacement = Commit(stack.PushAsync(definition));
        clear.GetResult();
        Assert.True(unrelated.GetResult().View.IsInteractive);
        Assert.Same(replacement.View, Assert.Single(stack.History));
        Assert.NotSame(first, replacement.View);
        Assert.Equal(1, first.Activations);
        Assert.Equal(1, first.Exits);
        Assert.Equal(1, first.Closes);
        Assert.Equal(NodeState.Disposed, second.State);
        Assert.Throws<InvalidOperationException>(() => original.View);
        var stale = original.CloseAsync();
        host.Tick();
        stale.GetResult();
        Assert.True(replacement.View.IsInteractive);
        var finish = stack.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        Assert.Empty(stack.History);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadingOverlayKeepsInputThroughScreenRemovalAndBattleLoad(bool inventoryLoading)
    {
        await using var ui = await Create();
        var room = Commit(panels.OpenAsync(menu)).View;
        var inventory = panels.OpenAsync(inventoryLoading ? delayed : menu);
        var details = Commit(panels.OpenAsync(menu)).View;
        var inventoryView = inventoryLoading ? null : inventory.GetResult().View;
        var loading = Commit(modals.OpenAsync(menu));
        var clear = panels.CloseAllAsync();
        host.Tick();
        if (inventoryLoading)
        {
            Assert.ThrowsAny<OperationCanceledException>(() => inventory.GetResult());
            Assert.True(loader.Request.IsCancellationRequested);
            var late = new MemoryResource(loader.Ready);
            loader.Delayed.SetResult(late);
            host.Tick();
            Assert.Equal(1, late.Disposals);
        }
        clear.GetResult();
        Assert.Empty(panels.Children);
        Assert.Equal(1, room.Closes);
        Assert.Equal(1, details.Closes);
        if (inventoryView != null) Assert.Equal(1, inventoryView.Closes);
        Assert.True(loading.View.IsInteractive);
        loader.Ready.LoadGate = new();
        var battle = panels.OpenAsync(menu);
        host.Tick();
        Assert.False(battle.IsCompleted);
        Assert.Same(loading.View, ui.InputOwner);
        loader.Ready.LoadGate.SetResult(true);
        host.Tick();
        var target = battle.GetResult().View;
        Assert.False(target.IsInteractive);
        var finish = loading.CloseAsync();
        host.Tick();
        finish.GetResult();
        Assert.True(target.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EitherTokenCancelsTheEntireReplacementAndRestoresEveryPanel(bool cancelClose)
    {
        await using var ui = await Create();
        using var closeToken = new CancellationTokenSource();
        using var openToken = new CancellationTokenSource();
        var first = Commit(panels.OpenAsync(menu)).View;
        var second = Commit(panels.OpenAsync(menu)).View;
        var close = panels.CloseAllAsync(closeToken.Token);
        var result = panels.OpenAsync(delayed, openToken.Token);
        host.Tick();
        Assert.False(first.IsInteractive || second.IsInteractive);
        (cancelClose ? closeToken : openToken).Cancel();
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(close.GetResult);
        Assert.ThrowsAny<OperationCanceledException>(() => result.GetResult());
        Assert.True(first.IsInteractive && second.IsInteractive);
        Assert.Equal(0, first.Closes + second.Closes);
        var late = new MemoryResource(loader.Ready);
        loader.Delayed.SetResult(late);
        host.Tick();
        Assert.Equal(1, late.Disposals);
        Assert.Equal(2, panels.Children.Count);
    }

    [Fact]
    public async Task FailedResultLoadLeavesTheCommittedModalInControl()
    {
        await using var ui = await Create();
        var old = Commit(modals.OpenAsync(menu)).View;
        var failure = new Exception("Failed result");
        loader.Ready.LoadFailure = failure;
        var clear = modals.CloseAllAsync();
        var result = modals.OpenAsync(menu);
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(clear.GetResult));
        Assert.Same(failure, Assert.Throws<Exception>(() => result.GetResult()));
        Assert.Same(old, ui.InputOwner);
        Assert.True(old.IsInteractive);
        Assert.Equal(0, old.Closes);
        Assert.False(hud.IsInteractive);
        Assert.Same(old, Assert.Single(modals.Children));
    }

    [Fact]
    public async Task APreCanceledResultLeavesMenusAndPendingInvitationsAlone()
    {
        await using var ui = await Create();
        var old = Commit(modals.OpenAsync(menu));
        var pending = modals.EnqueueDialogAsync(invite);
        var clear = modals.CloseAllAsync();
        var canceled = modals.OpenAsync(menu, new CancellationToken(true));
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(clear.GetResult);
        Assert.ThrowsAny<OperationCanceledException>(() => canceled.GetResult());
        Assert.True(old.View.IsInteractive);
        Assert.False(pending.IsCompleted);
        var close = old.CloseAsync();
        host.Tick();
        close.GetResult();
        host.Tick();
        Assert.IsType<Invite>(modals.Current);
    }

    [Fact]
    public async Task InvitationsAfterTheCloseWaitForTheReplacement()
    {
        await using var ui = await Create();
        _ = Commit(modals.OpenAsync(menu));
        var pending = modals.EnqueueDialogAsync(invite);
        var clear = modals.CloseAllAsync();
        var result = modals.OpenAsync(menu);
        var later = modals.EnqueueDialogAsync(invite);
        host.Tick();
        clear.GetResult();
        Assert.ThrowsAny<OperationCanceledException>(() => pending.GetResult());
        Assert.False(later.IsCompleted);
        var close = result.GetResult().CloseAsync();
        host.Tick();
        close.GetResult();
        host.Tick();
        Assert.IsType<Invite>(modals.Current);
        Assert.False(later.IsCompleted);
    }

    [Fact]
    public async Task FailedNativeInputWriteRollsBackEveryPanel()
    {
        await using var ui = await Create();
        var first = Commit(panels.OpenAsync(menu)).View;
        var second = Commit(panels.OpenAsync(menu)).View;
        var error = new IOException("Input write failed");
        var display = new Failure { Error = error };
        var clear = panels.CloseAllAsync();
        var result = panels.OpenAsync(new Window<Failure>("Failure", () => display));
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(clear.GetResult));
        Assert.Same(error, Assert.Throws<IOException>(() => result.GetResult()));
        Assert.True(first.IsInteractive && second.IsInteractive);
        Assert.True(((MemoryElement)first.Element!).Visible && ((MemoryElement)second.Element!).Visible);
        Assert.Equal(0, first.Closes + second.Closes);
        Assert.Equal(2, panels.Children.Count);
    }

    [Fact]
    public async Task DelayedFirstModalAndQueuedInvitationsCannotReappearAfterReplacement()
    {
        await using var ui = await Create();
        var opening = modals.OpenAsync(delayed);
        host.Tick();
        var waiting = modals.EnqueueDialogAsync(invite);
        var queued = modals.OpenAsync(menu);
        var clear = modals.CloseAllAsync();
        var result = modals.OpenAsync(menu);
        host.Tick();
        Assert.False(hud.IsInteractive || hudDisplay.Interactive);
        Assert.ThrowsAny<OperationCanceledException>(() => opening.GetResult());
        Assert.ThrowsAny<OperationCanceledException>(() => waiting.GetResult());
        Assert.ThrowsAny<OperationCanceledException>(() => queued.GetResult());
        var late = new MemoryResource(loader.Ready);
        loader.Delayed.SetResult(late);
        host.Tick();
        clear.GetResult();
        Assert.Equal(1, late.Disposals);
        Assert.Same(result.GetResult().View, Assert.Single(modals.Children));
        Assert.True(result.GetResult().View.IsInteractive);
    }

    [Fact]
    public async Task HiddenAndVisiblePanelsCloseOnceAndLaterRequestsWaitForTheReplacement()
    {
        await using var ui = await Create();
        var old = Commit(panels.OpenAsync(menu));
        var hidden = old.View;
        var hide = old.HideAsync();
        host.Tick();
        hide.GetResult();
        var active = Commit(panels.OpenAsync(menu)).View;
        var close = panels.CloseAllAsync();
        var result = panels.OpenAsync(delayed);
        var later = panels.OpenAsync(menu);
        var duplicate = old.CloseAsync();
        host.Tick();
        Assert.False(close.IsCompleted || result.IsCompleted || later.IsCompleted || duplicate.IsCompleted);
        loader.Delayed.SetResult(new MemoryResource(loader.Ready));
        host.Tick();
        close.GetResult();
        Assert.Same(result.GetResult().View, Assert.Single(panels.Children));
        Assert.True(result.GetResult().View.IsInteractive);
        host.Tick();
        duplicate.GetResult();
        Assert.True(later.GetResult().View.IsInteractive);
        Assert.Equal(1, active.Closes);
        Assert.Equal(1, hidden.Closes);
        Assert.Equal(1, hidden.Exits);
    }
}
