using Xunit;

namespace UIFramework.Tests;

public sealed class ContextCacheTests
{
    private sealed class Room : WindowView<string>
    {
        internal UINode? ParentAtOpen, ParentAtClose;
        internal int Opens, Closes;

        protected override void OnOpen()
        {
            ParentAtOpen = Parent;
            Opens++;
        }

        protected override void OnClose()
        {
            ParentAtClose = Parent;
            Closes++;
        }
    }

    private sealed class Card : UINode
    {
        internal int Disposals;

        protected override Task OnDisposeAsync()
        {
            Disposals++;
            return Task.CompletedTask;
        }
    }

    private sealed class HeldCard : UINode
    {
        internal readonly TaskCompletionSource<bool> Disposing = new();
        internal Task Cleanup = Task.CompletedTask;

        protected override Task OnDisposeAsync()
        {
            Disposing.SetResult(true);
            return Cleanup;
        }
    }

    private sealed class Display(IUIElement? parent = null) : MemoryElement, IUIElementHierarchy
    {
        internal IUIElement? Mount = parent;
        internal Exception? MoveFailure;
        internal int Moves;

        public bool IsNestedIn(IUIElement owner)
        {
            return owner == Mount;
        }

        public IUIElement CreateCacheRoot()
        {
            return new Display();
        }

        public void Reparent(IUIElement? mount)
        {
            Moves++;
            Mount = mount;
            if (MoveFailure == null) return;
            var failure = MoveFailure;
            MoveFailure = null;
            throw failure;
        }
    }

    private sealed class Assets : IUIResourceLoader, IUIResource
    {
        internal int Instances, Releases;

        public Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken)
        {
            return Task.FromResult<IUIResource>(this);
        }

        public IUIElement Instantiate(IUIElement? mount)
        {
            Instances++;
            return new Display(mount);
        }

        public void Dispose()
        {
            Releases++;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HiddenOwnerAndBorrowedChildMoveTogetherAndReleaseOnce(bool clear)
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            var assets = new Assets();
            var ui = new UIContext(host, assets, host);
            var panels = new PanelContainerNode();
            await panels.AttachAsync(ui.Root, "Lobby", new Display());
            var definition = new Window<Room, string>("Room", cacheMode: NodeCacheMode.KeepAlive);
            var first = await panels.OpenAsync(definition, "One");
            var room = first.View;
            var display = (Display)room.Element!;
            var card = new Card();
            var borrowed = new Display(display);
            await card.AttachAsync(room, "Card", borrowed, initiallyVisible: true);
            Assert.False(room.IsNested);
            Assert.True(card.IsNested);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await card.DestroyAsync());
            Assert.Throws<InvalidOperationException>(() => { _ = ((IAsyncDisposable)card).DisposeAsync(); });
            Assert.True(card.IsInteractive);

            await first.HideAsync();
            Assert.Same(panels, room.Parent);
            Assert.False(room.IsCached);
            await first.CloseAsync();
            Assert.Empty(panels.Children);
            Assert.Same(ui.CacheRoot, room.ParentAtClose);
            Assert.Same(ui.CacheRoot.Element, display.Mount);
            Assert.DoesNotContain(ui.CacheRoot, ui.Root.Children);
            Assert.False(ui.CacheRoot.IsVisible || ui.CacheRoot.IsInteractive);
            Assert.True(room.IsCached && card.IsCached);
            Assert.False(room.IsVisible || card.IsInteractive || display.Interactive || display.Visible);
            Assert.Same(display, borrowed.Mount);
            Assert.Equal(0, borrowed.Moves);
            Assert.Equal(0, card.Disposals);
            await panels.DestroyAsync();
            Assert.Equal(NodeState.Ready, room.State);

            var stack = new StackContainerNode();
            await stack.AttachAsync(ui.Root, "Match", new Display());
            var next = await stack.PushAsync(definition, "Two");
            Assert.NotSame(first, next);
            Assert.Throws<InvalidOperationException>(() => first.View);
            Assert.Same(room, next.View);
            Assert.Equal("Two", room.Parameters);
            Assert.Same(stack, room.ParentAtOpen);
            Assert.Same(stack.Element, display.Mount);
            Assert.Same(card, room.GetChild("Card"));
            Assert.True(room.IsInteractive && card.IsInteractive);
            Assert.Equal((1, 2, 1), (assets.Instances, room.Opens, room.Closes));
            await next.CloseAsync();
            if (clear)
            {
                await ui.ClearCacheAsync<Room>();
                Assert.Equal(NodeState.Disposed, room.State);
                await ui.ClearCacheAsync();
            }
            await ui.DisposeAsync();
            Assert.Equal(NodeState.Disposed, card.State);
            Assert.Equal((1, 1, 1, 2), (assets.Releases, display.Disposals, card.Disposals, room.Closes));
            Assert.Equal((0, 0), (borrowed.Moves, borrowed.Disposals));
            Assert.Equal(1, ((Display)ui.CacheRoot.Element!).Disposals);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RegisteredRemovalMovesBeforeTheFinalNotificationAndPreservesVisibilityEvents(bool bulk)
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            var assets = new Assets();
            await using var ui = new UIContext(host, assets, host);
            var lifecycle = new RecordingLifecycle();
            var screens = new PanelContainerNode();
            await screens.AttachAsync(ui.Root, "Screens", new Display());
            ui.Register(() => new Card(), "Card", cacheMode: NodeCacheMode.KeepAlive,
                configure: card => card.AddLifecycle(lifecycle));
            var card = await screens.OpenAsync<Card>();
            var display = (Display)card.Element!;
            var failure = display.MoveFailure = new IOException("cannot move");
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await card.CloseAsync()));
            Assert.True(card.IsInteractive && display.Visible);
            Assert.Same(screens, card.Parent);
            Assert.Same(screens.Element, display.Mount);
            lifecycle.Events.Clear();
            lifecycle.OnExited = exit =>
            {
                Assert.Same(screens, exit.Container);
                Assert.Empty(screens.Children);
                Assert.Same(ui.CacheRoot, card.Parent);
                Assert.Same(ui.CacheRoot.Element, display.Mount);
                Assert.True(card.IsCached);
            };
            if (bulk) await screens.CloseAllAsync();
            else await card.CloseAsync();
            Assert.Equal(new[] { "exiting:Close", "inactive", "visible:False", "exited:Close" }, lifecycle.Events);
            await screens.DestroyAsync();
            var stack = new StackContainerNode();
            await stack.AttachAsync(ui.Root, "Stack", new Display());
            Assert.Same(card, await stack.PushAsync<Card>());
            Assert.Same(stack, card.Parent);
            Assert.Same(stack.Element, display.Mount);
            Assert.True(card.IsInteractive);
            Assert.Single(lifecycle.Events, e => e == "active");
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MixedClearRestoresAllItsCacheMovesAndKeepsAnIndependentClose(bool failTyped)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new Assets(), host);
        var panels = new PanelContainerNode();
        var other = new PanelContainerNode();
        await panels.AttachAsync(ui.Root, "Screens", new Display());
        await other.AttachAsync(ui.Root, "Other", new Display());
        ui.Register(() => new Card(), "Card", cacheMode: NodeCacheMode.KeepAlive);
        var definition = new Window<Room, string>("Room", cacheMode: NodeCacheMode.KeepAlive);
        var registered = panels.OpenAsync<Card>();
        var independent = other.OpenAsync(definition, "Other");
        host.Tick();
        var card = await registered;
        var separate = independent.GetResult().View;
        var open = panels.OpenAsync(definition, "Room");
        host.Tick();
        var room = open.GetResult().View;
        var failedMove = (Display)(failTyped ? room.Element! : card.Element!);
        var error = failedMove.MoveFailure = new IOException("cache reparent");
        var close = independent.GetResult().CloseAsync();
        var clear = panels.CloseAllAsync();
        host.Tick();

        Assert.Same(error, Assert.Throws<IOException>(clear.GetResult));
        close.GetResult();
        Assert.True(separate.IsCached);
        Assert.Same(ui.CacheRoot.Element, ((Display)separate.Element!).Mount);
        Assert.Equal(1, separate.Closes);
        Assert.Equal(2, panels.Children.Count);
        Assert.Equal(0, room.Closes);
        foreach (var child in new UINode[] { card, room })
        {
            var display = (Display)child.Element!;
            Assert.Same(panels, child.Parent);
            Assert.Same(panels.Element, display.Mount);
            Assert.True(child.IsInteractive && display.Interactive && display.Visible);
        }
    }

    [Fact]
    public Task LateFailureReplacingAnOlderEntryCannotEvictTheNextOpening()
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            await using var ui = new UIContext(host, host, host);
            ui.Register(() => new HeldCard(), windowMode: WindowInstanceMode.Multiple, cacheMode: NodeCacheMode.KeepAlive);
            var first = new PanelContainerNode();
            var second = new PanelContainerNode();
            await first.AttachAsync(ui.Root, "First");
            await second.AttachAsync(ui.Root, "Second");
            var old = await first.OpenAsync<HeldCard>();
            var next = await first.OpenAsync<HeldCard>();
            var pending = new TaskCompletionSource<bool>();
            old.Cleanup = pending.Task;
            await old.CloseAsync();
            var replacing = next.CloseAsync();
            await old.Disposing.Task;
            Assert.Same(next, await second.OpenAsync<HeldCard>());
            await next.CloseAsync();
            var failure = new IOException("releasing previous instance");
            pending.SetException(failure);
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await replacing));
            Assert.Same(next, await second.OpenAsync<HeldCard>());
            Assert.False(next.Disposing.Task.IsCompleted);
        });
    }

    [Fact]
    public Task DistinctResourcesFactoriesAndInstanceModesNeverBorrowOneAnothersViews()
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            await using var ui = new UIContext(host, host, host);
            var panels = new PanelContainerNode();
            var stack = new StackContainerNode();
            await panels.AttachAsync(ui.Root, "Panels");
            await stack.AttachAsync(ui.Root, "Stack");
            var a = new Window<Room, string>("A", cacheMode: NodeCacheMode.KeepAlive);
            var b = new Window<Room, string>("B", cacheMode: NodeCacheMode.KeepAlive);
            var c = new Window<Room, string>("A", () => new Room(), cacheMode: NodeCacheMode.KeepAlive);
            var d = new Window<Room, string>("A", windowMode: WindowInstanceMode.Multiple, cacheMode: NodeCacheMode.KeepAlive);
            var first = await panels.OpenAsync(a, "A");
            var original = first.View;
            await first.CloseAsync();
            foreach (var definition in new[] { b, c })
            {
                var other = await panels.OpenAsync(definition, "Other");
                Assert.NotSame(original, other.View);
                await other.CloseAsync();
            }
            var multiple = await stack.PushAsync(d, "Multiple");
            Assert.NotSame(original, multiple.View);
            await multiple.CloseAsync();
            var same = await panels.OpenAsync(a, "Again");
            Assert.Same(original, same.View);
            await same.CloseAsync();
            await ui.ClearCacheAsync<Room>();
            Assert.Equal(4, host.Resources.Count);
            Assert.All(host.Resources, asset => Assert.Equal(1, asset.Disposals));
        });
    }

    [Fact]
    public Task CancelledCloseOrFailedReparentPreservesTheOriginalOpening()
    {
        return FrameTest.Run(async () =>
        {
            var host = new TestHost();
            var assets = new Assets();
            await using var ui = new UIContext(host, assets, host);
            var panels = new PanelContainerNode();
            await panels.AttachAsync(ui.Root, "Screens", new Display());
            var definition = new Window<Room, string>("Room", cacheMode: NodeCacheMode.KeepAlive);
            var first = await panels.OpenAsync(definition, "Room");
            var room = first.View;
            var display = (Display)room.Element!;
            using var cancellation = new CancellationTokenSource();
            var close = first.CloseAsync(cancellation.Token);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await close);
            Assert.Equal(0, display.Moves);
            var failure = display.MoveFailure = new IOException("native reparent");
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await first.CloseAsync()));
            Assert.Same(room, first.View);
            Assert.Same(panels, room.Parent);
            Assert.Same(panels.Element, display.Mount);
            Assert.True(room.IsInteractive && display.Interactive && display.Visible);
            Assert.False(room.IsCached);
            Assert.Equal(0, room.Closes);
            await first.CloseAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ui.ClearCacheAsync(cancellation.Token));
            Assert.True(room.IsCached);
            Assert.Equal(1, room.Closes);
        });
    }
}
