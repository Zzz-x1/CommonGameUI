using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    [Fact]
    public async Task UnchangedSourceKeepsVisibleFailureWithTheOpeningAndSeek()
    {
        var host = new UIFramework.Tests.ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var page = new WindowShop();
        page.Gate.SetResult(true);
        var gate = new TaskCompletionSource<bool>();
        page.View.Gates.Enqueue(gate);
        var data = Data(1);
        var open = panel.OpenAsync(new Window<WindowShop, Catalog>("Shop", () => page), data,
            transition: Transitions.Async(_ => throw new InvalidOperationException("Unexpected animation")));
        host.Tick();
        var seek = page.View.ScrollToAsync(0);
        data.NotifyChanged(nameof(Catalog.Items));
        gate.SetException(page.View.Error);
        ui.GetMvvm().FlushBindings();
        host.Tick();
        Assert.Same(page.View.Error, Assert.Throws<IOException>(() => open.GetResult()));
        Assert.Same(page.View.Error, await Assert.ThrowsAsync<IOException>(() => seek));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowLeavingTheViewportBeforeTheNextFlushNoLongerBlocksOpening(bool moved)
    {
        var ui = Context();
        var page = new Shop();
        var view = page.View;
        var gate = new TaskCompletionSource<bool>();
        view.Gates.Enqueue(gate);
        var opening = page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var seek = moved ? null : view.ScrollToAsync(0);
        var runtime = ui.GetMvvm();
        runtime.FlushBindings();
        if (moved) page.Catalog.Items.Move(0, 3);
        else
        {
            view.Offset = 30;
            view.State.Invalidate();
        }
        gate.SetException(view.Error);
        runtime.FlushBindings();
        Assert.True(opening.IsCompletedSuccessfully);
        if (seek != null) Assert.False(await seek);
        Assert.Same(view.Error, Assert.Throws<IOException>(runtime.ObserveTasks));
        Assert.Same(view.Error, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingTheCollectionEndsASeekEvenWhenItSharesTheSameItem(bool restoreOriginal)
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(10);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var seek = view.ScrollToAsync(6);
        var original = data.Items;
        data.Items = new(original);
        if (restoreOriginal) data.Items = original;
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
    }

    [Fact]
    public async Task SeekWithNoSourceDoesNotScrollTheNextAccount()
    {
        await using var ui = Context();
        var view = new View();
        var owner = new BindingSource<Catalog> { Value = Data(10) };
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = page.GetBinder().Items(view, owner.AsSource().Items, static item => item.Id, view.Configure);
        owner.Value = null;
        var seek = view.ScrollToAsync(6);
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
        owner.Value = Data(10);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(0, view.Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastScrollBeforeTheFirstFlushWins(bool playerScrollsLast)
    {
        await using var ui = Context();
        var view = new View();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, Data(10));
        view.Offset = 10;
        view.State.Invalidate();
        var seek = view.ScrollToAsync(6);
        if (playerScrollsLast)
        {
            view.Offset = 20;
            view.State.Invalidate();
        }
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.Equal(!playerScrollsLast, await seek);
        Assert.Equal(playerScrollsLast ? 20 : 60, view.Offset);
    }

    [Fact]
    public async Task AFailedSourceReadDuringASeekFaultsThePendingRequest()
    {
        await using var ui = Context();
        var view = new View { ViewportSize = 0 };
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var data = Data(10);
        var error = new IOException("Inventory unavailable");
        bool fail = false;
        var items = SourcePath<Catalog>.Fixed(data).Property(nameof(Catalog.Items),
            owner => fail ? throw error : owner.Items);
        using var binding = page.GetBinder().Items(view, items, static item => item.Id, view.Configure);
        var seek = view.ScrollToAsync(6);
        ui.GetMvvm().FlushBindings();
        Assert.False(seek.IsCompleted);
        fail = true;
        Assert.Same(error, Assert.Throws<IOException>(() => data.NotifyChanged(nameof(Catalog.Items))));
        Assert.True(seek.IsFaulted);
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => seek));
    }

    [Fact]
    public async Task ClearingThePreviousCollectionDoesNotCancelANewSeek()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(4);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var old = data.Items;
        data.Items = Data(10).Items;
        var seek = view.ScrollToAsync(8);
        old.Clear();
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.True(await seek);
        Assert.Equal(80, view.Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeekTracksTheRequestedInstanceBeforeTheIndexRefreshes(bool replaceCollection)
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(10);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        if (replaceCollection) data.Items = Data(10).Items;
        else data.Items.RemoveAt(9);
        var seek = view.ScrollToAsync(6);
        data.Items[6] = new Item { Id = 6, Count = 66 };
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
    }

    [Fact]
    public async Task ASeekIntoANewCollectionCannotFollowARemovedAndReinsertedItem()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(4);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        data.Items = Data(10).Items;
        var seek = view.ScrollToAsync(8);
        var item = data.Items[8];
        data.Items.RemoveAt(8);
        data.Items.Add(item);
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
    }

    [Fact]
    public async Task SeekAfterFirstSourceAssignmentTracksTheOriginalItem()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(10);
        var owner = new BindingSource<Catalog>();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = page.GetBinder().Items(view, owner.AsSource().Items, static item => item.Id, view.Configure);
        owner.Value = data;
        var seek = view.ScrollToAsync(8);
        data.Items[8] = new Item { Id = 8 };
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
    }

    [Fact]
    public async Task AnUnchangedSourceNotificationAndMoveKeepTheCurrentSeek()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(10);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var seek = view.ScrollToAsync(6);
        data.NotifyChanged(nameof(Catalog.Items));
        data.Items.Move(6, 7);
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.True(await seek);
        Assert.Equal(70, view.Offset);
    }

    [Fact]
    public async Task ReturnReconcilesRemovedItemsBeforeWritingTheirPendingValues()
    {
        await using var ui = Context();
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Windows");
        ui.Register(() => new Shop());
        var shop = await Advance(ui, panel.OpenAsync<Shop>());
        var view = shop.View;
        var old = view.Get(0);
        int writes = old.Writes;
        await Advance(ui, shop.HideAsync().AsTask());
        shop.Catalog.Items[0].Count = 42;
        shop.Catalog.Items.RemoveAt(0);
        await Advance(ui, shop.ShowAsync().AsTask());
        Assert.NotEqual(42, old.Count);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(writes + 1, old.Writes);
    }
}
