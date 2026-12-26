using Xunit;

namespace UIFramework.Tests;

public sealed class RegisteredBulkCloseTests
{
    private sealed class Screen : CounterView
    {
        internal Action? Leaving;
        internal int ExitNotifications;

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

    private async Task<UIContext> Create()
    {
        host.FocusHost = resources;
        var ui = new UIContext(host, resources, host);
        ui.Register(() => new Screen(), "Menu", WindowInstanceMode.Multiple);
        ui.Register(() => new Result(), "Result");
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

    [Fact]
    public async Task VisibleAndHiddenPanelsAndTheirWaitersAllObserveOneReplacement()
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
        first.Leaving = second.Leaving = () => observed.Add(panels.TryGet<Result>(out var result) && result.IsInteractive);
        var close = panels.CloseAllAsync();
        var replacement = Commit(panels.OpenAsync<Result>());
        close.GetResult();
        Assert.True(waiting.IsCompletedSuccessfully);
        Assert.Equal(new[] { true, true }, observed);
        Assert.Equal(1, first.Exited);
        Assert.Equal(1, second.Exited);
        Assert.Equal(1, hidden.Exited);
        Assert.Same(replacement, Assert.Single(panels.Children));
        Assert.True(replacement.IsInteractive);
        var finish = panels.CloseAllAsync();
        host.Tick();
        finish.GetResult();
        Assert.Empty(panels.Children);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task StackReplacesAnExistingSingleWithoutRevealingIt()
    {
        await using var ui = await Create();
        var root = Commit(stack.PushAsync<Result>());
        var first = Commit(stack.PushAsync<Screen>());
        var top = Commit(stack.PushAsync<Screen>());
        var close = stack.CloseAllAsync();
        var replacement = Commit(stack.PushAsync<Result>());
        close.GetResult();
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
    public async Task ModalReplacementPreservesBackgroundFocusAndCancelsTheQuestion()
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
        var replacement = Commit(modals.OpenAsync<Result>());
        close.GetResult();
        Assert.True(question.IsCanceled);
        Assert.Equal(1, top.Exited);
        Assert.Equal(1, first.Activated);
        Assert.Equal(oldActivations, background.Activated);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationOrFailedLoadPreservesCommittedStack(bool cancel)
    {
        await using var ui = await Create();
        var page = Commit(stack.PushAsync<Screen>());
        using var stop = new CancellationTokenSource();
        var failure = new IOException("Missing result");
        if (cancel) resources.LoadGate = new();
        else resources.LoadFailure = failure;
        var clear = stack.CloseAllAsync(stop.Token);
        var replacement = stack.PushAsync<Result>();
        host.Tick();
        if (cancel)
        {
            Assert.False(clear.IsCompleted || replacement.IsCompleted || page.IsInteractive);
            stop.Cancel();
            host.Tick();
            Assert.True(replacement.IsCanceled);
            Assert.ThrowsAny<OperationCanceledException>(clear.GetResult);
            resources.LoadGate!.SetResult(true);
        }
        else
        {
            Assert.Same(failure, Assert.Throws<IOException>(clear.GetResult));
            Assert.Same(failure, replacement.Exception!.InnerException);
        }
        Assert.True(page.IsInteractive);
        Assert.Equal(0, page.Exited);
        Assert.Same(page, Assert.Single(stack.History));
    }

    [Fact]
    public async Task PendingAndQueuedOpeningsAreCanceledBeforeClear()
    {
        await using var ui = await Create();
        var screen = Commit(panels.OpenAsync<Screen>());
        resources.LoadGate = new();
        var pending = panels.OpenAsync<Result>();
        host.Tick();
        var queued = panels.OpenAsync<Screen>();
        var clear = panels.CloseAllAsync();
        host.Tick();
        resources.LoadGate.SetResult(true);
        host.Tick();
        Assert.True(pending.IsCanceled && queued.IsCanceled);
        clear.GetResult();
        Assert.Equal(1, screen.Exited);
        Assert.Empty(panels.Children);
    }

    [Fact]
    public async Task OnlyTheLastConsecutiveClearPairsWithTheTypedReplacement()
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
    public async Task CrossApiReplacementSupersedesTheOnlyLoadingOpening(bool typedResult)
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
        Assert.False(clear.IsCompleted);
        resources.LoadGate.SetResult(true);
        host.Tick();
        host.Tick();
        if (typedResult) Assert.True(pendingRegistered!.IsCanceled);
        else Assert.ThrowsAny<OperationCanceledException>(() => pendingTyped!.GetResult());
        clear.GetResult();
        var replacement = Assert.Single(panels.Children);
        if (typedResult) Assert.Same(typed!.GetResult().View, replacement);
        else Assert.Same(await registered!, replacement);
        Assert.True(replacement.IsInteractive);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EitherCallerCanCancelACrossApiReplacement(bool typedResult, bool cancelClear)
    {
        await using var ui = await Create();
        using var clearToken = new CancellationTokenSource();
        using var openToken = new CancellationTokenSource();
        var definition = new Window<Typed>("Typed");
        if (typedResult) Commit(panels.OpenAsync<Screen>());
        else
        {
            var first = panels.OpenAsync(definition);
            host.Tick();
            first.GetResult();
        }
        var previous = Assert.Single(panels.Children);
        resources.LoadGate = new();
        var clear = panels.CloseAllAsync(clearToken.Token);
        var typed = typedResult ? panels.OpenAsync(definition, openToken.Token) : null;
        var registered = typedResult ? null : panels.OpenAsync<Result>(cancellationToken: openToken.Token);
        host.Tick();
        Assert.False(clear.IsCompleted || previous.IsInteractive);
        (cancelClear ? clearToken : openToken).Cancel();
        host.Tick();
        host.Tick();
        Assert.ThrowsAny<OperationCanceledException>(clear.GetResult);
        if (typedResult) Assert.ThrowsAny<OperationCanceledException>(() => typed!.GetResult());
        else Assert.True(registered!.IsCanceled);
        resources.LoadGate.SetResult(true);
        host.Tick();
        Assert.Same(previous, Assert.Single(panels.Children));
        Assert.True(previous.IsInteractive);
    }

    [Fact]
    public async Task MixedPanelWaitsForRegisteredAndTypedRemovalAndKeepsTheNewOpening()
    {
        await using var ui = await Create();
        var registered = Commit(panels.OpenAsync<Screen>());
        var definition = new Window<Typed>("Typed");
        var first = panels.OpenAsync(definition);
        host.Tick();
        var typed = first.GetResult().View;
        var clear = panels.CloseAllAsync();
        var replacement = panels.OpenAsync(definition);
        host.Tick();
        clear.GetResult();
        Assert.Equal(1, registered.Exited);
        Assert.Equal(1, typed.Closed);
        Assert.Same(replacement.GetResult().View, Assert.Single(panels.Children));
        Assert.True(replacement.GetResult().View.IsInteractive);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task PanelWaitsForTheResultAcrossBothApis(bool typedResult, bool fail, bool mixed)
    {
        await using var ui = await Create();
        var registered = mixed || typedResult ? Commit(panels.OpenAsync<Screen>()) : null;
        var definition = new Window<Typed>("Typed");
        Typed? typed = null;
        if (mixed || !typedResult)
        {
            var first = panels.OpenAsync(definition);
            host.Tick();
            typed = first.GetResult().View;
        }
        var previous = panels.Children.ToArray();
        var failure = new IOException("Result load failed");
        resources.LoadGate = new();
        if (fail) resources.LoadFailure = failure;
        var clear = panels.CloseAllAsync();
        var opening = typedResult ? panels.OpenAsync(definition) : null;
        var other = typedResult ? null : panels.OpenAsync<Result>();
        host.Tick();
        Assert.False(clear.IsCompleted);
        Assert.All(previous, view => Assert.True(view.IsVisible && !view.IsInteractive));
        Assert.Equal(0, (registered?.ExitNotifications ?? 0) + (typed?.Closed ?? 0));
        resources.LoadGate.SetResult(true);
        host.Tick();
        host.Tick();
        if (fail)
        {
            Assert.Same(failure, Assert.Throws<IOException>(clear.GetResult));
            if (typedResult) Assert.Same(failure, Assert.Throws<IOException>(() => opening!.GetResult()));
            else Assert.Same(failure, other!.Exception!.InnerException);
            Assert.All(previous, view => Assert.True(view.IsInteractive));
            Assert.Equal(0, (registered?.ExitNotifications ?? 0) + (typed?.Closed ?? 0));
            Assert.Equal(previous, panels.Children);
        }
        else
        {
            clear.GetResult();
            if (registered != null) Assert.Equal(1, registered.ExitNotifications);
            if (typed != null) Assert.Equal(1, typed.Closed);
            var replacement = Assert.Single(panels.Children);
            if (typedResult) Assert.Same(opening!.GetResult().View, replacement);
            else Assert.Same(await other!, replacement);
            Assert.True(replacement.IsInteractive);
        }
    }
}
