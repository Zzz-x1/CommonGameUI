using Xunit;

namespace UIFramework.Mvvm.Tests;

// These types must compile without generated references from a different file.
[ViewModel]
file readonly record struct LocalArgs(int Id);

file static class LocalHolder
{
    [ViewModel]
    public readonly record struct NestedArgs(int Id);
}

[ViewModel]
public readonly record struct OfferArgs(PlayerVm Player, PlayerVm Preview, int ItemId);

public sealed class OfferView : WindowView<OfferArgs>
{
    public readonly List<(int, int, int)> Quotes = new();
    public readonly List<int> Ids = new();
    public Task<int>? Pending;
    public Action? Applied;

    protected override void OnCreate()
    {
        var args = this.ArgsSource();
        var binder = this.GetBinder();
        binder.Apply(this, args.Player.Selected.Gold.WhenNull(-1), args.Preview.Gold, args.ItemId,
            static (view, gold, preview, id) =>
            {
                view.Quotes.Add((gold, preview, id));
                view.Applied?.Invoke();
            }, BindingUpdateTiming.Immediate);
        binder.Apply(Ids, args.ItemId, static (list, value) => list.Add(value));
    }

    protected override void OnSetArgs(OfferArgs args)
    {
        if (Pending != null) Prepare(_ => Pending, _ => { });
    }
}

public sealed partial class PlayerPage : WindowView<PlayerVm>
{
    public readonly BindingSource<PlayerVm> Selected = new();
    public readonly List<int> Selection = new();
    public readonly List<int> Fixed = new();
    public readonly List<int> Direct = new();
    public readonly PlayerVm Original = new();
    public TaskCompletionSource<int> Gate = new();

    protected override void OnCreate()
    {
        Bind.Apply(Selection, Selected.AsSource().Gold, static (list, gold) => list.Add(gold));
        Bind.Apply(Fixed, Original.AsSource().Gold, static (list, gold) => list.Add(gold));
        Bind.Apply(Direct, this.ArgsSource().Gold, static (list, gold) => list.Add(gold));
    }

    protected override void OnSetArgs(PlayerVm args)
    {
        Prepare(_ => Gate.Task, value => Original.Gold = value);
    }
}

public sealed class TypedSourceTests
{
    private sealed class Button : ICommandTarget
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

    private class ShopTab : TabView
    {
        internal readonly PlayerVm Player = new();
        internal readonly List<int> Values = new();
        internal Action<int>? Edit;
        protected override void OnCreate()
        {
            this.GetBinder().TwoWay(this, Player.AsSource().Gold,
                static (page, value) => page.Values.Add(value),
                static (page, edit) =>
                {
                    page.Edit = edit;
                    return () => page.Edit = null;
                });
        }
    }

    private sealed class Offers : ShopTab
    {
        internal EmbeddedTabs Details = null!;
        protected override void OnCreate()
        {
            base.OnCreate();
            Details = BindTabs("Details", "Price");
            Details.BindView<ShopTab>("Price");
        }

        protected override void OnOpen()
        {
            Prepare(_ => ((Loader)Element!).Data, value => Player.Gold = value);
        }
    }

    private sealed class Shop : WindowView
    {
        internal EmbeddedTabs Tabs = null!;
        protected override void OnCreate()
        {
            Tabs = BindTabs("Body", "Home");
            Tabs.BindView<Offers>("Offers");
        }
    }

    internal sealed class Loader : IUIResourceLoader, IUIResource, IWindowElement, IEmbeddedPages
    {
        internal Task<int> Data = Task.FromResult(5);

        public IEnumerable<KeyValuePair<string, IWindowElement>> Pages(string path)
        {
            if (path == "Details") yield return new("Price", new Loader());
            else
            {
                yield return new("Home", new Loader());
                yield return new("Offers", this);
            }
        }

        public void BindWindowLifetime(WindowViewBase view)
        {
        }

        public IWindowButton GetButton(string path)
        {
            throw new NotSupportedException();
        }

        public Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            return Task.FromResult<IUIResource>(this);
        }
        public IUIElement Instantiate(IUIElement? mount)
        {
            return this;
        }
        public void Dispose()
        {
        }
        public ValueTask DisposeAsync()
        {
            return default;
        }
        public void SetVisible(bool visible)
        {
        }
        public void SetInteractive(bool interactive)
        {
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
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedTabBindsOnlyOnSuccessfulSelection(bool retry)
    {
        var host = new UIFramework.Tests.ManualHost();
        var loader = new Loader();
        await using var ui = new UIContext(host, loader, host);
        host.Clock.PrewarmBudget = TimeSpan.FromSeconds(1);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var shop = new Shop();
        var open = panel.OpenAsync(new Window<Shop>("Shop", () => shop));
        host.Tick();
        open.GetResult();
        host.Tick();
        Assert.Single(shop.Tabs.Children);

        var data = new TaskCompletionSource<int>();
        loader.Data = data.Task;
        var select = shop.Tabs.SwitchAsync("Offers");
        host.Tick();
        var offers = Assert.IsType<Offers>(shop.Tabs.GetChild("Offers"));
        var price = Assert.IsType<ShopTab>(offers.Details.GetChild("Price"));
        price.Player.Gold = 11;
        ui.GetMvvm().FlushBindings();
        Assert.False(select.IsCompleted);
        Assert.Empty(offers.Values);
        Assert.Empty(price.Values);
        Assert.Null(offers.Edit);
        Assert.Null(price.Edit);
        if (retry)
        {
            data.SetException(new IOException("offline"));
            host.Tick();
            Assert.Throws<IOException>(() => select.GetResult());
            ui.GetMvvm().FlushBindings();
            Assert.Empty(offers.Values);
            Assert.Empty(price.Values);
            Assert.Null(offers.Edit);
            Assert.Null(price.Edit);
            loader.Data = Task.FromResult(5);
            select = shop.Tabs.SwitchAsync("Offers");
        }
        else data.SetResult(5);
        host.Tick();
        select.GetResult();
        Assert.Same(offers, shop.Tabs.GetChild("Offers"));
        Assert.Same(price, offers.Details.GetChild("Price"));
        Assert.Equal(5, Assert.Single(offers.Values));
        Assert.Equal(11, Assert.Single(price.Values));
        price.Edit!(9);
        Assert.Equal(9, price.Player.Gold);
    }

    [Fact]
    public Task TwoCommandsAwaitOneCloseWhileVmReleaseWaitsForBoth()
    {
        return UiPump.Run(async () =>
        {
            var host = new UIFramework.Tests.ManualHost();
            var runtime = new MvvmRuntime(host);
            var ui = new UIContext(host, new Loader(), host);
            ui.ConfigureMvvm(runtime);
            var panel = new PanelContainerNode();
            await panel.AttachAsync(ui.Root, "Shop");
            var vm = new PlayerVm();
            var open = panel.OpenAsync(new Window<OfferView, OfferArgs>("Offer"), new OfferArgs(vm, vm, 1));
            host.Tick();
            var window = open.GetResult();
            var view = window.View;
            var model = view.CreateViewModel<ClosingVm>("Order");
            var first = new Button();
            var second = new Button();
            view.BindCommand("Order.Close", first);
            view.BindCommand("Order.Other", second);
            UIOperation? close = null;
            var release = new TaskCompletionSource();
            var done = 0;
            model.Action = _ =>
            {
                // Both commands must already be running when the first close locks the page.
                second.Click!();
                return WaitForClose();
            };
            model.OtherAction = _ => WaitForClose();
            async Task WaitForClose()
            {
                close ??= panel.CloseAsync(window);
                await close;
                done++;
                await release.Task;
            }
            first.Click!();
            host.Tick();
            Assert.True(close!.IsCompleted);
            close.GetResult();
            Assert.Equal(2, done);
            Assert.Equal(0, model.Disposals);
            var shutdown = ui.DisposeAsync();
            Assert.False(shutdown.IsCompleted);
            release.SetResult();
            await shutdown;
            Assert.Equal(1, model.Disposals);
            Assert.Equal(0, runtime.PendingTaskCount);
        });
    }

    [Fact]
    public async Task HiddenWindowCatchesUpAndCachedWindowReconnectsOnceToCommittedArgs()
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer", cacheMode: NodeCacheMode.KeepAlive);
        var old = new PlayerVm { Gold = 5 };
        var open = panel.OpenAsync(offer, new OfferArgs(old, old, 1));
        host.Tick();
        var window = open.GetResult();
        var view = window.View;
        var hide = panel.HideAsync(window);
        host.Tick();
        hide.GetResult();
        old.Gold = 6;
        old.Gold = 7;
        runtime.FlushBindings();
        Assert.Equal((-1, 5, 1), Assert.Single(view.Quotes));
        var show = panel.ShowAsync(window);
        host.Tick();
        show.GetResult();
        Assert.Equal((-1, 7, 1), view.Quotes.Last());
        Assert.Single(view.Ids);
        var close = panel.CloseAsync(window);
        host.Tick();
        close.GetResult();
        old.Gold = 8;
        Assert.Equal(2, view.Quotes.Count);
        var next = new PlayerVm { Gold = 9 };
        var pending = new TaskCompletionSource<int>();
        view.Pending = pending.Task;
        var reopen = panel.OpenAsync(offer, new OfferArgs(next, next, 2));
        host.Tick();
        next.Gold = 10;
        old.Gold = 11;
        Assert.Equal(2, view.Quotes.Count);
        pending.SetResult(0);
        host.Tick();
        Assert.Same(view, reopen.GetResult().View);
        old.Gold = 12;
        runtime.FlushBindings();
        Assert.Equal(new[] { (-1, 5, 1), (-1, 7, 1), (-1, 10, 2) }, view.Quotes);
        Assert.Equal(new[] { 1, 2 }, view.Ids);
    }

    [Fact]
    public async Task OnlyCommittedArgumentsReachOneHandlerPerBinding()
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer");
        var a = new PlayerVm { Gold = 2 };
        var b = new PlayerVm { Gold = 9 };
        var player = new PlayerVm { Selected = a };
        var args = new OfferArgs(player, b, 42);
        var open = panel.OpenAsync(offer, args);
        host.Tick();
        var view = open.GetResult().View;
        runtime.FlushBindings();
        Assert.Equal((2, 9, 42), Assert.Single(view.Quotes));
        Assert.Equal(42, Assert.Single(view.Ids));
        foreach (bool cancel in new[] { true, false })
        {
            using var stop = new CancellationTokenSource();
            var wait = new TaskCompletionSource<int>();
            view.Pending = wait.Task;
            var replace = panel.OpenAsync(offer, new OfferArgs(b, a, 7), stop.Token);
            host.Tick();
            Assert.Equal(7, view.Parameters.ItemId);
            a.Gold++;
            Assert.Equal((a.Gold, 9, 42), view.Quotes.Last());
            if (cancel) stop.Cancel();
            else wait.SetException(new IOException());
            host.Tick();
            if (cancel)
            {
                Assert.Throws<OperationCanceledException>(() => replace.GetResult());
                wait.SetResult(1);
                host.Tick();
            }
            else Assert.Throws<IOException>(() => replace.GetResult());
            Assert.Equal(args, view.Parameters);
            runtime.FlushBindings();
            Assert.Equal(42, Assert.Single(view.Ids));
            Assert.Equal((a.Gold, 9, 42), view.Quotes.Last());
        }
        view.Pending = null;
        Assert.Equal(3, view.Quotes.Count);
        var update = panel.OpenAsync(offer, args);
        host.Tick();
        update.GetResult();
        runtime.FlushBindings();
        Assert.Equal(4, view.Quotes.Count);
        Assert.Equal(2, view.Ids.Count);
        var next = panel.OpenAsync(offer, new OfferArgs(player, a, 43));
        host.Tick();
        next.GetResult();
        b.Gold++;
        Assert.Equal(5, view.Quotes.Count);
        a.Gold++;
        Assert.Equal(6, view.Quotes.Count);
        Assert.Equal((5, 5, 43), view.Quotes.Last());
        player.Selected = null;
        Assert.Equal((-1, 5, 43), view.Quotes.Last());
        runtime.FlushBindings();
        Assert.Equal(new[] { 42, 42, 43 }, view.Ids);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstReadWaitsForCommitAndAnEmptySelectionWaitsForItsValue(bool cancel)
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new PlayerPage();
        var definition = new Window<PlayerPage, PlayerVm>("Player", () => page);
        using var stop = new CancellationTokenSource();
        var player = new PlayerVm { Gold = 3 };
        var first = panel.OpenAsync(definition, player, stop.Token);
        host.Tick();
        Assert.False(first.IsCompleted);
        Assert.Empty(page.Fixed);
        if (cancel)
        {
            stop.Cancel();
            host.Tick();
            Assert.Throws<OperationCanceledException>(() => first.GetResult());
        }
        page.Gate.SetResult(6);
        host.Tick();
        if (!cancel) first.GetResult();
        page.Selected.Value = player;
        page.Selected.Value = player;
        runtime.FlushBindings();
        if (cancel)
        {
            Assert.Empty(page.Selection);
            Assert.Empty(page.Fixed);
            Assert.Empty(page.Direct);
            return;
        }
        Assert.Equal(3, Assert.Single(page.Selection));
        Assert.Equal(6, Assert.Single(page.Fixed));
        Assert.Equal(3, Assert.Single(page.Direct));
        page.Gate = new();
        var next = panel.OpenAsync(definition, new PlayerVm { Gold = 7 });
        host.Tick();
        Assert.Equal(7, page.Parameters.Gold);
        player.Gold = 4;
        runtime.FlushBindings();
        Assert.Equal(new[] { 3, 4 }, page.Direct);
        page.Gate.SetResult(6);
        host.Tick();
        next.GetResult();
        runtime.FlushBindings();
        Assert.Equal(new[] { 3, 4, 7 }, page.Direct);
        Assert.Equal(new[] { 3, 4 }, page.Selection);
        Assert.Single(page.Fixed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArgumentCommandWaitsForCommitOrRollback(bool rollback)
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer", cacheMode: NodeCacheMode.KeepAlive);
        var old = new PlayerVm { Gold = 300 };
        var next = new PlayerVm { Gold = 500 };
        var open = panel.OpenAsync(offer, new OfferArgs(old, next, 1));
        host.Tick();
        var view = open.GetResult().View;
        var button = new Button();
        using var command = view.GetBinder().Command(button, view.ArgsSource().Player.Buy);
        var gate = new TaskCompletionSource<int>();
        view.Pending = gate.Task;
        var replace = panel.OpenAsync(offer, new OfferArgs(next, old, 2));
        host.Tick();
        Assert.Same(next, view.Parameters.Player);
        Assert.False(view.IsInteractive);
        button.Click!();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(300, old.Gold);
        Assert.Equal(500, next.Gold);
        if (rollback) gate.SetException(new IOException());
        else gate.SetResult(1);
        host.Tick();
        if (rollback) Assert.Throws<IOException>(() => replace.GetResult());
        else replace.GetResult();
        Assert.Same(rollback ? old : next, view.Parameters.Player);
        Assert.True(view.IsInteractive);
        button.Click!();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(rollback ? (200, 500) : (300, 400), (old.Gold, next.Gold));
    }

    [Fact]
    public async Task AllWindowsPublishBeforeImmediateHandlersAndFailuresAreIsolated()
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var first = new OfferView();
        var second = new OfferView();
        var error = new IOException();
        Exception? reported = null;
        host.Reported = () => reported = host.Errors.Last();
        int observed = 0;
        first.Applied = () =>
        {
            // Resolve the second window through a fresh binding before its own notification.
            using var probe = first.GetBinder().Apply(first, second.ArgsSource().ItemId,
                (_, id) => observed = id, BindingUpdateTiming.Immediate);
            throw error;
        };
        var player = new PlayerVm();
        var a = panel.OpenAsync(new Window<OfferView, OfferArgs>("A", () => first, WindowInstanceMode.Multiple),
            new OfferArgs(player, player, 1));
        var b = panel.OpenAsync(new Window<OfferView, OfferArgs>("B", () => second, WindowInstanceMode.Multiple),
            new OfferArgs(player, player, 2));
        host.Tick();
        a.GetResult();
        b.GetResult();
        Assert.Same(error, reported);
        Assert.Equal(2, observed);
        Assert.Single(second.Quotes);
        Assert.Single(first.Ids);
    }

    [Fact]
    public async Task DelayedSelectionRendersOnceAndRejectsAnEarlierConnection()
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Offer");
        var selected = new BindingSource<PlayerVm>();
        var a = new PlayerVm { Gold = 10 };
        var b = new PlayerVm { Gold = 20 };
        var results = new List<int>();
        node.GetBinder().Apply(results, selected.AsSource().Gold, b.AsSource().Gold,
            static (list, first, second) => list.Add(first + second));
        b.Gold++;
        selected.Value = a;
        runtime.FlushBindings();
        Assert.Equal(31, Assert.Single(results));
        var stale = (System.ComponentModel.PropertyChangedEventHandler)typeof(PlayerVm).GetField("__mvvmChanged",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(a)!;
        selected.Value = b;
        selected.Value = a;
        runtime.FlushBindings();
        stale(a, new System.ComponentModel.PropertyChangedEventArgs("Gold"));
        runtime.FlushBindings();
        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task ReentrantClickUsesLatestSelectionAndCannotInvokeAfterDisposal()
    {
        var host = new UIFramework.Tests.ManualHost();
        var runtime = new MvvmRuntime(host);
        await using var ui = new UIContext(host, new Loader(), host);
        ui.ConfigureMvvm(runtime);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Offer", initiallyVisible: true);
        var a = new PlayerVm { Gold = 100 };
        var b = new PlayerVm { Gold = 200 };
        var selected = new BindingSource<PlayerVm> { Value = a };
        var button = new Button();
        var bind = node.GetBinder();
        bind.Apply(button, selected.AsSource().Gold, static (target, amount) =>
        {
            if (amount == 200) target.Click?.Invoke();
        }, BindingUpdateTiming.Immediate);
        var command = bind.Command(button, selected.AsSource().Buy);
        var stale = button.Click!;
        selected.Value = b;
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(100, a.Gold);
        Assert.Equal(100, b.Gold);
        command.Dispose();
        stale();
        Assert.Equal(100, b.Gold);
    }
}
