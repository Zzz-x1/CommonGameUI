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
    public async Task ModalClearCancelsQuestionsAndRestoresHudBeforeSlowResult()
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
        var close = modals.CloseAllAsync();
        var result = modals.OpenAsync(delayed);
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => queued.GetResult());
        close.GetResult();
        Assert.ThrowsAny<OperationCanceledException>(() => answer.GetResult());
        Assert.Equal(new IUINode?[] { null, null }, notifications);
        Assert.Null(modals.Current);
        Assert.True(hud.IsInteractive && hudDisplay.Interactive);
        Assert.Equal(activated + 1, hud.Activated);
        Assert.Equal(1, bottom.Activations);
        Assert.Equal(1, bottom.Closes);
        Assert.Equal(1, top.Closes);
        Assert.Equal(1, question.Closes);
        host.Tick();
        Assert.False(result.IsCompleted || hud.IsInteractive);
        loader.Delayed.SetResult(new MemoryResource(loader.Ready));
        host.Tick();
        var replacement = result.GetResult().View;
        Assert.Same(replacement, ui.InputOwner);
        Assert.True(replacement.IsInteractive && room.View.IsVisible && hud.IsVisible);
        Assert.False(hudDisplay.Interactive || room.View.IsInteractive);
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
    public async Task StackClearAndLaterPushUseFreshIdentityWithoutResumingCoveredPage()
    {
        await using var ui = await Create();
        var definition = new Window<Menu>("Menu");
        var original = Commit(stack.PushAsync(definition));
        var first = original.View;
        var second = Commit(stack.PushAsync(new Window<Other>("Second"))).View;
        var clear = stack.CloseAllAsync();
        var unrelated = panels.OpenAsync(menu);
        var push = stack.PushAsync(definition);
        host.Tick();
        clear.GetResult();
        Assert.Empty(stack.History);
        host.Tick();
        var replacement = push.GetResult();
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

    [Fact]
    public async Task CancelingALaterOpenLeavesTheClearCommittedAndReleasesLateAssets()
    {
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var first = Commit(panels.OpenAsync(menu)).View;
        var second = Commit(panels.OpenAsync(menu)).View;
        var close = panels.CloseAllAsync();
        var result = panels.OpenAsync(delayed, stop.Token);
        host.Tick();
        close.GetResult();
        Assert.Equal(1, first.Closes);
        Assert.Equal(1, second.Closes);
        host.Tick();
        Assert.False(result.IsCompleted);
        stop.Cancel();
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => result.GetResult());
        var late = new MemoryResource(loader.Ready);
        loader.Delayed.SetResult(late);
        host.Tick();
        Assert.Equal(1, late.Disposals);
        Assert.Empty(panels.Children);
    }

    [Fact]
    public async Task CancelingALaterOpenCannotStopAnExitInProgress()
    {
        await using var ui = await Create();
        var first = Commit(panels.OpenAsync(menu)).View;
        var second = Commit(panels.OpenAsync(menu)).View;
        var playback = new TaskCompletionSource<bool>();
        second.Transition = Transitions.Async(context => playback.Task.WaitAsync(context.CancellationToken));
        using var stop = new CancellationTokenSource();
        var clear = panels.CloseAllAsync();
        var result = panels.OpenAsync(menu, stop.Token);
        Assert.True(first.IsInteractive && second.IsInteractive);
        host.Tick();
        Assert.False(first.IsInteractive || second.IsInteractive || clear.IsCompleted);
        stop.Cancel();
        host.Tick();
        var stillClosing = !clear.IsCompleted && first.Closes + second.Closes == 0;
        playback.SetResult(true);
        host.Tick();
        host.Tick();
        Assert.True(stillClosing);
        Assert.ThrowsAny<OperationCanceledException>(() => result.GetResult());
        clear.GetResult();
        Assert.Equal(1, first.Closes);
        Assert.Equal(1, second.Closes);
        Assert.Empty(panels.Children);
    }

    [Fact]
    public async Task ShutdownStopsModalClearPlaybackAndReleasesTheWindowOnce()
    {
        var ui = await Create();
        var old = Commit(modals.OpenAsync(menu)).View;
        var display = (MemoryElement)old.Element!;
        var playback = new TaskCompletionSource<bool>();
        CancellationToken animation = default;
        old.Transition = Transitions.Async(context =>
        {
            animation = context.CancellationToken;
            return playback.Task;
        });
        var clear = modals.CloseAllAsync();
        host.Tick();
        var shutdown = ui.DisposeAsync();
        var stopping = animation.IsCancellationRequested && !clear.IsCompleted && !shutdown.IsCompleted;
        playback.SetResult(true);
        host.Pump();
        Assert.True(stopping);
        Assert.True(shutdown.IsCompleted);
        await shutdown;
        Assert.Throws<ObjectDisposedException>(clear.GetResult);
        Assert.Equal(1, old.Closes);
        Assert.Equal(1, display.Disposals);
    }

    [Fact]
    public async Task FailedResultLoadCannotRestoreClearedModal()
    {
        await using var ui = await Create();
        var old = Commit(modals.OpenAsync(menu)).View;
        var failure = new Exception("Failed result");
        loader.Ready.LoadFailure = failure;
        var clear = modals.CloseAllAsync();
        var result = modals.OpenAsync(menu);
        host.Tick();
        clear.GetResult();
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => result.GetResult()));
        Assert.Null(ui.InputOwner);
        Assert.Equal(1, old.Closes);
        Assert.True(hud.IsInteractive);
        Assert.Empty(modals.Children);
    }

    [Fact]
    public async Task APreCanceledResultDoesNotSaveMenusOrPendingInvitations()
    {
        await using var ui = await Create();
        var old = Commit(modals.OpenAsync(menu)).View;
        var pending = modals.EnqueueDialogAsync(invite);
        var clear = modals.CloseAllAsync();
        var canceled = modals.OpenAsync(menu, new CancellationToken(true));
        host.Tick();
        host.Tick();
        clear.GetResult();
        Assert.ThrowsAny<OperationCanceledException>(() => canceled.GetResult());
        Assert.ThrowsAny<OperationCanceledException>(() => pending.GetResult());
        Assert.Equal(1, old.Closes);
        Assert.Empty(modals.Children);
        Assert.True(hud.IsInteractive);
    }

    [Fact]
    public async Task InvitationsAfterTheClearWaitForTheEarlierOpen()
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
        host.Tick();
        var close = result.GetResult().CloseAsync();
        host.Tick();
        close.GetResult();
        host.Tick();
        Assert.IsType<Invite>(modals.Current);
        Assert.False(later.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedNativeInputWriteInTheSameCommitRollsBackEveryPanel(bool mixed)
    {
        await using var ui = await Create();
        CounterView? registered = null;
        if (mixed)
        {
            ui.Register(() => new CounterView(), "Registered");
            var open = panels.OpenAsync<CounterView>();
            host.Tick();
            registered = await open;
        }
        var first = Commit(panels.OpenAsync(menu)).View;
        var second = Commit(panels.OpenAsync(menu)).View;
        var error = new IOException("Input write failed");
        var display = new Failure { Error = error };
        var clear = panels.CloseAllAsync();
        var result = stack.PushAsync(new Window<Failure>("Failure", () => display));
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(clear.GetResult));
        Assert.Same(error, Assert.Throws<IOException>(() => result.GetResult()));
        Assert.True(first.IsInteractive && second.IsInteractive);
        Assert.True(((MemoryElement)first.Element!).Visible && ((MemoryElement)second.Element!).Visible);
        Assert.Equal(0, first.Closes + second.Closes);
        Assert.Equal(mixed ? 3 : 2, panels.Children.Count);
        if (registered != null) Assert.True(registered.IsInteractive && registered.IsVisible);
    }

    [Fact]
    public async Task DelayedFirstModalAndQueuedInvitationsCannotReappearAfterClear()
    {
        await using var ui = await Create();
        var opening = modals.OpenAsync(delayed);
        host.Tick();
        var waiting = modals.EnqueueDialogAsync(invite);
        var queued = modals.OpenAsync(menu);
        var clear = modals.CloseAllAsync();
        var result = modals.OpenAsync(menu);
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(() => opening.GetResult());
        Assert.ThrowsAny<OperationCanceledException>(() => waiting.GetResult());
        Assert.ThrowsAny<OperationCanceledException>(() => queued.GetResult());
        var late = new MemoryResource(loader.Ready);
        loader.Delayed.SetResult(late);
        host.Tick();
        clear.GetResult();
        Assert.Equal(1, late.Disposals);
        host.Tick();
        Assert.Same(result.GetResult().View, Assert.Single(modals.Children));
        Assert.True(result.GetResult().View.IsInteractive);
    }

    [Fact]
    public async Task HiddenAndVisiblePanelsCloseOnceAndLaterOpensProgressIndependently()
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
        close.GetResult();
        host.Tick();
        duplicate.GetResult();
        Assert.False(result.IsCompleted);
        Assert.True(later.GetResult().View.IsInteractive);
        loader.Delayed.SetResult(new MemoryResource(loader.Ready));
        host.Tick();
        Assert.True(result.GetResult().View.IsInteractive);
        Assert.Equal(2, panels.Children.Count);
        Assert.Equal(1, active.Closes);
        Assert.Equal(1, hidden.Closes);
        Assert.Equal(1, hidden.Exits);
    }

    [Fact]
    public async Task ASecondClearSupersedesOnlyTheInterveningOpen()
    {
        await using var ui = await Create();
        var old = Commit(panels.OpenAsync(menu)).View;
        var first = panels.CloseAllAsync();
        var intervening = panels.OpenAsync(delayed);
        var second = panels.CloseAllAsync();
        var result = panels.OpenAsync(menu);
        for (int i = 0; i < 4; i++)
            host.Tick();
        first.GetResult();
        Assert.ThrowsAny<OperationCanceledException>(() => intervening.GetResult());
        second.GetResult();
        Assert.Equal(1, old.Closes);
        Assert.Same(result.GetResult().View, Assert.Single(panels.Children));
    }
}
