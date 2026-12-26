using Xunit;

namespace UIFramework.Tests;

public sealed class OperationCallbackTests
{
    private sealed class ResultView : WindowView
    {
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
