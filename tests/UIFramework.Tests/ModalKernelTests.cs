using Xunit;

namespace UIFramework.Tests;

public sealed class ModalKernelTests
{
    private sealed class Button : IWindowButtonGate
    {
        public event Action? Clicked;
        internal bool Blocked, Disabled;
        public void Protect(bool blocked)
        {
            Blocked = blocked;
        }

        internal void Click()
        {
            if (!Disabled) Clicked?.Invoke();
        }
    }

    private sealed class Settings : WindowView
    {
        internal readonly Button Close = new(), Back = new(), Other = new(), Save = new();
        internal Func<Task> Leave = () => Task.CompletedTask;
        internal TaskCompletionSource<bool> Saving = new();
        internal int Leaves, Inspected, Activations, Closes;
        internal bool Page;

        protected override void OnCreate()
        {
            var leave = CreateInputGroup();
            BindClick(Close, Ask, protect: leave);
            BindClick(Back, Ask, protect: leave);
            BindDismiss(source => source == DismissSource.Escape ? Ask() : Task.CompletedTask, protect: leave);
            var other = CreateInputGroup();
            BindClick(Other, () => Inspected++, protect: other);
            BindClick(Save, () => Saving.Task, protect: Page ? this : other);
        }

        internal async Task Exit()
        {
            await CloseSelfAsync();
        }

        private Task Ask()
        {
            Leaves++;
            return Leave();
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Activations++;
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Question : Dialog<string, bool>
    {
        internal int Activations, Closes, Dismissals;
        internal readonly Button Yes = new(), No = new(), Quit = new();
        internal Task<int>? Load;
        internal int Applied;

        protected override void OnCreate()
        {
            BindClick(Yes, () => Complete(true));
            BindClick(No, () => Complete(false));
            BindClick(Quit, Cancel);
            BindDismiss(source =>
            {
                Dismissals++;
                if (source == DismissSource.Escape) Complete(false);
            });
        }

        protected override void OnOpen()
        {
            if (Load != null) Prepare(_ => Load, value => Applied = value);
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Activations++;
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Prompt : Dialog<int, int>
    {
        protected override void OnCreate()
        {
            BindDismiss(_ => Complete(Parameters));
        }
    }

    private sealed class Backdrop(Func<Task> dismiss) : MemoryElement, IUIBackdrop
    {
        internal Task Dismiss()
        {
            return dismiss();
        }

        public Task ShowAsync(bool animate, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public Task HideAsync(bool animate, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public void Restore(bool visible)
        {
            SetVisible(visible);
        }
    }

    private sealed class Backdrops : IUIBackdropFactory
    {
        internal readonly List<Backdrop> Made = new();
        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> dismiss, CancellationToken token)
        {
            Made.Add(new Backdrop(dismiss));
            return Task.FromResult<IUIBackdrop>(Made[^1]);
        }
    }

    private sealed class Delay : NodeLifecycle
    {
        internal TaskCompletionSource<bool> Gate = new();

        public override Task DisposeAsync(IUINode node)
        {
            return Gate.Task;
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost loader = new();
    private readonly ModalContainerNode modal = new();
    private readonly Backdrops masks = new();
    private readonly Window<Settings> settings = new("Settings", cacheMode: NodeCacheMode.KeepAlive);
    private readonly Window<Question, string, bool> question = new("Question");
    private readonly Window<Prompt, int, int> prompt = new("Prompt");
    private readonly UINode background = new();
    private Question Current => Assert.IsType<Question>(modal.Current);

    private async Task<UIContext> Create(ModalBackdropMode mode = ModalBackdropMode.Shared)
    {
        var ui = new UIContext(host, loader, host);
        await background.AttachAsync(ui.Root, "Lobby", new MemoryElement(), initiallyVisible: true);
        modal.ConfigureBackdrop(masks, mode);
        await modal.AttachAsync(ui.Root, "Modals", new MemoryElement());
        return ui;
    }

    private Settings Open()
    {
        var call = modal.OpenAsync(settings);
        host.Tick();
        return call.GetResult().View;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsSharesLeaveAcrossButtonsAndEscapeThenRetries(bool escapeFirst)
    {
        await using var ui = await Create();
        Assert.False(modal.RequestDismiss(DismissSource.Escape));
        var view = Open();
        view.Leave = async () =>
        {
            view.Back.Click();
            Assert.True(modal.RequestDismiss(DismissSource.Escape));
            if (await modal.ShowDialogAsync(question, "Discard?", view.OpenLifetime)) await view.Exit();
        };
        if (escapeFirst) Assert.True(modal.RequestDismiss(DismissSource.Escape));
        else view.Close.Click();
        view.Back.Click();
        view.Close.Click();
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.True(view.Close.Blocked && view.Back.Blocked);
        Assert.Equal(1, view.Leaves);
        host.Tick();
        Assert.True(view.IsVisible && !view.IsActive);
        Assert.Same(Current, ui.InputOwner);
        await Assert.Single(masks.Made).Dismiss();
        Assert.Equal(1, Current.Dismissals);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.Equal(2, Current.Dismissals);
        host.Tick();
        host.Tick();
        Assert.True(view.IsInteractive && !view.Back.Blocked);
        Assert.Equal(2, view.Activations);
        view.Back.Click();
        host.Tick();
        Current.Yes.Click();
        host.Tick();
        Assert.False(view.IsInteractive);
        host.Tick();
        Assert.Equal(2, view.Leaves);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        Assert.True(background.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task GatesReleaseOnFailureAndCancellationWithoutChangingOtherGroupsOrBusinessState()
    {
        await using var ui = await Create();
        var view = Open();
        var gate = new TaskCompletionSource<bool>();
        view.Leave = () => gate.Task;
        view.Close.Click();
        view.Other.Click();
        view.Save.Click();
        view.Other.Click();
        Assert.Equal(1, view.Inspected);
        view.Back.Disabled = true;
        var error = new Exception();
        gate.SetException(error);
        host.Tick();
        Assert.Same(error, Assert.Single(host.Errors));
        Assert.True(view.Back.Disabled && !view.Back.Blocked && view.Other.Blocked);
        view.Leave = () => Task.FromCanceled(new CancellationToken(true));
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.False(view.Close.Blocked);
        view.Leave = () => throw new InvalidOperationException();
        view.Close.Click();
        Assert.Equal(2, host.Errors.Count);
        Assert.False(view.Close.Blocked);
        view.Saving.SetResult(true);
        host.Tick();
        Assert.False(view.Other.Blocked);
    }

    [Fact]
    public async Task OldCallbackCannotUnlockNewOpeningOrWholePage()
    {
        await using var ui = await Create();
        var old = Open();
        var gate = new TaskCompletionSource<bool>();
        old.Leave = () => gate.Task;
        old.Close.Click();
        var close = modal.CloseAsync(old.Self);
        host.Tick();
        close.GetResult();
        var reopen = modal.OpenAsync(new Window<Settings>("Settings", () => new Settings { Page = true },
            cacheMode: NodeCacheMode.KeepAlive));
        host.Tick();
        var fresh = reopen.GetResult().View;
        Assert.NotSame(old, fresh);
        fresh.Save.Click();
        gate.SetResult(true);
        host.Tick();
        Assert.False(fresh.IsInteractive);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        Assert.Equal(0, fresh.Leaves);
        fresh.Saving.SetResult(true);
        host.Tick();
        Assert.True(fresh.IsInteractive);
    }

    [Fact]
    public async Task ResultLockedBeforeCancellationAndDeliveredOnlyAfterCleanup()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var delay = new Delay();
        var view = new Question();
        view.AddLifecycle(delay);
        var answer = modal.ShowDialogAsync(new Window<Question, string, bool>("Q", () => view), "Buy?", token.Token);
        Assert.False(background.IsInteractive);
        Assert.True(modal.RequestDismiss(DismissSource.Escape));
        host.Tick();
        var queued = modal.EnqueueDialogAsync(question, "Invite");
        int resumes = 0;
        answer.OnCompleted(() => resumes++);
        answer.OnCompleted(() => resumes++);
        view.Yes.Click();
        view.No.Click();
        token.Cancel();
        host.Tick();
        Assert.Null(modal.Current);
        Assert.False(answer.IsCompleted);
        Assert.Single(loader.Loaded);
        delay.Gate.SetResult(true);
        host.Tick();
        Assert.True(answer.GetResult());
        Assert.True(answer.GetResult());
        Assert.Equal(2, resumes);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        host.Tick();
        Assert.Equal("Invite", Current.Parameters);
        Current.Quit.Click();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => queued.GetResult());
    }

    [Theory]
    [InlineData(ModalBackdropMode.Shared)]
    [InlineData(ModalBackdropMode.PerModal)]
    public async Task CoveredCancellationRemovesOnlyExpiredDialog(ModalBackdropMode mode)
    {
        await using var ui = await Create(mode);
        using var token = new CancellationTokenSource();
        var invite = modal.ShowDialogAsync(question, "Invite", token.Token);
        host.Tick();
        var first = Current;
        var alert = Open();
        var backdrop = modal.CurrentBackdrop;
        var pending = modal.EnqueueDialogAsync(question, "Later");
        var worker = new Thread(token.Cancel);
        worker.Start();
        worker.Join();
        Assert.False(invite.IsCompleted);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => invite.GetResult());
        Assert.Same(alert, ui.InputOwner);
        Assert.Same(backdrop, modal.CurrentBackdrop);
        Assert.True(alert.IsInteractive);
        Assert.Equal(1, alert.Activations);
        Assert.Equal(1, first.Closes);
        Assert.Equal(1, first.Activations);
        Assert.False(pending.IsCompleted);
        var close = modal.CloseCurrentAsync();
        host.Tick();
        close.GetResult();
        Assert.Null(modal.Current);
        Assert.All(masks.Made, mask => Assert.Equal(1, mask.Disposals));
        host.Tick();
        Assert.Equal("Later", Current.Parameters);
    }

    [Fact]
    public async Task SimultaneousReturnNeverReactivatesExpiredTarget()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var settingsView = Open();
        var answer = modal.ShowDialogAsync(question, "Expired", token.Token);
        host.Tick();
        var old = Current;
        var top = modal.ShowDialogAsync(prompt, 42);
        host.Tick();
        modal.RequestDismiss(DismissSource.Backdrop);
        token.Cancel();
        host.Tick();
        Assert.Equal(42, top.GetResult());
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Equal(1, old.Activations);
        Assert.Equal(1, old.Closes);
        Assert.Same(settingsView, modal.Current);
        Assert.True(settingsView.IsInteractive);
        host.Tick();
        Assert.Equal(1, old.Closes);
    }

    [Fact]
    public async Task QueueIsIndependentAndYieldsToContinuationBeforePromotion()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var first = modal.EnqueueDialogAsync(question, "Invite A");
        var drop = modal.EnqueueDialogAsync(question, "Expired", token.Token);
        var second = modal.EnqueueDialogAsync(prompt, 8);
        token.Cancel();
        host.Tick();
        Assert.Single(loader.Loaded);
        Assert.Throws<OperationCanceledException>(() => drop.GetResult());
        UIOperation<WindowRef<Settings>>? reward = null;
        first.OnCompleted(() => reward = modal.OpenAsync(settings));
        Current.No.Click();
        host.Tick();
        Assert.False(first.GetResult());
        host.Tick();
        Assert.Same(reward!.GetResult().View, modal.Current);
        Assert.False(second.IsCompleted);
        _ = modal.CloseCurrentAsync();
        host.Tick();
        host.Tick();
        modal.RequestDismiss(DismissSource.Escape);
        host.Tick();
        Assert.Equal(8, second.GetResult());
    }

    [Fact]
    public async Task DuplicateAndCoveredSingleAreRejectedWithoutReplacingAnswer()
    {
        await using var ui = await Create();
        var view = Open();
        var same = modal.OpenAsync(settings);
        host.Tick();
        Assert.Same(view.Self, same.GetResult());
        var answer = modal.ShowDialogAsync(question, "One");
        host.Tick();
        var duplicate = modal.ShowDialogAsync(question, "Two");
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => duplicate.GetResult());
        var covered = modal.OpenAsync(settings);
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => covered.GetResult());
        var bad = modal.CloseAsync(view.Self);
        host.Tick();
        Assert.Throws<InvalidOperationException>(bad.GetResult);
        Assert.Equal("One", Current.Parameters);
        Assert.True(Current.IsInteractive);
        var close = modal.CloseToAsync(view.Self);
        host.Tick();
        close.GetResult();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.True(view.IsInteractive);
    }

    [Fact]
    public async Task SuspendedPreparationCancellationAndLateCompletionDoNotAffectNextQuestion()
    {
        await using var ui = await Create();
        var load = new TaskCompletionSource<int>();
        using var token = new CancellationTokenSource();
        var view = new Question { Load = load.Task };
        var old = modal.ShowDialogAsync(new Window<Question, string, bool>("Question", () => view), "Old", token.Token);
        host.Tick();
        Assert.False(background.IsInteractive);
        token.Cancel();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => old.GetResult());
        Assert.True(background.IsInteractive);
        var next = modal.ShowDialogAsync(question, "New");
        load.SetResult(3);
        host.Tick();
        Assert.Equal(0, view.Applied);
        Assert.Equal("New", Current.Parameters);
        Assert.False(next.IsCompleted);
    }

    [Fact]
    public async Task FailuresAreDeliveredAfterRemovalAndBeforeTheNextInvitation()
    {
        await using var ui = await Create();
        var answer = modal.ShowDialogAsync(question, "A");
        host.Tick();
        var failure = new Exception();
        ((MemoryElement)Current.Element!).DisposeFailure = failure;
        var next = modal.EnqueueDialogAsync(question, "B");
        Current.Yes.Click();
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => answer.GetResult()));
        Assert.Same(failure, Assert.Single(host.Errors));
        host.Tick();
        Assert.Equal("B", Current.Parameters);
        Assert.False(next.IsCompleted);
    }

    [Fact]
    public async Task ContextShutdownSettlesActiveAndQueuedResultsWithoutAFrame()
    {
        var ui = await Create();
        var active = modal.ShowDialogAsync(question, "A");
        var queued = modal.EnqueueDialogAsync(question, "B");
        host.Tick();
        await ui.DisposeAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => active.GetResult());
        Assert.Throws<ObjectDisposedException>(() => queued.GetResult());
        Assert.Equal(1, Assert.Single(masks.Made).Disposals);
    }

    [Fact]
    public async Task NativeReturnFailurePreservesOriginalAndRetiresAnsweredDialog()
    {
        await using var ui = await Create();
        var answer = modal.ShowDialogAsync(question, "A");
        host.Tick();
        var view = Current;
        var failure = new Exception("restore background");
        ((MemoryElement)background.Element!).EnableFailure = failure;
        view.Yes.Click();
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => answer.GetResult()));
        Assert.Contains(failure, host.Errors);
        Assert.Equal(1, view.Closes);
        Assert.Null(modal.Current);
        Assert.Null(ui.InputOwner);
        ((MemoryElement)background.Element!).EnableFailure = null;
    }

    [Fact]
    public async Task PendingCancellationBeatsAnAnswerAndCannotCancelTheNextInstance()
    {
        await using var ui = await Create();
        using var token = new CancellationTokenSource();
        var cached = new Window<Question, string, bool>("Question", cacheMode: NodeCacheMode.KeepAlive);
        var answer = modal.ShowDialogAsync(cached, "Old", token.Token);
        host.Tick();
        var view = Current;
        var reference = view.Self;
        token.Cancel();
        view.Yes.Click();
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        var another = modal.ShowDialogAsync(cached, "New");
        host.Tick();
        Assert.Same(view, Current);
        Assert.NotSame(reference, Current.Self);
        Assert.Throws<InvalidOperationException>(() => modal.CloseAsync(reference));
        Assert.False(another.IsCompleted);
        Current.Yes.Click();
        host.Tick();
        Assert.True(another.GetResult());
    }

    [Fact]
    public async Task FailureCancelsDependentReturnAndTheQueueContinuesAfterCleanup()
    {
        await using var ui = await Create();
        var failure = new Exception();
        loader.LoadFailure = failure;
        var first = modal.EnqueueDialogAsync(question, "One");
        var back = modal.CloseCurrentAsync();
        var second = modal.EnqueueDialogAsync(question, "Two");
        host.Tick();
        Assert.Same(failure, Assert.Throws<Exception>(() => first.GetResult()));
        Assert.Throws<OperationCanceledException>(back.GetResult);
        loader.LoadFailure = null;
        host.Tick();
        Assert.Equal("Two", Current.Parameters);
        Assert.False(second.IsCompleted);
    }

    [Fact]
    public async Task ConcurrentPanelAndDialogUseTheFinalInputOwner()
    {
        await using var ui = await Create();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Cards", new MemoryElement());
        var card = panel.OpenAsync(settings);
        var first = modal.ShowDialogAsync(question, "Question");
        host.Tick();
        var view = card.GetResult().View;
        Assert.False(view.IsInteractive);
        Assert.False(((MemoryElement)view.Element!).Interactive);
        Current.Yes.Click();
        var other = panel.OpenAsync(settings);
        host.Tick();
        Assert.True(first.GetResult());
        Assert.Same(view, other.GetResult().View);
        Assert.True(view.IsInteractive);
        Assert.True(((MemoryElement)view.Element!).Interactive);
    }

    [Fact]
    public async Task NativeLossCancelsOnlyTheTopQuestion()
    {
        await using var ui = await Create();
        var view = Open();
        var first = modal.ShowDialogAsync(question, "Question");
        host.Tick();
        await Current.DisposeAsync();
        Assert.Throws<OperationCanceledException>(() => first.GetResult());
        Assert.Same(view, ui.InputOwner);
        Assert.True(view.IsInteractive);
        Assert.Equal(0, Assert.Single(masks.Made).Disposals);
    }
}
