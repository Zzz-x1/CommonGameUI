using Xunit;

namespace UIFramework.Tests;

public sealed class DialogLifecycleTests
{
    private sealed class Question : Dialog<string, bool>
    {
        internal void Answer(bool value)
        {
            Complete(value);
        }
    }

    private sealed class DelayedQuestion : DialogNode<bool>
    {
        internal Task Initialization = Task.CompletedTask;

        protected override Task OnInitializeAsync(CancellationToken token)
        {
            return Initialization;
        }
    }

    private sealed class Alert : WindowView
    {
        protected override void OnActivated(StateChangeContext context)
        {
            Context.Host.TryFocus(Element, null);
        }
    }

    private sealed class Cleanup : NodeLifecycle
    {
        internal Task Release = Task.CompletedTask;
        internal readonly List<int> Threads = new();

        public override Task DisposeAsync(IUINode node)
        {
            Threads.Add(Environment.CurrentManagedThreadId);
            return Release;
        }
    }

    // Pump posted continuations independently of the next kernel tick.
    private sealed class HostContext : SynchronizationContext, IDisposable
    {
        private readonly SynchronizationContext? _previous = Current;
        private readonly ManualHost _host;

        internal HostContext(ManualHost host, bool enabled = true)
        {
            _host = host;
            SetSynchronizationContext(enabled ? this : null);
        }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            _host.Post(() => callback(state));
        }

        public void Dispose()
        {
            SetSynchronizationContext(_previous);
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost loader = new();
    private readonly ModalContainerNode modal = new();
    private readonly object opener = new();
    private readonly Cleanup cleanup = new();
    private int exits;

    private T CreateDialog<T>() where T : UINode, new()
    {
        var view = new T();
        view.AddLifecycle(cleanup);
        return view;
    }

    private async Task<UIContext> Create(NodeCacheMode cache = NodeCacheMode.None)
    {
        host.FocusHost = loader;
        loader.Focus = opener;
        var ui = new UIContext(host, loader, host);
        ui.Register(CreateDialog<BoolDialog>, "Dialog", cacheMode: cache);
        ui.Register(() => new CounterView(), "Alert");
        await modal.AttachAsync(ui.Root, "Dialogs", new MemoryElement());
        return ui;
    }

    private Task<bool> Ask(bool typed, CancellationToken token)
    {
        var answer = typed
            ? modal.ShowDialogAsync(new Window<Question, string, bool>("Dialog", CreateDialog<Question>), "Leave?", token).AsTask()
            : modal.ShowDialogAsync<BoolDialog, bool>(cancellationToken: token);
        host.Tick();
        host.Pump();
        Assert.NotNull(modal.Current);
        Assert.True(modal.Current.IsInteractive);
        Assert.False(answer.IsCompleted);
        return answer;
    }

    private void Answer(bool value)
    {
        if (modal.Current is Question question) question.Answer(value);
        else Assert.IsType<BoolDialog>(modal.Current).Complete(value);
    }

    private static void OnWorker(Action action)
    {
        Exception? failure = null;
        var worker = new Thread(() => failure = Record.Exception(action));
        worker.Start();
        worker.Join();
        Assert.Null(failure);
    }

    private TaskCompletionSource HoldExit()
    {
        var animation = new TaskCompletionSource();
        modal.Current!.Node.Transition = Transitions.Async(_ =>
        {
            exits++;
            return animation.Task;
        });
        return animation;
    }

    private void PumpUntil(Func<bool> done)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Tick();
            return done();
        }, TimeSpan.FromSeconds(2)));
    }

    private void Finish(UIContext ui, Task answer)
    {
        PumpUntil(() => answer.IsCompleted);
        Assert.Null(modal.Current);
        Assert.Null(ui.InputOwner);
        Assert.Same(opener, loader.Focus);
        Assert.Equal(host.ThreadId, Assert.Single(cleanup.Threads));
        Assert.Equal(1, Assert.Single(loader.Loaded).Disposals);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnswerWinsBeforeAndAfterPostedDelivery(bool typed, bool flush)
    {
        using var context = new HostContext(host);
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var answer = Ask(typed, stop.Token);
        Answer(true);
        if (flush) host.Pump();
        stop.Cancel();
        Assert.False(answer.IsCompleted);
        Assert.NotNull(modal.Current);
        Assert.Same(modal.Current, ui.InputOwner);
        Finish(ui, answer);
        Assert.True(await answer);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WorkerCancellationAndAnswerRespectOrderBeforeNextPump(bool typed, bool cancelFirst)
    {
        using var context = new HostContext(host, enabled: false);
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var answer = Ask(typed, stop.Token);
        if (!cancelFirst) Answer(true);
        OnWorker(stop.Cancel);
        Answer(false);
        Assert.False(answer.IsCompleted);
        Finish(ui, answer);
        if (cancelFirst) Assert.True(answer.IsCanceled);
        else Assert.True(await answer);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RegisteredWaitersShareOneOutcomeAndCannotCancelTheNextOpening(bool cancelFirst, bool cancelLeader)
    {
        using var context = new HostContext(host, enabled: false);
        await using var ui = await Create(NodeCacheMode.KeepAlive);
        Task<bool> next;
        using (var leader = new CancellationTokenSource())
        using (var follower = new CancellationTokenSource())
        {
            var first = Ask(false, leader.Token);
            var dialog = Assert.IsType<BoolDialog>(modal.Current);
            var second = Ask(false, follower.Token);
            Assert.Same(dialog, modal.Current);
            if (!cancelFirst) dialog.Complete(false);
            OnWorker((cancelLeader ? leader : follower).Cancel);
            dialog.Complete(true);
            var both = Task.WhenAll(first, second);
            PumpUntil(() => both.IsCompleted);
            if (cancelFirst)
            {
                Assert.True(first.IsCanceled);
                Assert.True(second.IsCanceled);
            }
            else Assert.Equal(new[] { false, false }, await both);
            Assert.Null(modal.Current);
            Assert.True(dialog.IsCached);
            next = Ask(false, default);
            Assert.Same(dialog, modal.Current);
            leader.Cancel();
            follower.Cancel();
        }
        host.Tick();
        Assert.False(next.IsCompleted);
        Answer(true);
        PumpUntil(() => next.IsCompleted);
        Assert.True(await next);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisteredDialogOpeningResumesOnHostAfterWorkerCompletion(bool duringLoad)
    {
        using var context = new HostContext(host, enabled: false);
        var ui = await Create();
        var gate = new TaskCompletionSource<bool>();
        var dialog = CreateDialog<DelayedQuestion>();
        ui.Register(() => dialog, "Delayed");
        if (duringLoad) loader.LoadGate = gate;
        else dialog.Initialization = gate.Task;
        var answer = modal.ShowDialogAsync<DelayedQuestion, bool>();
        host.Tick();
        Assert.Null(modal.Current);
        OnWorker(() => gate.SetResult(true));
        PumpUntil(() => dialog.IsInteractive || answer.IsCompleted);
        Assert.Same(dialog, ui.InputOwner);
        dialog.Complete(false);
        Finish(ui, answer);
        Assert.False(await answer);
        Assert.Empty(host.Errors);
        await ui.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnswerWithoutSynchronizationContextStaysOnHost(bool typed)
    {
        using var context = new HostContext(host, enabled: false);
        await using var ui = await Create();
        var answer = Ask(typed, default);
        Answer(true);
        Finish(ui, answer);
        Assert.True(await answer);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CancellationDuringExitCannotInterruptAnAcceptedAnswer(bool typed, bool withContext)
    {
        using var context = new HostContext(host, withContext);
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var answer = Ask(typed, stop.Token);
        var animation = HoldExit();
        try
        {
            Answer(true);
            host.Tick();
            Assert.Equal(1, exits);
            stop.Cancel();
            host.Tick();
            Assert.False(answer.IsCompleted);
        }
        finally
        {
            OnWorker(animation.SetResult);
        }
        Finish(ui, answer);
        Assert.True(await answer);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnswerClosesOnlyItsOpeningWhenAnAlertIsAlreadyQueued(bool typed)
    {
        using var context = new HostContext(host);
        await using var ui = await Create();
        var answer = Ask(typed, default);
        var question = modal.Current!;
        Task showing = typed
            ? modal.OpenAsync(new Window<Alert>("Alert")).AsTask()
            : modal.OpenAsync<CounterView>();
        Assert.False(showing.IsCompleted);
        Answer(true);
        PumpUntil(() => showing.IsCompleted && answer.IsCompleted);
        await showing;
        Assert.True(await answer);
        Assert.Equal(NodeState.Disposed, question.State);
        var alert = Assert.Single(modal.Children);
        Assert.Same(alert, modal.Current);
        Assert.Same(alert, ui.InputOwner);
        Assert.True(alert.IsInteractive);
        Assert.Same(alert.Element, loader.Focus);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledDialogStillClosesWhenAnInFlightExplicitCloseIsWithdrawn(bool typed)
    {
        using var context = new HostContext(host);
        await using var ui = await Create();
        using var room = new CancellationTokenSource();
        using var caller = new CancellationTokenSource();
        var answer = Ask(typed, room.Token);
        var animation = HoldExit();
        var close = modal.Current!.CloseAsync(cancellationToken: caller.Token);
        try
        {
            host.Tick();
            Assert.Equal(1, exits);
            room.Cancel();
            host.Tick();
            caller.Cancel();
            host.Tick();
            Assert.False(answer.IsCompleted);
        }
        finally
        {
            animation.SetResult();
        }
        Finish(ui, answer);
        Assert.True(answer.IsCanceled);
        Assert.ThrowsAny<OperationCanceledException>(close.GetResult);
        Assert.Equal(1, exits);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedCloseToDeliversOriginalErrorToSettledTypedQuestion(bool accepted)
    {
        using var context = new HostContext(host);
        await using var ui = await Create();
        var open = modal.OpenAsync(new Window<Alert>("Shop"));
        host.Tick();
        var shop = open.GetResult();
        using var stop = new CancellationTokenSource();
        var answer = Ask(true, stop.Token);
        var question = Assert.IsType<Question>(modal.Current);
        var error = new IOException("Restore shop input");
        var display = Assert.IsType<MemoryElement>(shop.View.Element);
        display.EnableFailure = error;
        var close = modal.CloseToAsync(shop);
        if (accepted) question.Answer(false);
        else stop.Cancel();
        PumpUntil(() => close.IsCompleted && answer.IsCompleted);
        display.EnableFailure = null;
        Assert.Same(error, Assert.Throws<IOException>(close.GetResult));
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => answer));
        Assert.Equal(NodeState.Disposed, question.State);
        Assert.Same(shop.View, Assert.Single(modal.Children));
        Assert.Same(shop.View, ui.InputOwner);
        Assert.True(shop.View.IsInteractive);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CleanupFailureOverridesCancellationAndAnswer(bool typed, bool accepted)
    {
        using var context = new HostContext(host);
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var answer = Ask(typed, stop.Token);
        var error = new IOException("Display cleanup");
        Assert.Single(loader.Loaded).DisposeFailure = error;
        var release = new TaskCompletionSource();
        cleanup.Release = release.Task;
        try
        {
            if (accepted) Answer(true);
            stop.Cancel();
            host.Tick();
            Assert.Single(cleanup.Threads);
            Assert.False(answer.IsCompleted);
        }
        finally
        {
            release.SetResult();
        }
        Finish(ui, answer);
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => answer));
        Assert.Contains(error, host.Errors);
    }
}
