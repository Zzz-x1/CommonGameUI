using Xunit;

namespace UIFramework.Tests;

public sealed class EmbeddedPageTests
{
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
        internal Action? Opening, Hiding;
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
            return Task.FromResult<IUIResource>(this);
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
            ((Display)Element!).Opening?.Invoke();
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
        internal bool Warm;
        internal string Initial = "Equipment";
        internal Action<EmbeddedTabs>? Configure;

        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", Initial);
            Tabs.BindView<Equipment>("Equipment");
            Tabs.BindView<Category>("Materials");
            if (Warm) Tabs.Prewarm("Materials");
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
        Assert.True(second.Token.IsCancellationRequested);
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
    public async Task PrewarmIsDeferredHiddenAndJoinedByFirstSelection()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.Zero;
        view.Warm = true;
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        host.Tick();
        Assert.Single(view.Tabs.Children);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(1);
        host.Tick();
        var second = (Category)view.Tabs.GetChild("Materials");
        Assert.Equal(1, second.Opens);
        Assert.Equal(0, second.Enters);
        Assert.True(equipment.Interactive);
        Assert.False(materials.Visible || materials.Interactive);
        var change = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        Assert.False(change.IsCompleted);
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
    public async Task DestroyingNestedInitialPageWakesParentWithoutWaitingForData()
    {
        await using var ui = await Create();
        var wait = new TaskCompletionSource<int>();
        head.Data = wait.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        var first = (Equipment)view.Tabs.GetChild("Equipment");
        var child = (Category)first.Nested.GetChild("Head");
        await child.DisposeAsync();
        host.Tick();
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        Assert.Empty(stack.History);
        wait.SetResult(3);
        host.Tick();
        Assert.Equal(0, child.Applied);
    }

    [Fact]
    public async Task FailedPrewarmWakesJoinedSelectionAndLogsOnlyOnce()
    {
        await using var ui = await Create();
        view.Warm = true;
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        host.Tick();
        var joined = view.Tabs.SwitchAsync("Materials");
        host.Tick();
        var error = new Exception();
        pending.SetException(error);
        host.Tick();
        host.Tick();
        Assert.Same(error, Assert.Throws<Exception>(joined.GetResult));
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
    public async Task ASecondContextsCurrentSelectionPrecedesPrewarming()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        view.Warm = true;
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
        Assert.Equal(2, view.Tabs.Children.Count);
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
            Assert.Throws<InvalidOperationException>(() => view.Tabs.SwitchAsync("Other"));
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
            Assert.True(child.IsCancellationRequested);
            host.Tick();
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
    public async Task HostBudgetChecksEachNestedCreationAndDemandResumesTheSameSubtree()
    {
        await using var ui = await Create();
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(5);
        view.Initial = "Other";
        view.Configure = tabs => tabs.Prewarm("Equipment");
        equipment.Opening = () => host.Clock.PrewarmBudget = TimeSpan.Zero;
        var first = stack.PushAsync(bag);
        host.Tick();
        first.GetResult();
        host.Tick();
        var partial = (Equipment)view.Tabs.GetChild("Equipment");
        Assert.Equal(1, partial.Opens);
        Assert.Empty(partial.Nested.Children);
        Assert.Equal(1, host.Clock.PrewarmOverruns);
        host.Tick();
        Assert.Empty(partial.Nested.Children);
        var selected = view.Tabs.SwitchAsync("Equipment");
        host.Tick();
        host.Tick();
        selected.GetResult();
        Assert.Equal(1, partial.Opens);
        Assert.Equal("Head", partial.Nested.CurrentName);
        Assert.True(head.Visible && head.Interactive);
        Assert.Equal(1, host.Clock.PrewarmOverruns);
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
        var denied = Record.Exception(() => { nested.SwitchAsync("Head"); });
        exit.SetResult(true);
        host.Tick();
        parent.GetResult();
        Assert.False(premature);
        Assert.Throws<OperationCanceledException>(child.GetResult);
        Assert.IsType<InvalidOperationException>(denied);
        Assert.Equal("Head", nested.CurrentName);
    }

    [Fact]
    public async Task DisposingTabSourceStopsWriterBeforeRelease()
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
        var disposal = view.Tabs.GetChild("Equipment").DisposeAsync();
        host.Tick();
        bool cancelled = stop.IsCancellationRequested;
        writer.SetResult(true);
        host.Tick();
        await disposal;
        Assert.True(cancelled);
        Assert.Throws<ObjectDisposedException>(change.GetResult);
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
    [InlineData("covered")]
    [InlineData("return")]
    [InlineData("playing")]
    [InlineData("sameBatch")]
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
        var close = action == "covered" ? null : dialogs.CloseCurrentAsync(transition: Transitions.Async(_ =>
        {
            plays++;
            return exit.Task;
        }));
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
        var denied = Record.Exception(() => { question.Tabs.SwitchAsync("Other"); });
        writer.SetResult(true);
        host.Tick();
        host.Tick();
        Assert.True(cancelled);
        Assert.False(premature);
        Assert.IsType<InvalidOperationException>(denied);
        Assert.Throws<OperationCanceledException>(change.GetResult);
        Assert.Throws<OperationCanceledException>(() => answer.GetResult());
        Assert.True(question.IsCached);
        if (close == null) Assert.True(alert.IsInteractive);
        else
        {
            close.GetResult();
            Assert.Equal(1, plays);
        }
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
        var denied = Record.Exception(() => { view.Tabs.SwitchAsync("Materials"); });
        exit.SetResult(true);
        host.Tick();
        close.GetResult();
        Assert.IsType<InvalidOperationException>(denied);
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
        await tabs.SwitchAsync("Audio", false);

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
        await invalid.DisposeAsync();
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
