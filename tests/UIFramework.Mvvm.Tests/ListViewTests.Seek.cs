using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    [Fact]
    public async Task ReplacingTheCollectionEndsASeekEvenWhenItSharesTheSameItem()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(10);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var seek = view.ScrollToAsync(6);
        data.Items = new(data.Items);
        ui.GetMvvm().FlushBindings();
        Assert.True(seek.IsCompleted);
        Assert.False(await seek);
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
        var shop = await panel.OpenAsync<Shop>();
        var view = shop.View;
        var old = view.Get(0);
        int writes = old.Writes;
        await panel.HideAsync(shop);
        shop.Catalog.Items[0].Count = 42;
        shop.Catalog.Items.RemoveAt(0);
        await panel.ShowAsync(shop);
        Assert.NotEqual(42, old.Count);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(writes + 1, old.Writes);
    }
}
