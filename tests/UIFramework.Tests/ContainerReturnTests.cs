using UIFramework;
using Xunit;

namespace UIFramework.Tests;

public class ContainerReturnTests
{
    [Fact]
    public Task CloseCurrentModalReturnsOneLevelAndRejectsEmptyContainer() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui;
        var modals = await Attach<ModalContainerNode>(ui);
        var first = await modals.OpenAsync<CounterView>();
        var second = await modals.OpenAsync<CounterView>();
        await modals.CloseCurrentAsync(playAnimation: false);
        Assert.Same(first, modals.Current);
        Assert.True(first.IsInteractive);
        Assert.Equal(NodeState.Disposed, second.State);
        await modals.CloseCurrentAsync(playAnimation: false);
        Assert.Null(modals.Current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => modals.CloseCurrentAsync(playAnimation: true));
    });

    private static (UIContext UI, TestHost Host) Create()
    {
        var host = new TestHost(); var ui = new UIContext(host, host, host);
        ui.Register<CounterView>(() => new CounterView(), "modal", windowMode: WindowInstanceMode.Multiple); ui.Register<BoolDialog>(() => new BoolDialog());
        return (ui, host);
    }
    private static async Task<T> Attach<T>(UIContext ui) where T : UINode, new()
    { var node = new T(); await node.AttachAsync(ui.Root, typeof(T).Name, new MemoryElement()); return node; }

    private sealed class Backdrop : MemoryElement, IUIBackdrop
    {
        public int Hides;
        public Task ShowAsync(bool playAnimation, CancellationToken token) { Visible = true; return Task.CompletedTask; }
        public Task HideAsync(bool playAnimation, CancellationToken token) { Hides++; Visible = false; return Task.CompletedTask; }
        public void Restore(bool visible) => Visible = visible;
    }
    private sealed class Backdrops : IUIBackdropFactory
    {
        public readonly List<Backdrop> Created = new();
        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> request, CancellationToken token)
        { var backdrop = new Backdrop(); Created.Add(backdrop); return Task.FromResult<IUIBackdrop>(backdrop); }
    }
    private sealed class GatedDispose : NodeLifecycle
    {
        public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Task DisposeAsync(IUINode node) { Started.TrySetResult(true); return Gate.Task; }
    }
    private sealed class ExitGate : IUITransition, IUITransitionRun
    {
        public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TransitionContext? Context;
        public IUITransitionRun Create(TransitionContext context) { Context = context; return this; }
        public Task PlayAsync(CancellationToken token) { Started.TrySetResult(true); return Task.Delay(Timeout.Infinite, token); }
        public void Restore() { }
    }

    [Theory]
    [InlineData(ModalBackdropMode.Shared)]
    [InlineData(ModalBackdropMode.PerModal)]
    public Task DestroyingAnIntermediateModalCancelsThePreparedBatch(ModalBackdropMode mode) => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui;
        var modals = await Attach<ModalContainerNode>(ui);
        var backdrops = new Backdrops();
        modals.ConfigureBackdrop(backdrops, mode);
        var target = await modals.OpenAsync<CounterView>();
        var middle = await modals.OpenAsync<CounterView>();
        var top = await modals.OpenAsync<CounterView>();
        var gate = new ExitGate();
        top.Transition = gate;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var returning = modals.CloseToAsync(target, cancellationToken: timeout.Token);
        await gate.Started.Task.WaitAsync(timeout.Token);
        Assert.Same(top, modals.Current);
        await middle.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returning);
        Assert.False(timeout.IsCancellationRequested);
        Assert.Same(top, ui.InputOwner);
        Assert.True(top.IsVisible && top.IsInteractive);
        Assert.False(target.IsInteractive);
        Assert.True(modals.CurrentBackdrop is Backdrop { Visible: true });
        await modals.CloseToAsync(target, playAnimation: false);
        await modals.CloseCurrentAsync(playAnimation: false);
        Assert.All(backdrops.Created, backdrop => Assert.Equal(1, backdrop.Disposals));
    });

    [Fact]
    public Task QueuedPopToCancelsOnlyWhenItsLiveTargetWasExternallyDestroyed()
    {
        return FrameTest.Run(async () =>
        {
            var (ui, _) = Create();
            await using var scope = ui;
            var stack = await Attach<StackContainerNode>(ui);
            var target = await stack.PushAsync<CounterView>();
            var top = await stack.PushAsync<CounterView>();
            var pending = stack.PopToAsync(target);
            await target.DisposeAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Same(top, stack.Current);
            await Assert.ThrowsAsync<InvalidOperationException>(() => stack.PopToAsync(target));

            var pop = stack.PopAsync(playAnimation: false);
            var expired = stack.PopToAsync(top);
            await pop;
            await Assert.ThrowsAsync<InvalidOperationException>(() => expired);
        });
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("destroyed")]
    [InlineData("disposing")]
    public Task PopToKeepsPlayingWhenAnIntermediatePageDisappears(string scenario)
    {
        return FrameTest.Run(async () =>
        {
            var (ui, host) = Create();
            await using var scope = ui;
            var stack = await Attach<StackContainerNode>(ui);
            var target = await stack.PushAsync<CounterView>();
            var middle = new ArgumentView();
            var record = new RecordingLifecycle();
            var disposal = new GatedDispose();
            middle.AddLifecycle(record);
            if (scenario == "disposing") middle.AddLifecycle(disposal);
            ui.Register(() => middle, "Details", cacheMode: NodeCacheMode.KeepAlive);
            await stack.PushAsync<ArgumentView>("Details");
            var top = await stack.PushAsync<CounterView>();
            record.Events.Clear();

            var end = new TaskCompletionSource<bool>();
            int starts = 0;
            CancellationToken playback = default;
            top.Transition = Transitions.Async(context =>
            {
                starts++;
                playback = context.CancellationToken;
                return end.Task.WaitAsync(playback);
            });
            var returning = stack.PopToAsync(target);
            FrameTest.Tick();
            Assert.Equal(1, starts);
            var removed = scenario == "normal" ? Task.CompletedTask : middle.DisposeAsync().AsTask();
            try
            {
                Assert.False(playback.IsCancellationRequested);
                Assert.False(returning.IsCompleted);
                Assert.Same(top, stack.Current);
                Assert.False(top.IsInteractive);
                end.SetResult(true);
                await returning.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.Same(target, Assert.Single(stack.History));
                Assert.True(target.IsInteractive);
                Assert.Equal(1, starts);
                Assert.False(playback.IsCancellationRequested);
                Assert.Equal(1, top.Exited);
                Assert.Equal(1, host.Loaded[2].Disposals);
                Assert.Equal(scenario == "normal", middle.IsCached);
            }
            finally
            {
                disposal.Gate.TrySetResult(true);
                await removed;
            }
            if (scenario != "normal")
            {
                Assert.Equal(new[] { "dispose" }, record.Events);
                Assert.Equal(1, host.Loaded[1].Disposals);
            }
        });
    }

    [Theory]
    [InlineData("middle")]
    [InlineData("source")]
    [InlineData("target")]
    [InlineData("rollback")]
    public Task PopToValidatesTheSurvivingStackBeforePublishingTheBatch(string scenario)
    {
        return FrameTest.Run(async () =>
        {
            var (ui, _) = Create();
            await using var scope = ui;
            var stack = await Attach<StackContainerNode>(ui);
            var target = await stack.PushAsync<CounterView>();
            var middle = await stack.PushAsync<CounterView>();
            var top = await stack.PushAsync<CounterView>();
            var other = new StackContainerNode();
            await other.AttachAsync(ui.Root, "Other");
            var lost = scenario switch { "source" => top, "target" => target, _ => middle };
            var error = new IOException("Failed input write");
            other.DefaultTransition = Transitions.Async(async context =>
            {
                await lost.DisposeAsync();
                ((MemoryElement)lost.Element!).EnableFailure = new IOException("Enabled expired page");
                if (scenario == "rollback") ((MemoryElement)context.Node.Element!).EnableFailure = error;
            });
            var returning = stack.PopToAsync(target);
            var opening = other.PushAsync<CounterView>();
            if (scenario == "rollback")
            {
                Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => opening));
                Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => returning));
                Assert.Equal(new[] { target, top }, stack.History);
                Assert.True(top.IsInteractive);
                Assert.Null(other.Current);
                return;
            }
            await opening;
            if (scenario == "target")
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returning);
                Assert.Equal(new[] { middle, top }, stack.History);
                Assert.True(top.IsInteractive);
                return;
            }
            await returning.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Same(target, Assert.Single(stack.History));
            Assert.True(target.IsInteractive);
        });
    }

    [Theory]
    [InlineData("source")]
    [InlineData("sourceAndMiddle")]
    [InlineData("sourceThenCancel")]
    [InlineData("target")]
    [InlineData("stack")]
    [InlineData("cancel")]
    public Task PopToPreservesOriginalDestinationWhenPlaybackIsInterrupted(string reason)
    {
        return FrameTest.Run(async () =>
        {
            var (ui, host) = Create();
            await using var scope = ui;
            var stack = await Attach<StackContainerNode>(ui);
            var target = await stack.PushAsync<CounterView>();
            var middle = await stack.PushAsync<CounterView>();
            var top = await stack.PushAsync<CounterView>();
            var gate = new ExitGate();
            top.Transition = gate;
            middle.Transition = new FailureTransition(new IOException("Unexpected second playback"));
            using var cancel = new CancellationTokenSource();
            var returning = stack.PopToAsync(target, cancellationToken: cancel.Token);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            if (reason == "sourceAndMiddle") await middle.DisposeAsync();
            var sourceLost = reason is "source" or "sourceAndMiddle" or "sourceThenCancel";
            var disposal = reason switch
            {
                "target" => target.DisposeAsync(),
                "stack" => stack.DisposeAsync(),
                _ when sourceLost => top.DisposeAsync(),
                _ => default
            };
            if (reason is "cancel" or "sourceThenCancel") cancel.Cancel();
            await disposal;
            if (reason is "source" or "sourceAndMiddle")
            {
                await returning;
                Assert.Same(target, Assert.Single(stack.History));
                Assert.True(target.IsInteractive);
                Assert.Empty(host.Errors);
                return;
            }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returning);
            Assert.Empty(host.Errors);
            if (reason == "stack") return;
            Assert.Same(sourceLost ? middle : top, stack.Current);
            Assert.True(stack.Current!.IsInteractive);
        });
    }

    [Theory]
    [InlineData(ModalBackdropMode.Shared)]
    [InlineData(ModalBackdropMode.PerModal)]
    public Task ModalReturnKeepsTargetWithoutActivatingOrAnimatingIntermediateModal(ModalBackdropMode mode) => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); await using var scope = ui;
        var modals = await Attach<ModalContainerNode>(ui); var backdrops = new Backdrops(); modals.ConfigureBackdrop(backdrops, mode);
        var target = await modals.OpenAsync<CounterView>();
        var focus = new MemoryFocus(target.Element!); host.Focus = focus;
        var middle = await modals.OpenAsync<CounterView>();
        var top = await modals.OpenAsync<CounterView>();
        var middleState = middle.TransitionState; var targetState = target.TransitionState;
        await modals.CloseToAsync(target, playAnimation: false);
        Assert.Same(target, modals.Current); Assert.Same(target, ui.InputOwner); Assert.True(target.IsInteractive);
        Assert.Same(focus, host.Focus); Assert.Equal(NodeState.Disposed, middle.State); Assert.Equal(NodeState.Disposed, top.State);
        Assert.Equal(0, middle.Exited); Assert.Equal(1, top.Exited); Assert.Same(middleState, middle.TransitionState); Assert.Same(targetState, target.TransitionState);
        Assert.Equal(1, middle.Activated); Assert.Equal(2, target.Activated);
        Assert.Same(target, top.TransitionState!.Context.Target); Assert.Equal(LifecycleReason.Return, top.TransitionState.Context.Reason);
        Assert.Equal(TransitionPhase.Exit, top.TransitionState.Context.Phase);
        Assert.True(backdrops.Created[0].Visible); Assert.Equal(0, backdrops.Created[0].Disposals);
        if (mode == ModalBackdropMode.PerModal)
        {
            Assert.All(backdrops.Created.Skip(1), b => { Assert.False(b.Visible); Assert.Equal(1, b.Disposals); });
            Assert.Equal(0, backdrops.Created[1].Hides); Assert.Equal(1, backdrops.Created[2].Hides);
        }
        else Assert.Single(backdrops.Created);
        Assert.Equal(0, host.Resources[0].Disposals); Assert.Equal(0, host.Loaded[0].Disposals);
        Assert.All(host.Loaded.Skip(1), e => Assert.Equal(1, e.Disposals));
    });

    [Fact] public Task InvalidModalTargetsDoNotChangeHistory() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui;
        var modals = await Attach<ModalContainerNode>(ui); var other = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>(); var top = await modals.OpenAsync<CounterView>();
        await Assert.ThrowsAsync<ArgumentNullException>(() => modals.CloseToAsync((IUINode)null!));
        await modals.CloseToAsync(top);
        await Assert.ThrowsAsync<InvalidOperationException>(() => modals.CloseToAsync(other));
        await Assert.ThrowsAsync<InvalidOperationException>(() => other.CloseToAsync(target));
        Assert.Same(top, modals.Current); Assert.Equal(2, modals.Children.Count); Assert.True(top.IsInteractive);
    });

    [Fact] public Task CancelBeforeModalCommitRestoresOriginalHistoryAndBackdrop() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui;
        var modals = await Attach<ModalContainerNode>(ui); var backdrops = new Backdrops(); modals.ConfigureBackdrop(backdrops);
        var target = await modals.OpenAsync<CounterView>(); var middle = await modals.OpenAsync<CounterView>(); var top = await modals.OpenAsync<CounterView>();
        var gate = new ExitGate(); top.Transition = gate; using var cancellation = new CancellationTokenSource();
        var closing = modals.CloseToAsync(target, cancellationToken: cancellation.Token);
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(middle.IsVisible); Assert.True(target.IsVisible); Assert.False(middle.IsActive);
        using var queuedCancellation = new CancellationTokenSource();
        var queuedClose = top.CloseAsync(cancellationToken: queuedCancellation.Token); Assert.False(queuedClose.IsCompleted);
        queuedCancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await queuedClose);
        cancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closing);
        Assert.Same(top, modals.Current); Assert.Same(top, ui.InputOwner); Assert.True(top.IsVisible && top.IsInteractive);
        Assert.Equal(3, modals.Children.Count); Assert.Equal(NodeState.Ready, middle.State); Assert.True(backdrops.Created[0].Visible);
        Assert.True(middle.IsVisible);
        Assert.False(target.IsActive); Assert.False(middle.IsActive); top.Transition = Transitions.None;
        await modals.CloseToAsync(target); Assert.Same(target, modals.Current);
    });

    [Fact] public Task CleanupFailuresKeepCommittedTargetAndStillDisposeEveryRemovedModal() => FrameTest.Run(async () =>
    {
        var (ui, host) = Create(); await using var scope = ui; var modals = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>(); var middle = await modals.OpenAsync<CounterView>(); var top = await modals.OpenAsync<CounterView>();
        var first = new IOException("top cleanup"); var second = new IOException("middle cleanup");
        top.DisposeFailure = first; middle.DisposeFailure = second;
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => modals.CloseToAsync(target)));
        Assert.Contains(second, UIFailure.GetSecondaryExceptions(first)); Assert.Contains(second, host.Errors);
        Assert.Same(target, modals.Current); Assert.True(target.IsInteractive); Assert.Single(modals.Children);
        Assert.Equal(NodeState.Disposed, top.State); Assert.Equal(NodeState.Disposed, middle.State);
        Assert.All(host.Loaded.Skip(1), e => Assert.Equal(1, e.Disposals));
    });

    [Fact] public Task UncompletedCoveredDialogReturnsCancellationAfterBatchCleanup() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var modals = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>();
        var result = modals.ShowDialogAsync<BoolDialog, bool>();
        FrameTest.Tick();
        var dialog = modals.Current!;
        await modals.OpenAsync<CounterView>(); await modals.CloseToAsync(target);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        Assert.Equal(NodeState.Disposed, dialog.State); Assert.Same(target, modals.Current);
    });

    [Fact] public Task CompletedDialogJoinsBatchCloseAndWaitsForCleanup() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var modals = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>(); await modals.OpenAsync<CounterView>();
        var disposal = new GatedDispose(); ui.Register(() => { var node = new ResultDialog(); node.AddLifecycle(disposal); return node; }, windowMode: WindowInstanceMode.Multiple);
        var result = modals.ShowDialogAsync<ResultDialog, bool>();
        FrameTest.Tick();
        var dialog = (ResultDialog)modals.Current!;
        dialog.Complete(true); var close = modals.CloseToAsync(target, playAnimation: false);
        await disposal.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(result.IsCompleted);
        disposal.Gate.SetResult(true); await close; Assert.True(await result);
        Assert.Same(target, modals.Current); Assert.Equal(NodeState.Disposed, dialog.State);
    });
    public sealed class ResultDialog : DialogNode<bool> { }

    [Fact]
    public Task FailedExitRetiresSettledDialogAndRestoresPreviousOwner()
    {
        return FrameTest.Run(async () =>
        {
            var (ui, _) = Create();
            await using var scope = ui;
            var modals = await Attach<ModalContainerNode>(ui);
            var target = await modals.OpenAsync<CounterView>();
            var result = modals.ShowDialogAsync<BoolDialog, bool>();
            FrameTest.Tick();
            var dialog = Assert.IsType<BoolDialog>(modals.Current);
            var error = new IOException("exit failed");
            dialog.ExitFailure = error;
            dialog.Complete(true);
            Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => modals.CloseToAsync(target)));
            Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => result));
            Assert.Same(target, modals.Current);
            Assert.Same(target, ui.InputOwner);
            Assert.True(target.IsInteractive);
            Assert.Equal(NodeState.Disposed, dialog.State);
        });
    }

    [Fact] public Task DirectExternalCloseCancelsWaitingDialogWithoutDoubleClose() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var modals = await Attach<ModalContainerNode>(ui);
        var result = modals.ShowDialogAsync<BoolDialog, bool>();
        FrameTest.Tick();
        var dialog = modals.Current!;
        await dialog.CloseAsync(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        Assert.Null(modals.Current); Assert.Equal(NodeState.Disposed, dialog.State);
    });

    [Fact] public Task FailedExternalCloseRestoresUnansweredDialogAndAllowsLaterCompletion() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var modals = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>(); var result = modals.ShowDialogAsync<BoolDialog, bool>();
        FrameTest.Tick();
        var dialog = (BoolDialog)modals.Current!; var failure = new IOException("external close failed");
        dialog.ExitFailure = failure;
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => modals.CloseToAsync(target)));
        Assert.False(result.IsCompleted); Assert.True(dialog.IsInteractive);
        dialog.ExitFailure = null; dialog.Complete(false);
        Assert.False(await result); Assert.Same(target, modals.Current);
    });

    [Fact] public Task TargetNotificationFailureStillCleansAllRemovedModals() => FrameTest.Run(async () =>
    {
        var host = new TestHost(); await using var ui = new UIContext(host, host, host);
        var records = new List<RecordingLifecycle>();
        ui.Register(() => { var node = new CounterView(); var record = new RecordingLifecycle(); records.Add(record); node.AddLifecycle(record); return node; }, windowMode: WindowInstanceMode.Multiple);
        var modals = await Attach<ModalContainerNode>(ui);
        var target = await modals.OpenAsync<CounterView>(); var middle = await modals.OpenAsync<CounterView>(); var top = await modals.OpenAsync<CounterView>();
        records[1].Events.Clear(); var error = new IOException("target activation"); records[0].OnActive = _ => throw error;
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => modals.CloseToAsync(target)));
        Assert.Same(target, modals.Current); Assert.True(target.IsInteractive); Assert.Single(modals.Children);
        Assert.DoesNotContain("active", records[1].Events); Assert.Equal(NodeState.Disposed, top.State); Assert.Equal(NodeState.Disposed, middle.State);
        records[0].OnActive = null;
    });

    [Fact] public Task TabHideClearsSelectionRetainsInstancesAndCanReopenByName() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var tabs = await Attach<TabContainerNode>(ui);
        var first = new CounterView(); var other = new CounterView(); var display = new MemoryElement();
        await tabs.BindAsync("Map", first, display); await tabs.BindAsync("Journal", other);
        await tabs.SwitchAsync("Map"); await tabs.HideAsync(playAnimation: false);
        Assert.Null(tabs.Current); Assert.Null(tabs.CurrentName); Assert.False(first.IsVisible); Assert.False(first.IsActive);
        Assert.Equal(NodeState.Ready, first.State); Assert.Equal(0, display.Disposals); Assert.Equal(2, tabs.Items.Count);
        Assert.Equal(LifecycleReason.Hide, first.TransitionState!.Context.Reason); Assert.Null(first.TransitionState.Context.Target);
        await tabs.HideAsync();
        await tabs.SwitchAsync("Map"); Assert.Same(first, tabs.Current); Assert.Same(display, first.Element);
        Assert.Equal(1, first.Initialized); Assert.Equal(2, first.Entered); Assert.Equal(1, first.Exited);
    });

    [Fact] public Task TabHideCancellationPreservesSelectionButFailedAnimationAllowsHide() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var tabs = await Attach<TabContainerNode>(ui);
        var first = new CounterView(); await tabs.BindAsync("Map", first); await tabs.SwitchAsync("Map");
        var gate = new ExitGate(); first.Transition = gate; using var cancellation = new CancellationTokenSource();
        var hide = tabs.HideAsync(cancellationToken: cancellation.Token); await gate.Started.Task;
        cancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hide);
        Assert.Same(first, tabs.Current); Assert.True(first.IsInteractive);
        var failure = new IOException("hide animation"); first.Transition = new FailureTransition(failure);
        await tabs.HideAsync();
        Assert.Contains(failure, ((TestHost)ui.Log).Errors);
        Assert.Null(tabs.Current);
        Assert.False(first.IsVisible);
        first.Transition = Transitions.None;
        await tabs.SwitchAsync("Map");
        Assert.True(first.IsInteractive);
    });

    [Fact] public Task TabHideNotificationFailureDoesNotRestoreCommittedSelection() => FrameTest.Run(async () =>
    {
        var (ui, _) = Create(); await using var scope = ui; var tabs = await Attach<TabContainerNode>(ui);
        var page = new CounterView(); var events = new RecordingLifecycle(); page.AddLifecycle(events);
        await tabs.BindAsync("Tasks", page); await tabs.SwitchAsync("Tasks");
        var error = new IOException("hidden notification"); events.OnInactive = _ => throw error;
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => tabs.HideAsync()));
        Assert.Null(tabs.Current); Assert.False(page.IsVisible); Assert.Equal(NodeState.Ready, page.State);
        events.OnInactive = null; await tabs.SwitchAsync("Tasks"); Assert.Same(page, tabs.Current);
    });
}
