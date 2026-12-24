using Xunit;

namespace UIFramework.Mvvm.Tests;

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

    private sealed class Loader : IUIResourceLoader, IUIResource, IUIElement
    {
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

    [Fact]
    public async Task ArgumentCommandSwitchesOwnerOnlyWhenReplacementCommits()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer");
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
        button.Click!();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(200, old.Gold);
        Assert.Equal(500, next.Gold);
        gate.SetResult(1);
        host.Tick();
        replace.GetResult();
        button.Click!();
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(200, old.Gold);
        Assert.Equal(400, next.Gold);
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
        await node.AttachAsync(ui.Root, "Offer");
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
