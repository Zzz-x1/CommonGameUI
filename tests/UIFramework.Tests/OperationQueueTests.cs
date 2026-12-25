using UIFramework;
using Xunit;

namespace UIFramework.Tests;

public sealed class OperationQueueTests
{
    private sealed class Gate : IUITransition, IUITransitionRun
    {
        public readonly TaskCompletionSource<bool> Started = new();
        public readonly TaskCompletionSource<bool> Finish = new();
        public Exception? Failure, RestoreFailure;
        public int Plays;
        public IUITransitionRun Create(TransitionContext context) => this;
        public async Task PlayAsync(CancellationToken token)
        { Plays++; Started.TrySetResult(true); await Finish.Task.WaitAsync(token); if (Failure != null) throw Failure; }
        public void Restore() { if (RestoreFailure != null) throw RestoreFailure; }
    }
    private class CallbackView : UINode
    {
        public Func<Task>? Enter, Initialize;
        protected override Task OnInitializeAsync(CancellationToken token) => Initialize?.Invoke() ?? Task.CompletedTask;
        protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token) => Enter?.Invoke() ?? Task.CompletedTask;
    }
    private sealed class AView : CallbackView { }
    private static UIContext Create() { var host = new TestHost(); return new(host, host, host); }
    private static async Task<T> Attach<T>(UINode parent) where T : UINode, new()
    { var node = new T(); await node.AttachAsync(parent, typeof(T).Name); return node; }

    [Fact]
    public Task PanelExitsProtectOnlyTheRunningOpeningAndRestoreInputOnCancellation() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "page", windowMode: WindowInstanceMode.Multiple);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var first = await panels.OpenAsync<CounterView>();
        var second = await panels.OpenAsync<CounterView>();
        var third = await panels.OpenAsync<CounterView>();
        var gate = new Gate();
        first.Transition = gate;
        var secondGate = new Gate();
        second.Transition = secondGate;
        var active = panels.HideAsync(first);
        using var hideToken = new CancellationTokenSource();
        using var closeToken = new CancellationTokenSource();
        var native = Assert.IsType<MemoryElement>(second.Element);
        var host = (TestHost)ui.Host;
        var focus = host.Focus = new MemoryFocus(native);
        Task? reentrant = null;
        native.Disabled = () =>
        {
            native.Disabled = null;
            host.ClearFocus();
            reentrant = panels.ShowAsync(second);
        };
        var hide = panels.HideAsync(second, cancellationToken: hideToken.Token);
        var close = panels.CloseAsync(second, cancellationToken: closeToken.Token);
        try
        {
            Assert.True(first.IsInteractive && second.IsInteractive && third.IsInteractive);
            FrameTest.Tick();
            Assert.False(first.IsInteractive);
            Assert.True(second.IsInteractive && native.Interactive && third.IsInteractive);
            Assert.Same(focus, host.Focus);
            Assert.Null(reentrant);
            gate.Finish.SetResult(true);
            await active;
            await secondGate.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(second.IsInteractive || native.Interactive);
            Assert.True(third.IsInteractive);
            closeToken.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => close);
            Assert.False(hide.IsCompleted);
            Assert.False(second.IsInteractive || native.Interactive);
            hideToken.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hide);
        }
        finally
        {
            native.Disabled = null;
            gate.Finish.TrySetResult(true);
            secondGate.Finish.TrySetResult(true);
        }
        Assert.True(second.IsInteractive && native.Interactive);
        Assert.Same(focus, host.Focus);
        Assert.NotNull(reentrant);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reentrant);
        Assert.True(third.IsInteractive);
    });

    [Fact]
    public Task RegisteredContainerCannotAcceptInputUntilOpenCommits() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var gate = new Gate();
        var child = new StackContainerNode { Transition = gate };
        ui.Register(() => child, "child");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var open = panels.OpenAsync<StackContainerNode>();
        await gate.Started.Task;
        var during = (child.IsActive, child.IsInteractive, Assert.IsType<MemoryElement>(child.Element).Interactive);
        gate.Finish.SetResult(true);
        await open;
        Assert.Equal((false, false, false), during);
        Assert.True(child.IsInteractive);
    });

    [Fact]
    public Task CancelingQueuedPanelHidePreservesNestedStackOperationLock() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new StackContainerNode(), "stack");
        ui.Register(() => new CounterView(), "page");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var stack = await panels.OpenAsync<StackContainerNode>();
        var native = Assert.IsType<MemoryElement>(stack.Element);
        var page = await stack.PushAsync<CounterView>();
        var sibling = await panels.OpenAsync<CounterView>();
        var siblingGate = new Gate();
        sibling.Transition = siblingGate;
        var blocking = panels.HideAsync(sibling);
        var popGate = new Gate();
        page.Transition = popGate;
        var pop = stack.PopAsync(playAnimation: true);
        using var cancel = new CancellationTokenSource();
        var hide = panels.HideAsync(stack, cancellationToken: cancel.Token);
        FrameTest.Tick();
        try
        {
            Assert.False(hide.IsCompleted);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hide);
            Assert.False(blocking.IsCompleted);
            Assert.False(pop.IsCompleted);
            Assert.True(stack.IsVisible);
            Assert.False(stack.IsInteractive);
            Assert.False(native.Interactive);
        }
        finally
        {
            siblingGate.Finish.SetResult(true);
            popGate.Finish.SetResult(true);
        }
        await Task.WhenAll(blocking, pop);
        Assert.Empty(stack.History);
        Assert.True(stack.IsInteractive && native.Interactive);
    });

    [Fact]
    public Task PanelHideDrainsNestedPopAndKeepsStackLockedUntilShownAgain() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new StackContainerNode(), "stack");
        ui.Register(() => new CounterView(), "page");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var stack = await panels.OpenAsync<StackContainerNode>();
        var native = Assert.IsType<MemoryElement>(stack.Element);
        var page = await stack.PushAsync<CounterView>();
        var hideGate = new Gate();
        stack.Transition = hideGate;
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        page.Transition = Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        });
        var pop = stack.PopAsync(playAnimation: true);
        FrameTest.Tick();
        var hide = panels.HideAsync(stack);
        Assert.False(stop.IsCancellationRequested);
        FrameTest.Tick();
        try
        {
            Assert.True(stop.IsCancellationRequested);
            Assert.False(hide.IsCompleted || pop.IsCompleted || hideGate.Started.Task.IsCompleted);
            Assert.False(stack.IsInteractive || native.Interactive);
            writer.SetResult(true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pop);
            await hideGate.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Same(page, stack.Current);
            Assert.False(hide.IsCompleted || stack.IsInteractive || native.Interactive);
        }
        finally
        {
            writer.TrySetResult(true);
            hideGate.Finish.SetResult(true);
        }
        await hide;
        Assert.False(stack.IsVisible || stack.IsInteractive || native.Interactive);
        await panels.ShowAsync(stack, playAnimation: false);
        Assert.Same(page, Assert.Single(stack.History));
        Assert.True(page.IsInteractive && stack.IsInteractive && native.Interactive);
        Assert.All(((TestHost)ui.Host).Errors, error => Assert.IsAssignableFrom<OperationCanceledException>(error));
    });

    [Fact] public Task CompletionContinuationOnlyQueuesItsNextOperation() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var enter = new Gate(); var exit = new Gate();
        ui.Register(() => new CounterView { Transition = enter }); var panels = await Attach<PanelContainerNode>(ui.Root);
        var opening = panels.OpenAsync<CounterView>();
        async Task NextAsync()
        {
            var node = await opening; node.Transition = exit;
            var hiding = panels.HideAsync(node);
            Assert.True(node.IsInteractive);
            Assert.Equal(0, exit.Plays);
            FrameTest.Tick();
            Assert.False(node.IsInteractive); Assert.Equal(1, exit.Plays);
            var show = panels.ShowAsync(node, playAnimation: false); Assert.False(show.IsCompleted);
            exit.Finish.SetResult(true); await Task.WhenAll(hiding, show); Assert.True(node.IsInteractive);
        }
        var next = NextAsync(); enter.Finish.SetResult(true); await next;
    });

    [Fact] public Task QueueContinuesAfterOrdinaryFailureAndOtherContainerIsIndependent() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var gate = new Gate { Failure = new IOException("animation") }; int creates = 0;
        ui.Register(() => new CounterView { Transition = ++creates == 1 ? gate : Transitions.None });
        var a = await Attach<PanelContainerNode>(ui.Root); var b = await Attach<PanelContainerNode>(ui.Root);
        var failed = a.OpenAsync<CounterView>(); var next = a.OpenAsync<CounterView>();
        Assert.False(next.IsCompleted); Assert.NotNull(await b.OpenAsync<CounterView>());
        gate.Finish.SetResult(true);
        Assert.Same(await failed, await next);
        Assert.Same(gate.Failure, Assert.Single(((TestHost)ui.Log).Errors));
        Assert.Single(a.Children);
    });

    [Fact] public Task PendingCancellationDoesNotRunOrDelayFollowingRequest() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), "page", windowMode: WindowInstanceMode.Multiple);
        var stack = await Attach<StackContainerNode>(ui.Root); var first = await stack.PushAsync<CounterView>();
        var gate = new Gate(); first.Transition = gate;
        var active = stack.PopAsync(playAnimation: true); using var cancel = new CancellationTokenSource();
        var canceled = stack.PushAsync<CounterView>(cancellationToken: cancel.Token); var next = stack.PushAsync<CounterView>();
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.False(active.IsCompleted); gate.Finish.SetResult(true); await active; await next;
        Assert.Single(stack.History); Assert.Equal(2, ((TestHost)ui.Host).Loaded.Count);
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task DuplicateCloseSharesExecutionAndFollowerCancellationOnlyCancelsItsWait(bool modal) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), "page");
        ContainerNode container = modal ? await Attach<ModalContainerNode>(ui.Root) : await Attach<PanelContainerNode>(ui.Root);
        var node = modal ? await ((ModalContainerNode)container).OpenAsync<CounterView>() : await ((PanelContainerNode)container).OpenAsync<CounterView>();
        var gate = new Gate(); node.Transition = gate;
        Task Close(CancellationToken token = default) => modal ? ((ModalContainerNode)container).CloseAsync(node, cancellationToken: token) : ((PanelContainerNode)container).CloseAsync(node, cancellationToken: token);
        var first = Close(); using var cancel = new CancellationTokenSource(); var follower = Close(cancel.Token); var joined = Close();
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follower);
        Assert.False(first.IsCompleted); Assert.Equal(1, gate.Plays);
        gate.Finish.SetResult(true); await Task.WhenAll(first, joined); await Close();
        Assert.Equal(1, node.Exited); Assert.Equal(NodeState.Disposed, node.State);
    });

    [Fact] public Task DuplicateClosePreservesOriginalFailureThenAllowsExplicitRetry() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), "page"); var panels = await Attach<PanelContainerNode>(ui.Root);
        var node = await panels.OpenAsync<CounterView>();
        var failure = new IOException("close");
        var gate = new TaskCompletionSource<bool>();
        node.ExitPreparation = gate.Task;
        var a = panels.CloseAsync(node);
        var b = panels.CloseAsync(node);
        FrameTest.Tick();
        gate.SetException(failure);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => a));
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => b));
        Assert.True(node.IsActive);
        Assert.True(node.IsInteractive);
        node.ExitPreparation = null;
        await panels.CloseAsync(node);
    });

    [Fact] public Task QueuedOldTargetsCannotChangeCachedReopening() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), cacheMode: NodeCacheMode.KeepAlive);
        var panels = await Attach<PanelContainerNode>(ui.Root); var node = await panels.OpenAsync<CounterView>();
        var gate = new Gate(); node.Transition = gate;
        var close = panels.CloseAsync(node); var reopen = panels.OpenAsync<CounterView>(playAnimation: false);
        var oldHide = panels.HideAsync(node); var duplicateClose = panels.CloseAsync(node);
        gate.Finish.SetResult(true); await close; Assert.Same(node, await reopen);
        await Assert.ThrowsAsync<InvalidOperationException>(() => oldHide); await duplicateClose;
        Assert.True(node.IsActive); Assert.True(node.IsInteractive); Assert.True(panels.TryGet<CounterView>(out _));
    });

    [Fact] public Task TargetStateOperationsAndEmptyPopAreIdempotent() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), "page");
        var panels = await Attach<PanelContainerNode>(ui.Root); var window = await panels.OpenAsync<CounterView>();
        await panels.ShowAsync(window); await panels.HideAsync(window); await panels.HideAsync(window); await panels.ShowAsync(window);
        Assert.Equal(2, window.Entered); Assert.Equal(1, window.Exited);
        var stack = await Attach<StackContainerNode>(ui.Root); await stack.PopAsync(playAnimation: true);
        var page = await stack.PushAsync<CounterView>(); await stack.PopToAsync(page); Assert.Equal(1, page.Entered);
        await Task.WhenAll(stack.PopAsync(playAnimation: true), stack.PopAsync(playAnimation: true)); Assert.Empty(stack.History);
        var tabs = await Attach<TabContainerNode>(ui.Root); var item = new CounterView(); await tabs.BindAsync("A", item);
        await tabs.SwitchAsync("A"); await tabs.SwitchAsync("A"); await tabs.HideAsync(); await tabs.HideAsync();
        Assert.Equal(1, item.Entered); Assert.Equal(1, item.Exited);
    });

    [Fact] public Task QueuedNamedTabSwitchResolvesAfterBindCompletes() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var tabs = await Attach<TabContainerNode>(ui.Root); var gate = new TaskCompletionSource<bool>();
        var item = new CallbackView { Initialize = () => gate.Task };
        var bind = tabs.BindAsync("A", item); var select = tabs.SwitchAsync("A");
        Assert.False(select.IsCompleted); gate.SetResult(true); await Task.WhenAll(bind, select); Assert.Same(item, tabs.Current);
    });

    [Fact] public Task LifecycleCanOperateChildContainerButCannotEnqueueOnItsAncestor() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var stack = await Attach<StackContainerNode>(ui.Root);
        var view = new CallbackView(); ui.Register(() => view);
        view.Enter = async () =>
        {
            var child = await Attach<TabContainerNode>(view); await child.BindAsync("A", new UINode()); await child.SwitchAsync("A");
            await Assert.ThrowsAsync<InvalidOperationException>(() => stack.PopAsync(playAnimation: true));
        };
        await stack.PushAsync<CallbackView>(); Assert.Same(view, stack.Current);
    });

    [Fact] public Task CompletedLifecycleFrameDoesNotRejectLaterContinuation() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root);
        var signal = new TaskCompletionSource<bool>(); Task later = Task.CompletedTask;
        async Task ContinueAsync() { await signal.Task; await panels.HideAsync(panels.Children.Single()); }
        ui.Register(() => new CallbackView { Enter = () => { later = ContinueAsync(); return Task.CompletedTask; } });
        var node = await panels.OpenAsync<CallbackView>(); signal.SetResult(true); await later;
        Assert.False(node.IsVisible);
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task CrossContainerWaitCycleFailsInsteadOfDeadlocking(bool canceledPredecessor) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var a = await Attach<PanelContainerNode>(ui.Root); var b = await Attach<PanelContainerNode>(ui.Root);
        var entered = new TaskCompletionSource<bool>(); var resume = new TaskCompletionSource<bool>(); int creates = 0;
        ui.Register(() => new CallbackView { Enter = ++creates == 1 ? async () => { entered.SetResult(true); await resume.Task; await a.OpenAsync<CounterView>(); } : null });
        ui.Register(() => new CounterView { EnterFailure = null });
        var first = b.OpenAsync<CallbackView>(); await entered.Task;
        using var canceled = new CancellationTokenSource();
        Task? skipped = canceledPredecessor ? b.OpenAsync<CallbackView>(cancellationToken: canceled.Token) : null;
        var aView = new AView { Enter = async () => await b.OpenAsync<CallbackView>() };
        ui.Register(() => aView);
        var second = a.OpenAsync<AView>();
        if (skipped != null) { canceled.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => skipped); }
        resume.SetResult(true);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Contains("Circular", failure.Message); await second;
    });

    [Fact] public Task DisposalCancelsActiveAndPendingAndWaitsForDrain() => FrameTest.Run(async () =>
    {
        var ui = Create(); ui.Register(() => new CounterView(), "page", windowMode: WindowInstanceMode.Multiple); var stack = await Attach<StackContainerNode>(ui.Root);
        var host = (TestHost)ui.Host; host.LoadGate = new(); var active = stack.PushAsync<CounterView>(); var pending = stack.PushAsync<CounterView>();
        await ui.DisposeAsync(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(NodeState.Disposed, stack.State); Assert.Empty(host.Loaded);
    });

    [Fact] public Task RestorationFailureBlocksQueuedAndNewRequestsUntilDisposal() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var gate = new Gate { Failure = new IOException("play"), RestoreFailure = new IOException("cleanup") };
        ui.Register(() => new CounterView { Transition = gate }, "panel");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var failed = panels.OpenAsync<CounterView>();
        var queued = panels.OpenAsync<CounterView>();
        FrameTest.Tick();
        var host = (TestHost)ui.Host;
        var unsafeOrder = host.Loaded.Single().RestoreOrderFailure = new IOException("restore order");
        gate.Finish.SetResult(true);
        Assert.Same(unsafeOrder, await Assert.ThrowsAsync<IOException>(() => failed));
        Assert.Same(unsafeOrder, await Assert.ThrowsAsync<IOException>(() => queued));
        Assert.Same(unsafeOrder, await Assert.ThrowsAsync<IOException>(() => panels.OpenAsync<CounterView>()));
        Assert.Equal(new[] { gate.Failure, gate.RestoreFailure, unsafeOrder }, host.Errors);
    });
}
