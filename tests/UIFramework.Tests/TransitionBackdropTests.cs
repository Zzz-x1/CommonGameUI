using UIFramework;
using Xunit;

namespace UIFramework.Tests;

public class TransitionBackdropTests
{
    private static UIContext Create() { var host = new TestHost(); return new(host, host, host); }
    private static async Task<T> Attach<T>(UINode parent) where T : UINode, new()
    { var node = new T(); await node.AttachAsync(parent, typeof(T).Name, new MemoryElement()); return node; }

    private sealed class Recipe : IUITransition
    {
        public readonly List<Run> Runs = new();
        public Func<TransitionContext, CancellationToken, Task>? Play;
        public Exception? CreateFailure, RestoreFailure;
        public IUITransitionRun Create(TransitionContext context)
        {
            if (CreateFailure != null) throw CreateFailure;
            var run = new Run(this, context); Runs.Add(run); return run;
        }
    }
    private sealed class Run(Recipe owner, TransitionContext context) : IUITransitionRun
    {
        public TransitionContext Context => context;
        public bool Started;
        public int Restores;
        public bool Restored => Restores == 1;
        public Task PlayAsync(CancellationToken token) { Started = true; return owner.Play?.Invoke(context, token) ?? Task.CompletedTask; }
        public void Restore()
        {
            Restores++;
            if (owner.RestoreFailure != null) throw owner.RestoreFailure;
        }
    }
    private sealed class Backdrop : MemoryElement, IUIBackdrop
    {
        public int Shows, Hides, Restores;
        public Exception? ShowFailure, HideFailure, RestoreFailure;
        public Func<CancellationToken, Task>? ShowPlay, HidePlay;
        public Task ShowAsync(bool playAnimation, CancellationToken token) { Shows++; token.ThrowIfCancellationRequested(); Visible = true; if (ShowFailure != null) throw ShowFailure; return ShowPlay?.Invoke(token) ?? Task.CompletedTask; }
        public Task HideAsync(bool playAnimation, CancellationToken token) { Hides++; token.ThrowIfCancellationRequested(); Visible = false; if (HideFailure != null) throw HideFailure; return HidePlay?.Invoke(token) ?? Task.CompletedTask; }
        public void Restore(bool visible) { Restores++; Visible = visible; if (RestoreFailure != null) throw RestoreFailure; }
    }
    private sealed class Factory : IUIBackdropFactory
    {
        public readonly List<Backdrop> Displays = new();
        public Exception? Failure, ShowFailure;
        public Action<Backdrop>? Configure;
        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Failure != null) throw Failure;
            var backdrop = new Backdrop { ShowFailure = ShowFailure }; Configure?.Invoke(backdrop); Displays.Add(backdrop); return Task.FromResult<IUIBackdrop>(backdrop);
        }
    }

    [Fact]
    public Task RegisteredPanelWaitsForChildTransitionBeforeCachingAndReopening() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<CounterView>();
        var tabs = await Attach<TabContainerNode>(shop);
        var next = new CounterView();
        int entries = 0;
        next.AddLifecycle(new RecordingLifecycle { OnEntered = _ => entries++ });
        await tabs.BindAsync("Equipment", new CounterView(), new MemoryElement());
        await tabs.BindAsync("Materials", next, new MemoryElement());
        await tabs.SwitchAsync("Equipment", playAnimation: false);

        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        int cleanups = 0;
        Task? fromCancellation = null;
        next.Transition = Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            stop.Register(() => fromCancellation = tabs.SwitchAsync("Materials", playAnimation: false));
            return writer.Task;
        }, _ => cleanups++);

        var change = tabs.SwitchAsync("Materials");
        var queued = tabs.SwitchAsync("Materials", playAnimation: false);
        FrameTest.Tick();
        var close = shop.CloseAsync(playAnimation: false);
        Assert.False(stop.IsCancellationRequested);
        FrameTest.Tick();
        var late = tabs.SwitchAsync("Materials", playAnimation: false);
        FrameTest.Tick();
        var before = (stop.IsCancellationRequested, close.IsCompleted, shop.IsCached, cleanups);
        var reopen = panels.OpenAsync<CounterView>(playAnimation: false);
        FrameTest.Tick();
        try
        {
            // The caller's Task continuation runs on its own synchronization context.
            // Let it run while the child writer still holds the parent exit.
            Assert.NotNull(fromCancellation);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fromCancellation.WaitAsync(TimeSpan.FromSeconds(2)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(2)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.True(queued.IsCanceled && late.IsCanceled);
            Assert.False(reopen.IsCompleted || close.IsCompleted || shop.IsCached);
        }
        finally
        {
            writer.SetResult(true);
        }
        var error = await Record.ExceptionAsync(() => change);
        await close;
        Assert.Same(shop, await reopen);
        Assert.Equal((true, false, false, 0, "Equipment"),
            (before.IsCancellationRequested, before.IsCompleted, before.IsCached, before.cleanups, tabs.CurrentName));
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Empty(Assert.IsType<TestHost>(ui.Log).Errors);
        Assert.Equal(1, cleanups);
        // Entered counts OnEnteringAsync, which precedes animation.
        Assert.Equal(1, next.Entered);
        Assert.Equal(0, entries);
        Assert.False(next.HasEntered);
        Assert.Equal(0, next.Activated);
        await tabs.SwitchAsync("Materials", playAnimation: false);
        Assert.True(next.IsInteractive);
        Assert.Equal(1, entries);
    });

    [Theory]
    [InlineData("hidden")]
    [InlineData("stack")]
    [InlineData("modal")]
    public Task ClosingAnIntermediatePageStopsNestedWritersBeforeCache(string route) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "Shop", windowMode: WindowInstanceMode.Multiple, cacheMode: NodeCacheMode.KeepAlive);
        ui.Register(() => new ArgumentView(), "Top");
        CounterView shop;
        Func<Task> close;
        if (route == "hidden")
        {
            var panels = await Attach<PanelContainerNode>(ui.Root);
            shop = await panels.OpenAsync<CounterView>();
            await shop.HideAsync().AsTask();
            close = () => shop.CloseAsync().AsTask();
        }
        else if (route == "stack")
        {
            var stack = await Attach<StackContainerNode>(ui.Root);
            var first = await stack.PushAsync<CounterView>();
            shop = await stack.PushAsync<CounterView>();
            await stack.PushAsync<ArgumentView>("cover");
            close = () => stack.PopToAsync(first);
        }
        else
        {
            var modals = await Attach<ModalContainerNode>(ui.Root);
            var first = await modals.OpenAsync<CounterView>();
            shop = await modals.OpenAsync<CounterView>();
            await modals.OpenAsync<ArgumentView>("cover");
            close = () => modals.CloseToAsync(first);
        }
        var page = await Attach<UINode>(shop);
        var tabs = await Attach<TabContainerNode>(page);
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var target = new CounterView { Transition = Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }) };
        await tabs.BindAsync("Materials", target, new MemoryElement());
        var change = tabs.SwitchAsync("Materials");
        FrameTest.Tick();
        bool visible = shop.IsVisible;
        var closing = close();
        FrameTest.Tick();
        bool waiting = stop.IsCancellationRequested && !closing.IsCompleted && !shop.IsCached && shop.IsVisible == visible;
        writer.SetResult(true);
        await closing;
        Assert.True(waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => change);
        Assert.Null(tabs.Current);
        Assert.True(shop.IsCached);
    });

    [Fact]
    public Task CancelledParentExitWaitsForAllChildWritersThenAllowsNewWork() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<CounterView>();
        var a = await Attach<TabContainerNode>(shop);
        var b = new TabContainerNode();
        await b.AttachAsync(shop, "Second", new MemoryElement());
        var releases = new TaskCompletionSource<bool>();
        int stops = 0;
        IUITransition effect = Transitions.Async(context =>
        {
            context.CancellationToken.Register(() => stops++);
            return releases.Task;
        });
        foreach (var tabs in new[] { a, b })
            await tabs.BindAsync("Item", new CounterView { Transition = effect }, new MemoryElement());
        var left = a.SwitchAsync("Item");
        var right = b.SwitchAsync("Item");
        FrameTest.Tick();
        using var cancel = new CancellationTokenSource();
        var close = shop.CloseAsync(cancellationToken: cancel.Token);
        FrameTest.Tick();
        cancel.Cancel();
        bool held = stops == 2 && !close.IsCompleted && !shop.IsInteractive;
        releases.SetResult(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => right);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await close);
        Assert.True(held);
        Assert.True(shop.IsInteractive);
        await a.SwitchAsync("Item", playAnimation: false);
        Assert.True(a.Current!.IsInteractive);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ParticipantLossWhileDrainingChildrenCancelsTheClose(bool hidden) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        ui.Register(() => new ArgumentView(), "Lobby");
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var stack = await Attach<StackContainerNode>(ui.Root);
        var lobby = await stack.PushAsync<ArgumentView>("home");
        var shop = hidden ? await panels.OpenAsync<CounterView>() : await stack.PushAsync<CounterView>();
        if (hidden) await shop.HideAsync().AsTask();
        var tabs = await Attach<TabContainerNode>(shop);
        var release = new TaskCompletionSource<bool>();
        await tabs.BindAsync("Details", new CounterView { Transition = Transitions.Async(_ => release.Task) });
        var change = tabs.SwitchAsync("Details");
        FrameTest.Tick();
        var closing = hidden ? shop.CloseAsync().AsTask() : stack.PopToAsync(lobby);
        FrameTest.Tick();
        var disposal = hidden ? shop.DisposeAsync() : lobby.DisposeAsync();
        release.SetResult(true);
        await disposal;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => change);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closing);
        Assert.False(shop.IsCached);
        if (hidden) Assert.NotSame(shop, await panels.OpenAsync<CounterView>());
        else Assert.Same(shop, stack.Current);
    });

    [Fact]
    public Task UnsafeChildRestorationAlsoPreventsCachingOnRetry() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        var panels = await Attach<PanelContainerNode>(ui.Root);
        var shop = await panels.OpenAsync<CounterView>();
        var tabs = await Attach<TabContainerNode>(shop);
        var release = new TaskCompletionSource<bool>();
        var failure = new IOException("child order");
        var target = new CounterView { Transition = Transitions.Async(_ => release.Task) };
        await tabs.BindAsync("Details", target, new MemoryElement { RestoreOrderFailure = failure });
        var change = tabs.SwitchAsync("Details");
        FrameTest.Tick();
        var closing = shop.CloseAsync();
        FrameTest.Tick();
        release.SetResult(true);
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => change);
        Assert.Contains(failure, UIFailure.GetSecondaryExceptions(canceled));
        var first = await Record.ExceptionAsync(async () => await closing);
        var retry = await Record.ExceptionAsync(async () => await shop.CloseAsync());
        Assert.False(shop.IsCached);
        Assert.Same(failure, first);
        Assert.Same(failure, retry);
    });

    [Fact] public Task ContextDefaultIsInheritedAndCanBeOverriddenDisabledAndRestored() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var global = new Factory(); var local = new Factory();
        ui.DefaultBackdropFactory = global; ui.Register(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var first = await modals.OpenAsync<CounterView>(); Assert.Same(global.Displays[0], modals.CurrentBackdrop);
        await first.CloseAsync();
        modals.ConfigureBackdrop(local, ModalBackdropMode.PerModal);
        var second = await modals.OpenAsync<CounterView>(); Assert.Same(local.Displays[0], modals.CurrentBackdrop);
        await second.CloseAsync();
        modals.DisableBackdrop(); var without = await modals.OpenAsync<CounterView>(); Assert.Null(modals.CurrentBackdrop);
        await without.CloseAsync();
        modals.UseDefaultBackdrop(ModalBackdropMode.PerModal);
        var restored = await modals.OpenAsync<CounterView>(); Assert.Equal(ModalBackdropMode.PerModal, modals.BackdropMode);
        Assert.Same(global.Displays[1], modals.CurrentBackdrop); await restored.CloseAsync();
        Assert.All(global.Displays.Concat(local.Displays), display => Assert.Equal(1, display.Disposals));
    });

    [Fact] public Task DefaultDoesNotCrossContextsAndNullCreatesNoBackdrop() => FrameTest.Run(async () =>
    {
        await using var first = Create(); await using var second = Create();
        var factory = new Factory(); first.DefaultBackdropFactory = factory;
        first.Register(() => new CounterView()); second.Register(() => new CounterView());
        var a = await Attach<ModalContainerNode>(first.Root); var b = await Attach<ModalContainerNode>(second.Root);
        await a.OpenAsync<CounterView>(); await b.OpenAsync<CounterView>();
        Assert.NotNull(a.CurrentBackdrop); Assert.Null(b.CurrentBackdrop); Assert.Single(factory.Displays);
    });

    [Fact] public Task ChangingDefaultRetainsExistingSharedBackdropUntilLastClose() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var old = new Factory(); var next = new Factory();
        ui.DefaultBackdropFactory = old; ui.Register(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var modals = await Attach<ModalContainerNode>(ui.Root); var a = await modals.OpenAsync<CounterView>();
        var shared = modals.CurrentBackdrop; ui.DefaultBackdropFactory = null;
        var b = await modals.OpenAsync<CounterView>(); Assert.Same(shared, modals.CurrentBackdrop);
        ui.DefaultBackdropFactory = next; await b.CloseAsync(); Assert.Same(shared, modals.CurrentBackdrop);
        Assert.Empty(next.Displays); await a.CloseAsync(); Assert.Equal(1, old.Displays[0].Disposals);
        await modals.OpenAsync<CounterView>(); Assert.Same(next.Displays[0], modals.CurrentBackdrop);
    });

    [Fact] public Task AddingDefaultDuringUnshadedFlowSharesAndReleasesNewBackdrop() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var modals = await Attach<ModalContainerNode>(ui.Root); var lower = await modals.OpenAsync<CounterView>();
        Assert.Null(modals.CurrentBackdrop); var factory = new Factory(); ui.DefaultBackdropFactory = factory;
        var upper = await modals.OpenAsync<CounterView>(); var shared = modals.CurrentBackdrop;
        await upper.CloseAsync(); Assert.Same(shared, modals.CurrentBackdrop); Assert.True(factory.Displays[0].Visible);
        await lower.CloseAsync(); Assert.Equal(1, factory.Displays[0].Disposals); Assert.Null(modals.CurrentBackdrop);
    });

    [Fact] public Task PerModalUsesNewDefaultOnlyForNewDisplaysAndFailureIsNotReplaced() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var first = new Factory(); var second = new Factory();
        ui.DefaultBackdropFactory = first; var modals = await Attach<ModalContainerNode>(ui.Root); modals.UseDefaultBackdrop(ModalBackdropMode.PerModal);
        var a = await modals.OpenAsync<CounterView>(); ui.DefaultBackdropFactory = second;
        var b = await modals.OpenAsync<CounterView>(); Assert.Same(second.Displays[0], modals.CurrentBackdrop);
        await b.CloseAsync(); Assert.Same(first.Displays[0], modals.CurrentBackdrop);
        var error = new IOException("default backdrop"); ui.DefaultBackdropFactory = new Factory { Failure = error };
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => modals.OpenAsync<CounterView>()));
        Assert.Same(a, modals.Current); Assert.Same(first.Displays[0], modals.CurrentBackdrop);
    });

    private sealed class EnterPreparation(Task gate) : NodeLifecycle
    {
        public override Task EnteringAsync(LifecycleContext context, CancellationToken token) => gate.WaitAsync(token);
    }

    [Fact] public Task ModalPreparesBeforeBothAnimationsAndCommitsOnlyAfterBothFinish() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var host = (TestHost)ui.Host; var focus = new object(); host.Focus = focus;
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var preparation = new TaskCompletionSource<bool>();
        var window = new TaskCompletionSource<bool>(); var backdrop = new TaskCompletionSource<bool>();
        var windowStarted = new TaskCompletionSource<bool>(); var backdropStarted = new TaskCompletionSource<bool>();
        var view = new CounterView(); view.AddLifecycle(new EnterPreparation(preparation.Task));
        ui.Register(() => view, "modal");
        var recipe = new Recipe { Play = (_, token) => { windowStarted.TrySetResult(true); return window.Task.WaitAsync(token); } };
        modals.DefaultTransition = recipe;
        var factory = new Factory { Configure = display => display.ShowPlay = token =>
        { backdropStarted.SetResult(true); return backdrop.Task.WaitAsync(token); } };
        modals.ConfigureBackdrop(factory);
        var opening = modals.OpenAsync<CounterView>();
        FrameTest.Tick();
        Assert.Equal(0, Assert.Single(factory.Displays).Shows); Assert.Empty(recipe.Runs);
        preparation.SetResult(true);
        await Task.WhenAll(windowStarted.Task, backdropStarted.Task).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Null(modals.Current); Assert.Null(ui.InputOwner); Assert.Same(focus, host.Focus); Assert.False(modals.IsInteractive);
        window.SetResult(true); Assert.False(opening.IsCompleted);
        backdrop.SetResult(true); Assert.Same(view, await opening); Assert.Same(view, ui.InputOwner);

        window = new TaskCompletionSource<bool>(); backdrop = new TaskCompletionSource<bool>();
        var display = factory.Displays[0]; display.HidePlay = token => backdrop.Task.WaitAsync(token);
        var closing = view.CloseAsync();
        FrameTest.Tick();
        Assert.True(recipe.Runs.Last().Started); Assert.Equal(1, display.Hides); Assert.False(view.IsInteractive);
        backdrop.SetResult(true); Assert.False(closing.IsCompleted); Assert.Same(view, modals.Current);
        Assert.Equal(0, display.Disposals); Assert.Equal(0, host.Loaded.Single().Disposals);
        window.SetResult(true); await closing;
        Assert.Null(modals.Current); Assert.Null(ui.InputOwner); Assert.Same(focus, host.Focus);
        Assert.Equal(1, display.Disposals); Assert.Equal(1, host.Loaded.Single().Disposals);
    });

    [Theory]
    [InlineData(true, true)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(false, false)]
    public Task ModalAnimationFailureLeavesPartnerRunningUntilCommit(bool opening, bool backdropFails) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var factory = new Factory();
        modals.ConfigureBackdrop(factory);
        ui.Register<CounterView>(() => new CounterView(), "modal", windowMode: WindowInstanceMode.Multiple);
        var view = opening ? null : await modals.OpenAsync<CounterView>();
        var failure = new IOException("modal animation");
        var failed = new TaskCompletionSource<bool>();
        var finish = new TaskCompletionSource<bool>();
        var host = (TestHost)ui.Host;
        host.ErrorReported = new();
        CancellationToken siblingToken = default;
        Task Partner(CancellationToken token)
        {
            siblingToken = token;
            return finish.Task;
        }
        Task BackdropPlay(CancellationToken token)
        {
            return backdropFails ? failed.Task : Partner(token);
        }
        var recipe = new Recipe { Play = (_, token) => backdropFails ? Partner(token) : failed.Task };
        modals.DefaultTransition = recipe;
        if (opening) factory.Configure = display => display.ShowPlay = BackdropPlay;
        else factory.Displays[0].HidePlay = BackdropPlay;
        Task operation = opening ? modals.OpenAsync<CounterView>() : view!.CloseAsync().AsTask();
        FrameTest.Tick();
        var display = Assert.Single(factory.Displays);
        try
        {
            failed.SetException(failure);
            Assert.Same(failure, await host.ErrorReported.Task.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.False(siblingToken.IsCancellationRequested);
            Assert.False(operation.IsCompleted);
            Assert.False(modals.IsInteractive);
            Assert.Equal(0, display.Disposals);
            Assert.Equal(0, host.Loaded.Single().Disposals);
        }
        finally { finish.TrySetResult(true); }
        await operation;
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.True(Assert.Single(recipe.Runs).Restored);
        Assert.Equal(backdropFails ? 1 : 0, display.Restores);
        Assert.Equal(!opening, modals.IsInteractive);
        if (opening)
        {
            Assert.NotNull(modals.Current);
            Assert.True(modals.Current.IsInteractive);
            Assert.Same(modals.Current, ui.InputOwner);
            Assert.True(display.Visible && display.Interactive);
        }
        else
        {
            Assert.Null(modals.Current);
            Assert.Null(ui.InputOwner);
            Assert.Equal(1, display.Disposals);
        }
    });

    [Theory] [InlineData(true)] [InlineData(false)]
    public Task ModalCancellationStopsBothAnimationsAndRestoresInput(bool opening) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root);
        var factory = new Factory(); modals.ConfigureBackdrop(factory); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var view = opening ? null : await modals.OpenAsync<CounterView>();
        int stopped = 0;
        async Task Play(CancellationToken token)
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Interlocked.Increment(ref stopped); }
        }
        modals.DefaultTransition = new Recipe { Play = (_, token) => Play(token) };
        if (opening) factory.Configure = display => display.ShowPlay = Play;
        else factory.Displays[0].HidePlay = Play;
        using var cancellation = new CancellationTokenSource();
        Task operation = opening ? modals.OpenAsync<CounterView>(cancellationToken: cancellation.Token)
            : view!.CloseAsync(cancellationToken: cancellation.Token).AsTask();
        FrameTest.Tick();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(2, stopped); Assert.Equal(opening, modals.IsInteractive);
        if (opening) { Assert.Null(modals.Current); Assert.Null(ui.InputOwner); Assert.Equal(1, factory.Displays[0].Disposals); }
        else { Assert.Same(view, modals.Current); Assert.True(view!.IsInteractive); Assert.True(factory.Displays[0].Visible); }
    });

    [Fact] public Task DisposingModalContainerStopsWindowAndBackdropBeforeReleasingThem() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root);
        int stopped = 0;
        async Task Play(CancellationToken token)
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Interlocked.Increment(ref stopped); }
        }
        var factory = new Factory { Configure = display => display.ShowPlay = Play };
        modals.ConfigureBackdrop(factory); modals.DefaultTransition = new Recipe { Play = (_, token) => Play(token) };
        ui.Register<CounterView>(() => new CounterView(), "modal");
        var opening = modals.OpenAsync<CounterView>();
        FrameTest.Tick();
        await modals.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(2, stopped); Assert.Equal(1, factory.Displays.Single().Disposals);
        Assert.Equal(1, ((TestHost)ui.Host).Loaded.Single().Disposals);
        Assert.Null(ui.InputOwner); Assert.True(ui.Root.IsInteractive);
    });

    [Fact] public Task RecipePrecedenceIsNodeThenDirectContainerThenContext() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var global = new Recipe(); var local = new Recipe(); var own = new Recipe();
        ui.DefaultTransition = global;
        var panels = await Attach<PanelContainerNode>(ui.Root); panels.DefaultTransition = local;
        ui.Register(() => new CounterView { Transition = own }); ui.Register<ArgumentView>(() => new ArgumentView());
        await panels.OpenAsync<CounterView>(); await panels.OpenAsync<ArgumentView>("item");
        Assert.Single(own.Runs); Assert.Single(local.Runs); Assert.Empty(global.Runs);
        var other = await Attach<PanelContainerNode>(ui.Root); await other.OpenAsync<ArgumentView>("other");
        Assert.Single(global.Runs);
    });
    [Fact] public Task ExplicitInstantDoesNotAnimateAndRepeatedSingleOpenDoesNotReplay() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var recipe = new Recipe(); ui.DefaultTransition = recipe;
        var panels = await Attach<PanelContainerNode>(ui.Root);
        ui.Register(() => new CounterView { Transition = Transitions.None }); ui.Register<ArgumentView>(() => new ArgumentView());
        await panels.OpenAsync<CounterView>(); var item = await panels.OpenAsync<ArgumentView>("one");
        Assert.Same(item, await panels.OpenAsync<ArgumentView>()); Assert.Single(recipe.Runs);
    });
    [Fact] public Task StackDirectionAndPopToOnlyAnimateSourceAndTarget() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var stack = await Attach<StackContainerNode>(ui.Root); var recipe = new Recipe();
        stack.DefaultTransition = recipe; ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>(); await stack.PushAsync<CounterView>(); var top = await stack.PushAsync<CounterView>();
        recipe.Runs.Clear(); await stack.PopToAsync(first);
        Assert.Equal(2, recipe.Runs.Count);
        Assert.All(recipe.Runs, r => { Assert.Equal(TransitionDirection.Backward, r.Context.Direction); Assert.Same(top, r.Context.Source); Assert.Same(first, r.Context.Target); Assert.True(r.Restored); });
        Assert.False(recipe.Runs[0].Context.Entering); Assert.True(recipe.Runs[1].Context.Entering);
    });
    [Fact] public Task PairedAnimationsStartTogetherAndHistoryCommitsOnlyAfterBothFinish() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var stack = await Attach<StackContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>(); var recipe = new Recipe();
        var exit = new TaskCompletionSource<bool>(); var enter = new TaskCompletionSource<bool>();
        recipe.Play = (c, t) => (c.Entering ? enter.Task : exit.Task).WaitAsync(t); stack.DefaultTransition = recipe;
        var pending = stack.PushAsync<CounterView>();
        FrameTest.Tick();
        Assert.Equal(2, recipe.Runs.Count); Assert.All(recipe.Runs, r => Assert.True(r.Started)); Assert.Same(first, stack.Current);
        exit.SetResult(true); Assert.False(pending.IsCompleted); Assert.Same(first, stack.Current);
        enter.SetResult(true); await pending; Assert.Equal(2, stack.History.Count);
    });
    [Fact]
    public Task IndependentPlaybackFailuresAreBothLoggedAndBothRunsAreCleaned() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var stack = await Attach<StackContainerNode>(ui.Root);
        ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>();
        var exit = new IOException("exit");
        var enter = new InvalidOperationException("enter");
        var recipe = new Recipe { Play = (c, _) => c.Entering ? Task.FromException(enter) : throw exit };
        stack.DefaultTransition = recipe;
        var second = await stack.PushAsync<CounterView>();
        Assert.Equal(new Exception[] { exit, enter }, ((TestHost)ui.Log).Errors);
        Assert.Equal(2, recipe.Runs.Count);
        Assert.All(recipe.Runs, r => Assert.True(r.Restored));
        Assert.Same(second, stack.Current);
        Assert.True(second.IsInteractive);
        Assert.False(first.IsVisible);
    });

    [Fact]
    public Task SelfCanceledPlaybackDoesNotCancelSiblingOrWindow() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var stack = await Attach<StackContainerNode>(ui.Root);
        ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>();
        var held = new TaskCompletionSource<bool>();
        var canceled = Task.FromCanceled(new CancellationToken(true));
        CancellationToken siblingToken = default;
        var recipe = new Recipe { Play = (c, token) =>
        {
            if (c.Entering) return canceled;
            siblingToken = token;
            return held.Task;
        } };
        stack.DefaultTransition = recipe;
        var push = stack.PushAsync<CounterView>();
        FrameTest.Tick();
        try
        {
            Assert.False(siblingToken.IsCancellationRequested);
            Assert.False(push.IsCompleted);
            Assert.Same(first, stack.Current);
            Assert.False(first.IsInteractive);
        }
        finally { held.TrySetResult(true); }
        var next = await push;
        Assert.Same(next, stack.Current);
        Assert.True(next.IsInteractive);
        Assert.All(recipe.Runs, run => Assert.Equal(1, run.Restores));
        Assert.IsType<TaskCanceledException>(Assert.Single(((TestHost)ui.Log).Errors));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CreationFailureStillPlaysAndCleansOtherEffect(bool enterFails) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var stack = await Attach<StackContainerNode>(ui.Root);
        var source = new Recipe();
        ui.Register(() => new CounterView { Transition = source });
        var first = await stack.PushAsync<CounterView>();
        source.Runs.Clear();
        var error = new IOException("create");
        var target = new Recipe();
        (enterFails ? target : source).CreateFailure = error;
        ui.Register(() => new ArgumentView { Transition = target });
        var next = await stack.PushAsync<ArgumentView>("next");
        Assert.Same(error, Assert.Single(((TestHost)ui.Log).Errors));
        var run = Assert.Single((enterFails ? source : target).Runs);
        Assert.True(run.Started && run.Restored);
        Assert.Same(next, stack.Current);
        Assert.False(first.IsVisible);
        Assert.True(next.IsInteractive);
    });

    [Fact] public Task SharedRecipeCreatesIndependentRunsForMultipleWindows() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); var recipe = new Recipe(); panels.DefaultTransition = recipe;
        ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var a = await panels.OpenAsync<CounterView>(); var b = await panels.OpenAsync<CounterView>();
        Assert.NotSame(recipe.Runs[0], recipe.Runs[1]); Assert.Same(a, recipe.Runs[0].Context.Node); Assert.Same(b, recipe.Runs[1].Context.Node);
        await a.HideAsync(); await a.ShowAsync();
        Assert.Equal(LifecycleReason.Hide, recipe.Runs[2].Context.Reason); Assert.Equal(LifecycleReason.Show, recipe.Runs[3].Context.Reason);
    });
    [Theory] [InlineData(ModalBackdropMode.Shared, 1)] [InlineData(ModalBackdropMode.PerModal, 2)]
    public Task BackdropOwnershipMatchesConfiguredMode(ModalBackdropMode mode, int count) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var factory = new Factory(); modals.ConfigureBackdrop(factory, mode); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var a = await modals.OpenAsync<CounterView>(); var first = modals.CurrentBackdrop; var b = await modals.OpenAsync<CounterView>();
        Assert.Equal(count, factory.Displays.Count); Assert.Equal(mode == ModalBackdropMode.Shared, ReferenceEquals(first, modals.CurrentBackdrop));
        Assert.All(factory.Displays, display => Assert.Equal(1, display.Shows));
        await b.CloseAsync(); Assert.Same(first, modals.CurrentBackdrop); Assert.True(a.IsInteractive);
        Assert.Equal(mode == ModalBackdropMode.Shared ? 0 : 1, factory.Displays.Sum(display => display.Hides));
        Assert.Equal(mode == ModalBackdropMode.Shared ? 0 : 1, factory.Displays.Sum(d => d.Disposals));
        await a.CloseAsync(); Assert.Null(modals.CurrentBackdrop); Assert.All(factory.Displays, d => Assert.Equal(1, d.Disposals));
    });
    [Fact] public Task DismissCompletesDialogWithBusinessResultAndNonDismissibleReturnsFalse() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); modals.ConfigureBackdrop(new Factory()); ui.Register<BoolDialog>(() => new BoolDialog());
        var result = modals.ShowDialogAsync<BoolDialog, bool>();
        FrameTest.Tick();
        var dialog = (BoolDialog)modals.Current!;
        Assert.False(await modals.RequestDismissAsync());
        dialog.DismissRequested = _ => { dialog.Complete(false); return Task.CompletedTask; };
        Assert.True(await modals.RequestDismissAsync()); Assert.False(await result); Assert.Null(modals.Current);
    });
    [Fact] public Task OpeningFailureReleasesNewBackdropAndPreservesOriginal() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var original = new IOException("prepare"); var factory = new Factory();
        modals.ConfigureBackdrop(factory); ui.Register(() => new CounterView { EnterFailure = original });
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => modals.OpenAsync<CounterView>()));
        Assert.Equal(1, Assert.Single(factory.Displays).Disposals); Assert.Empty(modals.Children); Assert.Null(ui.InputOwner);
    });
    [Fact]
    public Task FailedNestedOpenKeepsSharedBackdropAndOuterInput() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var factory = new Factory();
        modals.ConfigureBackdrop(factory);
        var original = new IOException("nested preparation");
        int created = 0;
        ui.Register(() => new CounterView { EnterFailure = ++created == 2 ? original : null },
            windowMode: WindowInstanceMode.Multiple);
        var outer = await modals.OpenAsync<CounterView>();
        var display = modals.CurrentBackdrop;
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => modals.OpenAsync<CounterView>()));
        Assert.Same(display, modals.CurrentBackdrop);
        Assert.Equal(0, Assert.Single(factory.Displays).Disposals);
        Assert.True(outer.IsInteractive);
    });

    [Fact]
    public Task NonAnimatedHideFailureRestoresBackdropAndLeavesModalOpen() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var factory = new Factory();
        modals.ConfigureBackdrop(factory);
        ui.Register<CounterView>(() => new CounterView());
        var modal = await modals.OpenAsync<CounterView>();
        var backdrop = factory.Displays[0];
        var primary = backdrop.HideFailure = new IOException("hide");
        Assert.Same(primary, await Assert.ThrowsAsync<IOException>(async () => await modal.CloseAsync(playAnimation: false)));
        Assert.Same(modal, modals.Current);
        Assert.True(modal.IsVisible && backdrop.Visible && backdrop.Interactive);
    });
    [Fact] public Task ForcedDisposalReleasesAllBackdropDisplaysEvenWhenContentCleanupFails() => FrameTest.Run(async () =>
    {
        var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var factory = new Factory(); modals.ConfigureBackdrop(factory, ModalBackdropMode.PerModal); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var a = await modals.OpenAsync<CounterView>(); var b = await modals.OpenAsync<CounterView>(); b.DisposeFailure = new IOException("content");
        Assert.Same(b.DisposeFailure, await Assert.ThrowsAsync<IOException>(async () => await ui.DisposeAsync()));
        Assert.All(factory.Displays, d => Assert.Equal(1, d.Disposals)); Assert.Null(ui.InputOwner); Assert.Equal(NodeState.Disposed, a.State);
    });
    [Fact] public Task ContentAndBackdropCleanupFailuresRemainObservable() => FrameTest.Run(async () =>
    {
        var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var factory = new Factory(); modals.ConfigureBackdrop(factory); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var node = await modals.OpenAsync<CounterView>(); var primary = new IOException("content"); var secondary = new InvalidOperationException("backdrop");
        node.DisposeFailure = primary; factory.Displays[0].DisposeFailure = secondary;
        Assert.Same(primary, await Assert.ThrowsAsync<IOException>(async () => await node.CloseAsync()));
        Assert.Contains(secondary, UIFailure.GetSecondaryExceptions(primary)); Assert.Null(modals.Current); Assert.Null(modals.CurrentBackdrop); await ui.DisposeAsync();
    });

    [Fact] public Task CleanupAndPlaybackFailuresAreLoggedWithoutSkippingOtherRestores() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var stack = await Attach<StackContainerNode>(ui.Root); var recipe = new Recipe(); stack.DefaultTransition = recipe; ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var page = await stack.PushAsync<CounterView>(); recipe.Runs.Clear();
        var primary = new IOException("animation"); var restore = new InvalidOperationException("restore");
        recipe.Play = (_, _) => Task.FromException(primary); recipe.RestoreFailure = restore;
        var next = await stack.PushAsync<CounterView>();
        Assert.All(recipe.Runs, r => Assert.Equal(1, r.Restores));
        Assert.Equal(new Exception[] { primary, restore }, ((TestHost)ui.Log).Errors);
        Assert.Same(next, stack.Current);
        Assert.False(page.IsInteractive);
        Assert.True(next.IsInteractive);
    });
    [Theory] [InlineData(false)] [InlineData(true)]
    public Task BackdropCreateOrShowFailureDoesNotPublishModal(bool show) => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var original = new IOException("backdrop");
        var factory = new Factory { Failure = show ? null : original, ShowFailure = show ? original : null }; modals.ConfigureBackdrop(factory); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => modals.OpenAsync<CounterView>(playAnimation: false)));
        Assert.Empty(modals.Children); Assert.Null(modals.Current); Assert.Null(ui.InputOwner);
        Assert.All(factory.Displays, d => Assert.Equal(1, d.Disposals));
    });
    [Fact] public Task BackdropRestoreFailureIsSecondaryToOriginalHideFailure() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var factory = new Factory(); modals.ConfigureBackdrop(factory); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var node = await modals.OpenAsync<CounterView>(); var backdrop = factory.Displays[0];
        var original = new IOException("hide"); var secondary = new InvalidOperationException("restore"); backdrop.HideFailure = original; backdrop.RestoreFailure = secondary;
        Assert.Same(original, await Assert.ThrowsAsync<IOException>(async () => await node.CloseAsync(playAnimation: false)));
        Assert.Contains(secondary, UIFailure.GetSecondaryExceptions(original)); Assert.Same(node, modals.Current);
    });
    [Fact]
    public Task FailedAnimatedBackdropWithUnsafeRecoveryBlocksCommit() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var modals = await Attach<ModalContainerNode>(ui.Root);
        var animation = new IOException("show");
        var restore = new InvalidOperationException("restore");
        var factory = new Factory { ShowFailure = animation, Configure = b => b.RestoreFailure = restore };
        modals.ConfigureBackdrop(factory);
        ui.Register(() => new CounterView());
        var release = new TaskCompletionSource<bool>();
        CancellationToken writer = default;
        var recipe = new Recipe
        {
            Play = (_, token) =>
            {
                writer = token;
                return release.Task.WaitAsync(token);
            }
        };
        modals.DefaultTransition = recipe;
        var opening = modals.OpenAsync<CounterView>();
        FrameTest.Tick();
        try { Assert.True(writer.IsCancellationRequested); }
        finally { release.TrySetResult(true); }
        Assert.Same(restore, await Assert.ThrowsAsync<InvalidOperationException>(() => opening));
        Assert.True(Assert.Single(recipe.Runs).Restored);
        Assert.Equal(new Exception[] { animation, restore }, ((TestHost)ui.Log).Errors);
        Assert.Null(modals.Current);
        Assert.Null(ui.InputOwner);
        Assert.Equal(1, Assert.Single(factory.Displays).Disposals);
        Assert.Same(restore, await Assert.ThrowsAsync<InvalidOperationException>(() => modals.OpenAsync<CounterView>()));
    });

    [Fact] public Task DismissFailureAndConcurrentRequestAreObservable() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var node = await modals.OpenAsync<CounterView>();
        var gate = new TaskCompletionSource<bool>(); var original = new IOException("business dismiss");
        node.DismissRequested = async token => { await gate.Task.WaitAsync(token); throw original; };
        var pending = modals.RequestDismissAsync(); await Assert.ThrowsAsync<InvalidOperationException>(() => modals.RequestDismissAsync());
        gate.SetResult(true); Assert.Same(original, await Assert.ThrowsAsync<IOException>(() => pending)); Assert.Same(node, modals.Current);
    });
    [Fact] public Task ConfigurationCannotChangeWhileOpeningOrWhileModalsExist() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var modals = await Attach<ModalContainerNode>(ui.Root); var factory = new Factory(); modals.ConfigureBackdrop(factory);
        var recipe = new Recipe(); var gate = new TaskCompletionSource<bool>(); recipe.Play = (_, t) => gate.Task.WaitAsync(t); modals.DefaultTransition = recipe; ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var pending = modals.OpenAsync<CounterView>(); Assert.Throws<InvalidOperationException>(() => modals.ConfigureBackdrop(new Factory()));
        Assert.Throws<InvalidOperationException>(() => modals.DisableBackdrop()); Assert.Throws<InvalidOperationException>(() => modals.UseDefaultBackdrop());
        gate.SetResult(true); var node = await pending; Assert.Throws<InvalidOperationException>(() => modals.ConfigureBackdrop(new Factory()));
        Assert.Throws<InvalidOperationException>(() => modals.DisableBackdrop()); Assert.Throws<InvalidOperationException>(() => modals.UseDefaultBackdrop());
        await node.CloseAsync();
    });
    [Fact] public Task ParentInputLocksAlsoGateBackdropRequests() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panel = await Attach<PanelContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var shell = await panel.OpenAsync<CounterView>();
        var modals = await Attach<ModalContainerNode>(shell); var factory = new Factory(); modals.ConfigureBackdrop(factory); await modals.OpenAsync<CounterView>();
        var recipe = new Recipe(); var gate = new TaskCompletionSource<bool>(); recipe.Play = (_, t) => gate.Task.WaitAsync(t); shell.Transition = recipe;
        var pending = shell.HideAsync();
        FrameTest.Tick();
        Assert.False(factory.Displays[0].Interactive); gate.SetResult(true); await pending;
        Assert.False(factory.Displays[0].Visible); await shell.ShowAsync(); Assert.True(factory.Displays[0].Interactive); Assert.True(factory.Displays[0].Visible);
    });
    [Fact] public Task ModalPreparationBlocksBackgroundInputWithoutPrematureDeactivation() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var page = await panels.OpenAsync<CounterView>();
        var modals = await Attach<ModalContainerNode>(ui.Root); var recipe = new Recipe(); var gate = new TaskCompletionSource<bool>(); recipe.Play = (_, t) => gate.Task.WaitAsync(t); modals.DefaultTransition = recipe;
        var pending = modals.OpenAsync<CounterView>();
        FrameTest.Tick();
        Assert.True(page.IsActive); Assert.False(page.IsInteractive); Assert.Null(ui.InputOwner);
        gate.SetResult(true); var modal = await pending; Assert.False(page.IsActive); await modal.CloseAsync(); Assert.True(page.IsInteractive);
    });
    [Fact] public Task CancelingModalAnimationReleasesGlobalInputBlock() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var page = await panels.OpenAsync<CounterView>();
        var modals = await Attach<ModalContainerNode>(ui.Root); var recipe = new Recipe(); recipe.Play = (_, t) => Task.Delay(Timeout.Infinite, t); modals.DefaultTransition = recipe;
        using var cancel = new CancellationTokenSource(); var pending = modals.OpenAsync<CounterView>(cancellationToken: cancel.Token);
        FrameTest.Tick();
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(page.IsInteractive); Assert.Null(ui.InputOwner); Assert.Empty(modals.Children); Assert.True(Assert.Single(recipe.Runs).Restored);
    });
    [Fact] public Task DisposingModalContainerDuringAnimationDoesNotLeaveContextInputLocked() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var panels = await Attach<PanelContainerNode>(ui.Root); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var page = await panels.OpenAsync<CounterView>();
        var modals = await Attach<ModalContainerNode>(ui.Root); var recipe = new Recipe(); recipe.Play = (_, t) => Task.Delay(Timeout.Infinite, t); modals.DefaultTransition = recipe;
        var pending = modals.OpenAsync<CounterView>();
        FrameTest.Tick();
        Assert.False(page.IsInteractive);
        await modals.DisposeAsync(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(page.IsInteractive); Assert.Null(ui.InputOwner); Assert.Equal(NodeState.Disposed, modals.State);
    });
    [Fact] public Task CompetingModalContainerIsRejectedBeforeChangingExistingInputAndFocus() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple); var first = await Attach<ModalContainerNode>(ui.Root); var second = await Attach<ModalContainerNode>(ui.Root);
        var existing = await first.OpenAsync<CounterView>(); var focus = ((TestHost)ui.Host).Focus;
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.OpenAsync<CounterView>());
        Assert.True(existing.IsInteractive); Assert.Same(focus, ((TestHost)ui.Host).Focus); Assert.Empty(second.Children);
    });
    [Fact] public Task DisposingTransitionParticipantCancelsPlaybackAndReleasesContainer() => FrameTest.Run(async () =>
    {
        await using var ui = Create(); var tabs = await Attach<TabContainerNode>(ui.Root);
        var recipe = new Recipe { Play = (_, token) => Task.Delay(Timeout.Infinite, token) };
        var node = new UINode { Transition = recipe }; await tabs.BindAsync("Page", node, new MemoryElement());
        var entering = tabs.SwitchAsync("Page");
        FrameTest.Tick();
        Assert.True(Assert.Single(recipe.Runs).Started);
        await tabs.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => entering.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(Assert.Single(recipe.Runs).Restored); Assert.Equal(NodeState.Disposed, node.State); Assert.Null(tabs.Current);
        tabs = await Attach<TabContainerNode>(ui.Root);
        await tabs.BindAsync("Next", new UINode(), new MemoryElement()); await tabs.SwitchAsync("Next");
        Assert.True(tabs.Current!.IsInteractive);
    });

    [Fact]
    public Task CancellationAfterAnEffectFailedWaitsForLateWriterBeforeCleanupAndRollback() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var stack = await Attach<StackContainerNode>(ui.Root);
        ui.Register(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>();
        var error = new IOException("enter effect");
        var release = new TaskCompletionSource<bool>();
        using var cancel = new CancellationTokenSource();
        CancellationToken writer = default;
        var stopped = new TaskCompletionSource<bool>();
        var recipe = new Recipe
        {
            Play = (context, token) =>
            {
                if (context.Entering) return Task.FromException(error);
                writer = token;
                token.Register(() => stopped.SetResult(true));
                return release.Task;
            }
        };
        stack.DefaultTransition = recipe;
        var opening = stack.PushAsync<CounterView>(cancellationToken: cancel.Token);
        FrameTest.Tick();
        try
        {
            Assert.Same(error, Assert.Single(((TestHost)ui.Log).Errors));
            Assert.False(writer.IsCancellationRequested);
            cancel.Cancel();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(writer.IsCancellationRequested);
            Assert.False(opening.IsCompleted);
            Assert.Equal(2, recipe.Runs.Count);
            Assert.All(recipe.Runs, run => Assert.Equal(0, run.Restores));
            Assert.False(first.IsInteractive);
        }
        finally { release.TrySetResult(true); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.All(recipe.Runs, run => Assert.True(run.Restored));
        Assert.Same(first, stack.Current);
        Assert.True(first.IsInteractive);
        Assert.True((await stack.PushAsync<CounterView>(playAnimation: false)).IsInteractive);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FailedAsyncTransitionWaitsForIndependentPartnerAndCleansBothRuns(bool enterFails) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var stack = await Attach<StackContainerNode>(ui.Root);
        ui.Register<CounterView>(() => new CounterView(), windowMode: WindowInstanceMode.Multiple);
        var first = await stack.PushAsync<CounterView>();
        var primary = new IOException("play");
        var cleaned = new List<bool>();
        var release = new TaskCompletionSource<bool>();
        CancellationToken sibling = default;
        int plays = 0;
        stack.DefaultTransition = Transitions.Async(c =>
        {
            plays++;
            if (c.Entering == enterFails) return Task.FromException(primary);
            sibling = c.CancellationToken;
            return release.Task;
        }, c => cleaned.Add(c.Entering));
        var operation = stack.PushAsync<CounterView>();
        FrameTest.Tick();
        try
        {
            Assert.Equal(2, plays);
            Assert.False(operation.IsCompleted);
            Assert.False(sibling.IsCancellationRequested);
            Assert.Empty(cleaned);
            Assert.Same(first, stack.Current);
            Assert.False(first.IsInteractive);
        }
        finally { release.TrySetResult(true); }
        var second = await operation;
        Assert.Equal(new[] { false, true }, cleaned);
        Assert.Same(primary, Assert.Single(((TestHost)ui.Log).Errors));
        Assert.Same(second, stack.Current);
        Assert.True(second.IsInteractive);
    });
}
