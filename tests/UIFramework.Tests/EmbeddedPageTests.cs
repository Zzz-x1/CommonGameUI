using Xunit;

namespace UIFramework.Tests;

public sealed class EmbeddedPageTests
{
    private sealed class DelayedRemoval : NodeLifecycle
    {
        internal readonly TaskCompletionSource<bool> Gate = new();

        public override Task DisposeAsync(IUINode node)
        {
            return Gate.Task;
        }
    }

    private sealed class Details : WindowView
    {
    }

    private sealed class WindowViewForClock : WindowView
    {
    }

    private sealed class TabbedQuestion : Dialog<bool>
    {
        internal EmbeddedTabs Tabs = null!;
        internal int Closes;

        protected override void OnClose()
        {
            Closes++;
        }

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Equipment");
        }
    }

    private sealed class Confirmation : Dialog<bool>
    {
        internal EmbeddedTabs Tabs = null!;

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Equipment");
            Tabs.BindView<Category>("Materials");
        }
    }

    private sealed class Display : ITransitionLayout, IWindowElement, IEmbeddedPages, IUIResource, IUIResourceLoader
    {
        internal readonly List<KeyValuePair<string, IWindowElement>> Children = new();
        internal Action? Hiding;
        internal readonly Dictionary<string, Display> Resources = new();
        internal int Layouts;
        internal Exception? LayoutFailure;
        public void PrepareLayout()
        {
            if (!Visible) throw new InvalidOperationException();
            Layouts++;
            if (LayoutFailure != null) throw LayoutFailure;
        }

        internal bool Visible, Interactive;
        internal int Loads;
        internal Task<int> Data = Task.FromResult(1);

        internal Display Add(string name)
        {
            var child = new Display();
            Children.Add(new(name, child));
            return child;
        }

        public IEnumerable<KeyValuePair<string, IWindowElement>> Pages(string path)
        {
            return path == "Body" ? Children : throw new KeyNotFoundException(path);
        }

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            Loads++;
            return Task.FromResult<IUIResource>(Resources.GetValueOrDefault(resource, this));
        }

        public IUIElement Instantiate(IUIElement? mount)
        {
            return this;
        }

        public void BindWindowLifetime(WindowViewBase view)
        {
        }

        public IWindowButton GetButton(string path)
        {
            throw new NotSupportedException();
        }

        public void SetVisible(bool value)
        {
            if (!value) Hiding?.Invoke();
            Visible = value;
        }

        public void SetInteractive(bool value)
        {
            Interactive = value;
        }

        public object CaptureOrder()
        {
            return 0;
        }

        public void RestoreOrder(object order)
        {
        }

        public void BringToFront()
        {
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync()
        {
            return default;
        }
    }

    private class Category : TabView
    {
        internal int Creates, Opens, Enters, Exits, Closes, Applied;
        internal CancellationToken Token;

        protected override void OnCreate()
        {
            Creates++;
        }

        protected override void OnOpen()
        {
            Opens++;
            Prepare(ct =>
            {
                Token = ct;
                return ((Display)Element!).Data;
            }, value => Applied = value);
        }

        protected override void OnEntered(LifecycleContext operation)
        {
            Enters++;
        }

        protected override void OnExited(LifecycleContext operation)
        {
            Exits++;
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Equipment : Category
    {
        internal EmbeddedTabs Nested = null!;

        protected override void OnCreate()
        {
            base.OnCreate();
            Nested = BindTabs("Body", "Head");
            Nested.BindView<Category>("Head");
        }
    }

    private sealed class Inventory : WindowView
    {
        internal EmbeddedTabs Tabs = null!;
        internal string Initial = "Equipment";
        internal Action<EmbeddedTabs>? Configure;

        internal UIOperation Close()
        {
            return Self.CloseAsync();
        }

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", Initial);
            Tabs.BindView<Equipment>("Equipment");
            Tabs.BindView<Category>("Materials");
            Configure?.Invoke(Tabs);
        }
    }

    private readonly Inventory view = new();
    private readonly ManualHost host = new();
    private readonly Display root = new();
    private readonly Display equipment, head, materials, plain;
    private readonly StackContainerNode stack = new();
    private readonly Window<Inventory> bag;

    public EmbeddedPageTests()
    {
        equipment = root.Add("Equipment");
        head = equipment.Add("Head");
        equipment.Add("Feet");
        materials = root.Add("Materials");
        plain = root.Add("Other");
        bag = new Window<Inventory>("Bag", () => view, cacheMode: NodeCacheMode.KeepAlive);
    }

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, root, host);
        await stack.AttachAsync(ui.Root, "Pages");
        return ui;
    }

    private void Switch(string name)
    {
        var change = view.Tabs.SwitchAsync(name);
        host.Tick();
        change.GetResult();
    }

    [Fact]
    public async Task InitialSubtreeLazySelectionAndCacheHaveSeparateLifetimes()
    {
        await using var ui = await Create();
        var wait = new TaskCompletionSource<int>();
        head.Data = wait.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        Assert.False(root.Visible || equipment.Visible || head.Visible || open.IsCompleted);
        Assert.Null(view.Tabs.CurrentName);
        var initial = Assert.IsType<Equipment>(Assert.Single(view.Tabs.Children));
        wait.SetResult(10);
        host.Tick();
        open.GetResult();
        Assert.Equal("Equipment", view.Tabs.CurrentName);
        Assert.Equal("Head", initial.Nested.CurrentName);
        Assert.True(root.Visible && equipment.Visible && head.Visible && head.Interactive);
        Assert.False(materials.Visible || plain.Visible);
        Assert.Equal(1, initial.Enters);
        Switch("Equipment");
        Assert.Equal(1, initial.Enters);
        Switch("Materials");
        var second = (Category)view.Tabs.GetChild("Materials");
        Assert.Equal(1, initial.Exits);
        Assert.Equal(1, second.Enters);
        Assert.False(head.Visible);
        Switch("Equipment");
        Assert.True(head.Visible && head.Interactive);
        Assert.Equal(2, initial.Enters);
        Assert.Equal(1, initial.Opens);
        Switch("Other");
        Assert.True(plain.Visible && plain.Interactive);
        var hide = view.Tabs.HideAsync();
        host.Tick();
        hide.GetResult();
        Assert.Null(view.Tabs.CurrentName);
        Assert.False(plain.Visible);
        var close = stack.PopAsync();
        host.Tick();
        close.GetResult();
        Assert.Equal(1, initial.Closes);
        Assert.Equal(1, second.Closes);
        open = stack.PushAsync(bag);
        host.Tick();
        Assert.Same(view, open.GetResult().View);
        Assert.Equal(1, initial.Creates);
        Assert.Equal(2, initial.Opens);
        Assert.Equal(1, second.Opens);
        Assert.Equal(1, root.Loads);
        Assert.True(head.Visible && head.Interactive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmbeddedTabPagesRejectIndependentVisibilityChanges(bool show)
    {
        await using var ui = await Create();
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        var first = Assert.IsType<Equipment>(Assert.Single(view.Tabs.Children));
        Switch("Materials");
        var second = view.Tabs.GetChild("Materials");

        var inactive = show ? first.ShowAsync() : first.HideAsync();
        var selected = show ? second.ShowAsync() : second.HideAsync();
        Assert.False(inactive.IsCompleted || selected.IsCompleted);
        host.Tick();
        Assert.Throws<InvalidOperationException>(inactive.GetResult);
        Assert.Throws<InvalidOperationException>(selected.GetResult);
        Assert.Equal("Materials", view.Tabs.CurrentName);
        Assert.False(first.IsVisible || first.IsInteractive || equipment.Visible || equipment.Interactive);
        Assert.True(second.IsVisible && second.IsInteractive && materials.Visible && materials.Interactive);

        Switch("Equipment");
        Assert.Equal("Equipment", view.Tabs.CurrentName);
        Assert.True(head.Visible && head.Interactive);
        Assert.False(materials.Visible || materials.Interactive);
        var hide = view.Tabs.HideAsync();
        host.Tick();
        hide.GetResult();
        Assert.Null(view.Tabs.CurrentName);
        Assert.False(first.IsVisible || first.IsInteractive || equipment.Visible || equipment.Interactive);
    }

    [Fact]
    public async Task PendingSwitchKeepsCommittedSelectionAndClosePreventsLateApply()
    {
        await using var ui = await Create();
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var change = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        var second = (Category)view.Tabs.GetChild("Materials");
        Assert.Equal("Equipment", view.Tabs.CurrentName);
        Assert.True(equipment.Visible && !equipment.Interactive);
        Assert.False(materials.Visible);
        var close = stack.PopAsync();
        Assert.False(second.Token.IsCancellationRequested);
        host.Tick();
        close.GetResult();
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.True(second.Token.IsCancellationRequested);
        Assert.Equal(0, second.Enters + second.Closes);
        materials.Data = Task.FromResult(2);
        open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        Switch("Materials");
        pending.SetResult(1);
        host.Tick();
        Assert.Equal(2, second.Applied);
        Assert.Equal(1, second.Enters);
    }

    [Fact]
    public async Task IdleFramesAndCacheReopenLeaveUnselectedPageUncreated()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.Zero;
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        host.Tick();
        Assert.Single(view.Tabs.Children);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(1);
        host.Tick();
        Assert.Single(view.Tabs.Children);
        var close = stack.PopAsync();
        host.Tick();
        close.GetResult();
        var reopen = stack.PushAsync(bag);
        host.Tick();
        reopen.GetResult();
        host.Tick();
        Assert.Single(view.Tabs.Children);
        Assert.True(equipment.Interactive);
        Assert.False(materials.Visible || materials.Interactive);
        var change = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        Assert.False(change.IsCompleted);
        var second = (Category)view.Tabs.GetChild("Materials");
        Assert.Equal(1, second.Creates);
        Assert.Equal(1, second.Opens);
        Assert.Equal(0, second.Enters);
        Assert.False(materials.Visible || materials.Interactive);
        pending.SetResult(7);
        host.Tick();
        host.Tick();
        change.GetResult();
        Assert.Equal(1, second.Opens);
        Assert.Equal(1, second.Enters);
        Assert.Equal(7, second.Applied);
        Assert.True(materials.Visible && materials.Interactive);
    }

    [Fact]
    public async Task DestroyingWindowWakesNestedInitialPageWithoutWaitingForData()
    {
        await using var ui = await Create();
        var wait = new TaskCompletionSource<int>();
        head.Data = wait.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        var first = (Equipment)view.Tabs.GetChild("Equipment");
        var child = (Category)first.Nested.GetChild("Head");
        Assert.True(child.IsNested && first.IsNested && first.Nested.IsNested);
        Assert.Throws<InvalidOperationException>(() => { _ = child.DisposeAsync(); });
        await view.DisposeAsync();
        host.Tick();
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.Empty(stack.History);
        wait.SetResult(3);
        host.Tick();
        Assert.Equal(0, child.Applied);
    }

    [Fact]
    public async Task DelayedSelectionFailureLogsOnlyOnce()
    {
        await using var ui = await Create();
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        host.Tick();
        var selection = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        var error = new Exception();
        pending.SetException(error);
        host.Tick();
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(selection.GetResult));
        Assert.Same(error, Assert.Single(host.Errors));
        Assert.Equal("Equipment", view.Tabs.CurrentName);
        Assert.True(equipment.Interactive && !materials.Visible);
    }

    [Fact]
    public async Task FailedSwitchRestoresInteractionAndCanRetry()
    {
        await using var ui = await Create();
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        var error = new Exception();
        materials.Data = Task.FromException<int>(error);
        var change = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(change.GetResult));
        Assert.True(equipment.Visible && equipment.Interactive);
        Assert.Equal("Equipment", view.Tabs.CurrentName);
        materials.Data = Task.FromResult(3);
        Switch("Materials");
        Assert.True(materials.Interactive);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("binding")]
    [InlineData("unknown")]
    public async Task InvalidDeclarationsFailBeforePublication(string invalid)
    {
        await using var ui = await Create();
        if (invalid == "duplicate") root.Add("Other");
        if (invalid == "missing") view.Initial = "Unknown";
        if (invalid == "binding") view.Configure = tabs => tabs.BindView<Category>("Equipment");
        if (invalid == "unknown") view.Configure = tabs => tabs.BindView<Category>("Missing");
        var open = stack.PushAsync(bag);
        host.Tick();
        Assert.True(open.IsCompleted);
        Assert.ThrowsAny<Exception>(() => open.GetResult());
        Assert.Empty(stack.History);
        Assert.False(root.Visible);
    }

    [Fact]
    public async Task AnotherContextCannotTriggerUnselectedPages()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        var first = stack.PushAsync(bag);
        host.Tick();
        first.GetResult();
        await using var other = new UIContext(host, new TestHost(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(other.Root, "Other");
        int pagesAtOpen = 0;
        var demand = panel.OpenAsync(new Window<WindowViewForClock>("Current", () =>
        {
            pagesAtOpen = view.Tabs.Children.Count;
            return new WindowViewForClock();
        }));
        host.Tick();
        demand.GetResult();
        Assert.Equal(1, pagesAtOpen);
        Assert.Single(view.Tabs.Children);
    }

    [Fact]
    public async Task TabSwitchInheritsTheContextUnlessExplicitlyDisabled()
    {
        await using var ui = await Create();
        var opening = stack.PushAsync(bag);
        host.Tick();
        opening.GetResult();
        var targets = new List<int?>();
        ui.DefaultTransition = Transitions.Async(context =>
        {
            targets.Add(context.TargetIndex);
            return Task.CompletedTask;
        });
        var first = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        first.GetResult();
        var second = view.Tabs.SwitchAsync("Other", transition: Transitions.None);
        host.Tick();
        second.GetResult();
        Assert.Equal(new int?[] { 1 }, targets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TabOrderUsesCommittedSelectionEvenWhenTheTransitionFails(bool fail)
    {
        await using var ui = await Create();
        var trace = new List<string>();
        var error = new Exception("tab animation");
        var first = stack.PushAsync(bag);
        host.Tick();
        first.GetResult();
        view.Tabs.DefaultTransition = Transitions.Async(context =>
        {
            trace.Add($"default {context.SourceIndex} {context.TargetIndex}");
            return Task.CompletedTask;
        });
        var change = view.Tabs.SwitchAsync("Other", transition: Transitions.Async(context =>
        {
            trace.Add($"override {context.SourceIndex} {context.TargetIndex}");
            return fail ? Task.FromException(error) : Task.CompletedTask;
        }));
        var next = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        change.GetResult();
        if (fail) Assert.Same(error, Assert.Single(host.Errors));
        else Assert.Empty(host.Errors);
        host.Tick();
        next.GetResult();
        Assert.Equal(new[] { "override 0 2", "default 2 1" }, trace);
        Assert.Equal(1, materials.Layouts);
        Assert.True(materials.Interactive && !plain.Visible);
    }

    [Fact]
    public async Task RequiredLayoutFailureRestoresSelectionWithoutStartingAnEffect()
    {
        await using var ui = await Create();
        var opening = stack.PushAsync(bag);
        host.Tick();
        opening.GetResult();
        var failure = materials.LayoutFailure = new IOException("layout");
        int plays = 0;
        var change = view.Tabs.SwitchAsync("Materials", transition: Transitions.Async(_ =>
        {
            plays++;
            return Task.CompletedTask;
        }));
        host.Tick();
        Assert.Same(failure, Assert.Throws<IOException>(change.GetResult));
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Equal(0, plays);
        Assert.True(equipment.Interactive && !materials.Visible);
        materials.LayoutFailure = null;
        Switch("Materials");
        Assert.True(materials.Interactive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParentExitWaitsForChildWritersAndRestoresCommittedSubtree(bool cancel)
    {
        await using var ui = await Create();
        var opening = stack.PushAsync(bag);
        host.Tick();
        opening.GetResult();
        var stop = new TaskCompletionSource<bool>();
        int childCleanups = 0, exits = 0;
        CancellationToken child = default;
        var callback = new IOException("child stop");
        var change = view.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            child = context.CancellationToken;
            if (cancel) child.Register(() => throw callback);
            return stop.Task;
        }, _ => childCleanups++));
        host.Tick();
        bool preview = materials.Visible && equipment.Visible && !materials.Interactive && !equipment.Interactive;
        using var exit = new CancellationTokenSource();
        var close = stack.PopAsync(exit.Token, transition: Transitions.Async(_ =>
        {
            Assert.Equal(1, childCleanups);
            Assert.False(view.IsInteractive);
            Assert.True(equipment.Visible && head.Visible);
            Assert.False(materials.Visible);
            Assert.Equal("Equipment", view.Tabs.CurrentName);
            exits++;
            if (cancel) exit.Cancel();
            return Task.CompletedTask;
        }));
        try
        {
            Assert.True(preview);
            Assert.False(child.IsCancellationRequested);
            host.Tick();
            Assert.True(child.IsCancellationRequested);
            Assert.Equal(0, childCleanups + exits);
            Assert.False(close.IsCompleted || change.IsCompleted || view.IsInteractive);
        }
        finally
        {
            stop.SetResult(true);
            host.Tick();
            host.Tick();
        }
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Equal(1, childCleanups);
        Assert.Equal(1, exits);
        if (cancel)
        {
            var error = Assert.IsType<AggregateException>(Assert.Single(host.Errors));
            Assert.Same(callback, Assert.Single(error.InnerExceptions));
            Assert.ThrowsAny<OperationCanceledException>(close.GetResult);
            Assert.True(root.Interactive && equipment.Interactive && head.Interactive);
            Assert.False(materials.Visible);
        }
        else
        {
            Assert.Empty(host.Errors);
            close.GetResult();
            Assert.False(root.Visible || equipment.Visible || head.Visible);
        }
    }

    [Fact]
    public async Task ClearDetectsLostPanelWhileWaitingForTabPlaybackToStop()
    {
        await using var ui = await Create();
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels");
        root.Resources["Details"] = new Display();
        root.Resources["Notice"] = new Display();
        var opening = panels.OpenAsync(bag);
        var details = panels.OpenAsync(new Window<Details>("Details"));
        host.Tick();
        opening.GetResult();
        var writer = new TaskCompletionSource<bool>();
        var child = view.Tabs.HideAsync(transition: Transitions.Async(_ => writer.Task));
        host.Tick();
        var clear = panels.CloseAllAsync();
        var later = panels.OpenAsync(new Window<WindowViewForClock>("Notice"));
        host.Tick();
        var waiting = !clear.IsCompleted && !child.IsCompleted;
        var destroy = details.GetResult().View.DestroyAsync();
        host.Tick();
        host.Tick();
        writer.SetResult(true);
        for (int i = 0; i < 4; i++)
            host.Tick();
        Assert.True(waiting);
        destroy.GetResult();
        Assert.ThrowsAny<OperationCanceledException>(child.GetResult);
        Assert.Throws<ObjectDisposedException>(clear.GetResult);
        Assert.True(view.IsInteractive && later.GetResult().View.IsInteractive);
        Assert.DoesNotContain(host.Errors, error => error is NullReferenceException);
    }

    // The public API rejects new switches during exit. Hide the existing groups
    // from the early cancellation pass only, so final validation encounters real writers.
    private void StartExitWithoutEarlyCancellation(params PageView[] pages)
    {
        var groups = pages.Select(page => page.Groups).ToArray();
        try
        {
            foreach (var page in pages)
                page.Groups = null;
            host.Tick();
        }
        finally
        {
            for (int i = 0; i < pages.Length; i++)
                pages[i].Groups = groups[i];
        }
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("self")]
    [InlineData("pop")]
    [InlineData("popTo")]
    [InlineData("reuse")]
    [InlineData("modal")]
    public async Task FinalRemovalWaitsForAWriterAfterTheEarlyExitCheck(string action)
    {
        await using var ui = await Create();
        var panel = new PanelContainerNode();
        var dialogs = new ModalContainerNode();
        await panel.AttachAsync(ui.Root, "Panel");
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        var home = new Window<WindowViewForClock>("Home");
        root.Resources["Home"] = new Display();
        root.Resources["Notice"] = new Display();
        var first = stack.PushAsync(home);
        host.Tick();
        var target = first.GetResult();
        if (action is "popTo" or "reuse")
        {
            root.Resources["Middle"] = new Display();
            var middle = stack.PushAsync(new Window<Details>("Middle"));
            host.Tick();
            middle.GetResult();
        }
        var exit = new TaskCompletionSource<bool>();
        int plays = 0;
        var transition = Transitions.Async(_ =>
        {
            plays++;
            return exit.Task;
        });
        var open = action switch
        {
            "panel" or "self" => panel.OpenAsync(bag, transition: Transitions.Pair(Transitions.None, transition)),
            "modal" => dialogs.OpenAsync(bag),
            _ => stack.PushAsync(bag)
        };
        host.Tick();
        var current = open.GetResult();
        var page = (Category)view.Tabs.GetChild("Equipment");
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        int cleanups = 0;
        var child = view.Tabs.HideAsync(transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }, _ => cleanups++));
        host.Tick();
        UIOperation close = action switch
        {
            "panel" => current.CloseAsync(transition: transition),
            "self" => view.Close(),
            "modal" => current.CloseAsync(transition: transition),
            "popTo" => stack.PopToAsync(target, transition: transition),
            "reuse" => stack.PushAsync(home, transition: transition),
            _ => stack.PopAsync(transition: transition)
        };
        StartExitWithoutEarlyCancellation(view);
        exit.SetResult(true);
        var notice = panel.OpenAsync(new Window<WindowViewForClock>("Notice"));
        host.Tick();
        var before = (stop.IsCancellationRequested, close.IsCompleted, view.IsCached,
            page.Closes, cleanups, notice.IsCompleted);
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        Assert.Equal((true, false, false, 0, 0, true), before);
        Assert.Throws<OperationCanceledException>(child.GetResult);
        notice.GetResult();
        close.GetResult();
        Assert.True(view.IsCached);
        Assert.Equal((1, 1, 1), (page.Closes, cleanups, plays));
        Assert.Same(target.View, Assert.Single(stack.History));
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CloseToWaitsForBothRemovedWritersAndLeavesTheTargetRunning(bool topFirst)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        var retained = dialogs.OpenAsync(bag);
        host.Tick();
        var target = retained.GetResult();
        var retainedWriter = new TaskCompletionSource<bool>();
        CancellationToken retainedStop = default;
        var selection = view.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            retainedStop = context.CancellationToken;
            return retainedWriter.Task;
        }));
        host.Tick();
        var middle = new TabbedQuestion();
        var top = new Confirmation();
        foreach (var name in new[] { "Invite", "Confirm" })
        {
            var display = root.Resources[name] = new Display();
            display.Add("Equipment");
            display.Add("Materials");
        }
        var invite = dialogs.ShowDialogAsync(new Window<TabbedQuestion, ValueTuple, bool>(
            "Invite", () => middle, cacheMode: NodeCacheMode.KeepAlive));
        host.Tick();
        var confirm = dialogs.ShowDialogAsync(new Window<Confirmation, ValueTuple, bool>(
            "Confirm", () => top, cacheMode: NodeCacheMode.KeepAlive));
        host.Tick();
        int plays = 0;
        var exit = new TaskCompletionSource<bool>();
        var first = new TaskCompletionSource<bool>();
        var second = new TaskCompletionSource<bool>();
        CancellationToken upperStop = default, lowerStop = default;
        var upper = top.Tabs.HideAsync(transition: Transitions.Async(context =>
        {
            upperStop = context.CancellationToken;
            return topFirst ? first.Task : second.Task;
        }));
        var lower = middle.Tabs.HideAsync(transition: Transitions.Async(context =>
        {
            lowerStop = context.CancellationToken;
            return topFirst ? second.Task : first.Task;
        }));
        host.Tick();
        var close = dialogs.CloseToAsync(target, transition: Transitions.Async(_ =>
        {
            plays++;
            return exit.Task;
        }));
        StartExitWithoutEarlyCancellation(top, middle);
        exit.SetResult(true);
        host.Tick();
        bool bothCancelled = upperStop.IsCancellationRequested && lowerStop.IsCancellationRequested;
        first.SetResult(true);
        host.Tick();
        host.Tick();
        bool early = close.IsCompleted || invite.IsCompleted || confirm.IsCompleted ||
            top.IsCached || middle.IsCached || middle.Closes != 0;
        second.SetResult(true);
        host.Tick();
        host.Tick();
        bool retainedPending = !selection.IsCompleted && !retainedStop.IsCancellationRequested;
        retainedWriter.SetResult(true);
        host.Tick();
        Assert.True(bothCancelled);
        Assert.False(early);
        Assert.True(retainedPending);
        close.GetResult();
        selection.GetResult();
        Assert.Throws<OperationCanceledException>(lower.GetResult);
        Assert.Throws<OperationCanceledException>(upper.GetResult);
        Assert.Throws<OperationCanceledException>(() => invite.GetResult());
        Assert.Throws<OperationCanceledException>(() => confirm.GetResult());
        Assert.True(top.IsCached && middle.IsCached);
        Assert.Equal((1, 1), (plays, middle.Closes));
        Assert.Equal("Materials", view.Tabs.CurrentName);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task NestedSelectionIgnoresZeroBufferBudget()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.Zero;
        view.Initial = "Other";
        var first = stack.PushAsync(bag);
        host.Tick();
        first.GetResult();
        host.Tick();
        Assert.Single(view.Tabs.Children);
        Switch("Equipment");
        var selected = (Equipment)view.Tabs.GetChild("Equipment");
        Assert.Equal(1, selected.Opens);
        Assert.Equal("Head", selected.Nested.CurrentName);
        Assert.Single(selected.Nested.Children);
        Assert.True(head.Visible && head.Interactive);
        Assert.Equal(0, host.Clock.PrewarmOverruns);
    }

    [Fact]
    public async Task NestedExitWaitsForWritersAndRejectsNewSwitches()
    {
        await using var ui = await Create();
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        var nested = ((Equipment)view.Tabs.GetChild("Equipment")).Nested;
        var writer = new TaskCompletionSource<bool>();
        var exit = new TaskCompletionSource<bool>();
        var child = nested.SwitchAsync("Feet", transition: Transitions.Async(_ => writer.Task));
        host.Tick();
        var parent = view.Tabs.SwitchAsync("Materials", transition: Transitions.Async(_ => exit.Task));
        host.Tick();
        bool premature = materials.Visible;
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        var denied = nested.SwitchAsync("Head");
        exit.SetResult(true);
        host.Tick();
        parent.GetResult();
        Assert.False(premature);
        Assert.Throws<OperationCanceledException>(child.GetResult);
        Assert.True(denied.IsCompleted);
        Assert.Throws<InvalidOperationException>(denied.GetResult);
        Assert.Equal("Head", nested.CurrentName);
    }

    [Fact]
    public async Task DisposingWindowStopsTabWriterBeforeRelease()
    {
        await using var ui = await Create();
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var change = view.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }));
        host.Tick();
        var disposal = view.DisposeAsync();
        host.Tick();
        bool cancelled = stop.IsCancellationRequested;
        Assert.False(disposal.IsCompleted);
        writer.SetResult(true);
        host.Tick();
        await disposal;
        Assert.True(cancelled);
        Assert.Throws<OperationCanceledException>(change.GetResult);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellingPreparationCanExpireAnotherDialogWithAnActiveTransition(bool finishing)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var invite = new TabbedQuestion();
        var confirm = new Confirmation();
        // The final scan visits Invite before cancelling Confirm's preparation.
        var confirmation = dialogs.ShowDialogAsync(new Window<Confirmation, ValueTuple, bool>(
            "Confirm", () => confirm), second.Token);
        host.Tick();
        var load = new TaskCompletionSource<int>();
        materials.Data = load.Task;
        var prepare = confirm.Tabs.SwitchAsync("Materials");
        host.Tick();
        var tab = (Category)confirm.Tabs.GetChild("Materials");
        using var propagate = tab.Token.Register(first.Cancel);
        var answer = dialogs.ShowDialogAsync(new Window<TabbedQuestion, ValueTuple, bool>(
            "Invite", () => invite, cacheMode: NodeCacheMode.KeepAlive), first.Token);
        host.Tick();
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var change = invite.Tabs.SwitchAsync("Other", transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }));
        host.Tick();
        var open = dialogs.OpenAsync(new Window<WindowViewForClock>("Alert"));
        host.Tick();
        open.GetResult();
        var close = dialogs.CloseCurrentAsync(transition: Transitions.Async(_ =>
        {
            second.Cancel();
            return Task.CompletedTask;
        }));
        if (finishing) writer.SetResult(true);
        host.Tick();
        host.Tick();
        bool premature = invite.IsCached || answer.IsCompleted;
        bool cancelled = stop.IsCancellationRequested;
        writer.TrySetResult(true);
        load.SetResult(1);
        host.Tick();
        host.Tick();
        if (!finishing)
        {
            Assert.True(cancelled);
            Assert.False(premature);
        }
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(prepare.GetResult);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.Throws<OperationCanceledException>(() => confirmation.GetResult());
        close.GetResult();
        Assert.True(invite.IsCached);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedStandaloneExpiryRetiresTheDialogAndReportsTheWriteFailure(bool multiple)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var expiry = new CancellationTokenSource();
        var question = new TabbedQuestion();
        var confirmation = root.Resources["Confirm"] = new Display();
        confirmation.Add("Equipment");
        confirmation.Add("Materials");
        var alertDisplay = root.Resources["Alert"] = new Display();
        var answer = dialogs.ShowDialogAsync(
            new Window<TabbedQuestion, ValueTuple, bool>("Invite", () => question), expiry.Token);
        host.Tick();
        var delay = new DelayedRemoval();
        UIOperation<bool>? secondAnswer = null;
        if (multiple)
        {
            var second = new Confirmation();
            second.AddLifecycle(delay);
            secondAnswer = dialogs.ShowDialogAsync(
                new Window<Confirmation, ValueTuple, bool>("Confirm", () => second), expiry.Token);
            host.Tick();
        }
        var open = dialogs.OpenAsync(new Window<WindowViewForClock>("Alert"));
        host.Tick();
        var alert = open.GetResult().View;
        var failure = new Exception("Hide expired page");
        equipment.Hiding = () =>
        {
            equipment.Hiding = null;
            throw failure;
        };
        expiry.Cancel();
        host.Tick();
        if (secondAnswer != null)
        {
            host.Tick();
            bool early = answer.IsCompleted || secondAnswer.IsCompleted;
            bool visible = question.IsVisible || root.Visible || confirmation.Visible;
            delay.Gate.SetResult(true);
            host.Tick();
            host.Tick();
            Assert.False(early);
            Assert.False(visible);
            Assert.Same(failure, Assert.Throws<Exception>(() => secondAnswer.GetResult()));
        }
        Assert.Empty(UIFailure.GetSecondaryExceptions(failure));
        Assert.Same(failure, Assert.Throws<Exception>(() => answer.GetResult()));
        Assert.Same(failure, Assert.Single(host.Errors));
        Assert.Equal(1, question.Closes);
        Assert.True(alert.IsInteractive && alertDisplay.Visible && alertDisplay.Interactive);
        var close = dialogs.CloseCurrentAsync();
        host.Tick();
        close.GetResult();
        Assert.Null(dialogs.Current);
    }

    [Fact]
    public async Task TopCloseProtectsInputWhileCoveredExpiryWaitsForAWriter()
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var covered = new CancellationTokenSource();
        using var top = new CancellationTokenSource();
        var invite = new TabbedQuestion();
        var first = dialogs.ShowDialogAsync(
            new Window<TabbedQuestion, ValueTuple, bool>("Invite", () => invite), covered.Token);
        host.Tick();
        var writer = new TaskCompletionSource<bool>();
        var change = invite.Tabs.SwitchAsync("Materials", transition: Transitions.Async(_ => writer.Task));
        host.Tick();
        var alert = new Confirmation();
        var display = root.Resources["Confirm"] = new Display();
        display.Add("Equipment");
        display.Add("Materials");
        var last = dialogs.ShowDialogAsync(
            new Window<Confirmation, ValueTuple, bool>("Confirm", () => alert), top.Token);
        host.Tick();
        covered.Cancel();
        top.Cancel();
        host.Tick();
        bool unlocked = alert.IsInteractive || display.Interactive;
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        host.Tick();
        Assert.False(unlocked);
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(() => first.GetResult());
        Assert.Throws<OperationCanceledException>(() => last.GetResult());
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData("covered")]
    [InlineData("return")]
    [InlineData("playing")]
    [InlineData("sameBatch")]
    [InlineData("cancelReturn")]
    [InlineData("cancelQueuedReturn")]
    public async Task ExpiredCoveredDialogWaitsForTabWritersBeforeCaching(string action)
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var expiry = new CancellationTokenSource();
        var question = new TabbedQuestion();
        var definition = new Window<TabbedQuestion, ValueTuple, bool>("Invite", () => question, cacheMode: NodeCacheMode.KeepAlive);
        var answer = dialogs.ShowDialogAsync(definition, expiry.Token);
        host.Tick();
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var change = question.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }));
        host.Tick();
        var open = dialogs.OpenAsync(new Window<WindowViewForClock>("Alert"));
        host.Tick();
        var alert = open.GetResult().View;
        var exit = new TaskCompletionSource<bool>();
        int plays = 0;
        using var back = new CancellationTokenSource();
        var transition = Transitions.Async(_ =>
        {
            plays++;
            return exit.Task;
        });
        var close = action is "covered" or "cancelQueuedReturn" ? null : dialogs.CloseCurrentAsync(back.Token, transition: transition);
        if (action == "playing") host.Tick();
        if (action == "sameBatch")
        {
            var panel = new PanelContainerNode();
            await panel.AttachAsync(ui.Root, "Notice");
            _ = panel.OpenAsync(new Window<WindowViewForClock>("Notice", () =>
            {
                expiry.Cancel();
                return new WindowViewForClock();
            }));
        }
        else expiry.Cancel();
        exit.SetResult(true);
        host.Tick();
        bool cancelled = stop.IsCancellationRequested;
        bool premature = question.IsCached || answer.IsCompleted;
        bool cancelledReturn = action is "cancelReturn" or "cancelQueuedReturn";
        bool inputRestored = true;
        if (cancelledReturn)
        {
            close ??= dialogs.CloseCurrentAsync(back.Token, transition: transition);
            back.Cancel();
            host.Tick();
            inputRestored = alert.IsInteractive;
            premature |= question.IsCached || answer.IsCompleted || question.Closes != 0;
            Assert.Throws<OperationCanceledException>(close!.GetResult);
        }
        var denied = question.Tabs.SwitchAsync("Other");
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        Assert.True(cancelled);
        Assert.False(premature);
        Assert.True(denied.IsCompleted);
        Assert.Throws<InvalidOperationException>(denied.GetResult);
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.True(question.IsCached);
        Assert.Equal(1, question.Closes);
        Assert.True(inputRestored);
        Assert.Equal(action is "covered" or "cancelQueuedReturn" ? 0 : 1, plays);
        if (close == null || cancelledReturn) Assert.True(alert.IsInteractive);
        else close.GetResult();
    }

    [Fact]
    public async Task CloseToBlocksSwitchesInEveryRemovedModal()
    {
        await using var ui = await Create();
        var modal = new ModalContainerNode();
        await modal.AttachAsync(ui.Root, "Modals");
        var dialog = new Window<WindowViewForClock>("Dialog", windowMode: WindowInstanceMode.Multiple);
        var first = modal.OpenAsync(dialog);
        host.Tick();
        var middle = modal.OpenAsync(bag);
        host.Tick();
        middle.GetResult();
        var last = modal.OpenAsync(dialog);
        host.Tick();
        last.GetResult();
        var exit = new TaskCompletionSource<bool>();
        var close = modal.CloseToAsync(first.GetResult(), transition: Transitions.Async(_ => exit.Task));
        host.Tick();
        var denied = view.Tabs.SwitchAsync("Materials");
        exit.SetResult(true);
        host.Tick();
        close.GetResult();
        Assert.True(denied.IsCompleted);
        Assert.Throws<InvalidOperationException>(denied.GetResult);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CoveredDialogExpiringDuringValidationMustWaitForChildWriters(bool sameBatch)
    {
        await using var ui = await Create();
        var tabs = new TabContainerNode();
        var invalid = new UINode();
        await tabs.AttachAsync(ui.Root, "Audio");
        await tabs.BindAsync("Audio", new UINode(), new Display());
        await tabs.BindAsync("Graphics", invalid, new Display());
        var initial = tabs.SwitchAsync("Audio", false);
        host.Tick();
        await initial;

        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var expiry = new CancellationTokenSource();
        var question = new TabbedQuestion();
        var definition = new Window<TabbedQuestion, ValueTuple, bool>(
            "Invite", () => question, cacheMode: NodeCacheMode.KeepAlive);
        var answer = dialogs.ShowDialogAsync(definition, expiry.Token);
        host.Tick();
        int cleanups = 0;
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var change = question.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }, _ => cleanups++));
        host.Tick();
        var open = dialogs.OpenAsync(new Window<WindowViewForClock>("Alert"));
        host.Tick();
        open.GetResult();

        // As in TabKernelTests, reporting a disposed target can cancel another
        // operation after preparation but before the batch cancellation cutoff.
        int exits = 0;
        var close = dialogs.CloseCurrentAsync(transition: Transitions.Async(_ =>
        {
            exits++;
            return Task.CompletedTask;
        }));
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Panel");
        var unrelated = panel.OpenAsync(new Window<WindowViewForClock>("Notice"));
        var rejected = ui.Kernel.SwitchAsync(tabs, "Graphics");
        await tabs.DisposeAsync();
        if (sameBatch) writer.SetResult(true);
        host.Reported = expiry.Cancel;
        host.Tick();
        host.Reported = null;
        var beforeStop = (Cancelled: stop.IsCancellationRequested, Cached: question.IsCached,
            Answered: answer.IsCompleted, Closed: close.IsCompleted);

        bool advanced = unrelated.IsCompleted;
        writer.TrySetResult(true);
        host.Tick();
        host.Tick();
        Assert.Throws<ObjectDisposedException>(rejected.GetResult);
        Assert.True(expiry.IsCancellationRequested);
        Assert.Equal((!sameBatch, false, false, false), beforeStop);
        Assert.True(advanced);
        unrelated.GetResult();
        Assert.Equal(1, exits);
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        close.GetResult();
        Assert.True(question.IsCached);
        Assert.Equal((1, 1), (question.Closes, cleanups));
    }

    [Fact]
    public async Task ExpiryDuringNativeCommitWaitsForTheNextReceiptAndChildCleanup()
    {
        await using var ui = await Create();
        var dialogs = new ModalContainerNode();
        await dialogs.AttachAsync(ui.Root, "Dialogs");
        dialogs.DisableBackdrop();
        using var expiry = new CancellationTokenSource();
        var invite = new TabbedQuestion();
        var answer = dialogs.ShowDialogAsync(new Window<TabbedQuestion, ValueTuple, bool>(
            "Invite", () => invite, cacheMode: NodeCacheMode.KeepAlive), expiry.Token);
        host.Tick();
        int cleanups = 0;
        var writer = new TaskCompletionSource<bool>();
        CancellationToken stop = default;
        var change = invite.Tabs.SwitchAsync("Materials", transition: Transitions.Async(context =>
        {
            stop = context.CancellationToken;
            return writer.Task;
        }, _ => cleanups++));
        host.Tick();
        var alert = dialogs.OpenAsync(new Window<WindowViewForClock>("Alert"));
        host.Tick();
        alert.GetResult();
        var close = dialogs.CloseCurrentAsync();
        try
        {
            root.Hiding = expiry.Cancel;
            host.Tick();
            root.Hiding = null;
            close.GetResult();
            Assert.True(expiry.IsCancellationRequested);
            Assert.False(stop.IsCancellationRequested || invite.IsCached || answer.IsCompleted);
            host.Tick();
            Assert.True(stop.IsCancellationRequested);
            Assert.False(invite.IsCached || answer.IsCompleted);
        }
        finally
        {
            writer.TrySetResult(true);
            host.Tick();
            host.Tick();
        }
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.True(invite.IsCached);
        Assert.Equal((1, 1), (invite.Closes, cleanups));
    }
}
