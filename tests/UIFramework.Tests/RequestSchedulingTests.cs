using Xunit;

namespace UIFramework.Tests;

public sealed class RequestSchedulingTests
{
    private sealed class Screen : WindowView
    {
        internal int Closes;

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Question : Dialog<bool>
    {
    }

    private sealed class Display : MemoryElement, IUIElement, IUIResource, IUIResourceLoader
    {
        internal Action? Hide;

        void IUIElement.SetVisible(bool visible)
        {
            SetVisible(visible);
            if (!visible) Hide?.Invoke();
        }

        public IUIElement Instantiate(IUIElement? mount)
        {
            return this;
        }

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            return Task.FromResult<IUIResource>(this);
        }

        public void Dispose()
        {
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost loader = new();
    private readonly ModalContainerNode modals = new();
    private readonly PanelContainerNode panels = new();
    private readonly Window<Screen> screen = new("Page", windowMode: WindowInstanceMode.Multiple);

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, loader, host);
        await modals.AttachAsync(ui.Root, "Dialogs");
        await panels.AttachAsync(ui.Root, "Panels");
        return ui;
    }

    private WindowRef<Screen> OpenModal()
    {
        var open = modals.OpenAsync(screen);
        host.Tick();
        return open.GetResult();
    }

    [Fact]
    public async Task SubmissionCannotGateInputOrFinishEvenAnExpiredOrCancelledClose()
    {
        await using var ui = await Create();
        var panel = panels.OpenAsync(screen);
        host.Tick();
        var view = panel.GetResult().View;
        var open = modals.OpenAsync(screen);
        Assert.True(view.IsInteractive);
        Assert.Null(ui.InputOwner);
        Assert.Null(ui.PendingModal);
        Assert.Single(loader.Loaded);
        host.Tick();
        var window = open.GetResult();
        var modal = window.View;
        var first = modals.CloseAsync(window);
        var second = modals.CloseAsync(window);
        var cancelled = modals.CloseAsync(window, new CancellationToken(true));
        Assert.NotSame(first, second);
        Assert.False(cancelled.IsCompleted);
        Assert.True(modal.IsInteractive);
        Assert.True(loader.Loaded.Last().Interactive);
        host.Tick();
        first.GetResult();
        second.GetResult();
        Assert.Throws<OperationCanceledException>(cancelled.GetResult);
        var stale = modals.CloseAsync(window);
        Assert.False(stale.IsCompleted);
        host.Tick();
        stale.GetResult();
        Assert.Equal(1, modal.Closes);
        Assert.True(view.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task LastWithdrawalStopsPlaybackAndRetainsTheOriginalOpening()
    {
        await using var ui = await Create();
        var open = panels.OpenAsync(screen);
        host.Tick();
        var window = open.GetResult();
        using var a = new CancellationTokenSource();
        using var b = new CancellationTokenSource();
        var writer = new TaskCompletionSource<bool>();
        CancellationToken playback = default;
        var left = panels.CloseAsync(window, a.Token, Transitions.Async(context =>
        {
            playback = context.CancellationToken;
            return writer.Task;
        }));
        var right = panels.CloseAsync(window, b.Token);
        host.Tick();
        a.Cancel();
        host.Tick();
        Assert.Throws<OperationCanceledException>(left.GetResult);
        Assert.False(playback.IsCancellationRequested);
        Assert.False(window.View.IsInteractive);
        b.Cancel();
        host.Tick();
        var stopped = playback.IsCancellationRequested;
        writer.SetResult(true);
        host.Tick();
        Assert.True(stopped);
        Assert.Throws<OperationCanceledException>(right.GetResult);
        Assert.True(window.View.IsInteractive);
        Assert.Same(window, window.View.Self);
        Assert.Equal(0, window.View.Closes);
        var retry = panels.CloseAsync(window);
        host.Tick();
        retry.GetResult();
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task ReturnAndTargetedClosuresShareOnlyTheLiveRange(bool withdrawReturn, bool withdrawB, bool withdrawC)
    {
        await using var ui = await Create();
        var a = OpenModal();
        var b = OpenModal();
        var c = OpenModal();
        var second = b.View;
        var third = c.View;
        using var back = new CancellationTokenSource();
        using var left = new CancellationTokenSource();
        using var right = new CancellationTokenSource();
        var writer = new TaskCompletionSource<bool>();
        CancellationToken playback = default;
        int runs = 0, cleanups = 0;
        var returning = modals.CloseToAsync(a, back.Token, Transitions.Async(context =>
        {
            runs++;
            playback = context.CancellationToken;
            return writer.Task;
        }, _ => cleanups++));
        host.Tick();
        var closeB = modals.CloseAsync(b, left.Token);
        var closeC = modals.CloseAsync(c, right.Token);
        if (withdrawReturn)
        {
            back.Cancel();
            host.Tick();
        }
        if (withdrawB) left.Cancel();
        if (withdrawC) right.Cancel();
        host.Tick();
        var stopped = playback.IsCancellationRequested;
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        Assert.Equal(withdrawReturn && (withdrawB || withdrawC), stopped);
        Assert.Equal(1, runs);
        Assert.Equal(1, cleanups);
        AssertResult(returning, withdrawReturn);
        if (withdrawReturn && withdrawC && !withdrawB)
            Assert.Throws<InvalidOperationException>(closeB.GetResult);
        else AssertResult(closeB, withdrawB);
        AssertResult(closeC, withdrawC);
        bool retainC = withdrawReturn && withdrawC;
        bool retainB = retainC || withdrawReturn && withdrawB;
        Assert.Equal(retainC ? 0 : 1, third.Closes);
        Assert.Equal(retainB ? 0 : 1, second.Closes);
        Assert.Same(retainC ? c : retainB ? b : a, modals.Top);
        Assert.True(modals.Top!.Instance!.IsInteractive);
    }

    private static void AssertResult(UIOperation request, bool cancelled)
    {
        Assert.True(request.IsCompleted);
        if (cancelled) Assert.Throws<OperationCanceledException>(request.GetResult);
        else request.GetResult();
    }

    [Fact]
    public async Task FirstFinalWriteEndsCancellationForEveryRequester()
    {
        var display = new Display();
        await using var ui = new UIContext(host, display, host);
        await panels.AttachAsync(ui.Root, "Panels");
        var open = panels.OpenAsync(screen);
        host.Tick();
        var window = open.GetResult();
        using var cancel = new CancellationTokenSource();
        var call = panels.CloseAsync(window, cancel.Token);
        var joined = panels.CloseAsync(window, cancel.Token);
        display.Hide = cancel.Cancel;
        host.Tick();
        Assert.True(cancel.IsCancellationRequested);
        call.GetResult();
        joined.GetResult();
        Assert.False(window.Published);
    }

    [Fact]
    public async Task TargetedCloseAfterAnEarlierPopKeepsTheNextWindowIntact()
    {
        await using var ui = await Create();
        var original = OpenModal();
        var view = original.View;
        var pop = modals.CloseCurrentAsync();
        var open = modals.OpenAsync(screen);
        var close = modals.CloseAsync(original);
        host.Tick();
        pop.GetResult();
        host.Tick();
        var next = open.GetResult();
        host.Tick();
        close.GetResult();
        Assert.Equal(1, view.Closes);
        Assert.Same(next, modals.Top);
        Assert.True(next.View.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task QueuedReturnCanWithdrawBeforeTheHeadHasFinished()
    {
        await using var ui = await Create();
        var first = OpenModal();
        var writer = new TaskCompletionSource<bool>();
        var open = modals.OpenAsync(screen, transition: Transitions.Async(_ => writer.Task));
        host.Tick();
        var canceled = modals.CloseToAsync(first, new CancellationToken(true));
        Assert.False(canceled.IsCompleted);
        host.Tick();
        bool delivered = canceled.IsCompleted;
        writer.SetResult(true);
        host.Tick();
        Assert.True(delivered);
        Assert.Throws<OperationCanceledException>(canceled.GetResult);
        Assert.Same(open.GetResult(), modals.Top);
    }

    [Fact]
    public async Task WithdrawingARequestDeliversOnlyAfterTheBatch()
    {
        await using var ui = await Create();
        var modal = OpenModal();
        var stale = modals.CloseAsync(modal, new CancellationToken(true));
        var active = modals.CloseAsync(modal);
        bool delivered = false;
        var open = panels.OpenAsync(new Window<Screen>("Inspect", () =>
        {
            delivered = stale.IsCompleted || active.IsCompleted;
            return new Screen();
        }));
        host.Tick();
        open.GetResult();
        active.GetResult();
        Assert.Throws<OperationCanceledException>(stale.GetResult);
        Assert.False(delivered);
    }

    [Fact]
    public async Task InactiveDialogContainerRejectsWorkBeforeLoading()
    {
        await using var ui = await Create();
        var open = panels.OpenAsync(screen);
        host.Tick();
        var owner = open.GetResult();
        var nested = new ModalContainerNode();
        await nested.AttachAsync(owner.View, "Questions");
        var hide = panels.HideAsync(owner);
        host.Tick();
        hide.GetResult();
        Assert.False(nested.IsActive);
        var request = nested.EnqueueDialogAsync(new Window<Question, ValueTuple, bool>("Question"));
        Assert.False(request.IsCompleted);
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => request.GetResult());
        Assert.Single(loader.Loaded);
        Assert.Null(ui.InputOwner);
        Assert.Null(ui.PendingModal);
    }

    [Fact]
    public async Task ADialogCannotPublishWhenItsParentHidesInTheSameBatch()
    {
        await using var ui = await Create();
        var open = panels.OpenAsync(screen);
        host.Tick();
        var owner = open.GetResult();
        var nested = new ModalContainerNode();
        await nested.AttachAsync(owner.View, "Questions");
        var request = nested.OpenAsync(screen);
        var hide = panels.HideAsync(owner);
        host.Tick();
        hide.GetResult();
        Assert.Throws<InvalidOperationException>(() => request.GetResult());
        Assert.False(nested.IsVisible);
        Assert.Null(ui.InputOwner);
        Assert.Null(ui.PendingModal);
    }
}
