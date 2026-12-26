using Xunit;

namespace UIFramework.Tests;

public sealed class RegisteredBulkCloseTests
{
    public enum Outcome { Success, Failure, Canceled }

    private sealed class PanelAssets : IUIResourceLoader
    {
        internal readonly TestHost Result = new();
        internal readonly TestHost Other = new();

        internal bool ResultRequested;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            if (resource != "Result") return Other.LoadAsync(resource, token);
            ResultRequested = true;
            return Result.LoadAsync(resource, token);
        }
    }

    private sealed class Screen : CounterView
    {
        internal Action? Leaving;
        internal int ExitNotifications;
        internal Task? Cleanup;

        protected override Task OnDisposeAsync()
        {
            return Cleanup ?? base.OnDisposeAsync();
        }

        protected override void OnExited(LifecycleContext context)
        {
            base.OnExited(context);
            ExitNotifications++;
            Leaving?.Invoke();
        }
    }

    private sealed class Result : CounterView
    {
    }

    private sealed class Notice : CounterView
    {
    }

    private sealed class Typed : WindowView
    {
        internal int Closed;

        protected override void OnClose()
        {
            Closed++;
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost resources = new();
    private readonly PanelContainerNode panels = new();
    private readonly StackContainerNode stack = new();
    private readonly ModalContainerNode modals = new();

    private async Task<UIContext> Create(IUIResourceLoader? loader = null)
    {
        host.FocusHost = resources;
        var ui = new UIContext(host, loader ?? resources, host);
        ui.Register(() => new Screen(), "Menu", WindowInstanceMode.Multiple);
        ui.Register(() => new Result(), "Result");
        ui.Register(() => new Notice(), "Notice");
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        await stack.AttachAsync(ui.Root, "Stack", new MemoryElement());
        await modals.AttachAsync(ui.Root, "Modals", new MemoryElement());
        return ui;
    }

    private T Commit<T>(Task<T> opening)
    {
        host.Tick();
        Assert.True(opening.IsCompleted);
        return opening.GetAwaiter().GetResult();
    }

    private void AdvanceFrames()
    {
        for (int i = 0; i < 4; i++)
            host.Tick();
    }

    [Fact]
    public async Task VisibleAndHiddenPanelsAndTheirWaitersObserveOneClear()
    {
        await using var ui = await Create();
        var first = Commit(panels.OpenAsync<Screen>());
        var second = Commit(panels.OpenAsync<Screen>());
        var hidden = Commit(panels.OpenAsync<Screen>());
        var hide = hidden.HideAsync();
        host.Tick();
        hide.GetResult();
        var waiting = first.WaitForCloseAsync();
        var observed = new List<bool>();
        first.Leaving = second.Leaving = () => observed.Add(!panels.TryGet<Screen>(out _));
        var close = panels.CloseAllAsync();
        var opening = panels.OpenAsync<Result>();
        host.Tick();
        close.GetResult();
        Assert.True(waiting.IsCompletedSuccessfully);
        Assert.Equal(new[] { true, true }, observed);
        Assert.Equal(1, first.Exited);
        Assert.Equal(1, second.Exited);
        Assert.Equal(1, hidden.Exited);
        var replacement = Commit(opening);
        Assert.Same(replacement, Assert.Single(panels.Children));
        Assert.True(replacement.IsInteractive);
        var finish = panels.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        Assert.Empty(panels.Children);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task StackClearsAnExistingSingleBeforePushingItAgain()
    {
        await using var ui = await Create();
        var root = Commit(stack.PushAsync<Result>());
        var first = Commit(stack.PushAsync<Screen>());
        var top = Commit(stack.PushAsync<Screen>());
        var close = stack.CloseAllAsync();
        var opening = stack.PushAsync<Result>();
        host.Tick();
        close.GetResult();
        Assert.Empty(stack.History);
        var replacement = Commit(opening);
        Assert.NotSame(root, replacement);
        Assert.Same(replacement, Assert.Single(stack.History));
        Assert.True(replacement.IsInteractive);
        Assert.Equal(1, root.Activated);
        Assert.Equal(1, first.Activated);
        Assert.Equal(1, top.Exited);
        Assert.Same(replacement.Element, resources.Focus);
        var finish = stack.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        Assert.Empty(stack.History);
        Assert.Null(resources.Focus);
    }

    [Fact]
    public async Task EmptyModalClearAllowsLaterRegisteredOpen()
    {
        await using var ui = await Create();
        var clear = modals.CloseAllAsync();
        var opening = modals.OpenAsync<Result>();
        AdvanceFrames();
        clear.GetResult();
        Assert.True(opening.IsCompletedSuccessfully);
        Assert.Same(await opening, ui.InputOwner);
        Assert.True(Assert.Single(modals.Children).IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearedModalCanOpenWithTheOtherApiInTheSameIntake(bool typedFirst)
    {
        await using var ui = await Create();
        if (typedFirst)
        {
            var menu = modals.OpenAsync(new Window<Typed>("Menu"));
            host.Tick();
            menu.GetResult();
        }
        else Commit(modals.OpenAsync<Screen>());
        var previous = Assert.Single(modals.Children);
        var clear = modals.CloseAllAsync();
        Task next = typedFirst ? modals.OpenAsync<Result>() : modals.OpenAsync(new Window<Typed>("Result")).AsTask();
        AdvanceFrames();
        clear.GetResult();
        Assert.True(next.IsCompletedSuccessfully);
        Assert.Equal(NodeState.Disposed, previous.State);
        var current = Assert.Single(modals.Children);
        Assert.Same(current, ui.InputOwner);
        Assert.True(current.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SecondModalClearCancelsOnlyTheInterveningOpenAcrossApis(bool typedFirst, bool populated)
    {
        await using var ui = await Create();
        Task Open(bool typed)
        {
            return typed ? modals.OpenAsync(new Window<Typed>("Result")).AsTask() : modals.OpenAsync<Result>();
        }

        if (populated)
        {
            var initial = Open(typedFirst);
            host.Tick();
            Assert.True(initial.IsCompletedSuccessfully);
        }
        var first = modals.CloseAllAsync();
        var intervening = Open(!typedFirst);
        var second = modals.CloseAllAsync();
        var final = Open(typedFirst);
        AdvanceFrames();
        first.GetResult();
        second.GetResult();
        Assert.True(intervening.IsCanceled);
        Assert.True(final.IsCompletedSuccessfully);
        var current = Assert.Single(modals.Children);
        Assert.Same(current, ui.InputOwner);
        Assert.True(current.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task ModalClearRestoresFocusAndCancelsTheQuestionBeforeTheNextOpen()
    {
        await using var ui = await Create();
        ui.Register(() => new BoolDialog(), "Question");
        var background = Commit(stack.PushAsync<Result>());
        var original = new MemoryFocus(background.Element!);
        resources.Focus = original;
        var first = Commit(modals.OpenAsync<Screen>());
        var question = modals.ShowDialogAsync<BoolDialog, bool>();
        host.Tick();
        var top = Commit(modals.OpenAsync<Screen>());
        var oldActivations = background.Activated;
        var close = modals.CloseAllAsync();
        var opening = modals.OpenAsync<Result>();
        host.Tick();
        close.GetResult();
        Assert.True(question.IsCanceled);
        Assert.Equal(1, top.Exited);
        Assert.Equal(1, first.Activated);
        Assert.Equal(oldActivations + 1, background.Activated);
        Assert.Null(ui.InputOwner);
        Assert.Same(original, resources.Focus);
        var replacement = Commit(opening);
        Assert.Same(replacement, ui.InputOwner);
        Assert.Same(replacement.Element, resources.Focus);
        Assert.True(replacement.IsInteractive);
        var finish = modals.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        Assert.Null(ui.InputOwner);
        Assert.Same(original, resources.Focus);
        Assert.True(background.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task AFailedPushDoesNotRestoreAClearedStack()
    {
        await using var ui = await Create();
        var page = Commit(stack.PushAsync<Screen>());
        var failure = resources.LoadFailure = new IOException("Missing result");
        var clear = stack.CloseAllAsync();
        var push = stack.PushAsync<Result>();
        host.Tick();
        clear.GetResult();
        host.Tick();
        Assert.Same(failure, push.Exception!.InnerException);
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Equal(1, page.Exited);
        Assert.Empty(stack.History);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAndQueuedOpeningsAreCanceledBeforeClear(bool mixed)
    {
        await using var ui = await Create();
        var screen = Commit(panels.OpenAsync<Screen>());
        resources.LoadGate = new();
        var pending = panels.OpenAsync<Result>();
        var typed = mixed ? panels.OpenAsync(new Window<Typed>("Typed")) : null;
        host.Tick();
        var queued = panels.OpenAsync<Screen>();
        var clear = panels.CloseAllAsync();
        host.Tick();
        resources.LoadGate.SetResult(true);
        AdvanceFrames();
        Assert.True(pending.IsCanceled && queued.IsCanceled);
        if (typed != null) Assert.ThrowsAny<OperationCanceledException>(() => typed.GetResult());
        clear.GetResult();
        Assert.Equal(1, screen.Exited);
        Assert.Empty(panels.Children);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task ConsecutiveClearsLeaveTheLaterTypedWindowAlone()
    {
        await using var ui = await Create();
        var menu = Commit(panels.OpenAsync<Screen>());
        var first = panels.CloseAllAsync();
        var second = panels.CloseAllAsync();
        var opening = panels.OpenAsync(new Window<Typed>("Result"));
        host.Tick();
        first.GetResult();
        host.Tick();
        host.Tick();
        second.GetResult();
        Assert.Same(opening.GetResult().View, Assert.Single(panels.Children));
        Assert.Equal(1, menu.ExitNotifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearSupersedesEarlierLoadingOpenAndIgnoresLaterOpenAcrossApis(bool typedResult)
    {
        await using var ui = await Create();
        var definition = new Window<Typed>("Typed");
        resources.LoadGate = new();
        var pendingTyped = typedResult ? null : panels.OpenAsync(definition);
        var pendingRegistered = typedResult ? panels.OpenAsync<Screen>() : null;
        host.Tick();
        var clear = panels.CloseAllAsync();
        var typed = typedResult ? panels.OpenAsync(definition) : null;
        var registered = typedResult ? null : panels.OpenAsync<Result>();
        host.Tick();
        host.Tick();
        var clearedBeforeLoad = clear.IsCompleted;
        resources.LoadGate.SetResult(true);
        AdvanceFrames();
        Assert.True(clearedBeforeLoad);
        if (typedResult) Assert.True(pendingRegistered!.IsCanceled);
        else Assert.ThrowsAny<OperationCanceledException>(() => pendingTyped!.GetResult());
        clear.GetResult();
        var replacement = Assert.Single(panels.Children);
        if (typedResult) Assert.Same(typed!.GetResult().View, replacement);
        else Assert.Same(await registered!, replacement);
        Assert.True(replacement.IsInteractive);
        Assert.Empty(host.Errors);
    }

    private (Task Result, Task Notice) OpenResultAndNotice(bool noticeFirst, CancellationToken token = default)
    {
        var result = new Window<Typed>("Result");
        if (noticeFirst)
        {
            var notice = panels.OpenAsync<Notice>();
            return (panels.OpenAsync(result, token).AsTask(), notice);
        }
        return (panels.OpenAsync(result, token).AsTask(), panels.OpenAsync<Notice>());
    }

    [Theory]
    [InlineData(true, Outcome.Success, false)]
    [InlineData(false, Outcome.Success, false)]
    [InlineData(true, Outcome.Failure, false)]
    [InlineData(false, Outcome.Failure, false)]
    [InlineData(true, Outcome.Canceled, false)]
    [InlineData(false, Outcome.Canceled, false)]
    [InlineData(true, Outcome.Success, true)]
    [InlineData(false, Outcome.Success, true)]
    [InlineData(true, Outcome.Failure, true)]
    [InlineData(false, Outcome.Failure, true)]
    public async Task ClearResultAndNoticeHaveIndependentOutcomes(bool noticeFirst, Outcome outcome, bool failNotice)
    {
        var assets = new PanelAssets();
        await using var ui = await Create(assets);
        var menu = Commit(panels.OpenAsync<Screen>());
        using var stop = new CancellationTokenSource();
        assets.Result.LoadGate = new();
        if (outcome == Outcome.Failure) assets.Result.LoadFailure = new IOException("Missing result");
        if (failNotice) assets.Other.LoadFailure = new IOException("Missing notice");

        var clear = panels.CloseAllAsync();
        var (result, notice) = OpenResultAndNotice(noticeFirst, stop.Token);
        AdvanceFrames();
        var clearFinishedDuringLoad = clear.IsCompleted && menu.State == NodeState.Disposed;
        var resultPending = assets.ResultRequested && !result.IsCompleted;
        var noticeSettled = notice.IsCompleted;
        if (outcome == Outcome.Canceled)
        {
            stop.Cancel();
            AdvanceFrames();
        }
        assets.Result.LoadGate.SetResult(true);
        AdvanceFrames();

        Assert.True(clearFinishedDuringLoad);
        Assert.True(resultPending);
        Assert.True(noticeSettled);
        clear.GetResult();
        Assert.Equal(1, menu.ExitNotifications);
        if (outcome == Outcome.Failure) Assert.Same(assets.Result.LoadFailure, result.Exception!.InnerException);
        else if (outcome == Outcome.Canceled) Assert.True(result.IsCanceled);
        else Assert.True(result.IsCompletedSuccessfully);
        if (failNotice) Assert.Same(assets.Other.LoadFailure, notice.Exception!.InnerException);
        else Assert.True(notice.IsCompletedSuccessfully);
        var remaining = panels.Children;
        Assert.Equal((outcome == Outcome.Success ? 1 : 0) + (failNotice ? 0 : 1), remaining.Count);
        Assert.Equal(outcome == Outcome.Success, remaining.Any(view => view.Name == "Result"));
        Assert.Equal(!failNotice, remaining.Any(view => view.Name == "Notice"));
        Assert.All(remaining, view => Assert.True(view.IsInteractive));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClearCutsOffEarlierOpensAndKeepsBothLaterWindows(bool noticeFirst)
    {
        await using var ui = await Create();
        var menu = Commit(panels.OpenAsync<Screen>());
        var earlierTyped = panels.OpenAsync(new Window<Typed>("Inventory"));
        var earlierRegistered = panels.OpenAsync<Screen>();
        var clear = panels.CloseAllAsync();
        var (result, notice) = OpenResultAndNotice(noticeFirst);
        Assert.False(earlierTyped.IsCompleted || earlierRegistered.IsCompleted || clear.IsCompleted);
        Assert.True(menu.IsInteractive);
        Assert.Same(menu, Assert.Single(panels.Children));
        AdvanceFrames();
        Assert.ThrowsAny<OperationCanceledException>(() => earlierTyped.GetResult());
        Assert.True(earlierRegistered.IsCanceled);
        clear.GetResult();
        Assert.Equal(1, menu.ExitNotifications);
        Assert.True(result.IsCompletedSuccessfully && notice.IsCompletedSuccessfully);
        Assert.Equal(new[] { "Notice", "Result" }, panels.Children.Select(child => child.Name).Order());
        Assert.All(panels.Children, view => Assert.True(view.IsInteractive));
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedClearCommitsOrRestoresBothKindsOfWindowTogether(bool failExit)
    {
        await using var ui = await Create();
        var registered = Commit(panels.OpenAsync<Screen>());
        var first = panels.OpenAsync(new Window<Typed>("Menu"));
        host.Tick();
        var typed = first.GetResult().View;
        var exit = new TaskCompletionSource<bool>();
        registered.ExitPreparation = exit.Task;
        var clear = panels.CloseAllAsync();
        var later = panels.OpenAsync<Result>();
        host.Tick();
        var waiting = !clear.IsCompleted && typed.IsVisible && registered.IsVisible &&
            typed.Closed == 0 && registered.ExitNotifications == 0;
        var failure = new IOException("Exit failed");
        if (failExit) exit.SetException(failure);
        else exit.SetResult(true);
        AdvanceFrames();

        Assert.True(waiting);
        Assert.True(later.IsCompletedSuccessfully);
        Assert.True((await later).IsInteractive);
        if (!failExit)
        {
            clear.GetResult();
            Assert.Equal(1, registered.ExitNotifications);
            Assert.Equal(1, typed.Closed);
            Assert.Single(panels.Children);
        }
        else
        {
            Assert.Same(failure, Assert.Throws<IOException>(clear.GetResult));
            Assert.True(registered.IsInteractive && typed.IsInteractive);
            Assert.Equal(0, registered.ExitNotifications + typed.Closed);
            Assert.Equal(3, panels.Children.Count);
        }
    }

    [Fact]
    public async Task MixedClearRollsBackSurvivorsWhenTypedMenuIsDestroyedDuringRegisteredExit()
    {
        await using var ui = await Create();
        var registered = Commit(panels.OpenAsync<Screen>());
        var opening = panels.OpenAsync(new Window<Typed>("Menu"));
        host.Tick();
        var typed = opening.GetResult().View;
        var display = Assert.IsType<MemoryElement>(typed.Element);
        var exit = new TaskCompletionSource<bool>();
        registered.ExitPreparation = exit.Task;
        var clear = panels.CloseAllAsync();
        var later = panels.OpenAsync<Result>();
        host.Tick();
        var destroyed = typed.DestroyAsync();
        host.Tick();
        host.Tick();
        exit.SetResult(true);
        AdvanceFrames();
        destroyed.GetResult();
        Assert.Throws<ObjectDisposedException>(clear.GetResult);
        Assert.Equal(0, registered.ExitNotifications);
        Assert.True(registered.IsInteractive);
        Assert.Equal(1, typed.Closed);
        Assert.Equal(1, display.Disposals);
        Assert.True(later.IsCompletedSuccessfully);
        Assert.True((await later).IsInteractive);
        Assert.Equal(2, panels.Children.Count);
        Assert.DoesNotContain(host.Errors, error => error is NullReferenceException);
    }

    [Fact]
    public async Task MixedClearReleasesEveryTargetAndReportsBothCleanupFailures()
    {
        await using var ui = await Create();
        var hidden = Commit(panels.OpenAsync<Screen>());
        var hide = hidden.HideAsync();
        host.Tick();
        hide.GetResult();
        var active = Commit(panels.OpenAsync<Screen>());
        var opening = panels.OpenAsync(new Window<Typed>("Inventory"));
        host.Tick();
        var typed = opening.GetResult().View;
        var registeredFailure = active.DisposeFailure = new IOException("Menu cleanup failed");
        var typedFailure = ((MemoryElement)typed.Element!).DisposeFailure = new IOException("Inventory cleanup failed");
        var clear = panels.CloseAllAsync();
        AdvanceFrames();
        var error = Assert.Throws<IOException>(clear.GetResult);
        Assert.Contains(error, new[] { registeredFailure, typedFailure });
        Assert.Same(error == registeredFailure ? typedFailure : registeredFailure,
            Assert.Single(UIFailure.GetSecondaryExceptions(error)));
        Assert.Empty(panels.Children);
        Assert.Equal(1, typed.Closed);
        Assert.All(resources.Loaded, display => Assert.Equal(1, display.Disposals));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyClearWaitsForItsCleanupAndReportsItsFailure(bool typedMenu)
    {
        await using var ui = await Create();
        var error = new IOException("Menu cleanup failed");
        var cleanup = new TaskCompletionSource<bool>();
        var definition = new Window<Typed>("Typed");
        if (typedMenu)
        {
            var opening = panels.OpenAsync(definition);
            host.Tick();
            ((MemoryElement)opening.GetResult().View.Element!).DisposeFailure = error;
        }
        else Commit(panels.OpenAsync<Screen>()).Cleanup = cleanup.Task;
        var clear = panels.CloseAllAsync();
        Task next = typedMenu ? panels.OpenAsync<Result>() : panels.OpenAsync(definition).AsTask();
        AdvanceFrames();
        var earlyOpen = !clear.IsCompleted && next.IsCompletedSuccessfully;
        if (!typedMenu) cleanup.SetException(error);
        AdvanceFrames();
        Assert.Same(error, Assert.Throws<IOException>(clear.GetResult));
        Assert.True(next.IsCompletedSuccessfully);
        if (!typedMenu) Assert.True(earlyOpen);
        Assert.True(Assert.Single(panels.Children).IsInteractive);
    }
}
