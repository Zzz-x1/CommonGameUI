using Xunit;

namespace UIFramework.Tests;

public sealed class TypedContainerTests
{
    private sealed class Backdrop(List<Display> order) : Display(order), IUIBackdrop
    {
        public Task ShowAsync(bool playAnimation, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public Task HideAsync(bool playAnimation, CancellationToken token)
        {
            throw new NotSupportedException();
        }

        public void Restore(bool visible)
        {
            SetVisible(visible);
        }
    }

    private class Display(List<Display> order) : IUIElement, IUIResource
    {
        internal TaskCompletionSource<bool>? Cleanup;
        internal Exception? RaiseFailure, RestoreFailure, HideFailure;
        internal int Raises, Released;
        internal Action? Enabled;

        public IUIElement Instantiate(IUIElement? mount)
        {
            order.Add(this);
            return this;
        }

        public void BringToFront()
        {
            Raises++;
            order.Remove(this);
            order.Add(this);
            if (RaiseFailure != null) throw RaiseFailure;
        }

        public object CaptureOrder()
        {
            return order.IndexOf(this);
        }

        public void RestoreOrder(object index)
        {
            if (RestoreFailure != null) throw RestoreFailure;
            order.Remove(this);
            order.Insert((int)index, this);
        }

        public void SetVisible(bool visible)
        {
            if (!visible && HideFailure != null) throw HideFailure;
        }

        public void SetInteractive(bool interactive)
        {
            if (interactive) Enabled?.Invoke();
        }

        public ValueTask DisposeAsync()
        {
            order.Remove(this);
            return Cleanup == null ? default : new ValueTask(Cleanup.Task);
        }

        public void Dispose()
        {
            Released++;
        }
    }

    private sealed class Loader : IUIResourceLoader, IUIBackdropFactory
    {
        internal readonly List<Display> Order = new();
        internal TaskCompletionSource<IUIResource>? Pending;

        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> requestDismiss, CancellationToken token)
        {
            var mask = new Backdrop(Order);
            Order.Add(mask);
            return Task.FromResult<IUIBackdrop>(mask);
        }

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            var pending = Pending;
            Pending = null;
            return pending?.Task ?? Task.FromResult<IUIResource>(new Display(Order));
        }
    }

    private sealed class DelayedRows(Task ready) : IPagePresentation
    {
        public void Prepare(WindowViewBase? candidate)
        {
        }

        public void RefreshPending()
        {
        }

        public void Measure(WindowRequest request)
        {
            request.WaitForRows(ready);
        }

        public void Finish(bool published)
        {
        }
    }

    private sealed class Inventory : WindowView
    {
        internal int Creates, Opens, Closes;
        protected override void OnCreate()
        {
            Creates++;
        }

        protected override void OnOpen()
        {
            Opens++;
        }

        protected override void OnClose()
        {
            Closes++;
        }

        internal UIOperation Back()
        {
            return CloseSelfAsync();
        }
    }

    private sealed class Item : WindowView<int>
    {
        internal UIOperation Back()
        {
            return CloseSelfAsync();
        }
    }

    private sealed class Offer : WindowView<int>
    {
        internal readonly TaskCompletionSource<int> Gate = new();

        protected override void OnSetArgs(int args)
        {
            if (args == 2) Prepare(_ => Gate.Task, _ => { });
        }
    }

    private readonly record struct IconArgs(int ItemId, float DurationSeconds) : ITransitionTiming;

    private sealed class Fly : TransitionSystem<bool, IconArgs>
    {
        internal int? BoundId;
        internal readonly List<(int Id, bool Entering)> Drawn = new();
        internal int Cleanups;

        public override void Prepare(in TransitionContext context, ref bool entering, in IconArgs args)
        {
            entering = context.Entering;
            Assert.IsType<Inventory>(entering ? context.Source : context.Target);
            Assert.Equal(args.ItemId, Assert.IsType<Item>(context.Node).Parameters);
        }

        public override void Process(float progress, ref bool entering, in IconArgs args)
        {
            if (BoundId == args.ItemId) Drawn.Add((args.ItemId, entering));
        }

        public override void Cleanup(ref bool entering, in IconArgs args)
        {
            Cleanups++;
        }
    }

    private readonly ManualHost host = new();
    private readonly Loader loader = new();
    private readonly StackContainerNode pages = new();
    private readonly PanelContainerNode cards = new();
    private readonly Window<Inventory> inventory = new("Inventory", cacheMode: NodeCacheMode.KeepAlive);
    private readonly Window<Item, int> item = new("Item", windowMode: WindowInstanceMode.Multiple);

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, loader, host);
        await pages.AttachAsync(ui.Root, "Pages");
        await cards.AttachAsync(ui.Root, "Cards");
        return ui;
    }

    private T Tick<T>(UIOperation<T> operation)
    {
        host.Tick();
        Assert.True(operation.IsCompleted);
        return operation.GetResult();
    }

    [Fact]
    public async Task FailedModalPlacementRestoresTheSharedBackdropBeforePlayback()
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.ConfigureBackdrop(loader, ModalBackdropMode.Shared);
        var lower = Tick(dialogs.OpenAsync(item, 1)).View;
        var mask = (Display)dialogs.CurrentBackdrop!;
        var error = new IOException("placement");
        var display = new Display(loader.Order) { RaiseFailure = error };
        loader.Pending = new();
        loader.Pending.SetResult(display);
        var open = dialogs.OpenAsync(item, 2, transition: Transitions.Async(_ =>
            throw new InvalidOperationException("Playback requires successful placement.")));
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(() => open.GetResult()));
        Assert.Equal(new[] { mask, lower.Element }, loader.Order);
        Assert.Equal(2, mask.Raises);
        Assert.True(lower.IsInteractive);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("cancel")]
    [InlineData("fail")]
    public async Task SharedBackdropFollowsTheVisibleModalDuringEntry(string outcome)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.ConfigureBackdrop(loader, ModalBackdropMode.Shared);
        var lower = Tick(dialogs.OpenAsync(item, 1)).View;
        var mask = (Display)dialogs.CurrentBackdrop!;
        var rows = new TaskCompletionSource<bool>();
        var upper = new Item { OpeningBindings = new DelayedRows(rows.Task) };
        var details = new Window<Item, int>("Details", () => upper, windowMode: WindowInstanceMode.Multiple);
        var playback = new TaskCompletionSource<bool>();
        using var cancel = new CancellationTokenSource();
        Display[]? sample = null;
        var open = dialogs.OpenAsync(details, 2, cancel.Token, Transitions.Async(_ =>
        {
            sample = loader.Order.ToArray();
            return playback.Task;
        }));
        host.Tick();
        Assert.Null(sample);
        Assert.True(loader.Order.IndexOf(mask) < loader.Order.IndexOf((Display)lower.Element!));
        rows.SetResult(true);
        host.Tick();
        var shown = new[] { lower.Element, mask, upper.Element };
        var error = new IOException("opening");
        if (outcome == "cancel") cancel.Cancel();
        if (outcome == "fail") playback.SetException(error);
        else playback.SetResult(true);
        host.Tick();
        if (outcome != "cancel")
        {
            if (outcome == "fail") Assert.Same(error, Assert.Single(host.Errors));
            Assert.Same(upper, open.GetResult().View);
            Assert.Equal(shown, loader.Order);
        }
        else
        {
            Assert.ThrowsAny<OperationCanceledException>(() => open.GetResult());
            Assert.Equal(new[] { mask, lower.Element }, loader.Order);
            Assert.True(lower.IsInteractive);
        }
        Assert.Equal(shown, sample);
        Assert.Equal(2, mask.Raises);
        Assert.Equal(1, sample![2].Raises);
    }

    [Fact]
    public async Task AnimatedPanelsArePlacedOnlyOnceInAcceptanceOrder()
    {
        await using var ui = await Create();
        var entries = new List<UIOperation<WindowRef<Item>>>();
        var effect = Transitions.Async(_ => Task.CompletedTask);
        for (int i = 0; i < 32; i++)
            entries.Add(cards.OpenAsync(item, i, transition: effect));
        host.Tick();
        Assert.Equal(entries.Select(op => op.GetResult().View.Element), loader.Order);
        Assert.Equal(32, loader.Order.Sum(panel => panel.Raises));
    }

    [Fact]
    public async Task RemeasuringAfterRowsArriveKeepsThePanelInPlace()
    {
        await using var ui = await Create();
        var rows = new TaskCompletionSource<bool>();
        var shop = new Window<Item, int>("Shop", () => new Item { OpeningBindings = new DelayedRows(rows.Task) });
        var open = cards.OpenAsync(shop, 1, transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        Assert.False(open.IsCompleted);
        var above = Tick(cards.OpenAsync(inventory));
        rows.SetResult(true);
        var below = Tick(open);
        Assert.Equal(new[] { below.View.Element, above.View.Element }, loader.Order);
        Assert.All(loader.Order, panel => Assert.Equal(1, panel.Raises));
    }

    [Fact]
    public async Task FailedHideWhileWaitingForRowsStopsTheBatch()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory)).View;
        var detail = Tick(pages.PushAsync(item, 1)).View;
        var rows = new TaskCompletionSource<bool>();
        bag.OpeningBindings = new DelayedRows(rows.Task);
        var display = (Display)bag.Element!;
        var error = display.HideFailure = new IOException("hide");
        var back = pages.PopAsync(transition: Transitions.Async(_ => Task.CompletedTask));
        var other = cards.OpenAsync(item, 2);
        host.Tick();
        display.HideFailure = null;
        Assert.Same(error, Assert.Throws<IOException>(back.GetResult));
        Assert.Same(error, Assert.Throws<IOException>(() => other.GetResult()));
        Assert.True(ui.Kernel.Stopped);
        Assert.Same(detail, pages.Current);
        Assert.Empty(cards.Openings);
        rows.SetResult(true);
        host.Tick();
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task FailedPreviewRollbackStopsUnpublishedOperationsInTheSameContext()
    {
        await using var ui = await Create();
        var prior = Tick(pages.PushAsync(inventory)).View;
        var load = loader.Pending = new();
        var earlier = cards.OpenAsync(item, 1, transition: Transitions.Async(_ => Task.CompletedTask));
        var later = Tick(cards.OpenAsync(item, 2));
        var display = (Display)later.View.Element!;
        var error = display.RaiseFailure = new IOException("placement");
        var restoreError = display.RestoreFailure = new IOException("restore");
        load.SetResult(new Display(loader.Order));
        var other = pages.PopAsync();
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(() => earlier.GetResult()));
        Assert.Equal(new[] { error, restoreError }, host.Errors);
        Assert.Contains(restoreError, UIFailure.GetSecondaryExceptions(error));
        Assert.True(other.IsCompleted);
        Assert.Same(prior, pages.Current);
        Assert.Same(error, Assert.Throws<IOException>(() => other.GetResult()));
    }

    [Fact]
    public async Task FailedPreviewOrderWriteRestoresTheOtherPanels()
    {
        await using var ui = await Create();
        var load = loader.Pending = new();
        var earlier = cards.OpenAsync(item, 1, transition: Transitions.Async(_ =>
            throw new InvalidOperationException("Playback requires successful placement.")));
        var later = Tick(cards.OpenAsync(item, 2));
        var last = Tick(cards.OpenAsync(item, 3));
        var error = new IOException("placement");
        ((Display)later.View.Element!).RaiseFailure = error;
        load.SetResult(new Display(loader.Order));
        host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(() => earlier.GetResult()));
        Assert.Same(error, Assert.Single(host.Errors));
        Assert.Equal(new[] { later.View.Element, last.View.Element }, loader.Order);
        Assert.True(later.View.IsInteractive && last.View.IsInteractive);
    }

    [Fact]
    public async Task EarlierPanelCannotCoverLaterOpeningsDuringItsDelayedAnimation()
    {
        await using var ui = await Create();
        var load = loader.Pending = new();
        var play = new TaskCompletionSource<bool>();
        var earlier = cards.OpenAsync(item, 1, transition: Transitions.Async(_ => play.Task));
        var later = Tick(cards.OpenAsync(item, 2));
        var lastPlay = new TaskCompletionSource<bool>();
        var last = cards.OpenAsync(item, 3, transition: Transitions.Async(_ => lastPlay.Task));
        host.Tick();
        var lastDisplay = loader.Order.Last();
        var firstDisplay = new Display(loader.Order);
        load.SetResult(firstDisplay);
        host.Tick();
        var whilePlaying = loader.Order.ToArray();
        play.SetResult(true);
        host.Tick();
        var afterFirst = loader.Order.ToArray();
        lastPlay.SetResult(true);
        host.Tick();
        var expected = new[] { firstDisplay, later.View.Element, lastDisplay };
        Assert.Same(firstDisplay, earlier.GetResult().View.Element);
        Assert.Same(lastDisplay, last.GetResult().View.Element);
        Assert.Equal(expected, whilePlaying);
        Assert.Equal(expected, afterFirst);
        Assert.Equal(expected, loader.Order);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArgumentRollbackPrecedesNativeInputRestoration(bool cancel)
    {
        await using var ui = await Create();
        var offer = new Window<Offer, int>("Offer", cacheMode: NodeCacheMode.KeepAlive);
        var view = Tick(cards.OpenAsync(offer, 1)).View;
        var observed = new List<(bool Interactive, int Item)>();
        Assert.IsType<Display>(view.Element).Enabled = () => observed.Add((view.IsInteractive, view.Parameters));
        using var token = new CancellationTokenSource();
        var update = cards.OpenAsync(offer, 2, token.Token);
        host.Tick();
        Assert.False(view.IsInteractive);
        Assert.Equal(2, view.Parameters);
        if (cancel) token.Cancel();
        else view.Gate.SetException(new IOException());
        host.Tick();
        if (cancel) Assert.ThrowsAny<OperationCanceledException>(() => update.GetResult());
        else Assert.Throws<IOException>(() => update.GetResult());
        Assert.Equal((true, 1), Assert.Single(observed));
        Assert.True(view.IsInteractive);
        Assert.Equal(1, view.Parameters);
    }

    [Fact]
    public async Task PanelOrderIsIndependentOfResourceAndCleanupOrder()
    {
        await using var ui = await Create();
        var pending = loader.Pending = new();
        var first = cards.OpenAsync(item, 1001);
        var right = Tick(cards.OpenAsync(item, 1002));
        Assert.False(first.IsCompleted);
        var display = new Display(loader.Order);
        pending.SetResult(display);
        var left = Tick(first);
        Assert.Equal(new[] { left.View.Element, right.View.Element }, loader.Order);
        var token = left.View.OpenLifetime;
        var hide = cards.HideAsync(left);
        Assert.True(left.View.IsInteractive);
        Assert.True(right.View.IsInteractive);
        var show = cards.ShowAsync(left);
        host.Tick();
        hide.GetResult();
        Assert.False(left.View.IsVisible || show.IsCompleted);
        host.Tick();
        show.GetResult();
        Assert.True(left.View.IsInteractive);
        Assert.Equal(token, left.View.OpenLifetime);
        display.Cleanup = new();
        var a = cards.CloseAsync(left);
        var b = cards.CloseAsync(right);
        host.Tick();
        Assert.False(a.IsCompleted);
        var joined = cards.CloseAsync(left);
        Assert.NotSame(a, joined);
        Assert.True(b.IsCompleted);
        b.GetResult();
        Assert.True(token.IsCancellationRequested);
        display.Cleanup.SetResult(true);
        host.Tick();
        a.GetResult();
        joined.GetResult();
        Assert.Equal(1, display.Released);
        Assert.Empty(loader.Order);
        var stale = cards.ShowAsync(left);
        host.Tick();
        Assert.True(stale.IsCompleted);
        Assert.Throws<InvalidOperationException>(stale.GetResult);
    }

    [Fact]
    public async Task StackRestoresIdentityAndOnlyReopensAfterClose()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        var view = bag.View;
        var token = view.OpenLifetime;
        var first = Tick(pages.PushAsync(item, 1));
        var second = Tick(pages.PushAsync(item, 2));
        Assert.False(view.IsVisible);
        Assert.Equal(3, pages.History.Count);
        var wrong = first.View.Back();
        host.Tick();
        Assert.Throws<InvalidOperationException>(wrong.GetResult);
        Assert.Same(second.View, pages.Current);
        var pop = second.View.Back();
        host.Tick();
        pop.GetResult();
        Assert.Same(first.View, pages.Current);
        Assert.Same(bag, Tick(pages.PushAsync(inventory)));
        Assert.True(view.IsInteractive);
        Assert.Single(pages.History);
        Assert.Equal(1, view.Opens);
        Assert.False(token.IsCancellationRequested);
        var close = pages.PopAsync();
        host.Tick();
        close.GetResult();
        Assert.True(token.IsCancellationRequested && view.IsCached);
        Assert.Equal(1, view.Closes);
        Assert.Throws<InvalidOperationException>(() => bag.View);
        var again = Tick(pages.PushAsync(inventory));
        Assert.NotSame(bag, again);
        Assert.Same(view, again.View);
        Assert.Equal(1, view.Creates);
        Assert.Equal(2, view.Opens);
        Assert.NotEqual(token, view.OpenLifetime);
        var stale = pages.PopToAsync(bag);
        host.Tick();
        Assert.True(stale.IsCompleted);
        Assert.Throws<InvalidOperationException>(stale.GetResult);
        close = pages.PopAsync();
        host.Tick();
        close.GetResult();
        var clear = pages.ClearCacheAsync<Inventory>();
        host.Tick();
        await clear;
        Assert.Equal(NodeState.Disposed, view.State);
        Assert.Empty(loader.Order);
    }

    [Fact]
    public async Task UnexpectedTopLossRestoresTheSurvivingOpeningOnTheNextFrame()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        var top = Tick(pages.PushAsync(item, 1));
        await top.View.DisposeAsync();
        Assert.Throws<InvalidOperationException>(() => top.View);
        host.Tick();
        Assert.Same(bag.View, pages.Current);
        Assert.True(bag.View.IsVisible && bag.View.IsInteractive);
        Assert.Equal(1, bag.View.Opens);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task CancelledHeadCancelsOnlyDependentBackAndDiscardsLateLoad()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        var pending = loader.Pending = new();
        using var cancel = new CancellationTokenSource();
        var detail = pages.PushAsync(item, 1, cancel.Token);
        var back = pages.PopAsync();
        host.Tick();
        cancel.Cancel();
        var target = pages.PopToAsync(bag);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => detail.GetResult());
        Assert.Throws<OperationCanceledException>(back.GetResult);
        var late = new Display(loader.Order);
        pending.SetResult(late);
        host.Tick();
        target.GetResult();
        Assert.Same(bag.View, pages.Current);
        Assert.Equal(1, late.Released);
        Assert.Single(loader.Order);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task FailedPushCancelsConsecutiveReturnsUntilIndependentTarget()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        var detail = new Window<Item, int>("Item");
        var first = Tick(pages.PushAsync(detail, 1));
        var duplicate = pages.PushAsync(detail, 2);
        var a = pages.PopAsync();
        var b = pages.PopAsync();
        var target = pages.PopToAsync(bag);
        host.Tick();
        Assert.Throws<InvalidOperationException>(() => duplicate.GetResult());
        Assert.Throws<OperationCanceledException>(a.GetResult);
        Assert.Throws<OperationCanceledException>(b.GetResult);
        Assert.Same(first.View, pages.Current);
        Assert.Equal(1, first.View.Parameters);
        Assert.True(first.View.IsInteractive);
        host.Tick();
        target.GetResult();
        Assert.Same(bag.View, pages.Current);
        Assert.True(bag.View.IsInteractive);
    }

    [Fact]
    public async Task QueuedCancellationDoesNotWaitForBlockedHead()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        var pending = loader.Pending = new();
        var head = pages.PushAsync(item, 1);
        host.Tick();
        using var cancel = new CancellationTokenSource();
        var queued = pages.PushAsync(item, 2, cancel.Token);
        var back = pages.PopAsync();
        cancel.Cancel();
        host.Tick();
        Assert.False(head.IsCompleted);
        Assert.Throws<OperationCanceledException>(() => queued.GetResult());
        Assert.Throws<OperationCanceledException>(back.GetResult);
        var pop = pages.PopAsync();
        pending.SetResult(new Display(loader.Order));
        Tick(head);
        host.Tick();
        pop.GetResult();
        Assert.Same(bag.View, pages.Current);
        Assert.True(bag.View.IsInteractive);
    }

    [Fact]
    public async Task BackUsesPublishedHistoryEvenWhileCleanupIsWaiting()
    {
        await using var ui = await Create();
        var bag = Tick(pages.PushAsync(inventory));
        Tick(pages.PushAsync(item, 1));
        var top = Tick(pages.PushAsync(item, 2));
        var pending = ((Display)top.View.Element!).Cleanup = new();
        var first = pages.PopAsync();
        var next = pages.PopAsync();
        host.Tick();
        Assert.False(first.IsCompleted || next.IsCompleted);
        host.Tick();
        next.GetResult();
        Assert.Same(bag.View, pages.Current);
        var error = new Exception();
        pending.SetException(error);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(first.GetResult));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedEffectUsesTypedArgumentsAndRechecksTheItemOnDirectReturn(bool present)
    {
        await using var ui = await Create();
        Tick(pages.PushAsync(inventory));
        var fly = new Fly { BoundId = 7 };
        var group = Transitions.Group(shared: fly.WithArgs(new IconArgs(7, 0)));
        // Method-group conversion checks the exact public signature, including optional parameters.
        Func<Window<Item, int>, int, CancellationToken, IUITransition?, UIOperation<WindowRef<Item>>> push = pages.PushAsync;
        Tick(push(item, 7, default, Transitions.Pair(group, group)));
        Assert.Equal((7, true), Assert.Single(fly.Drawn));
        fly.BoundId = present ? 7 : 8;
        var back = pages.PopAsync();
        host.Tick();
        back.GetResult();
        Assert.Empty(host.Errors);
        Assert.Equal(2, fly.Cleanups);
        if (present) Assert.Equal((7, false), fly.Drawn[1]);
        else Assert.Single(fly.Drawn);
    }

    [Theory]
    [InlineData("context", "context")]
    [InlineData("container", "container")]
    [InlineData("view", "view")]
    [InlineData("request", "request")]
    [InlineData("none", null)]
    public async Task TypedOpeningUsesTheMostSpecificTransition(string level, string? expected)
    {
        await using var ui = await Create();
        string? played = null;
        IUITransition Mark(string name)
        {
            return Transitions.Async(_ =>
            {
                played = name;
                return Task.CompletedTask;
            });
        }

        ui.DefaultTransition = Mark("context");
        if (level != "context") cards.DefaultTransition = Mark("container");
        var view = new Inventory();
        if (level is "view" or "request" or "none") view.Transition = Mark("view");
        var effect = level switch
        {
            "request" => Mark("request"),
            "none" => Transitions.None,
            _ => null
        };
        Tick(cards.OpenAsync(new Window<Inventory>("Card", () => view), transition: effect));
        Assert.Equal(expected, played);
    }

    [Theory]
    [InlineData("request")]
    [InlineData("view")]
    [InlineData("container")]
    public async Task ExplicitNoneSuppressesTheContextOnOpeningAndDirectReturn(string level)
    {
        await using var ui = await Create();
        var home = Tick(pages.PushAsync(inventory));
        int runs = 0;
        ui.DefaultTransition = Transitions.Async(_ =>
        {
            runs++;
            return Task.CompletedTask;
        });
        var detail = new Item();
        if (level == "container") pages.DefaultTransition = Transitions.None;
        if (level == "view") detail.Transition = Transitions.None;
        var effect = level == "request" ? Transitions.None : null;
        Tick(pages.PushAsync(new Window<Item, int>("Item", () => detail), 7, transition: effect));
        pages.DefaultTransition = null;
        var back = pages.PopAsync();
        host.Tick();
        back.GetResult();
        Assert.Equal(0, runs);
        Assert.True(home.View.IsInteractive);
    }

    [Theory]
    [InlineData("view")]
    [InlineData("container")]
    [InlineData("context")]
    public async Task UnconfiguredOpeningDoesNotFreezeTheImplicitNoAnimationDefault(string level)
    {
        await using var ui = await Create();
        Assert.Same(Transitions.None, ui.DefaultTransition);
        var opening = Tick(cards.OpenAsync(inventory));
        int runs = 0;
        var effect = Transitions.Async(_ =>
        {
            runs++;
            return Task.CompletedTask;
        });
        if (level == "view") opening.View.Transition = effect;
        else if (level == "container") cards.DefaultTransition = effect;
        else ui.DefaultTransition = effect;
        var close = cards.CloseAsync(opening);
        host.Tick();
        close.GetResult();
        Assert.Equal(1, runs);
    }

    [Theory]
    [InlineData("pop")]
    [InlineData("reference")]
    [InlineData("single")]
    [InlineData("explicit")]
    public async Task DirectReturnReusesTheAcceptedPairUnlessExplicitlyOverridden(string route)
    {
        await using var ui = await Create();
        var trace = new List<string>();
        IUITransition Mark(string name)
        {
            return Transitions.Async(context =>
            {
                trace.Add($"{name}/{context.Node.Name}/{context.Entering}");
                return Task.CompletedTask;
            });
        }
        var original = Tick(pages.PushAsync(inventory));
        original.View.Transition = Mark("wrong");
        var pair = Transitions.Pair(
            open: Transitions.Group(exit: Mark("out"), enter: Mark("open"), shared: Mark("expand")),
            close: Transitions.Group(exit: Mark("close"), enter: Mark("in"), shared: Mark("collapse")));
        Tick(pages.PushAsync(item, 7, transition: pair));
        Assert.Equal(new[] { "out/Inventory/False", "open/Item/True", "expand/Item/True" }, trace);
        trace.Clear();
        var back = route switch
        {
            "pop" => pages.PopAsync(),
            "reference" => pages.PopToAsync(original),
            "single" => pages.PushAsync(inventory),
            _ => pages.PopAsync(transition: Mark("override"))
        };
        host.Tick();
        back.GetResult();
        if (route == "explicit") Assert.Equal(new[] { "override/Item/False" }, trace);
        else Assert.Equal(new[] { "close/Item/False", "in/Inventory/True", "collapse/Item/False" }, trace);
        Assert.True(original.View.IsInteractive);
    }

    [Fact]
    public async Task CrossLayerReturnUsesOnlyTheActualEndpointsAndDestinationEffect()
    {
        await using var ui = await Create();
        var home = Tick(pages.PushAsync(inventory));
        Tick(pages.PushAsync(item, 1));
        var pair = Transitions.Pair(Transitions.None, Transitions.Async(_ => throw new Exception()));
        Tick(pages.PushAsync(item, 2, transition: pair));
        TransitionContext? observed = null;
        home.View.Transition = Transitions.Async(context =>
        {
            observed = context;
            return Task.CompletedTask;
        });
        var back = pages.PopToAsync(home);
        host.Tick();
        back.GetResult();
        Assert.Empty(host.Errors);
        Assert.Same(home.View, observed!.Target);
        Assert.Equal(2, ((Item)observed.Source!).Parameters);
    }

    [Fact]
    public async Task FailedPlaybackWaitsForTheOtherWriterAndRetainsAllCleanupErrors()
    {
        await using var ui = await Create();
        var home = Tick(pages.PushAsync(inventory));
        var first = new Exception("failed");
        var second = new Exception("cleanup");
        var stop = new TaskCompletionSource<bool>();
        var cleanups = 0;
        CancellationToken token = default;
        var effects = Transitions.Group(
            exit: Transitions.Async(context =>
            {
                token = context.CancellationToken;
                return stop.Task;
            }, _ =>
            {
                cleanups++;
                throw second;
            }),
            enter: Transitions.Async(_ => Task.FromException(first), _ => cleanups++));
        var open = pages.PushAsync(item, 1, transition: effects);
        host.Tick();
        try
        {
            Assert.False(token.IsCancellationRequested);
            Assert.False(open.IsCompleted || home.View.IsInteractive);
            Assert.Equal(0, cleanups);
            Assert.Equal(2, loader.Order.Count);
        }
        finally
        {
            stop.TrySetResult(true);
            host.Tick();
        }
        Assert.True(open.GetResult().View.IsInteractive);
        Assert.Equal(new[] { first, second }, host.Errors);
        Assert.Equal(2, cleanups);
        Assert.False(home.View.IsInteractive);
        Assert.Equal(2, loader.Order.Count);
    }

    [Fact]
    public async Task CancelledDirectReturnCanRetryAfterTheItemIsFilteredOut()
    {
        await using var ui = await Create();
        var home = Tick(pages.PushAsync(inventory));
        var stop = new TaskCompletionSource<bool>();
        var calls = 0;
        var resolved = 0;
        var bound = true;
        var plays = 0;
        var pair = Transitions.Pair(Transitions.None, Transitions.Group(
            exit: Transitions.Async(_ =>
            {
                calls++;
                return Task.CompletedTask;
            }),
            shared: Transitions.Async(context =>
            {
                Assert.Same(home.View, context.Target);
                resolved++;
                if (!bound) return Task.CompletedTask;
                plays++;
                return stop.Task;
            })));
        var top = Tick(pages.PushAsync(item, 2, transition: pair));
        using var cancel = new CancellationTokenSource();
        var back = pages.PopAsync(cancel.Token);
        host.Tick();
        cancel.Cancel();
        host.Tick();
        Assert.False(back.IsCompleted || top.View.IsInteractive);
        stop.SetResult(true);
        host.Tick();
        Assert.Throws<OperationCanceledException>(back.GetResult);
        Assert.True(top.View.IsInteractive && !home.View.IsVisible);
        bound = false;
        var retry = pages.PopAsync();
        host.Tick();
        retry.GetResult();
        Assert.Equal(2, calls);
        Assert.Equal(2, resolved);
        Assert.Equal(1, plays);
        Assert.True(home.View.IsInteractive);
    }

    [Theory]
    [InlineData("stack")]
    [InlineData("panel")]
    [InlineData("modal")]
    public async Task CachedOpeningIsAboveItsSourceBeforePlayback(string container)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        UIOperation<WindowRef<Inventory>> Open(IUITransition? effect = null)
        {
            return container switch
            {
                "stack" => pages.PushAsync(inventory, transition: effect),
                "panel" => cards.OpenAsync(inventory, transition: effect),
                _ => dialogs.OpenAsync(inventory, transition: effect)
            };
        }
        var old = Tick(Open());
        var cached = old.View.Element;
        var pop = old.View.Back();
        host.Tick();
        pop.GetResult();
        Tick(container switch
        {
            "stack" => pages.PushAsync(item, 1),
            "panel" => cards.OpenAsync(item, 1),
            _ => dialogs.OpenAsync(item, 1)
        });
        IUIElement? front = null;
        var reopened = Tick(Open(Transitions.Async(context =>
        {
            front = loader.Order.Last();
            return Task.CompletedTask;
        })));
        Assert.Same(cached, reopened.View.Element);
        Assert.Same(cached, loader.Order.Last());
        Assert.Same(cached, front);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CachedOpeningAbortsOnlyForActualCancellation(bool cancel)
    {
        await using var ui = await Create();
        var old = Tick(pages.PushAsync(inventory));
        var cached = old.View.Element;
        var pop = pages.PopAsync();
        host.Tick();
        pop.GetResult();
        var bottom = Tick(pages.PushAsync(item, 1));
        var top = Tick(pages.PushAsync(item, 2));
        using var stop = new CancellationTokenSource();
        var gate = new TaskCompletionSource<bool>();
        var failure = new IOException("transition");
        var pending = pages.PushAsync(inventory, stop.Token, Transitions.Async(_ => gate.Task));
        host.Tick();
        var front = loader.Order.Last();
        if (cancel)
        {
            stop.Cancel();
            gate.SetResult(true);
        }
        else gate.SetException(failure);
        host.Tick();
        if (cancel)
        {
            Assert.Throws<OperationCanceledException>(() => pending.GetResult());
            Assert.Equal(new[] { bottom.View.Element, top.View.Element }, loader.Order);
            Assert.Same(top.View, pages.Current);
            Assert.True(top.View.IsInteractive);
        }
        else
        {
            var current = pending.GetResult().View;
            Assert.Same(failure, Assert.Single(host.Errors));
            Assert.True(current.IsInteractive);
            Assert.Same(current, pages.Current);
            Assert.Equal(new[] { bottom.View.Element, top.View.Element, current.Element }, loader.Order);
        }
        Assert.Same(cached, front);
    }
}
