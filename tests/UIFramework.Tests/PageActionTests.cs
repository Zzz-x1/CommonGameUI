using Xunit;

namespace UIFramework.Tests;

public sealed class PageActionTests
{
    private sealed class Button : IWindowButtonGate
    {
        public event Action? Clicked;
        internal bool Protected;

        public void Protect(bool blocked)
        {
            Protected = blocked;
        }

        internal void Click()
        {
            Clicked?.Invoke();
        }
    }

    private sealed class Page : WindowView
    {
        internal readonly Button Equip = new(), Inspect = new(), Save = new(), Leave = new();
        internal readonly TaskCompletionSource<bool> Request = new();
        internal int Inspections, Requests;
        internal bool Closed;

        protected override void OnCreate()
        {
            BindClick(Equip, EquipAsync);
            BindClick(Inspect, () => Inspections++);
            BindClick(Save, EquipAsync, protect: this);
            BindClick(Leave, LeaveAsync);
        }

        private Task EquipAsync()
        {
            Requests++;
            return Request.Task;
        }

        private async Task LeaveAsync()
        {
            await CloseSelfAsync();
            Closed = true;
            await Request.Task;
        }
    }

    private sealed class Waiting : WindowView
    {
        internal UIOperation Other = null!;

        protected override void OnOpen()
        {
            Prepare(async _ =>
            {
                await Other;
                return 1;
            }, _ => { });
        }
    }

    private readonly ManualHost host = new();
    private readonly PanelContainerNode panel = new();
    private readonly Window<Page> page = new("Page", cacheMode: NodeCacheMode.KeepAlive);

    private async Task<UIContext> Create()
    {
        var ui = new UIContext(host, new TestHost(), host);
        await panel.AttachAsync(ui.Root, "Cards");
        return ui;
    }

    private Page Open()
    {
        var open = panel.OpenAsync(page);
        host.Tick();
        return open.GetResult().View;
    }

    [Fact]
    public async Task BusyButtonGatesOnlyItsOwnBindingAndReportsOriginalError()
    {
        await using var ui = await Create();
        var view = Open();
        view.Equip.Click();
        view.Equip.Click();
        Assert.True(view.Equip.Protected);
        view.Inspect.Click();
        Assert.Equal(1, view.Inspections);
        Assert.Equal(1, view.Requests);
        var error = new Exception();
        view.Request.SetException(error);
        host.Tick();
        Assert.False(view.Equip.Protected);
        Assert.Same(error, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task PageAndContainerReleaseTheirOwnInputProtection()
    {
        await using var ui = await Create();
        var view = Open();
        view.Save.Click();
        view.Inspect.Click();
        Assert.False(view.IsInteractive);
        var update = panel.OpenAsync(page);
        host.Tick();
        update.GetResult();
        Assert.False(view.IsInteractive);
        Assert.False(((MemoryElement)view.Element!).Interactive);
        Assert.Equal(0, view.Inspections);
        view.Request.SetResult(true);
        host.Tick();
        Assert.True(view.IsInteractive);
        Assert.True(((MemoryElement)view.Element!).Interactive);
    }

    [Fact]
    public async Task SelfCloseDoesNotAwaitBusinessAndBusyCacheCannotAffectNextOpening()
    {
        await using var ui = await Create();
        var first = Open();
        first.Leave.Click();
        host.Tick();
        Assert.True(first.Closed && first.IsCached);
        var second = Open();
        Assert.NotSame(first, second);
        second.Save.Click();
        first.Request.SetResult(true);
        host.Tick();
        Assert.Equal(NodeState.Disposed, first.State);
        Assert.False(second.IsInteractive);
        second.Request.SetResult(true);
        host.Tick();
        Assert.True(second.IsInteractive);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task CircularPreparationAcrossContainersFailsBothInsteadOfHanging()
    {
        await using var ui = await Create();
        var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Pages");
        var left = new Waiting();
        var right = new Waiting();
        var a = panel.OpenAsync(new Window<Waiting>("A", () => left));
        var b = stack.PushAsync(new Window<Waiting>("B", () => right));
        left.Other = b;
        right.Other = a;
        host.Tick();
        host.Tick();
        var failure = Assert.Throws<InvalidOperationException>(() => b.GetResult());
        Assert.Contains("Circular", failure.Message);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => a.GetResult()));
        Assert.Empty(stack.History);
    }
}
