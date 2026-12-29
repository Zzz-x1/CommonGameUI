using System.Collections.ObjectModel;
using UIFramework.Tests;
using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests(ITestOutputHelper output)
{
    [ViewModel]
    public sealed class Item
    {
        public int Id { get; init; }
        public int Clicks;
        [FieldNotify] public int Count { get; set; }
        [Command] public void Select()
        {
            Clicks++;
        }
    }

    [ViewModel]
    public sealed class Catalog
    {
        [FieldNotify] public ObservableCollection<Item> Items { get; set; } = new();
    }

    private sealed class Card : UINode, ICommandTarget
    {
        internal bool Ready;
        internal int Writes, Count;
        internal float Y;
        internal Action<int>? Edit;
        public event Action? Invoked;
        internal Action Click => Invoked!;
        public void SetEnabled(bool enabled)
        {
        }
        public void Dispose()
        {
        }
    }

    private sealed class View : IListViewport
    {
        public ListViewState State { get; } = new();
        public ListLayout Layout { get; set; } = new(100, 10, buffer: 0);
        public float Offset { get; set; }
        public float ViewportSize { get; set; } = 20;
        public float Extent;
        internal int Created, Setup, Failures;
        internal Action<int>? Creating;
        internal Card? FailsPlacement;
        internal Queue<TaskCompletionSource<bool>> Gates = new();
        internal Task<IUINode>? PendingRow;
        internal bool Inputs;
        internal readonly IOException Error = new("card");

        public void SetExtent(float extent)
        {
            Extent = extent;
        }

        public async Task<IUINode> CreateRowAsync(IUINode owner, CancellationToken token)
        {
            int id = ++Created;
            Creating?.Invoke(id);
            if (PendingRow != null) return await PendingRow;
            if (Gates.Count > 0) await Gates.Dequeue().Task;
            if (Failures > 0)
            {
                Failures--;
                throw Error;
            }
            var row = new Card();
            await row.AttachAsync(owner, "Card" + id, initiallyVisible: true);
            return row;
        }

        public void Place(IUINode row, float x, float y, float width, float height)
        {
            if (row == FailsPlacement) throw Error;
            ((Card)row).Y = y;
        }

        public void SetReady(IUINode row, bool ready)
        {
            ((Card)row).Ready = ready;
        }

        internal void Configure(IUINode node, BindingSource<Item> source)
        {
            Setup++;
            var card = (Card)node;
            var bind = node.GetBinder();
            var vm = source.AsSource();
            if (!Inputs) bind.Apply(card, vm.Count, Display);
            else
            {
                bind.TwoWay(card, vm.Count, Display, static (control, edit) =>
                {
                    control.Edit = edit;
                    return () => control.Edit = null;
                });
                bind.Command(card, vm.Select);
            }
        }

        private static void Display(Card card, int count)
        {
            card.Writes++;
            card.Count = count;
        }

        internal Card Get(int id)
        {
            Assert.True(this.TryGetItemView(id, out var row));
            return (Card)row;
        }

        internal IDisposable Bind(IUINode page, Catalog catalog)
        {
            return page.GetBinder().Items(this, catalog.AsSource().Items, key: static item => item.Id, setup: Configure);
        }
    }

    private static Catalog Data(int count)
    {
        var data = new Catalog();
        for (int i = 0; i < count; i++)
            data.Items.Add(new Item { Id = i, Count = i });
        return data;
    }

    private static T Advance<T>(UIContext ui, T request) where T : Task
    {
        ((ManualHost)ui.Host).Tick();
        Assert.True(request.IsCompleted);
        return request;
    }

    private static UIContext Context()
    {
        var host = new ManualHost();
        return new UIContext(host, new TypedSourceTests.Loader(), host);
    }

    [Fact]
    public async Task PropertyPauseDoesNotMatchTypedLists()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var view = new View();
        var data = Data(1);
        using var binding = view.Bind(page, data);
        Assert.Throws<KeyNotFoundException>(() => page.PauseBinding(nameof(Catalog.Items)));
        var sizes = new List<int>();
        page.GetBinder().Apply(sizes, data.AsSource().Items, static (target, items) => target.Add(items.Count));
        page.PauseBinding(nameof(Catalog.Items));
        data.Items = Data(2).Items;
        ui.GetMvvm().FlushBindings();
        Assert.Equal(1, view.Get(1).Count);
        Assert.Equal(new[] { 1 }, sizes);
        page.ResumeBinding(nameof(Catalog.Items));
        Assert.Equal(new[] { 1, 2 }, sizes);
    }

    [Fact]
    public async Task ReusesBeforeCreatingAndRejectsOldInputEvenWhenTheKeyReturns()
    {
        await using var ui = Context();
        var view = new View { Inputs = true };
        var data = Data(8);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var card = view.Get(0);
        Assert.True(view.TryGetItemView(0, out _, out long old));
        var click = card.Click;
        var edit = card.Edit!;
        view.Offset = 10;
        view.State.Invalidate();
        ui.GetMvvm().FlushBindings();
        Assert.Same(card, view.Get(2));
        Assert.Equal(2, card.Count);
        Assert.Equal(20, card.Y);
        view.ScrollToTop();
        ui.GetMvvm().FlushBindings();
        Assert.True(view.TryGetItemView(0, out var same, out long latest));
        Assert.Same(card, same);
        Assert.NotEqual(old, latest);
        click();
        edit(100);
        Assert.Equal((0, 0), (data.Items[0].Clicks, data.Items[0].Count));
        card.Click();
        card.Edit!(9);
        Assert.Equal((1, 9), (data.Items[0].Clicks, data.Items[0].Count));
        Assert.Equal((2, 2), (view.Created, view.Setup));
    }

    [Fact]
    public async Task AnEditDuringValidationPreservesBothEditsForTheNextRefresh()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var view = new View();
        var data = Data(10);
        var runtime = ui.GetMvvm();
        bool edit = false;
        using var binding = page.GetBinder().Items(view, data.AsSource().Items, item =>
        {
            if (edit)
            {
                edit = false;
                data.Items[1] = new Item { Id = 11 };
            }
            return item.Id;
        }, view.Configure);
        data.Items[0] = new Item { Id = 10 };
        edit = true;
        runtime.FlushBindings();
        runtime.FlushBindings();
        Assert.True(view.TryGetItemView(10, out _));
        Assert.True(view.TryGetItemView(11, out _));
    }

    [Fact]
    public async Task ReplacingTheSourceKeepsOldCardsInertUntilValidationSucceeds()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var data = Data(4);
        var view = new View { Inputs = true };
        var runtime = ui.GetMvvm();
        var original = data.Items[0];
        Action? click = null;
        using var binding = page.GetBinder().Items(view, data.AsSource().Items, item =>
        {
            if (click != null)
            {
                click();
                Assert.False(view.TryGetItemView(0, out _));
            }
            return item.Id;
        }, view.Configure);
        click = view.Get(0).Click;
        data.Items = new ObservableCollection<Item> { new() { Id = 20 }, new() { Id = 20 } };
        Assert.Throws<InvalidOperationException>(runtime.FlushBindings);
        click();
        Assert.Equal(0, original.Clicks);
        Assert.False(view.TryGetItemView(0, out _));
        data.Items.RemoveAt(1);
        runtime.FlushBindings();
        Assert.True(view.TryGetItemView(20, out _));
    }

    [Fact]
    public async Task PreservesMovesRetargetsSameKeyAndRecoversFromDuplicateKeys()
    {
        await using var ui = Context();
        var view = new View();
        var data = Data(4);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, data);
        var runtime = ui.GetMvvm();
        var old = data.Items[0];
        Assert.True(view.TryGetItemView(0, out var row, out var generation));
        data.Items.Move(0, 1);
        runtime.FlushBindings();
        Assert.True(view.TryGetItemView(0, out var moved, out var after));
        Assert.Same(row, moved);
        Assert.Equal(generation, after);
        Assert.Equal(10, ((Card)row).Y);
        old.Count++;
        data.Items[1] = new Item { Id = 0, Count = 42 };
        runtime.FlushBindings();
        Assert.True(view.TryGetItemView(0, out _, out after));
        Assert.NotEqual(generation, after);
        Assert.Equal(42, view.Get(0).Count);
        old.Count++;
        runtime.FlushBindings();
        Assert.Equal(2, view.Get(0).Writes);
        data.Items.Add(new Item { Id = 2 });
        Assert.Throws<InvalidOperationException>(runtime.FlushBindings);
        data.Items.RemoveAt(4);
        runtime.FlushBindings();
        Assert.Equal(42, view.Get(0).Count);
        var stale = data.Items;
        data.Items = Data(3).Items;
        runtime.FlushBindings();
        stale.Clear();
        runtime.FlushBindings();
        Assert.Equal(30, view.Extent);
        Assert.Equal(0, view.Get(0).Count);
        data.Items.Clear();
        runtime.FlushBindings();
        Assert.False(view.TryGetItemView(0, out _));
        Assert.Equal(1, runtime.SubscriptionCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedCardsMoveEvenWhenCreationIsDeferred(bool limitVisibleRows)
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = limitVisibleRows ? TimeSpan.FromSeconds(2) : TimeSpan.Zero;
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var view = new View { Layout = new(100, 10, buffer: 2, budget: limitVisibleRows ? 1 : 2) };
        var data = Data(2);
        using var binding = view.Bind(page, data);
        host.Tick();
        ui.GetMvvm().FlushBindings();
        var retained = view.Get(1);

        data.Items.Insert(1, new Item { Id = 2 });
        data.Items.Insert(2, new Item { Id = 3 });
        if (limitVisibleRows) view.Offset = 10;
        host.Tick();
        ui.GetMvvm().FlushBindings();

        Assert.Equal(10, view.Get(2).Y);
        Assert.False(view.TryGetItemView(3, out _));
        Assert.Same(retained, view.Get(1));
        Assert.Equal(30, retained.Y);
    }

    [Fact]
    public async Task MovingABufferedCardCanFailWithoutBlockingTheNewVisibleCard()
    {
        var host = new ManualHost();
        host.Clock.PrewarmBudget = TimeSpan.Zero;
        var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        var view = new View { Layout = new(100, 10, buffer: 2) };
        var data = Data(2);
        using var binding = view.Bind(page, data);
        view.FailsPlacement = view.Get(1);
        data.Items.Insert(1, new Item { Id = 2 });
        data.Items.Insert(2, new Item { Id = 3 });

        host.Tick();
        var runtime = ui.GetMvvm();
        runtime.FlushBindings();
        Assert.Equal(10, view.Get(2).Y);
        Assert.False(view.TryGetItemView(1, out _));
        Assert.Same(view.Error, Assert.Throws<IOException>(runtime.ObserveTasks));
        Assert.Same(view.Error, await Assert.ThrowsAsync<IOException>(() => ui.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task BudgetPrioritizesVisibleRowsAndSupersedingScrollWins()
    {
        await using var ui = Context();
        var view = new View { Layout = new(100, 10, buffer: 1, budget: 1) };
        var page = new UINode();
        await page.AttachAsync(ui.Root, "List", initiallyVisible: true);
        using var binding = view.Bind(page, Data(20));
        var runtime = ui.GetMvvm();
        Assert.Equal(1, view.Created);
        var earlier = view.ScrollToAsync(4);
        var latest = view.ScrollToAsync(15);
        Assert.False(await earlier);
        runtime.FlushBindings();
        Assert.True(latest.IsCompleted);
        Assert.True(await latest);
        Assert.Equal(15, view.Get(15).Count);
        Assert.Equal(2, view.Created);
        runtime.FlushBindings();
        runtime.FlushBindings();
        var visible = new List<int>();
        view.ForEachVisibleItem((_, index) => visible.Add(index));
        Assert.Equal(new[] { 15, 16 }, visible);
        Assert.Equal(4, view.Created);
        Assert.True(view.TryGetItemView(14, out _));
        view.ScrollToBottom();
        runtime.FlushBindings();
        Assert.Equal(180, view.Offset);
        Assert.False(await view.ScrollToAsync(50));
    }
}
