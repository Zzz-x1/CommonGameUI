using Xunit;

namespace UIFramework.Tests;

public sealed class OperationCallbackTests
{
    private sealed class ResultView : WindowView
    {
    }

    private sealed class WaitingPage(Func<CancellationToken, Task> enter) : UINode
    {
        protected override Task OnEnteringAsync(LifecycleContext context, CancellationToken token)
        {
            return enter(token);
        }
    }

    private sealed class WaitingWindow : WindowView
    {
        internal Func<CancellationToken, Task<bool>> Load = null!;

        protected override void OnOpen()
        {
            Prepare(Load, _ => { });
        }
    }

    private readonly ManualHost host = new();
    private readonly PanelContainerNode panels = new();

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, new TestHost(), host);
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        return ui;
    }

    [Fact]
    public async Task ThrowingCallbacksDoNotStrandTheTaskOrSkipOtherCallbacks()
    {
        await using var ui = await Create();
        var opening = panels.OpenAsync(new Window<ResultView>("Result"));
        var first = new Exception("first");
        var second = new Exception("second");
        var trace = new List<int>();
        opening.OnCompleted(() => throw first);
        opening.OnCompleted(() => trace.Add(1));
        var task = opening.AsTask();
        opening.OnCompleted(() => throw second);
        opening.OnCompleted(() => trace.Add(task.IsCompletedSuccessfully ? 2 : -1));

        host.Tick();

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Same(opening.GetResult(), await task);
        Assert.Equal(new[] { first, second }, host.Errors);
        host.Tick();
        Assert.Equal(new[] { 1, 2 }, trace);
    }

    [Fact]
    public async Task SingleThrowingCallbackDoesNotInterruptAnotherOperationInTheSameFrame()
    {
        await using var ui = await Create();
        var other = new PanelContainerNode();
        await other.AttachAsync(ui.Root, "Other", new MemoryElement());
        var error = new Exception("callback");
        var opening = panels.OpenAsync(new Window<ResultView>("Result"));
        opening.OnCompleted(() => throw error);
        var another = other.OpenAsync(new Window<ResultView>("Other")).AsTask();

        host.Tick();

        Assert.True(opening.IsCompleted);
        Assert.True(another.IsCompletedSuccessfully);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task ThrowingCallbackCannotChangeTheOriginalFailure()
    {
        await using var ui = await Create();
        var original = new IOException("failed to create");
        var callback = new Exception("callback");
        var opening = panels.OpenAsync(new Window<ResultView>("Result", () => throw original));
        opening.OnCompleted(() => throw callback);
        var waiter = opening.AsTask();

        host.Tick();

        Assert.True(waiter.IsFaulted);
        Assert.Same(original, Assert.Throws<IOException>(() => opening.GetResult()));
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => waiter));
        Assert.Contains(callback, host.Errors);
    }

    [Fact]
    public async Task ThrowingCallbackCannotReplaceCancellation()
    {
        await using var ui = await Create();
        using var stop = new CancellationTokenSource();
        var opening = panels.OpenAsync(new Window<ResultView>("Result"), stop.Token);
        var callback = new Exception("callback");
        opening.OnCompleted(() => throw callback);
        var waiter = opening.AsTask();
        stop.Cancel();

        host.Tick();

        Assert.True(waiter.IsCanceled);
        Assert.Same(callback, Assert.Single(host.Errors));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ThrowingEntryCancellationCallbacksDoNotInterruptTheTick(bool typed, bool clear)
    {
        await using var ui = await Create();
        var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Pages", new MemoryElement());
        var first = new InvalidOperationException("entry callback");
        var second = new IOException("another callback");
        var pending = new TaskCompletionSource<bool>();
        Task<bool> WaitForCancellation(CancellationToken token)
        {
            token.Register(() => pending.TrySetCanceled(token));
            token.Register(() => throw first);
            token.Register(() => throw second);
            return pending.Task;
        }
        ui.Register(() => new WaitingPage(WaitForCancellation), "Inventory");
        using var cancel = new CancellationTokenSource();
        Task opening = typed
            ? stack.PushAsync(new Window<WaitingWindow>("Inventory", () => new WaitingWindow { Load = WaitForCancellation }),
                cancel.Token).AsTask()
            : stack.PushAsync<WaitingPage>(cancellationToken: cancel.Token);
        host.Tick();
        Assert.False(opening.IsCompleted);

        var clearing = clear ? stack.CloseAllAsync() : null;
        if (!clear) cancel.Cancel();
        var other = panels.OpenAsync(new Window<ResultView>("Result"));
        host.Tick();
        Assert.True(other.GetResult().View.IsInteractive);
        for (int i = 0; i < 6 && (!opening.IsCompleted || clearing?.IsCompleted == false); i++)
            host.Tick();

        clearing?.GetResult();
        Assert.True(pending.Task.IsCanceled && opening.IsCanceled);
        Assert.Null(stack.Current);
        Assert.True(stack.IsInteractive);
        Assert.Equal(2, host.Errors.Count);
        Assert.Contains(first, host.Errors);
        Assert.Contains(second, host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingLifetimeCallbackDoesNotFaultWindowClose(bool openingLifetime)
    {
        await using var ui = await Create();
        var opening = panels.OpenAsync(new Window<ResultView>("Result"));
        host.Tick();
        var view = opening.GetResult().View;
        var lifetime = openingLifetime ? view.OpenLifetime : view.Lifetime;
        var error = new InvalidOperationException("lifetime callback");
        using var registration = lifetime.Register(() => throw error);

        var closing = view.CloseAsync();
        host.Tick();

        closing.GetResult();
        Assert.True(lifetime.IsCancellationRequested);
        Assert.Equal(NodeState.Disposed, view.State);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingClearCallbackDoesNotStrandRegisteredOrMixedWaiters(bool mixed)
    {
        await using var ui = await Create();
        ui.Register(() => new CounterView(), "Menu");
        var menu = panels.OpenAsync<CounterView>();
        host.Tick();
        Assert.True(menu.IsCompletedSuccessfully);
        if (mixed)
        {
            var opening = panels.OpenAsync(new Window<ResultView>("Result"));
            host.Tick();
            opening.GetResult();
        }

        var error = new Exception("clear");
        var clear = panels.CloseAllAsync();
        clear.OnCompleted(() => throw error);
        var waiter = clear.AsTask();
        host.Tick();

        Assert.True(waiter.IsCompletedSuccessfully);
        Assert.Empty(panels.Children);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task LateRegistrationRunsInlineAndPropagatesToTheCaller()
    {
        await using var ui = await Create();
        var opening = panels.OpenAsync(new Window<ResultView>("Result"));
        host.Tick();
        opening.GetResult();

        var error = new Exception("late");
        Assert.Same(error, Assert.Throws<Exception>(() => opening.OnCompleted(() => throw error)));
        Assert.Empty(host.Errors);
    }
}
