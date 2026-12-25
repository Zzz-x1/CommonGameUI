using Xunit;

namespace UIFramework.Tests;

public sealed class WindowKernelTests
{
    private sealed class Animation : IUITransition, IUITransitionRun
    {
        internal TaskCompletionSource<bool> End = new();
        internal int Starts, Cleanups;
        internal TransitionContext? Context;
        internal CancellationToken Token;
        internal Action? OnCleanup;

        public IUITransitionRun Create(TransitionContext context)
        {
            Context = context;
            return this;
        }

        public Task PlayAsync(CancellationToken token)
        {
            Starts++;
            Token = token;
            return End.Task;
        }

        public void Restore()
        {
            Cleanups++;
            OnCleanup?.Invoke();
        }
    }

    private sealed class Button : IWindowButton
    {
        public event Action? Clicked;

        internal void Click()
        {
            Clicked?.Invoke();
        }
    }

    private sealed class Settings : WindowView
    {
        internal readonly Button Close = new();
        internal int Creates, Opens, Closes;
        internal bool Cancelled;

        protected override void OnCreate()
        {
            Creates++;
            BindClick(Close, CloseSelfAsync);
        }

        protected override void OnOpen()
        {
            Opens++;
        }

        protected override void OnClose()
        {
            Cancelled = OpenLifetime.IsCancellationRequested;
            Closes++;
        }
    }

    private sealed class Item : WindowView<int>
    {
        internal readonly List<string> Trace = new();
        internal WindowRef? Reference;
        internal CancellationToken Token, Preparation;
        internal Func<int, Task<int>> Load = Task.FromResult;
        internal Action? Applied;
        internal int Shown, Set;

        protected override void OnCreate()
        {
            Trace.Add("create");
        }

        protected override void OnSetArgs(int args)
        {
            Reference = Self;
            Token = OpenLifetime;
            Set = args;
            Trace.Add($"args {args} {Parameters}");
            Prepare(ct =>
            {
                Preparation = ct;
                return Load(args);
            }, value =>
            {
                Trace.Add($"apply {value}");
                Applied?.Invoke();
                Shown = value;
            });
        }

        protected override void OnOpen()
        {
            Trace.Add($"open {Parameters} {Set} {Reference == Self} {Token == OpenLifetime}");
            Prepare(_ => Task.FromResult(1), _ => Trace.Add("second"));
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Trace.Add($"active {Shown}");
        }

        protected override void OnEntered(LifecycleContext context)
        {
            Trace.Add($"entered {IsInteractive}");
        }

        protected override void OnClose()
        {
            Trace.Add($"close {OpenLifetime.IsCancellationRequested}");
        }
    }

    private sealed class DelayedInitialization(Task task) : NodeLifecycle
    {
        public override Task InitializeAsync(IUINode node, CancellationToken token)
        {
            return task;
        }
    }

    private sealed class Resource : IUIResource
    {
        internal readonly MemoryElement Element = new();
        internal int Instances, Releases;

        public IUIElement Instantiate(IUIElement? mount)
        {
            Instances++;
            return Element;
        }

        public void Dispose()
        {
            Releases++;
        }
    }

    private sealed class Loader : IUIResourceLoader
    {
        internal readonly List<Resource> Resources = new();
        internal Task<IUIResource>? Pending;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken)
        {
            if (Pending != null) return Pending;
            var loaded = new Resource();
            Resources.Add(loaded);
            return Task.FromResult<IUIResource>(loaded);
        }
    }

    private readonly ManualHost host = new();
    private readonly Loader loader = new();
    private readonly PanelContainerNode windows = new();
    private readonly Window<Item, int> item = new("Item");
    private readonly Window<Settings> settings = new("Settings");

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, loader, host);
        await windows.AttachAsync(ui.Root, "Windows");
        return ui;
    }

    [Fact]
    public async Task FirstOpenUpdateCloseAndReopen()
    {
        await using var ui = await Create();
        var first = windows.OpenAsync(item, 1001);
        async Task Observe()
        {
            var opening = await first;
            opening.View.Trace.Add("delivered");
        }
        var observer = Observe();
        Assert.False(first.IsCompleted);
        host.Tick();
        Assert.True(observer.IsCompletedSuccessfully);
        await observer;
        var opening = await first;
        var view = opening.View;
        Assert.Equal(new[] { "create", "args 1001 1001", "open 1001 1001 True True", "apply 1001", "second",
            "active 1001", "entered True", "delivered" }, view.Trace);
        Assert.Same(view.Reference, opening);
        var token = view.Token;
        var next = windows.OpenAsync(new Window<Item, int>("Item"), 1002);
        Assert.True(view.IsInteractive);
        host.Tick();
        Assert.Same(opening, await next);
        Assert.Equal(new[] { "args 1002 1002", "apply 1002" }, view.Trace.Skip(8));
        Assert.Equal(token, view.OpenLifetime);
        Assert.False(token.IsCancellationRequested);
        var close = windows.CloseAsync(opening);
        Assert.True(view.IsInteractive);
        Assert.False(token.IsCancellationRequested);
        host.Tick();
        Assert.True(close.IsCompleted);
        await close;
        Assert.True(token.IsCancellationRequested);
        Assert.Equal("close True", view.Trace.Last());
        Assert.Equal(1, Assert.Single(loader.Resources).Releases);
        Assert.Throws<InvalidOperationException>(() => opening.View);
        var retry = windows.OpenAsync(item, 1003);
        host.Tick();
        var reopened = await retry;
        Assert.NotSame(opening, reopened);
        Assert.Same(opening, await first);
        var stale = windows.CloseAsync(opening);
        host.Tick();
        stale.GetResult();
        Assert.True(reopened.View.IsInteractive);
    }

    [Fact]
    public async Task DelayedAttachmentAndDataHoldBackFirstVisibility()
    {
        await using var ui = await Create();
        var gate = new TaskCompletionSource<bool>();
        var data = new TaskCompletionSource<int>();
        var view = new Item { Load = _ => data.Task };
        view.AddLifecycle(new DelayedInitialization(gate.Task));
        var open = windows.OpenAsync(new Window<Item, int>("Item", () => view), 7);
        host.Tick();
        Assert.Equal(new[] { "create" }, view.Trace);
        var display = loader.Resources.Single().Element;
        Assert.False(display.Visible);
        gate.SetResult(true);
        host.Tick();
        Assert.Equal(new[] { "create", "args 7 7", "open 7 7 True True" }, view.Trace);
        Assert.False(display.Visible || open.IsCompleted);
        var other = windows.OpenAsync(settings);
        host.Tick();
        Assert.True(other.IsCompleted);
        data.SetResult(42);
        Assert.False(display.Visible || open.IsCompleted);
        host.Tick();
        Assert.True(open.IsCompleted);
        Assert.Same(view, (await open).View);
        Assert.Equal(42, view.Shown);
        Assert.True(display.Visible && display.Interactive);
        Assert.Equal(new[] { "apply 42", "second", "active 42", "entered True" }, view.Trace.Skip(3));
    }

    [Fact]
    public async Task FailedAndCancelledUpdatesPreserveCommittedArgsAndIgnoreLateResults()
    {
        await using var ui = await Create();
        var first = windows.OpenAsync(item, 1);
        host.Tick();
        var opening = await first;
        var view = opening.View;
        var lifetime = view.OpenLifetime;
        var error = new Exception();
        view.Load = _ => Task.FromException<int>(error);
        var failed = windows.OpenAsync(item, 2);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(() => failed.GetResult()));
        Assert.Equal(1, view.Parameters);
        Assert.True(view.IsInteractive);
        var late = new TaskCompletionSource<int>();
        view.Load = _ => late.Task;
        using var cancel = new CancellationTokenSource();
        var update = windows.OpenAsync(item, 3, cancel.Token);
        host.Tick();
        Assert.Equal(3, view.Parameters);
        var preparation = view.Preparation;
        cancel.Cancel();
        var last = windows.OpenAsync(item, 4);
        host.Tick();
        Assert.Throws<OperationCanceledException>(() => update.GetResult());
        Assert.True(preparation.IsCancellationRequested);
        Assert.Equal(1, view.Parameters);
        view.Load = Task.FromResult;
        host.Tick();
        Assert.Same(opening, await last);
        late.SetResult(3);
        host.Tick();
        Assert.Equal(4, view.Shown);
        Assert.Equal(4, view.Parameters);
        Assert.True(view.IsInteractive);
        Assert.False(lifetime.IsCancellationRequested);
        Assert.Single(view.Trace, x => x.StartsWith("open "));
        Assert.DoesNotContain("apply 3", view.Trace);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task FailedApplicationEndsProvisionalLifetimeWithoutClose()
    {
        await using var ui = await Create();
        var error = new Exception();
        var view = new Item { Applied = () => throw error };
        var open = windows.OpenAsync(new Window<Item, int>("Item", () => view), 7);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(() => open.GetResult()));
        Assert.True(view.Token.IsCancellationRequested);
        Assert.DoesNotContain(view.Trace, x => x.StartsWith("entered") || x.StartsWith("close"));
        Assert.Equal(1, loader.Resources.Single().Element.Disposals);
        Assert.Equal(1, loader.Resources.Single().Releases);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TargetedCloseContinuesWhileARequestRemains(bool all)
    {
        await using var ui = await Create();
        var open = windows.OpenAsync(settings);
        host.Tick();
        var reference = await open;
        var view = reference.View;
        Assert.Equal(1, view.Creates);
        Assert.Equal(1, view.Opens);
        using var a = new CancellationTokenSource();
        using var b = new CancellationTokenSource();
        var left = windows.CloseAsync(reference, a.Token);
        var right = windows.CloseAsync(reference, b.Token);
        a.Cancel();
        if (all) b.Cancel();
        var joined = windows.CloseAsync(reference);
        host.Tick();
        Assert.Throws<OperationCanceledException>(left.GetResult);
        if (all) Assert.Throws<OperationCanceledException>(right.GetResult);
        else await right;
        await joined;
        Assert.Equal(1, view.Closes);
        Assert.True(view.Cancelled);
        Assert.Equal(1, loader.Resources.Single().Releases);
    }

    [Fact]
    public async Task ButtonAndExternalCloseShareOneCleanup()
    {
        await using var ui = await Create();
        var open = windows.OpenAsync(settings);
        host.Tick();
        var reference = await open;
        var view = reference.View;
        Assert.True(view.IsInteractive);
        view.Close.Click();
        Assert.True(view.IsInteractive);
        var joined = windows.CloseAsync(reference);
        host.Tick();
        Assert.True(joined.IsCompleted);
        Assert.Equal(1, view.Closes);
        Assert.True(view.Cancelled);
        Assert.Equal(1, loader.Resources.Single().Releases);
        view.Close.Click();
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task LateResourceAfterShutdownIsReleasedWithoutInstantiation()
    {
        var ui = await Create();
        var source = new TaskCompletionSource<IUIResource>();
        loader.Pending = source.Task;
        var operation = windows.OpenAsync(settings);
        host.Tick();
        await ui.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => operation.GetResult());
        var unused = new Resource();
        source.SetResult(unused);
        host.Pump();
        Assert.Equal(0, unused.Instances);
        Assert.Equal(1, unused.Releases);
    }

    [Fact]
    public async Task ResourceArrivalStartsOneViewAndDestroyedPreparationCannotWrite()
    {
        await using var ui = await Create();
        var source = new TaskCompletionSource<IUIResource>();
        loader.Pending = source.Task;
        var data = new TaskCompletionSource<int>();
        var view = new Item { Load = _ => data.Task };
        var open = windows.OpenAsync(new Window<Item, int>("Item", () => view), 1001);
        host.Tick();
        Assert.Empty(view.Trace);
        var resource = new Resource();
        source.SetResult(resource);
        Assert.Equal(0, resource.Instances);
        host.Tick();
        Assert.Equal(1, resource.Instances);
        Assert.False(resource.Element.Visible);
        await view.DisposeAsync();
        host.Tick();
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.True(view.Token.IsCancellationRequested);
        data.SetResult(900);
        host.Tick();
        Assert.Equal(0, view.Shown);
        Assert.Equal(1, resource.Releases);
        Assert.Equal(1, resource.Element.Disposals);
    }

    [Fact]
    public async Task WithdrawnCloseDoesNotHideAFollowingCleanupFailure()
    {
        await using var ui = await Create();
        var open = windows.OpenAsync(settings);
        host.Tick();
        var reference = await open;
        var view = reference.View;
        var resource = loader.Resources.Single();
        var error = new Exception();
        resource.Element.DisposeFailure = error;
        using var cancel = new CancellationTokenSource();
        var wait = windows.CloseAsync(reference, cancel.Token);
        cancel.Cancel();
        host.Tick();
        Assert.Throws<OperationCanceledException>(wait.GetResult);
        Assert.True(view.IsInteractive);
        Assert.Equal(0, view.Closes);
        var next = windows.CloseAsync(reference);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(next.GetResult));
        Assert.Equal(1, view.Closes);
        Assert.Equal(1, resource.Releases);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task TabAndPanelRollbackTogether()
    {
        await using var ui = await Create();
        var tabs = new TabContainerNode();
        await tabs.AttachAsync(ui.Root, "Tabs");
        await tabs.BindAsync("A", new UINode(), new MemoryElement());
        await tabs.BindAsync("B", new UINode(), new MemoryElement());
        var initial = tabs.SwitchAsync("A", false);
        host.Tick();
        await initial;
        var change = ui.Kernel.SwitchAsync(tabs, "B");
        var error = new Exception();
        var view = new Item { Applied = () => loader.Resources.Single().Element.EnableFailure = error };
        var open = windows.OpenAsync(new Window<Item, int>("Item", () => view), 7);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(change.GetResult));
        Assert.Same(error, Assert.Throws<Exception>(() => open.GetResult()));
        Assert.Equal("A", tabs.CurrentName);
        Assert.True(view.Token.IsCancellationRequested);
        Assert.Equal(1, loader.Resources.Single().Releases);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task AnimationSeesReadyContentAndCleansBeforePublication()
    {
        await using var ui = await Create();
        var data = new TaskCompletionSource<int>();
        var animation = new Animation();
        var view = new Item { Load = _ => data.Task, Transition = animation };
        animation.OnCleanup = () => view.Trace.Add($"cleanup {view.IsInteractive}");
        var definition = new Window<Item, int>("Item", () => view);
        var open = windows.OpenAsync(definition, 5);
        host.Tick();
        var native = Assert.Single(loader.Resources).Element;
        Assert.False(native.Visible);
        Assert.Equal(0, animation.Starts);
        data.SetResult(42);
        host.Tick();
        Assert.Equal(1, animation.Starts);
        Assert.Equal(42, view.Shown);
        Assert.True(native.Visible);
        Assert.False(native.Interactive || open.IsCompleted || view.HasEntered);
        host.Tick();
        Assert.Equal(1, animation.Starts);
        animation.End.SetResult(true);
        Assert.Equal(0, animation.Cleanups);
        host.Tick();
        var opening = open.GetResult();
        Assert.Equal(new[] { "cleanup False", "active 42", "entered True" }, view.Trace.TakeLast(3));
        Assert.True(native.Interactive);
        var update = windows.OpenAsync(definition, 6);
        host.Tick();
        Assert.Same(opening, update.GetResult());
        Assert.Equal(1, animation.Starts);

        animation.End = new();
        var close = windows.CloseAsync(opening);
        host.Tick();
        Assert.False(close.IsCompleted || view.Token.IsCancellationRequested || native.Interactive);
        Assert.True(native.Visible);
        Assert.False(animation.Context!.Entering);
        animation.End.SetResult(true);
        host.Tick();
        close.GetResult();
        Assert.True(view.Token.IsCancellationRequested);
        Assert.Equal("close True", view.Trace.Last());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisposalWaitsForTheLastNativeWriteEvenWhenTheFramePumpHasStopped(bool shutdown)
    {
        var ui = await Create();
        var view = new Item();
        var animation = new Animation();
        var open = windows.OpenAsync(new Window<Item, int>("Item", () => view), 3, transition: animation);
        host.Tick();
        var native = loader.Resources.Single().Element;
        var disposal = shutdown ? ui.DisposeAsync() : view.DisposeAsync();
        if (!shutdown) host.Tick();
        Assert.True(animation.Token.IsCancellationRequested);
        Assert.False(open.IsCompleted || disposal.IsCompleted);
        Assert.Equal(0, native.Disposals + animation.Cleanups);
        animation.End.SetResult(true);
        if (shutdown) host.Pump();
        else host.Tick();
        Assert.True(disposal.IsCompleted);
        await disposal;
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.Equal(1, native.Disposals);
        Assert.Equal(1, animation.Cleanups);
        Assert.DoesNotContain(view.Trace, item => item.StartsWith("entered"));
        if (!shutdown) await ui.DisposeAsync();
    }

    [Fact]
    public async Task FailedAndRetriedReturnReusesTheOpeningButCacheReopenUsesFreshConfiguration()
    {
        await using var ui = await Create();
        var page = new Settings();
        var definition = new Window<Settings>("Settings", () => page, cacheMode: NodeCacheMode.KeepAlive);
        var configured = new Animation();
        page.Transition = configured;
        var once = new Animation();
        var open = windows.OpenAsync(definition, transition: Transitions.Pair(Transitions.None, once));
        host.Tick();
        var original = open.GetResult();
        var failed = windows.CloseAsync(original);
        host.Tick();
        var error = new Exception("failed exit");
        once.End.SetException(error);
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(failed.GetResult));
        Assert.True(original.View.IsInteractive);
        once.End = new();
        var retry = windows.CloseAsync(original);
        host.Tick();
        once.End.SetResult(true);
        host.Tick();
        retry.GetResult();
        Assert.Equal(2, once.Starts);
        var next = windows.OpenAsync(definition);
        host.Tick();
        Assert.Equal(1, configured.Starts);
        Assert.True(configured.Context!.Lifecycle.IsCacheReuse);
        configured.End.SetResult(true);
        host.Tick();
        Assert.NotSame(original, next.GetResult());
        Assert.Same(page, next.GetResult().View);
    }

    [Fact]
    public async Task ShutdownDrainsSimultaneousFailureAndCancellationReceiptsOnce()
    {
        var ui = await Create();
        var enter = new Animation();
        var shared = new Animation();
        using var cancel = new CancellationTokenSource();
        var open = windows.OpenAsync(settings, cancel.Token, Transitions.Group(enter: enter, shared: shared));
        host.Tick();
        cancel.Cancel();
        var first = new Exception("enter");
        var second = new Exception("shared");
        enter.End.SetException(first);
        shared.End.SetException(second);
        host.Pump();
        var shutdown = ui.DisposeAsync();
        Assert.True(shutdown.IsCompleted);
        await shutdown;
        var failure = Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.Contains(first, UIFailure.GetSecondaryExceptions(failure));
        Assert.Contains(second, UIFailure.GetSecondaryExceptions(failure));
        Assert.Equal(1, enter.Cleanups);
        Assert.Equal(1, shared.Cleanups);
        Assert.Equal(1, Assert.Single(loader.Resources).Releases);
    }

    [Fact]
    public async Task ShowingAHiddenPanelPlaysOnceVisibleShowsDoNotReplay()
    {
        await using var ui = await Create();
        var open = windows.OpenAsync(settings);
        host.Tick();
        var original = open.GetResult();
        var hide = windows.HideAsync(original);
        host.Tick();
        hide.GetResult();
        Assert.False(original.View.IsVisible);
        var animation = new Animation();
        var show = windows.ShowAsync(original, transition: animation);
        host.Tick();
        Assert.Equal(1, animation.Starts);
        Assert.False(show.IsCompleted || original.View.IsInteractive);
        animation.End.SetResult(true);
        host.Tick();
        show.GetResult();
        Assert.True(original.View.IsInteractive);
        var again = windows.ShowAsync(original, transition: animation);
        host.Tick();
        again.GetResult();
        Assert.Equal(1, animation.Starts);
    }
}
