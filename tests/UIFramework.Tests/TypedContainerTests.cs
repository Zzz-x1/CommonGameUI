using Xunit;

namespace UIFramework.Tests;

public sealed class TypedContainerTests
{
    private sealed class Display(List<Display> order) : IUIElement, IUIResource
    {
        internal TaskCompletionSource<bool>? Cleanup;
        internal int Released;

        public IUIElement Instantiate(IUIElement? mount)
        {
            order.Add(this);
            return this;
        }

        public void BringToFront()
        {
            order.Remove(this);
            order.Add(this);
        }

        public object CaptureOrder()
        {
            return order.IndexOf(this);
        }

        public void RestoreOrder(object index)
        {
            order.Remove(this);
            order.Insert((int)index, this);
        }

        public void SetVisible(bool visible)
        {
        }

        public void SetInteractive(bool interactive)
        {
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

    private sealed class Loader : IUIResourceLoader
    {
        internal readonly List<Display> Order = new();
        internal TaskCompletionSource<IUIResource>? Pending;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            var pending = Pending;
            Pending = null;
            return pending?.Task ?? Task.FromResult<IUIResource>(new Display(Order));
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
        Assert.False(left.View.IsInteractive);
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
        Assert.Same(a, cards.CloseAsync(left));
        Assert.True(b.IsCompleted);
        b.GetResult();
        Assert.True(token.IsCancellationRequested);
        display.Cleanup.SetResult(true);
        host.Tick();
        a.GetResult();
        Assert.Equal(1, display.Released);
        Assert.Empty(loader.Order);
        Assert.Throws<InvalidOperationException>(() => { cards.ShowAsync(left); });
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
        Assert.Throws<InvalidOperationException>(() => { pages.PopToAsync(bag); });
        close = pages.PopAsync();
        host.Tick();
        close.GetResult();
        await pages.ClearCacheAsync<Inventory>();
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
        Assert.False(first.View.IsInteractive);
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
}
