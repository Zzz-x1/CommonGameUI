using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class OpeningPresentationTests
{
    internal sealed class Display : IUIResourceLoader, IUIResource, IUIElement, ITransitionLayout
    {
        internal Action? Layout;
        public void PrepareLayout()
        {
            Layout?.Invoke();
        }
        public Task<IUIResource> LoadAsync(string path, CancellationToken token)
        {
            return Task.FromResult<IUIResource>(this);
        }
        public IUIElement Instantiate(IUIElement? mount)
        {
            return this;
        }
        public void SetVisible(bool visible)
        {
        }
        public void SetInteractive(bool interactive)
        {
        }
        public void BringToFront()
        {
        }
        public object CaptureOrder()
        {
            return 0;
        }
        public void RestoreOrder(object order)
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

    private sealed class BuyButton : ICommandTarget
    {
        public event Action? Invoked;
        internal Action? Click => Invoked;
        public void SetEnabled(bool value)
        {
        }
        public void Dispose()
        {
        }
    }

    private sealed class Card : WindowView<OfferArgs>
    {
        internal readonly List<string> Trace = new();
        internal readonly BuyButton Buy = new();
        internal TaskCompletionSource<int>? Gate;
        internal Action<int>? Edit;

        protected override void OnCreate()
        {
            Trace.Add("create");
            var args = this.ArgsSource();
            var bind = this.GetBinder();
            bind.Apply(this, args.ItemId, args.Player.Selected.Gold, static (card, id, gold) =>
                card.Trace.Add($"draw {id} {gold}"));
            bind.Command(Buy, args.Preview.Buy);
            bind.TwoWay(this, args.Preview.Gold, static (_, _) => { }, static (card, edit) =>
            {
                card.Edit = edit;
                return () => card.Edit = null;
            });
        }

        protected override void OnSetArgs(OfferArgs args)
        {
            Trace.Add("args");
            if (Gate != null) Prepare(_ => Gate.Task, _ => Trace.Add("prepared"));
        }

        protected override void OnOpen()
        {
            Trace.Add("open");
        }
    }

    private sealed class OpenBinding : WindowView<PlayerVm>
    {
        internal readonly PlayerVm Fixed = new();
        internal readonly List<int> Writes = new();
        internal readonly TaskCompletionSource<int> Data = new();

        protected override void OnOpen()
        {
            this.GetBinder().Apply(Writes, Fixed.AsSource().Gold, static (writes, value) => writes.Add(value));
            Prepare(_ => Data.Task, value => Fixed.Gold = value);
        }
    }

    [Fact]
    public async Task FixedBindingRegisteredInOnOpenReadsPreparedDataOnce()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new Display(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Inventory");
        var view = new OpenBinding();
        var open = panel.OpenAsync(new Window<OpenBinding, PlayerVm>("Offer", () => view), new PlayerVm(),
            transition: Transitions.Async(_ =>
            {
                Assert.Equal(300, Assert.Single(view.Writes));
                return Task.CompletedTask;
            }));
        host.Tick();
        Assert.Empty(view.Writes);
        view.Data.SetResult(300);
        host.Tick();
        open.GetResult();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(300, Assert.Single(view.Writes));
        Assert.Empty(host.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnimatedCardDrawsBeforeLayoutAndOnlyPublishesAfterPlayback(bool cached)
    {
        var host = new ManualHost();
        var display = new Display();
        await using var ui = new UIContext(host, display, host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Inventory");
        var card = new Card();
        var window = new Window<Card, OfferArgs>("Card", () => card, cacheMode: NodeCacheMode.KeepAlive);
        var shield = new PlayerVm { Gold = 200 };
        var sword = new PlayerVm { Gold = 300 };
        var external = new List<int>();
        Action? stale = null;
        Action<int>? staleEdit = null;
        if (cached)
        {
            var first = panel.OpenAsync(window, new OfferArgs(new PlayerVm { Selected = shield }, shield, 1));
            host.Tick();
            stale = card.Buy.Click;
            staleEdit = card.Edit;
            var close = panel.CloseAsync(first.GetResult());
            host.Tick();
            close.GetResult();
            card.Trace.Clear();
        }
        var gate = card.Gate = new();
        var play = new TaskCompletionSource<bool>();
        display.Layout = () => card.Trace.Add("layout");
        var open = panel.OpenAsync(window, new OfferArgs(new PlayerVm { Selected = sword }, sword, 2),
            transition: Transitions.Async(_ =>
            {
                card.Trace.Add("animate");
                return play.Task;
            }));
        host.Tick();
        var observer = new UINode();
        await observer.AttachAsync(ui.Root, "Observer", initiallyVisible: true);
        observer.GetBinder().Apply(external, card.ArgsSource().ItemId,
            static (ids, id) => ids.Add(id), BindingUpdateTiming.Immediate);
        Assert.False(open.IsCompleted);
        Assert.Equal(cached ? new[] { "args", "open" } : new[] { "create", "args", "open" }, card.Trace);
        int writes;
        try
        {
            gate.SetResult(1);
            host.Tick();
            Assert.Equal(new[] { "prepared", "draw 2 300", "layout", "animate" }, card.Trace.TakeLast(4));
            Assert.False(card.IsInteractive);
            Assert.Equal(cached ? new[] { 1 } : Array.Empty<int>(), external);
            stale?.Invoke();
            staleEdit?.Invoke(1);
            card.Buy.Click!();
            card.Edit!(5);
            Assert.Equal(200, shield.Gold);
            Assert.Equal(300, sword.Gold);
            writes = card.Trace.Count;
        }
        finally
        {
            play.TrySetResult(true);
            host.Tick();
        }
        Assert.Same(card, open.GetResult().View);
        ui.GetMvvm().FlushBindings();
        Assert.True(card.IsInteractive);
        Assert.Equal(writes, card.Trace.Count);
        Assert.Equal(cached ? new[] { 1, 2 } : new[] { 2 }, external);
        stale?.Invoke();
        staleEdit?.Invoke(1);
        Assert.Equal(300, sword.Gold);
        card.Edit!(400);
        Assert.Equal(400, sword.Gold);
        card.Buy.Click!();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(300, sword.Gold);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyRealCancellationRollsBackThePreparedWindow(bool cancel)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new Display(), host);
        var pages = new StackContainerNode();
        await pages.AttachAsync(ui.Root, "Pages");
        var old = new PlayerVm { Gold = 500 };
        var first = pages.PushAsync(new Window<Card, OfferArgs>("Bag", windowMode: WindowInstanceMode.Multiple),
            new OfferArgs(new PlayerVm { Selected = old }, old, 1));
        host.Tick();
        var bag = first.GetResult().View;
        var next = new PlayerVm { Gold = 300 };
        var owner = new PlayerVm { Selected = next };
        Card? created = null;
        var details = new Window<Card, OfferArgs>("Details", () => created = new Card(), WindowInstanceMode.Multiple);
        var play = new TaskCompletionSource<bool>();
        var error = new IOException("Playback");
        using var stop = new CancellationTokenSource();
        var open = pages.PushAsync(details, new OfferArgs(owner, next, 2), stop.Token,
            Transitions.Async(_ => play.Task));
        host.Tick();
        var candidate = created!;
        var external = new List<int>();
        Action click;
        Action<int> edit;
        int writes;
        try
        {
            bag.GetBinder().Apply(external, candidate.ArgsSource().ItemId,
                static (ids, id) => ids.Add(id), BindingUpdateTiming.Immediate);
            Assert.Contains("draw 2 300", candidate.Trace);
            click = candidate.Buy.Click!;
            edit = candidate.Edit!;
            owner.Selected = new PlayerVm { Gold = 333 };
            ui.GetMvvm().FlushBindings();
            Assert.Equal("draw 2 333", candidate.Trace.Last());
            writes = candidate.Trace.Count;
            if (cancel)
            {
                stop.Cancel();
                host.Tick();
                Assert.False(open.IsCompleted);
                owner.Selected.Gold++;
                ui.GetMvvm().FlushBindings();
                Assert.Equal(writes, candidate.Trace.Count);
            }
            else play.SetException(error);
        }
        finally
        {
            play.TrySetResult(true);
            host.Tick();
        }

        if (!cancel)
        {
            Assert.Same(candidate, open.GetResult().View);
            Assert.Same(error, Assert.Single(host.Errors));
            Assert.True(candidate.IsInteractive);
            Assert.False(bag.IsInteractive);
            ui.GetMvvm().FlushBindings();
            Assert.Equal(writes, candidate.Trace.Count);
            edit(400);
            click();
            await ui.WhenMvvmIdleAsync();
            Assert.Equal(300, next.Gold);
            return;
        }

        Assert.Throws<OperationCanceledException>(() => open.GetResult());
        Assert.Same(bag, pages.Current);
        Assert.True(bag.IsInteractive);
        Assert.Equal(NodeState.Disposed, candidate.State);
        click();
        edit(12);
        Assert.Equal(300, next.Gold);
        next.Gold++;
        owner.Selected.Gold++;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(writes, candidate.Trace.Count);
        Assert.Empty(external);
        bag.Edit!(600);
        Assert.Equal(600, old.Gold);

        var retry = pages.PushAsync(details, new OfferArgs(owner, next, 3),
            transition: Transitions.Async(_ => Task.CompletedTask));
        host.Tick();
        var fresh = retry.GetResult().View;
        ui.GetMvvm().FlushBindings();
        Assert.Equal($"draw 3 {owner.Selected.Gold}", Assert.Single(fresh.Trace, s => s.StartsWith("draw")));
        Assert.Empty(external);
    }

    [Fact]
    public async Task DisposingDuringPlaybackRevokesInputBeforeLateCompletion()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new Display(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Inventory");
        var card = new Card();
        var player = new PlayerVm { Gold = 300 };
        var play = new TaskCompletionSource<bool>();
        var open = panel.OpenAsync(new Window<Card, OfferArgs>("Card", () => card),
            new OfferArgs(new PlayerVm { Selected = player }, player, 8), transition: Transitions.Async(_ => play.Task));
        host.Tick();
        var click = card.Buy.Click!;
        var edit = card.Edit!;
        var disposal = card.DisposeAsync();
        try
        {
            host.Tick();
            Assert.False(disposal.IsCompleted);
            click();
            edit(0);
            Assert.Equal(300, player.Gold);
        }
        finally
        {
            play.TrySetResult(true);
            host.Tick();
        }
        await disposal;
        Assert.Throws<ObjectDisposedException>(() => open.GetResult());
        player.Gold++;
        ui.GetMvvm().FlushBindings();
        Assert.Equal("draw 8 300", card.Trace.Last());
    }
}
