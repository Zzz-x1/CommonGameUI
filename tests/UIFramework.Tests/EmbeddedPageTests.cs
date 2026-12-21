using Xunit;

namespace UIFramework.Tests;

public sealed class EmbeddedPageTests
{
    private sealed class Display : IWindowElement, IEmbeddedPages, IUIResource, IUIResourceLoader
    {
        internal readonly List<KeyValuePair<string, IWindowElement>> Children = new();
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
        ui.PrewarmBudget = TimeSpan.Zero;
        view.Warm = true;
        var pending = new TaskCompletionSource<int>();
        materials.Data = pending.Task;
        var open = stack.PushAsync(bag);
        host.Tick();
        open.GetResult();
        host.Tick();
        Assert.Single(view.Tabs.Children);
        ui.PrewarmBudget = TimeSpan.FromSeconds(1);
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
}
