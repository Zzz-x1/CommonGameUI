using Xunit;

namespace UIFramework.Tests;

public sealed class RegisteredSchedulingTests
{
    private sealed class Page : UINode
    {
        internal Action? Entered, Exited;
        internal int Closed;

        protected override void OnEntered(LifecycleContext context)
        {
            Entered?.Invoke();
        }

        protected override void OnExited(LifecycleContext context)
        {
            Closed++;
            Exited?.Invoke();
        }
    }

    private sealed class TypedPage : WindowView
    {
        internal Action? Entered;

        protected override void OnEntered(LifecycleContext context)
        {
            Entered?.Invoke();
        }
    }

    private sealed class InputControl(int depth, IOException? error = null) : NodeLifecycle
    {
        internal MemoryElement Display = null!;
        internal int EnteredCount;

        public override async Task InitializeAsync(IUINode node, CancellationToken token)
        {
            for (int i = 0; i < depth; i++)
            {
                var child = new UINode();
                await child.AttachAsync(node, i == depth - 1 ? "Button" : "Body", new MemoryElement(),
                    token, initiallyVisible: true);
                node = child;
            }
            Display = (MemoryElement)node.Element!;
            Display.EnableFailure = error;
        }

        public override void Entered(LifecycleContext context)
        {
            EnteredCount++;
        }
    }

    private sealed class CustomContainer : ContainerNode
    {
        private UINode? _shown;

        protected override bool IsPresented(UINode child)
        {
            return child == _shown;
        }

        internal Task<Page> Open()
        {
            return OperateAsync("Open", async token =>
            {
                var page = (Page)await AcquireAsync<Page>(null, token);
                var enter = Describe(page, LifecycleReason.Open, null, page);
                await PrepareChangeAsync(null, enter, token, false);
                _shown = page;
                CompleteChange(enter, null, null, page, enter);
                return page;
            }, default);
        }

        internal Task Close(Page page)
        {
            return CloseInstanceAsync(page, async (node, token) =>
            {
                var exit = Describe(node, LifecycleReason.Close, node, null);
                await PrepareChangeAsync(exit, null, token, false);
                _shown = null;
                Action notify = () => CompleteChange(exit, node, exit, null, null);
                await FinishCloseAsync(node, notify);
            }, default).AsTask();
        }
    }

    private sealed class PendingTab(Task initialized) : UINode
    {
        protected override Task OnInitializeAsync(CancellationToken token)
        {
            return initialized.WaitAsync(token);
        }
    }

    private sealed class Animation : IUITransition, IUITransitionRun
    {
        internal readonly TaskCompletionSource<bool> End = new();
        internal int Starts, Restores;
        internal CancellationToken Playback;

        public IUITransitionRun Create(TransitionContext context)
        {
            return this;
        }

        public Task PlayAsync(CancellationToken token)
        {
            Starts++;
            Playback = token;
            return End.Task;
        }

        public void Restore()
        {
            Restores++;
        }
    }

    private readonly ManualHost host = new();
    private readonly TestHost resources = new();

    [Fact]
    public async Task CustomContainerNotifiesAfterAllReadyContainersHavePublished()
    {
        await using var ui = new UIContext(host, resources, host);
        var custom = new CustomContainer();
        await custom.AttachAsync(ui.Root, "Custom");
        var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Stack");
        bool observed = false;
        ui.Register(() => new Page { Entered = () => observed = stack.Current?.IsInteractive == true }, "Page");
        ui.Register(() => new CounterView());
        var opening = custom.Open();
        var other = stack.PushAsync<CounterView>();
        Assert.False(observed);
        host.Tick();
        Assert.True(opening.IsCompletedSuccessfully && other.IsCompletedSuccessfully);
        Assert.True(observed);
        var page = await opening;
        bool observedClose = false;
        page.Exited = () => observedClose = stack.Current == null && page.State == NodeState.Ready;
        var closing = custom.Close(page);
        var pop = stack.PopAsync(false);
        Assert.True(page.IsInteractive);
        host.Tick();
        Assert.True(closing.IsCompletedSuccessfully && pop.IsCompletedSuccessfully);
        Assert.True(observedClose);
        Assert.Equal(1, page.Closed);
        Assert.Equal(NodeState.Disposed, page.State);
        Assert.Equal(1, Assert.Single(resources.Loaded).Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPushCancelsOnlyDependentReturns(bool cancel)
    {
        await using var ui = new UIContext(host, resources, host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        ui.Register(() => new Page());
        var opening = pages.PushAsync<Page>();
        host.Tick();
        var page = await opening;
        var next = pages.PushAsync<CounterView>(cancellationToken: new CancellationToken(cancel));
        var first = pages.PopAsync(false);
        var second = pages.PopAsync(false);
        var target = pages.PopToAsync(page);
        host.Tick();
        host.Tick();
        if (cancel) Assert.True(next.IsCanceled);
        else Assert.IsType<KeyNotFoundException>(next.Exception!.InnerException);
        Assert.True(first.IsCanceled && second.IsCanceled);
        Assert.True(target.IsCompletedSuccessfully);
        Assert.Same(page, pages.Current);
        Assert.True(page.IsInteractive);
    }

    [Fact]
    public async Task DuplicateBindWhileInitializingLeavesOnlyTheFirstChild()
    {
        await using var ui = new UIContext(host, resources, host);
        var tabs = new TabContainerNode();
        await tabs.AttachAsync(ui.Root, "Tabs");
        var ready = new TaskCompletionSource<bool>();
        var page = new PendingTab(ready.Task);
        var first = tabs.BindAsync("Item", page);
        var other = new Page();
        await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.BindAsync("Item", other));
        Assert.Equal(NodeState.Detached, other.State);
        ready.SetResult(true);
        await first;
        Assert.Same(page, Assert.Single(tabs.Children));
        Assert.Same(page, tabs.Items["Item"]);
    }

    public static IEnumerable<object[]> InputCases()
    {
        bool[] flags = [false, true];
        foreach (var scenario in flags)
        foreach (var typedOther in flags)
        foreach (var typedInventory in flags)
        foreach (var otherFirst in flags)
            yield return [scenario, typedOther, typedInventory, otherFirst];
    }

    private static Task OpenInventory(UIContext ui, StackContainerNode stack, bool typed,
        InputControl control, Action entered)
    {
        if (typed)
        {
            var page = new TypedPage { Entered = entered };
            page.AddLifecycle(control);
            return stack.PushAsync(new Window<TypedPage>("Inventory", () => page)).AsTask();
        }
        ui.Register(() => new Page { Entered = entered }, "Inventory", configure: node => node.AddLifecycle(control));
        return stack.PushAsync<Page>(playAnimation: false);
    }

    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task FailedInputWriteRestoresOnlyItsStack(bool nested, bool typedFailure, bool typedSuccess, bool failedFirst)
    {
        await using var ui = new UIContext(host, resources, host);
        var left = new StackContainerNode();
        var right = new StackContainerNode();
        await left.AttachAsync(ui.Root, "Left", new MemoryElement());
        await right.AttachAsync(ui.Root, "Right", new MemoryElement());
        ui.Register(() => new CounterView(), "Previous");
        Task previous = typedFailure
            ? right.PushAsync(new Window<TypedPage>("Previous", windowMode: WindowInstanceMode.Multiple)).AsTask()
            : right.PushAsync<CounterView>(playAnimation: false);
        host.Tick();
        await previous;
        var prior = Assert.Single(right.History);
        var error = new IOException("Cannot enable input");
        var failure = new InputControl(nested ? 1 : 0, error);
        var equipment = new TypedPage();
        equipment.AddLifecycle(failure);
        ui.Register(() => new UINode(), "Equipment", configure: node => node.AddLifecycle(failure));
        Task Fail()
        {
            if (typedFailure)
                return right.PushAsync(new Window<TypedPage>("Equipment", () => equipment,
                    windowMode: WindowInstanceMode.Multiple)).AsTask();
            return right.PushAsync<UINode>(playAnimation: false);
        }

        bool priorInteractiveOnEnter = false;
        void Observe()
        {
            priorInteractiveOnEnter = right.Current == prior && prior.IsInteractive;
        }
        var control = new InputControl(1);
        var failed = failedFirst ? Fail() : null;
        var opened = OpenInventory(ui, left, typedSuccess, control, Observe);
        failed ??= Fail();
        host.Tick();

        Assert.True(failed.IsFaulted);
        Assert.Same(error, failed.Exception!.InnerException);
        Assert.Same(error, Assert.Single(host.Errors));
        Assert.Equal(0, failure.EnteredCount);
        Assert.Same(prior, Assert.Single(right.History));
        Assert.Same(prior, Assert.Single(right.Children));
        Assert.Same(prior, right.Current);
        Assert.True(prior.IsInteractive && ((MemoryElement)prior.Element!).Interactive);
        Assert.True(opened.IsCompletedSuccessfully);
        var inventory = Assert.Single(left.History);
        Assert.True(inventory.IsInteractive && ((MemoryElement)inventory.Element!).Interactive);
        Assert.Equal(1, control.EnteredCount);
        Assert.True(priorInteractiveOnEnter);
        var child = Assert.Single(inventory.Children);
        Assert.True(child.IsInteractive && control.Display.Interactive);
        Assert.True(child.IsVisible && control.Display.Visible);
    }

    [Fact]
    public async Task IndependentFailuresKeepTheirOriginalErrorsAndPublishTheSuccessfulPush()
    {
        await using var ui = new UIContext(host, resources, host);
        var equipment = new StackContainerNode();
        var inventory = new StackContainerNode();
        var settings = new StackContainerNode();
        await equipment.AttachAsync(ui.Root, "Equipment", new MemoryElement());
        await inventory.AttachAsync(ui.Root, "Inventory", new MemoryElement());
        await settings.AttachAsync(ui.Root, "Settings", new MemoryElement());
        var first = new IOException("Equipment button");
        var last = new IOException("Settings button");
        var page = new TypedPage();
        page.AddLifecycle(new InputControl(1, first));
        ui.Register(() => new CounterView(), "Settings", configure: node => node.AddLifecycle(new InputControl(1, last)));

        var typed = equipment.PushAsync(new Window<TypedPage>("Equipment", () => page));
        var opened = inventory.PushAsync(new Window<TypedPage>("Inventory"));
        var registered = settings.PushAsync<CounterView>();
        host.Tick();

        Assert.Same(first, Assert.Throws<IOException>(() => typed.GetResult()));
        Assert.Same(last, registered.Exception!.InnerException);
        Assert.Equal(new[] { first, last }, host.Errors);
        Assert.Null(equipment.Current);
        Assert.Null(settings.Current);
        Assert.Same(opened.GetResult().View, inventory.Current);
        Assert.True(inventory.Current!.IsInteractive);
    }

    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task ModalOutcomeDeterminesIndependentOpeningInput(bool fail, bool typedModal, bool typedPage, bool modalFirst)
    {
        await using var ui = new UIContext(host, resources, host);
        var pages = new StackContainerNode();
        var modals = new ModalContainerNode();
        await pages.AttachAsync(ui.Root, "Pages", new MemoryElement());
        await modals.AttachAsync(ui.Root, "Dialogs", new MemoryElement());
        var error = new IOException("Cannot enable reward");
        var rewardButton = new InputControl(2, fail ? error : null);
        var reward = new TypedPage();
        reward.AddLifecycle(rewardButton);
        ui.Register(() => new CounterView(), "Reward", configure: node => node.AddLifecycle(rewardButton));
        Task ShowReward()
        {
            if (typedModal)
                return modals.OpenAsync(new Window<TypedPage>("Reward", () => reward)).AsTask();
            return modals.OpenAsync<CounterView>(playAnimation: false);
        }

        var inventoryButton = new InputControl(2);
        bool? interactiveOnEnter = null;
        void Observe()
        {
            interactiveOnEnter = pages.Current?.IsInteractive;
        }
        var dialog = modalFirst ? ShowReward() : null;
        var opened = OpenInventory(ui, pages, typedPage, inventoryButton, Observe);
        dialog ??= ShowReward();
        host.Tick();

        Assert.True(opened.IsCompletedSuccessfully);
        Assert.Equal(fail, interactiveOnEnter);
        Assert.Equal(fail, pages.Current!.IsInteractive);
        Assert.True(inventoryButton.Display.Visible);
        Assert.Equal(fail, inventoryButton.Display.Interactive);
        Assert.Null(ui.PendingModal);
        if (fail)
        {
            Assert.True(dialog.IsFaulted);
            Assert.Same(error, dialog.Exception!.InnerException);
            Assert.Same(error, Assert.Single(host.Errors));
            Assert.Equal(0, rewardButton.EnteredCount);
            Assert.Null(modals.Current);
            Assert.Null(ui.InputOwner);
        }
        else
        {
            Assert.True(dialog.IsCompletedSuccessfully);
            Assert.Same(modals.Current, ui.InputOwner);
            Assert.True(rewardButton.Display.Visible && rewardButton.Display.Interactive);
            var close = modals.Current!.CloseAsync();
            host.Tick();
            close.GetResult();
            Assert.True(pages.Current.IsInteractive);
            Assert.True(inventoryButton.Display.Interactive);
            Assert.Empty(host.Errors);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearStopsEarlierPushPlaybackBeforeTheNextPush(bool typed)
    {
        await using var ui = new UIContext(host, resources, host);
        var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Pages", new MemoryElement());
        var animation = new Animation();
        ui.Register(() => new Page { Transition = animation }, "Inventory");
        ui.Register(() => new CounterView(), "Result");
        Task earlier = typed
            ? stack.PushAsync(new Window<TypedPage>("Inventory"), transition: animation).AsTask()
            : stack.PushAsync<Page>();
        host.Tick();
        Assert.Equal(1, animation.Starts);
        var clear = stack.CloseAllAsync();
        Task later = typed
            ? stack.PushAsync(new Window<TypedPage>("Result")).AsTask()
            : stack.PushAsync<CounterView>();
        Assert.False(animation.Playback.IsCancellationRequested);
        host.Tick();
        var stopping = animation.Playback.IsCancellationRequested && !clear.IsCompleted && !later.IsCompleted;
        animation.End.SetResult(true);
        for (int i = 0; i < 4; i++)
            host.Tick();
        Assert.True(stopping);
        Assert.True(earlier.IsCanceled);
        Assert.Equal(1, animation.Restores);
        clear.GetResult();
        Assert.True(later.IsCompletedSuccessfully);
        Assert.True(Assert.Single(stack.History).IsInteractive);
        Assert.Equal(1, resources.Loaded[0].Disposals);
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData("caller")]
    [InlineData("callerWithCleanupFailure")]
    [InlineData("viewDisposed")]
    public async Task CancelingAnOpenReportsOnlyActualCleanupFailures(string reason)
    {
        await using var ui = new UIContext(host, resources, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        var animation = new Animation();
        var page = new Page { Transition = animation };
        ui.Register(() => page, "Inventory");
        using var stop = new CancellationTokenSource();
        var opening = panels.OpenAsync<Page>(cancellationToken: stop.Token);
        host.Tick();
        var display = Assert.Single(resources.Loaded);
        if (reason == "callerWithCleanupFailure") display.DisposeFailure = new IOException("Inventory cleanup failed");
        ValueTask disposal = default;
        if (reason == "viewDisposed") disposal = page.DisposeAsync();
        else stop.Cancel();
        host.Tick();
        animation.End.SetResult(true);
        for (int frame = 0; frame < 4; frame++)
            host.Tick();
        Assert.True(disposal.IsCompleted);
        await disposal;
        Assert.True(animation.Playback.IsCancellationRequested);
        Assert.True(opening.IsCanceled);
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(1, display.Disposals);
        Assert.Empty(panels.Children);
        if (display.DisposeFailure != null)
        {
            Assert.Same(display.DisposeFailure, Assert.Single(UIFailure.GetSecondaryExceptions(canceled)));
            Assert.Same(display.DisposeFailure, Assert.Single(host.Errors));
        }
        else Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task DisposingAViewDuringInitializationCancelsTheOpenWithoutLogging()
    {
        await using var ui = new UIContext(host, resources, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        var view = new PendingTab(new TaskCompletionSource<bool>().Task);
        ui.Register(() => view, "Inventory");
        var opening = panels.OpenAsync<PendingTab>();
        host.Tick();
        Assert.Equal(NodeState.Initializing, view.State);
        var disposal = view.DisposeAsync();
        for (int frame = 0; frame < 4; frame++)
            host.Tick();
        Assert.True(disposal.IsCompleted);
        await disposal;
        Assert.True(opening.IsCanceled);
        Assert.Equal(1, Assert.Single(resources.Loaded).Disposals);
        Assert.Empty(panels.Children);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task UnrelatedCancellationThrownByAViewIsReported()
    {
        await using var ui = new UIContext(host, resources, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        var failure = new OperationCanceledException(new CancellationToken(true));
        ui.Register(() => new CounterView { EnterFailure = failure }, "Inventory");
        var opening = panels.OpenAsync<CounterView>();
        host.Tick();
        Assert.Same(failure, await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening));
        Assert.Same(failure, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task NoSideEffectsUntilFrameAndShutdownNeedsNoFurtherTick()
    {
        var ui = new UIContext(host, resources, host);
        var modal = new ModalContainerNode();
        await modal.AttachAsync(ui.Root, "Modal", new MemoryElement());
        int created = 0;
        ui.Register(() =>
        {
            created++;
            return new Page();
        }, "Page");
        using var cancel = new CancellationTokenSource();
        var canceled = modal.OpenAsync<Page>(cancellationToken: cancel.Token);
        cancel.Cancel();
        Assert.False(canceled.IsCompleted);
        host.Tick();
        Assert.True(canceled.IsCanceled);
        var pending = modal.OpenAsync<Page>();
        Assert.False(pending.IsCompleted);
        Assert.True(modal.IsInteractive);
        Assert.Null(ui.InputOwner);
        Assert.Empty(resources.Loaded);
        Assert.Equal(0, created);
        await ui.DisposeAsync();
        Assert.True(pending.IsCanceled);
        Assert.Empty(resources.Loaded);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task ResourceCompletionAndCallbackRequestsWaitForAnotherFrame()
    {
        await using var ui = new UIContext(host, resources, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        Task? next = null;
        var page = new Page();
        page.Entered = () => next = page.CloseAsync().AsTask();
        ui.Register(() => page, "Page");
        resources.LoadGate = new();
        var opened = panels.OpenAsync<Page>();
        host.Tick();
        Assert.False(panels.IsInteractive);
        resources.LoadGate.SetResult(true);
        Assert.Empty(resources.Loaded);
        Assert.False(opened.IsCompleted);
        host.Tick();
        Assert.True(opened.IsCompletedSuccessfully);
        Assert.Same(page, await opened);
        Assert.True(page.IsInteractive);
        Assert.NotNull(next);
        Assert.False(next.IsCompleted);
        host.Tick();
        Assert.True(next.IsCompletedSuccessfully);
        Assert.Equal(1, page.Closed);
        var expired = page.CloseAsync();
        Assert.False(expired.IsCompleted);
        host.Tick();
        expired.GetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedContainersPrepareInAcceptanceOrderAndSharePublication(bool typedFirst)
    {
        await using var ui = new UIContext(host, resources, host);
        var left = new StackContainerNode();
        var right = new StackContainerNode();
        await left.AttachAsync(ui.Root, "Left", new MemoryElement());
        await right.AttachAsync(ui.Root, "Right", new MemoryElement());
        var trace = new List<string>();
        var entered = new List<string>();
        void Observe(string side)
        {
            entered.Add(left.Current?.IsInteractive == true && right.Current?.IsInteractive == true ? side : "incomplete");
        }
        ui.Register(() =>
        {
            trace.Add("left");
            return new Page { Entered = () => Observe("left") };
        }, "Left");
        var typed = new Window<TypedPage>("Right", () =>
        {
            trace.Add("right");
            return new TypedPage { Entered = () => Observe("right") };
        });
        var second = typedFirst ? right.PushAsync(typed) : null;
        var first = left.PushAsync<Page>();
        second ??= right.PushAsync(typed);
        Assert.Empty(trace);
        host.Tick();
        Assert.Equal(typedFirst ? ["right", "left"] : new[] { "left", "right" }, trace);
        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompleted);
        Assert.Equal(trace, entered);
        Assert.Same(second.GetResult().View, right.Current);
    }

    [Fact]
    public async Task PreCanceledLeaderCannotSelectTheSurvivingCloseAnimation()
    {
        await using var ui = new UIContext(host, resources, host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        ui.Register(() => new Page(), "Page");
        var opening = panels.OpenAsync<Page>();
        host.Tick();
        var page = await opening;
        var animation = new Animation();
        page.Transition = animation;
        var canceled = page.CloseAsync(playAnimation: true, new CancellationToken(true));
        var close = page.CloseAsync(playAnimation: false);
        Assert.True(page.IsInteractive);
        host.Tick();
        Assert.Throws<OperationCanceledException>(canceled.GetResult);
        close.GetResult();
        Assert.Equal(0, animation.Starts);
        Assert.Equal(1, page.Closed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task ReturnAndTwoIndependentClosesResolveAfterPlaybackStops(int canceled)
    {
        await using var ui = new UIContext(host, resources, host);
        var modals = new ModalContainerNode();
        modals.DisableBackdrop();
        await modals.AttachAsync(ui.Root, "Modal", new MemoryElement());
        ui.Register(() => new Page(), "Page", windowMode: WindowInstanceMode.Multiple);
        async Task<Page> Open()
        {
            var opening = modals.OpenAsync<Page>();
            host.Tick();
            Assert.True(opening.IsCompletedSuccessfully);
            return await opening;
        }
        var a = await Open();
        var b = await Open();
        var c = await Open();
        var animation = new Animation();
        c.Transition = animation;
        using var back = new CancellationTokenSource();
        using var closeB = new CancellationTokenSource();
        using var closeC = new CancellationTokenSource();
        var returning = modals.CloseToAsync(a, cancellationToken: back.Token);
        host.Tick();
        var bRequest = b.CloseAsync(cancellationToken: closeB.Token);
        var cRequest = c.CloseAsync(cancellationToken: closeC.Token);
        Assert.Equal(1, animation.Starts);
        if ((canceled & 1) != 0) back.Cancel();
        host.Tick();
        if ((canceled & 2) != 0) closeB.Cancel();
        if ((canceled & 4) != 0) closeC.Cancel();
        host.Tick();
        if (canceled == 7)
        {
            Assert.True(animation.Playback.IsCancellationRequested);
            Assert.False(bRequest.IsCompleted);
            Assert.False(cRequest.IsCompleted);
        }
        animation.End.SetResult(true);
        Assert.Same(c, modals.Current);
        host.Tick();
        host.Tick();
        var expected = canceled switch { 3 => b, 5 or 7 => c, _ => a };
        Assert.Same(expected, modals.Current);
        Assert.Same(expected, ui.InputOwner);
        Assert.True(expected.IsInteractive);
        Assert.True(((MemoryElement)expected.Element!).Interactive);
        Assert.Equal(0, a.Closed);
        Assert.Equal(expected == c ? 0 : 1, c.Closed);
        Assert.Equal(expected == a ? NodeState.Disposed : NodeState.Ready, b.State);
        Assert.Equal(canceled == 3 ? 2 : 1, animation.Starts);
        Assert.Equal(animation.Starts, animation.Restores);
        var requests = new[] { returning, bRequest.AsTask(), cRequest.AsTask() };
        for (int i = 0; i < requests.Length; i++)
        {
            var request = requests[i];
            Assert.True(request.IsCompleted);
            if ((canceled & (1 << i)) != 0)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            else if (canceled == 5 && i == 1)
                await Assert.ThrowsAsync<InvalidOperationException>(() => request);
            else await request;
        }
    }
}
