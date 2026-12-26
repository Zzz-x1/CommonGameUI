using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    public enum ReleaseBy
    {
        Caller,
        Viewport,
        Page
    }

    private sealed class Shop : UINode
    {
        internal readonly View View = new();
        internal readonly Catalog Catalog = Data(10);
        protected override Task OnInitializeAsync(CancellationToken token)
        {
            View.Bind(this, Catalog);
            return Task.CompletedTask;
        }
    }

    private sealed class WindowShop : WindowView<Catalog>
    {
        internal readonly View View = new();
        internal readonly View Fixed = new();
        internal readonly TaskCompletionSource<bool> Gate = new();

        protected override void OnCreate()
        {
            this.GetBinder().Items(View, this.ArgsSource().Items, static item => item.Id, View.Configure);
            Fixed.Bind(this, Data(5));
        }

        protected override void OnSetArgs(Catalog args)
        {
            Prepare(_ => Gate.Task, _ => { });
        }
    }

    private sealed class Replay : ObservableCollection<Item>
    {
        public override event NotifyCollectionChangedEventHandler? CollectionChanged;
        internal Action Capture()
        {
            var saved = CollectionChanged;
            return () => saved?.Invoke(this, new(NotifyCollectionChangedAction.Reset));
        }
    }

    [Fact]
    public async Task DisposedHandleCannotDisconnectAReboundList()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var view = new View();
        var previous = view.Bind(page, Data(1));
        view.State.Dispose();
        var catalog = Data(1);
        using var current = view.Bind(page, catalog);
        previous.Dispose();
        catalog.Items[0].Count = 42;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(42, view.Get(0).Count);
    }

    [Theory]
    [InlineData(ReleaseBy.Caller)]
    [InlineData(ReleaseBy.Viewport)]
    [InlineData(ReleaseBy.Page)]
    public async Task RetainingTheHandleDoesNotRetainDisposedListObjects(ReleaseBy release)
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var (handle, references) = BindList(page, release);
        if (release == ReleaseBy.Page) await page.DisposeAsync();
        ui.GetMvvm().FlushBindings();
        await ui.GetMvvm().WhenIdleAsync();
        Assert.Empty(page.Children);
        Assert.Equal(0, ui.GetMvvm().SubscriptionCount);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.All(references, reference => Assert.False(reference.IsAlive));
        GC.KeepAlive(handle);
        GC.KeepAlive(page);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IDisposable Handle, WeakReference[] References) BindList(IUINode page, ReleaseBy release)
    {
        var view = new View();
        var catalog = Data(2);
        var handle = view.Bind(page, catalog);
        WeakReference[] references = [new(view), new(catalog), new(catalog.Items), new(catalog.Items[0]), new(view.Get(0))];
        if (release == ReleaseBy.Viewport) view.State.Dispose();
        if (release == ReleaseBy.Caller) handle.Dispose();
        return (handle, references);
    }

    [Fact]
    public async Task FailedOldCreationCannotFaultReplacementSeekOrOpening()
    {
        var ui = Context();
        var page = new Shop();
        var view = page.View;
        var old = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(old);
        var opening = page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        page.Catalog.Items[0] = new Item { Id = 0, Count = 99 };
        var seek = view.ScrollToAsync(0);
        old.SetException(view.Error);
        Assert.False(seek.IsCompleted);
        ui.GetMvvm().FlushBindings();
        Assert.True(opening.IsCompletedSuccessfully);
        Assert.True(await seek);
        Assert.Equal(99, view.Get(0).Count);
        Assert.Same(view.Error, Assert.Throws<IOException>(ui.GetMvvm().ObserveTasks));
        Assert.Same(view.Error, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task ReattachedCollectionRejectsCallbacksFromItsOldSubscription()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var view = new View();
        var first = new Replay { new Item { Id = 1 } };
        var data = new Catalog { Items = first };
        using var binding = view.Bind(page, data);
        var stale = first.Capture();
        data.Items = Data(4).Items;
        ui.GetMvvm().FlushBindings();
        data.Items = first;
        ui.GetMvvm().FlushBindings();
        Assert.True(view.TryGetItemView(1, out _, out var version));
        stale();
        ui.GetMvvm().FlushBindings();
        Assert.True(view.TryGetItemView(1, out _, out var current));
        Assert.Equal(version, current);
    }

    [Fact]
    public async Task InitializationWaitsForVisibleRowsOnlyAndMovementKeepsThePendingCreation()
    {
        await using var ui = Context();
        var page = new Shop();
        var view = page.View;
        view.Layout = new(100, 10, buffer: 1);
        var visible = new TaskCompletionSource<bool>();
        var buffer = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(visible);
        view.Gates.Enqueue(Completed());
        view.Gates.Enqueue(buffer);
        var opening = page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        Assert.False(opening.IsCompleted);
        Assert.False(view.TryGetItemView(0, out _));
        page.Catalog.Items.Move(0, 1);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(3, view.Created);
        visible.SetResult(true);
        Assert.Equal(10, view.Get(0).Y);
        Assert.True(opening.IsCompleted);
        Assert.False(buffer.Task.IsCompleted);
        buffer.SetResult(true);
        await opening;
        Assert.Equal(3, view.Setup);
    }

    private static TaskCompletionSource<bool> Completed()
    {
        var gate = new TaskCompletionSource<bool>();
        gate.SetResult(true);
        return gate;
    }

    [Fact]
    public async Task FailedCreationReportsOriginalErrorAndNextChangeFillsTheHole()
    {
        await using var ui = Context();
        var page = new Shop();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var view = page.View;
        var runtime = ui.GetMvvm();
        view.ViewportSize = 30;
        view.Failures = 1;
        var wait = view.ScrollToAsync(3);
        Assert.Same(view.Error, Assert.Throws<IOException>(runtime.FlushBindings));
        Assert.Same(view.Error, await Assert.ThrowsAsync<IOException>(() => wait));
        Assert.False(view.TryGetItemView(5, out _));
        page.Catalog.Items.Add(new Item { Id = 12 });
        runtime.FlushBindings();
        Assert.Equal(5, view.Get(5).Count);
        Assert.Equal(3, view.Setup);
    }

    [Fact]
    public async Task HiddenDormantAndDisposedListsDropStaleInputAndDoNotFollowOldRequests()
    {
        await using var ui = Context();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Windows");
        ui.Register(() => new Shop { View = { Inputs = true } }, cacheMode: NodeCacheMode.KeepAlive);
        var page = await Advance(ui, panel.OpenAsync<Shop>());
        var view = page.View;
        var runtime = ui.GetMvvm();
        runtime.FlushBindings();
        var old = view.Get(0);
        var press = old.Click;
        await Advance(ui, page.HideAsync().AsTask());
        page.Catalog.Items[0].Count = 21;
        view.Offset = 40;
        view.State.Invalidate();
        runtime.FlushBindings();
        Assert.Equal(0, old.Count);
        Assert.False(view.TryGetItemView(4, out _));
        await Advance(ui, page.ShowAsync().AsTask());
        runtime.FlushBindings();
        Assert.Equal(4, view.Get(4).Count);
        await Advance(ui, page.HideAsync().AsTask());
        Assert.False(view.TryGetItemView(4, out _));
        view.ScrollToTop();
        runtime.FlushBindings();
        await Advance(ui, page.ShowAsync().AsTask());
        runtime.FlushBindings();
        Assert.Equal(21, view.Get(0).Count);
        var seek = view.ScrollToAsync(7);
        await Advance(ui, page.CloseAsync().AsTask());
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
        Assert.Equal(0, runtime.SubscriptionCount);
        Assert.Same(page, await Advance(ui, panel.OpenAsync<Shop>()));
        runtime.FlushBindings();
        press();
        Assert.Equal(0, page.Catalog.Items[0].Clicks);
        view.Get(0).Click();
        Assert.Equal(1, page.Catalog.Items[0].Clicks);
        Assert.Equal(2, view.Setup);
        view.State.Dispose();
        Assert.False(view.TryGetItemView(0, out _));
        Assert.Equal(0, runtime.SubscriptionCount);
        Assert.Empty(page.Children);
    }

    [Fact]
    public async Task ReplacedPendingItemRejectsLateCreationAndOldWaitEvenWhenKeyReturns()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Page", initiallyVisible: true);
        var view = new View { ViewportSize = 10 };
        var data = Data(6);
        var runtime = ui.GetMvvm();
        using var binding = view.Bind(page, data);
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        view.ViewportSize = 20;
        var wait = view.ScrollToAsync(5);
        runtime.FlushBindings();
        var old = data.Items[5];
        data.Items[5] = new Item { Id = 5, Count = 10 };
        data.Items[5] = old;
        runtime.FlushBindings();
        gate.SetResult(true);
        Assert.True(wait.IsCompleted);
        Assert.False(await wait);
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(2, page.Children.Count);
        Assert.Equal(5, view.Get(5).Count);
        Assert.Equal(2, view.Setup);
    }

    [Fact]
    public async Task ScrollDoesNotSnapBackWhenPlayerMovesDuringLoad()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Page", initiallyVisible: true);
        var view = new View { ViewportSize = 10 };
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        using var binding = view.Bind(page, Data(8));
        var wait = view.ScrollToAsync(0);
        ui.GetMvvm().FlushBindings();
        view.Offset = 40;
        view.State.Invalidate();
        gate.SetResult(true);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(40, view.Offset);
        Assert.False(await wait);
        await ui.WhenMvvmIdleAsync();
        Assert.Equal(4, view.Get(4).Count);
    }

    [Fact]
    public async Task ShowingEmptyAndNewEmptyBindingResetNativeContentExtent()
    {
        await using var ui = Context();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Windows");
        ui.Register(() => new UINode());
        var page = await Advance(ui, panel.OpenAsync<UINode>());
        var view = new View { Extent = 1000 };
        var data = Data(0);
        using var binding = view.Bind(page, data);
        Assert.Equal(0, view.Extent);
        data.Items = Data(10).Items;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(100, view.Extent);
        await Advance(ui, page.HideAsync().AsTask());
        data.Items.Clear();
        await Advance(ui, page.ShowAsync().AsTask());
        ui.GetMvvm().FlushBindings();
        Assert.Equal(0, view.Extent);
        Assert.False(view.TryGetItemView(0, out _));
    }

    [Fact]
    public async Task PendingSeekCancellationAndDisposalDoNotWaitForTheNativeLoad()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var view = new View { ViewportSize = 10 };
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        var binding = view.Bind(page, Data(4));
        using var cancel = new CancellationTokenSource();
        var canceled = view.ScrollToAsync(0, cancel.Token);
        ui.GetMvvm().FlushBindings();
        cancel.Cancel();
        Assert.True(canceled.IsCanceled);
        var waiting = view.ScrollToAsync(0);
        binding.Dispose();
        Assert.True(waiting.IsCompleted);
        gate.SetResult(true);
        await ui.WhenMvvmIdleAsync();
        Assert.False(await waiting);
        Assert.Empty(page.Children);
        Assert.Equal(0, view.Setup);
    }

    [Fact]
    public async Task MovingAPendingTargetKeepsTheSameWaitAndCreationAcrossRanges()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var view = new View { ViewportSize = 10 };
        var data = Data(8);
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        using var binding = view.Bind(page, data);
        var wait = view.ScrollToAsync(0);
        ui.GetMvvm().FlushBindings();
        data.Items.Move(0, 7);
        ui.GetMvvm().FlushBindings();
        gate.SetResult(true);
        Assert.True(wait.IsCompleted);
        Assert.True(await wait);
        Assert.Equal(70, view.Offset);
        Assert.Equal(1, view.Created);
        Assert.Equal(0, view.Get(0).Count);
    }

    [Fact]
    public async Task TypedListConsumesOnlyCommittedWindowArgumentsAndAttachesAfterPublication()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new WindowShop();
        var window = new Window<WindowShop, Catalog>("Shop", () => page);
        var open = panel.OpenAsync(window, Data(3));
        host.Tick();
        var runtime = ui.GetMvvm();
        runtime.FlushBindings();
        int created = page.Fixed.Created;
        page.Gate.SetResult(true);
        host.Tick();
        open.GetResult();
        runtime.FlushBindings();
        Assert.Equal(0, created);
        Assert.Equal(2, page.Fixed.Created);
        Assert.Equal(2, page.View.Created);
        Assert.Equal(30, page.View.Extent);
        var update = panel.OpenAsync(window, Data(8));
        host.Tick();
        update.GetResult();
        runtime.FlushBindings();
        Assert.Equal(80, page.View.Extent);
        Assert.Empty(host.Errors);
    }

    [Fact]
    public async Task HiddenLoadFinishesOnShowWithoutAdditionalScroll()
    {
        await using var ui = Context();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Windows");
        ui.Register(() => new Shop());
        var shop = await Advance(ui, panel.OpenAsync<Shop>());
        var view = shop.View;
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        view.ViewportSize = 30;
        view.State.Invalidate();
        ui.GetMvvm().FlushBindings();
        await Advance(ui, shop.HideAsync().AsTask());
        gate.SetResult(true);
        Assert.False(view.TryGetItemView(2, out _));
        await Advance(ui, shop.ShowAsync().AsTask());
        ui.GetMvvm().FlushBindings();
        Assert.Equal(2, view.Get(2).Count);
    }

    [Fact]
    public async Task ABufferedTargetMustBePositionedBeforeAnUnrelatedCompletionCanResolveItsSeek()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Page", initiallyVisible: true);
        var view = new View { ViewportSize = 10, Layout = new(100, 10, buffer: 1) };
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        using var binding = view.Bind(page, Data(4));
        var seek = view.ScrollToAsync(1);
        gate.SetResult(true);
        Assert.False(seek.IsCompleted);
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompletedSuccessfully);
        Assert.Equal(10, view.Offset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BufferFailureIsObservedSeparatelyFromVisibleInitialization(bool synchronous)
    {
        var ui = Context();
        var page = new Shop();
        var view = page.View;
        view.Layout = new(100, 10, buffer: 1);
        var visible = new TaskCompletionSource<bool>();
        var buffer = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(visible);
        view.Gates.Enqueue(Completed());
        view.Gates.Enqueue(buffer);
        if (synchronous) buffer.SetException(view.Error);
        var opening = page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        if (!synchronous) buffer.SetException(view.Error);
        visible.SetResult(true);
        Assert.True(opening.IsCompletedSuccessfully);
        Assert.Same(view.Error, Assert.Throws<IOException>(ui.GetMvvm().ObserveTasks));
        Assert.Same(view.Error, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }
}
