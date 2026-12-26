using Xunit;

namespace UIFramework.Tests;

public sealed class ReceiverOperationTests
{
    private sealed class Room : WindowView
    {
        internal int Closes;

        internal UIOperation ClickClose()
        {
            return this.CloseAsync();
        }

        protected override void OnClose()
        {
            Closes++;
        }
    }

    private sealed class Backdrop : MemoryElement, IUIBackdrop, IUIBackdropFactory
    {
        internal readonly TaskCompletionSource<IUIBackdrop> Ready = new();

        public Task<IUIBackdrop> CreateAsync(IUIElement? mount, Func<Task> requestDismiss, CancellationToken token)
        {
            return Ready.Task;
        }

        public Task HideAsync(bool playAnimation, CancellationToken token)
        {
            return Task.CompletedTask;
        }

        public Task ShowAsync(bool playAnimation, CancellationToken token)
        {
            return Task.CompletedTask;
        }

        public void Restore(bool visible)
        {
            SetVisible(visible);
        }
    }

    private readonly ManualHost _host = new();
    private readonly TestHost _loader = new();

    [Fact]
    public void ContainersExposeOnlyNavigationAndBulkTargets()
    {
        foreach (var type in new[] { typeof(PanelContainerNode), typeof(StackContainerNode), typeof(ModalContainerNode) })
        {
            var methods = type.GetMethods();
            Assert.DoesNotContain(methods, method => method.Name is "CloseAsync" or "ShowAsync" or "HideAsync" or "CloseAll");
            var clear = Assert.Single(methods, method => method.Name == "CloseAllAsync");
            Assert.Empty(clear.GetParameters());
            Assert.Equal(typeof(UIOperation), clear.ReturnType);
        }
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(IUINode)));
    }

    [Fact]
    public async Task ReusedViewTargetsItsCurrentOpeningWhileCapturedSelfStaysWithTheOriginal()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var left = new PanelContainerNode();
        var right = new PanelContainerNode();
        await left.AttachAsync(ui.Root, "Left");
        await right.AttachAsync(ui.Root, "Right");
        var definition = new Window<Room>("Room", cacheMode: NodeCacheMode.KeepAlive);
        var first = left.OpenAsync(definition);
        _host.Tick();
        var room = first.GetResult().View;
        var original = room.Self;
        var closing = room.ClickClose();
        Assert.True(room.IsInteractive);
        _host.Tick();
        closing.GetResult();
        var second = right.OpenAsync(definition);
        _host.Tick();
        var current = second.GetResult();
        Assert.Same(room, current.View);
        Assert.NotSame(original, current);
        var staleClose = original.CloseAsync();
        var staleHide = original.HideAsync();
        Assert.False(staleClose.IsCompleted || staleHide.IsCompleted);
        _host.Tick();
        staleClose.GetResult();
        Assert.Throws<InvalidOperationException>(staleHide.GetResult);
        Assert.True(room.IsInteractive);
        Assert.Same(current, room.Self);
        Assert.Equal(1, room.Closes);
        var hide = room.HideAsync();
        _host.Tick();
        hide.GetResult();
        Assert.False(room.IsVisible || room.IsInteractive);
        var show = room.ShowAsync();
        _host.Tick();
        show.GetResult();
        Assert.True(room.IsVisible && room.IsInteractive);
        Assert.Same(current, room.Self);
        var destroy = current.View.DestroyAsync();
        Assert.Equal(NodeState.Ready, room.State);
        _host.Tick();
        destroy.GetResult();
        Assert.Equal(2, room.Closes);
        Assert.Empty(right.Children);
        Assert.Equal(NodeState.Disposed, room.State);
        Assert.Equal(1, Assert.Single(_loader.Loaded).Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VisibilityCannotRemoveAStackOrModalOpening(bool modal)
    {
        await using var ui = new UIContext(_host, _loader, _host);
        ContainerNode owner = modal ? new ModalContainerNode() : new StackContainerNode();
        await owner.AttachAsync(ui.Root, "History");
        var room = new Window<Room>("Room");
        var open = owner is StackContainerNode stack ? stack.PushAsync(room) : ((ModalContainerNode)owner).OpenAsync(room);
        _host.Tick();
        var window = open.GetResult();
        var hide = window.HideAsync();
        var show = window.ShowAsync();
        _host.Tick();
        Assert.Throws<InvalidOperationException>(hide.GetResult);
        Assert.Throws<InvalidOperationException>(show.GetResult);
        Assert.True(window.View.IsInteractive);
        Assert.Equal(0, window.View.Closes);
    }

    [Fact]
    public async Task QueuedDestroyCannotClaimAReusedWindowWhileItsBackdropIsLoading()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var panel = new PanelContainerNode();
        var modal = new ModalContainerNode();
        var backdrop = new Backdrop();
        modal.ConfigureBackdrop(backdrop);
        await panel.AttachAsync(ui.Root, "Screens");
        await modal.AttachAsync(ui.Root, "Overlay");
        var definition = new Window<Room>("Room", cacheMode: NodeCacheMode.KeepAlive);
        var original = panel.OpenAsync(definition).AsTask();
        _host.Tick();
        var opening = await original;
        var room = opening.View;
        var close = opening.CloseAsync();
        _host.Tick();
        close.GetResult();
        Assert.True(room.IsCached);

        var reuse = modal.OpenAsync(definition);
        var lateDestroy = room.DestroyAsync();
        _host.Tick();
        Assert.False(reuse.IsCompleted);
        Assert.Throws<InvalidOperationException>(lateDestroy.GetResult);
        Assert.Equal(NodeState.Ready, room.State);
        backdrop.Ready.SetResult(backdrop);
        _host.Tick();
        Assert.Same(room, reuse.GetResult().View);
        Assert.True(room.IsInteractive);
    }

    [Fact]
    public async Task QueuedDestroyAndExternalLossShareOneRelease()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Panel");
        var open = panel.OpenAsync(new Window<Room>("Room", cacheMode: NodeCacheMode.KeepAlive));
        _host.Tick();
        var room = open.GetResult().View;
        var destroy = room.DestroyAsync();
        await room.DisposeAsync();
        _host.Tick();
        destroy.GetResult();
        Assert.Equal(1, room.Closes);
        Assert.Equal(1, Assert.Single(_loader.Loaded).Disposals);
        Assert.Equal(1, Assert.Single(_loader.Resources).Disposals);
        Assert.Empty(panel.Children);
    }

    [Fact]
    public async Task NodeVisibilityAndDestructionAreQueuedAndCancellable()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        IUINode node = new UINode();
        var parent = new MemoryElement();
        await node.Node.AttachAsync(ui.Root, "Room", parent, initiallyVisible: true);
        var child = new UINode();
        var display = new MemoryElement();
        await child.AttachAsync(node, "Card", display, initiallyVisible: true);
        var hide = node.HideAsync();
        var show = node.ShowAsync();
        Assert.True(display.Interactive);
        Assert.False(hide.IsCompleted || show.IsCompleted);
        _host.Tick();
        hide.GetResult();
        Assert.False(display.Visible || display.Interactive || show.IsCompleted);
        _host.Tick();
        show.GetResult();
        Assert.True(display.Visible && display.Interactive);
        using var token = new CancellationTokenSource();
        var canceled = node.DestroyAsync(token.Token);
        token.Cancel();
        _host.Tick();
        Assert.Throws<OperationCanceledException>(canceled.GetResult);
        Assert.True(node.IsInteractive);
        var destroy = node.DestroyAsync();
        Assert.False(destroy.IsCompleted);
        Assert.Equal(NodeState.Ready, node.State);
        _host.Tick();
        destroy.GetResult();
        Assert.Equal(NodeState.Disposed, child.State);
        Assert.Equal(1, parent.Disposals);
        Assert.Equal(1, display.Disposals);
        await node.DisposeAsync();
        Assert.Equal(1, parent.Disposals);
    }

    [Fact]
    public async Task FailedNativeShowRestoresTheHiddenSubtreeBeforeRetry()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var group = new UINode();
        var child = new UINode();
        var display = new MemoryElement();
        await group.AttachAsync(ui.Root, "Group");
        await child.AttachAsync(group, "Card", display, initiallyVisible: true);
        var error = new IOException("Enable input");
        display.EnableFailure = error;
        var failed = group.ShowAsync();
        _host.Tick();
        Assert.Same(error, Assert.Throws<IOException>(failed.GetResult));
        Assert.False(group.IsVisible || child.IsVisible || display.Visible || display.Interactive);
        display.EnableFailure = null;
        var show = group.ShowAsync();
        _host.Tick();
        show.GetResult();
        Assert.True(group.IsVisible && child.IsVisible && display.Visible && display.Interactive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegisteredTabPagesRejectIndependentVisibilityChanges(bool show)
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var tabs = new TabContainerNode();
        await tabs.AttachAsync(ui.Root, "Tabs");
        var first = new UINode();
        var second = new UINode();
        await tabs.BindAsync("Map", first);
        await tabs.BindAsync("Tasks", second);
        var initial = tabs.SwitchAsync("Map");
        _host.Tick();
        await initial;

        var selected = show ? first.ShowAsync() : first.HideAsync();
        var inactive = show ? second.ShowAsync() : second.HideAsync();
        Assert.False(selected.IsCompleted || inactive.IsCompleted);
        _host.Tick();
        Assert.Throws<InvalidOperationException>(selected.GetResult);
        Assert.Throws<InvalidOperationException>(inactive.GetResult);
        Assert.Same(first, tabs.Current);
        Assert.True(first.IsVisible && first.IsInteractive);
        Assert.False(second.IsVisible || second.IsInteractive);

        var marker = new UINode();
        await marker.AttachAsync(first, "Marker", initiallyVisible: true);
        var hideMarker = marker.HideAsync();
        _host.Tick();
        hideMarker.GetResult();
        Assert.False(marker.IsVisible || marker.IsInteractive);
        Assert.True(first.IsVisible && first.IsInteractive);
        var change = tabs.SwitchAsync("Tasks");
        _host.Tick();
        await change;
        Assert.Same(second, tabs.Current);
        Assert.True(second.IsVisible && second.IsInteractive);
        var hide = tabs.HideAsync();
        _host.Tick();
        await hide;
        Assert.Null(tabs.Current);
        Assert.False(second.IsVisible || second.IsInteractive);
    }

    [Fact]
    public async Task NestedTabCannotBeDestroyedIndependently()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        var tabs = new TabContainerNode();
        await tabs.AttachAsync(ui.Root, "Tabs");
        var page = new UINode();
        await tabs.BindAsync("Page", page);
        Assert.True(page.IsNested);
        var attempted = page.DestroyAsync();
        _host.Tick();
        Assert.Throws<InvalidOperationException>(attempted.GetResult);
        Assert.Equal(NodeState.Ready, page.State);
        Assert.Same(page, tabs.Items["Page"]);
        var destroy = tabs.DestroyAsync();
        _host.Tick();
        destroy.GetResult();
        Assert.Equal(NodeState.Disposed, page.State);
    }

    [Fact]
    public async Task RegisteredCloseKeepsItsTargetAndCannotPopAnotherPage()
    {
        await using var ui = new UIContext(_host, _loader, _host);
        ui.Register(() => new CounterView(), "Page", WindowInstanceMode.Multiple);
        var stack = new StackContainerNode();
        await stack.AttachAsync(ui.Root, "Stack");
        var lower = stack.PushAsync<CounterView>();
        _host.Tick();
        var first = await lower;
        var upper = stack.PushAsync<CounterView>();
        var close = first.CloseAsync();
        _host.Tick();
        var second = await upper;
        _host.Tick();
        Assert.Throws<InvalidOperationException>(close.GetResult);
        Assert.Same(second, stack.Current);
        var dismiss = second.CloseAsync();
        _host.Tick();
        dismiss.GetResult();
        Assert.Same(first, stack.Current);
        Assert.True(first.IsInteractive);
    }
}
