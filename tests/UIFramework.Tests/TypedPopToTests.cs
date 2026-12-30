using Xunit;

namespace UIFramework.Tests;

public sealed class TypedPopToTests
{
    private class Page : WindowView
    {
        internal int Enters, Closes;

        protected override void OnEntered(LifecycleContext context)
        {
            Enters++;
        }

        protected override void OnClose()
        {
            Closes++;
        }

        internal UIOperation Close()
        {
            return Self.CloseAsync();
        }
    }

    private sealed class Single : Page
    {
    }

    private sealed class DelayDisposal : IUINodeExtension
    {
        internal Page? Hold;
        internal readonly TaskCompletionSource<bool> Gate = new();

        public void BeforeInitialize(UINode node)
        {
        }

        public Task AfterInitializeAsync(UINode node, CancellationToken token)
        {
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync(UINode node)
        {
            return node == Hold ? new ValueTask(Gate.Task) : default;
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost resources = new();
    private readonly StackContainerNode pages = new();
    private readonly Window<Page> page = new("Page", windowMode: WindowInstanceMode.Multiple);
    private readonly Window<Single> single = new("Single");
    private readonly TaskCompletionSource<bool> animation = new();
    private readonly DelayDisposal disposal = new();
    private Page a = null!, b = null!, c = null!;
    private CancellationToken playback;
    private int plays, cleanups;

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, resources, host);
        ui.AddNodeExtension(disposal);
        await pages.AttachAsync(ui.Root, "Pages");
        a = Push(page);
        b = Push(single);
        c = Push(page);
        return ui;
    }

    private T Push<T>(Window<T> definition) where T : WindowView, new()
    {
        var push = pages.PushAsync(definition);
        host.Tick();
        return push.GetResult().View;
    }

    private UIOperation Return(CancellationToken token = default, Action? cleanup = null)
    {
        var operation = pages.PopToAsync(a.Self, token, Transitions.Async(context =>
        {
            plays++;
            playback = context.CancellationToken;
            Assert.Same(c, context.Source);
            Assert.Same(a, context.Target);
            return animation.Task.WaitAsync(playback);
        }, _ =>
        {
            cleanups++;
            cleanup?.Invoke();
        }));
        host.Tick();
        Assert.False(operation.IsCompleted);
        Assert.False(c.IsInteractive);
        return operation;
    }

    private void Tick()
    {
        for (int i = 0; i < 4; i++)
            host.Tick();
    }

    private void AssertReturned(UIOperation operation)
    {
        operation.GetResult();
        Assert.Same(a, Assert.Single(pages.History));
        Assert.True(a.IsInteractive);
        Assert.Equal(2, a.Enters);
        Assert.Equal(1, b.Enters);
        Assert.Equal(1, b.Closes);
        Assert.Equal(1, c.Closes);
        Assert.Equal(1, plays);
        Assert.Equal(1, cleanups);
        Assert.Equal(1, resources.Loaded[1].Disposals);
        Assert.Equal(1, resources.Loaded[2].Disposals);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("playing")]
    [InlineData("cleanup")]
    public async Task ReturnUsesOnlyTheSurvivingEntries(string loss)
    {
        await using var ui = await Create();
        var operation = Return(cleanup: () =>
        {
            if (loss == "cleanup") Assert.True(b.DisposeAsync().IsCompletedSuccessfully);
        });
        if (loss == "playing") await b.DisposeAsync();
        host.Tick();
        Assert.False(playback.IsCancellationRequested);
        Assert.False(operation.IsCompleted);
        Assert.Same(c, pages.Current);
        animation.SetResult(true);
        Tick();
        Assert.False(playback.IsCancellationRequested);
        AssertReturned(operation);
    }

    [Fact]
    public async Task DelayedDisposalCannotBlockOrDetachANewOpeningOfTheSameSingleton()
    {
        await using var ui = await Create();
        var operation = Return();
        disposal.Hold = b;
        var pending = b.DisposeAsync();
        Single replacement;
        try
        {
            animation.SetResult(true);
            Tick();
            operation.GetResult();
            Assert.Same(a, Assert.Single(pages.History));
            Assert.False(pending.IsCompleted);
            Assert.False(playback.IsCancellationRequested);
            replacement = Push(single);
            Assert.NotSame(b, replacement);
        }
        finally
        {
            disposal.Gate.SetResult(true);
            await pending;
        }
        Assert.Same(replacement, Push(single));
        Assert.Equal(1, b.Closes);
        Assert.Equal(1, resources.Loaded[1].Disposals);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingSourceReturnsToOriginalTargetEvenIfItIsAlreadyTop(bool loseMiddle)
    {
        await using var ui = await Create();
        var operation = Return();
        if (loseMiddle) await b.DisposeAsync();
        var lost = c.DisposeAsync();
        Tick();
        Assert.True(playback.IsCancellationRequested);
        Assert.True(lost.IsCompletedSuccessfully);
        AssertReturned(operation);
    }

    [Theory]
    [InlineData("target")]
    [InlineData("stack")]
    [InlineData("caller")]
    [InlineData("callerAfterSource")]
    public async Task CancellationNeverChoosesAnotherDestination(string reason)
    {
        await using var ui = await Create();
        using var caller = new CancellationTokenSource();
        var operation = Return(caller.Token);
        ValueTask lost = default;
        if (reason == "stack") lost = pages.DisposeAsync();
        if (reason == "target") lost = a.DisposeAsync();
        if (reason == "callerAfterSource") lost = c.DisposeAsync();
        if (reason.StartsWith("caller")) caller.Cancel();
        Tick();
        Assert.ThrowsAny<OperationCanceledException>(operation.GetResult);
        Assert.True(lost.IsCompletedSuccessfully);
        Assert.True(playback.IsCancellationRequested);
        if (reason != "stack")
        {
            var survivor = reason == "callerAfterSource" ? b : c;
            Assert.Same(survivor, pages.Current);
            Assert.True(survivor.IsInteractive);
        }
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task TargetAlreadyDisposingAtSubmissionIsStale()
    {
        await using var ui = await Create();
        disposal.Hold = b;
        var target = b.Self;
        var pending = b.DisposeAsync();
        try
        {
            var stale = pages.PopToAsync(target);
            Assert.False(stale.IsCompleted);
            host.Tick();
            Assert.Throws<InvalidOperationException>(stale.GetResult);
            Assert.True(c.IsInteractive);
        }
        finally
        {
            disposal.Gate.SetResult(true);
            await pending;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedPopToCancelsOnlyForExternalLossOfALiveTarget(bool close)
    {
        await using var ui = await Create();
        var target = b.Self;
        var pending = pages.PopToAsync(target);
        await b.DisposeAsync();
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(pending.GetResult);
        Assert.Same(c, pages.Current);

        var stale = pages.PopToAsync(target);
        host.Tick();
        Assert.Throws<InvalidOperationException>(stale.GetResult);

        var removal = close ? c.Close() : pages.PopAsync();
        var expired = pages.PopToAsync(c.Self);
        Tick();
        removal.GetResult();
        Assert.Throws<InvalidOperationException>(expired.GetResult);
        Assert.Same(a, pages.Current);
    }

    [Fact]
    public async Task QueuedClosesDoNotExpireParticipatingPages()
    {
        await using var ui = await Create();
        var operation = Return();
        var closeB = b.Close();
        var closeC = c.Close();
        host.Tick();
        Assert.False(closeB.IsCompleted || closeC.IsCompleted);
        Assert.Equal(new[] { a, b, c }, pages.History);
        Assert.False(playback.IsCancellationRequested);
        animation.SetResult(true);
        Tick();
        closeB.GetResult();
        closeC.GetResult();
        AssertReturned(operation);
    }

    [Fact]
    public async Task FailedReturnRestoresSurvivingPagesAndAllowsIndependentPush()
    {
        await using var ui = await Create();
        var operation = Return();
        await b.DisposeAsync();
        var other = new StackContainerNode();
        await other.AttachAsync(ui.Root, "Other");
        var failure = new IOException("native input");
        resources.Loaded[0].EnableFailure = failure;
        var push = other.PushAsync(page);
        animation.SetResult(true);
        host.Tick();
        Assert.Same(failure, Assert.Throws<IOException>(operation.GetResult));
        Assert.Same(push.GetResult().View, other.Current);
        Assert.True(other.Current!.IsInteractive);
        Assert.Equal(new[] { a, c }, pages.History);
        Assert.True(c.IsInteractive);
        Assert.False(a.IsVisible);
        Assert.Equal(1, b.Closes);
        Assert.Equal(0, c.Closes);
    }
}
