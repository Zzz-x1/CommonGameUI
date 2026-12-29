using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    [ViewModel]
    public sealed class Inventory
    {
        [FieldNotify] public ObservableList<Item> Items { get; set; } = new();
    }

    [Fact]
    public async Task ObservableListKeepsMovesAndExpiresPressesAndSeeksOnRemoval()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        var data = new Inventory { Items = new ObservableList<Item>(Data(6).Items) };
        var view = new View { Inputs = true };
        using var binding = page.GetBinder().Items(view, data.AsSource().Items, static item => item.Id, view.Configure);
        var runtime = ui.GetMvvm();
        var items = data.Items;
        var first = items[0];
        var card = view.Get(0);
        var click = card.Click;
        var seek = view.ScrollToAsync(0);
        items.Move(0, 1);
        runtime.FlushBindings();
        Assert.True(await seek);
        Assert.Same(card, view.Get(0));
        Assert.Equal(10, card.Y);
        click();
        Assert.Equal(1, first.Clicks);

        seek = view.ScrollToAsync(0);
        items.RemoveAt(1);
        items.Insert(1, first);
        Assert.False(await seek);
        click();
        Assert.Equal(1, first.Clicks);
        runtime.FlushBindings();
        view.Get(0).Click();
        Assert.Equal(2, first.Clicks);

        seek = view.ScrollToAsync(0);
        items[1] = new Item { Id = 0, Count = 25 };
        Assert.False(await seek);
        runtime.FlushBindings();
        Assert.Equal(25, view.Get(0).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => items.Move(1, items.Count));
        Assert.Equal(6, items.Count);
        seek = view.ScrollToAsync(4);
        items.Clear();
        Assert.False(await seek);
        runtime.FlushBindings();
        Assert.Equal(0, view.Extent);
    }

    [Fact]
    public async Task ObservableListSupportsSavedAndTypedBindingsAcrossSourceSwaps()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        var inventory = new Inventory();
        page.SetViewModel("Bag", inventory);
        var saved = new SerializedListView();
        saved.Bind(page, "Bag.Items");
        var view = new View();
        using var binding = page.GetBinder().Items(view, inventory.AsSource().Items, static item => item.Id, view.Configure);
        var runtime = ui.GetMvvm();
        var first = inventory.Items;
        first.Add(new Item { Id = 1, Count = 10 });
        runtime.FlushBindings();
        Assert.Same(first[0], Assert.Single(saved.Items));
        Assert.Equal(10, view.Get(1).Count);

        var second = inventory.Items = new ObservableList<Item> { new() { Id = 2, Count = 20 } };
        runtime.FlushBindings();
        first.Clear();
        runtime.FlushBindings();
        Assert.Same(second[0], Assert.Single(saved.Items));
        Assert.Equal(20, view.Get(2).Count);
        inventory.Items = first;
        first.Add(new Item { Id = 3, Count = 30 });
        runtime.FlushBindings();
        first[0] = new Item { Id = 3, Count = 31 };
        runtime.FlushBindings();
        Assert.Same(first[0], Assert.Single(saved.Items));
        Assert.Equal(31, view.Get(3).Count);

        binding.Dispose();
        first.Clear();
        runtime.FlushBindings();
        Assert.Empty(saved.Items);
        Assert.False(view.TryGetItemView(3, out _));
    }

    [Fact]
    public async Task WarmObservableListScrollReplacementMoveAndPropertyUpdatesDoNotAllocate()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        var inventory = new Inventory { Items = new ObservableList<Item>(Data(1000).Items) };
        var view = new View { Offset = 100, Layout = new(100, 10, buffer: 2) };
        using var binding = page.GetBinder().Items(view, inventory.AsSource().Items, static item => item.Id, view.Configure);
        var runtime = ui.GetMvvm();
        var items = inventory.Items;
        var spare = new Item { Id = 1000 };
        int first = 10;
        void Update()
        {
            first = first == 10 ? 11 : 10;
            view.Offset = first * 10;
            view.State.Invalidate();
            (items[first], spare) = (spare, items[first]);
            items.Move(first + 1, first + 2);
            items[first + 1].Count++;
            items[first + 2].Count++;
            runtime.FlushBindings();
        }

        for (int i = 0; i < 32; i++)
            Update();
        Measure("ObservableList", Update, 500, true);
        Assert.Equal(items[first + 1].Count, view.Get(items[first + 1].Id).Count);
        Assert.Equal(6, view.Created);
    }
}
