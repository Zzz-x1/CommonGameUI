using Xunit;

namespace UIFramework.Tests;

public sealed class ChildWriterTests
{
    private sealed class Shop : WindowView { }
    private sealed class Item : WindowView { }
    private sealed class Details : WindowView { }
    private sealed class RegisteredDetails : UINode { }

    public static IEnumerable<object[]> Openings()
    {
        bool[] flags = [false, true];
        foreach (var typedShop in flags)
        foreach (var typedDetails in flags)
        foreach (var clear in flags)
            yield return [typedShop, typedDetails, clear];
    }

    [Theory]
    [MemberData(nameof(Openings))]
    public async Task CachedShopDrainsDescendantBeforeReuse(bool typedShop, bool typedDetails, bool clear)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TestHost(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        ui.Register(() => new RegisteredDetails(), "Details");
        var shop = new Window<Shop>("Shop", cacheMode: NodeCacheMode.KeepAlive);
        var details = new Window<Details>("Details");
        async Task<UINode> OpenShop()
        {
            if (typedShop) return (await panels.OpenAsync(shop)).View;
            return await panels.OpenAsync<CounterView>(playAnimation: false);
        }

        var opened = OpenShop();
        host.Tick();
        var owner = await opened;
        var content = new UINode();
        await content.AttachAsync(owner, "Content", new MemoryElement(), initiallyVisible: true);
        var stack = new StackContainerNode();
        await stack.AttachAsync(content, "Nested", new MemoryElement());
        ui.Register(() => new UINode(), "Item");
        Task initial = typedDetails ? stack.PushAsync(new Window<Item>("Item")).AsTask() :
            stack.PushAsync<UINode>(playAnimation: false);
        host.Tick();
        await initial;
        var item = stack.Current!;
        var writer = new TaskCompletionSource<bool>();
        CancellationToken playback = default;
        int cleanup = 0;
        stack.DefaultTransition = Transitions.Async(context =>
        {
            playback = context.CancellationToken;
            return writer.Task;
        }, _ => cleanup++);
        Task OpenDetails()
        {
            return typedDetails ? stack.PushAsync(details).AsTask() : stack.PushAsync<RegisteredDetails>();
        }

        var change = OpenDetails();
        host.Tick();
        var queued = OpenDetails();
        var close = clear ? panels.CloseAllAsync() : owner.CloseAsync();
        host.Tick();
        var reopen = OpenShop();
        host.Tick();
        bool held = playback.IsCancellationRequested && !close.IsCompleted && !reopen.IsCompleted &&
            !owner.IsCached && !owner.IsInteractive && cleanup == 0;
        writer.SetResult(true);
        for (int i = 0; i < 10; i++)
            host.Tick();

        Assert.True(held);
        Assert.True(change.IsCanceled && queued.IsCanceled);
        close.GetResult();
        Assert.True(reopen.IsCompletedSuccessfully);
        Assert.Same(owner, await reopen);
        Assert.Same(item, Assert.Single(stack.History));
        Assert.Same(item, stack.Current);
        Assert.True(item.IsInteractive && ((MemoryElement)item.Element!).Interactive);
        Assert.True(cleanup > 0);
        Assert.Empty(host.Errors);
        stack.DefaultTransition = Transitions.None;
        var fresh = OpenDetails();
        host.Tick();
        Assert.True(fresh.IsCompletedSuccessfully);
        Assert.NotSame(item, stack.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoppingAChildRejectsReentrantOpensAndLogsCallbackError(bool typedShop)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TestHost(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        ui.Register(() => new CounterView(), "Shop", cacheMode: NodeCacheMode.KeepAlive);
        ui.Register(() => new RegisteredDetails(), "Details");
        Task opened = typedShop
            ? panels.OpenAsync(new Window<Shop>("Shop", cacheMode: NodeCacheMode.KeepAlive)).AsTask()
            : panels.OpenAsync<CounterView>();
        host.Tick();
        await opened;
        var shop = Assert.Single(panels.Children);
        var stack = new StackContainerNode();
        await stack.AttachAsync(shop, "Stack", new MemoryElement());
        var writer = new TaskCompletionSource<bool>();
        var failure = new IOException("child stop");
        Task? reentrant = null;
        stack.DefaultTransition = Transitions.Async(context =>
        {
            context.CancellationToken.Register(() =>
            {
                reentrant = typedShop ? stack.PushAsync<RegisteredDetails>() :
                    stack.PushAsync(new Window<Item>("Item")).AsTask();
                throw failure;
            });
            return writer.Task;
        });
        Task details = typedShop ? stack.PushAsync<RegisteredDetails>() :
            stack.PushAsync(new Window<Details>("Details")).AsTask();
        host.Tick();
        using var cancellation = new CancellationTokenSource();
        var close = shop.CloseAsync(cancellationToken: cancellation.Token);
        host.Tick();
        bool held = !close.IsCompleted && !shop.IsInteractive;
        cancellation.Cancel();
        host.Tick();
        writer.SetResult(true);
        for (int i = 0; i < 10; i++)
            host.Tick();

        Assert.True(held);
        Assert.True(details.IsCanceled && reentrant?.IsCanceled == true);
        Assert.ThrowsAny<OperationCanceledException>(close.GetResult);
        Assert.True(shop.IsInteractive);
        Assert.Null(stack.Current);
        Assert.Same(failure, Assert.Single(host.Errors));
    }

    [Fact]
    public async Task ParentSignalsBothQueuesBeforeWaitingOnDependentWriter()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TestHost(), host);
        var panels = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Panels", new MemoryElement());
        var open = panels.OpenAsync(new Window<Shop>("Shop", cacheMode: NodeCacheMode.KeepAlive));
        host.Tick();
        var shop = open.GetResult().View;
        var left = new StackContainerNode();
        var right = new StackContainerNode();
        await left.AttachAsync(shop, "Left", new MemoryElement());
        await right.AttachAsync(shop, "Right", new MemoryElement());
        ui.Register(() => new RegisteredDetails(), "Details");

        CancellationToken waiting = default, playing = default;
        var writer = new TaskCompletionSource<bool>();
        right.DefaultTransition = Transitions.Async(context =>
        {
            playing = context.CancellationToken;
            return writer.Task;
        });
        var details = right.PushAsync<RegisteredDetails>();
        var item = left.PushAsync(new Window<Item>("Item"), transition: Transitions.Async(context =>
        {
            waiting = context.CancellationToken;
            return details;
        }));
        host.Tick();
        var close = shop.CloseAsync();
        host.Tick();
        bool bothStopped = waiting.IsCancellationRequested && playing.IsCancellationRequested;
        writer.SetResult(true);
        for (int i = 0; i < 12; i++)
            host.Tick();

        Assert.True(bothStopped);
        Assert.True(details.IsCanceled);
        Assert.ThrowsAny<OperationCanceledException>(() => item.GetResult());
        close.GetResult();
        Assert.True(shop.IsCached);
        Assert.Empty(host.Errors);
    }
}
