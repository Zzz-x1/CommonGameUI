using System.Collections;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class CollectionItemTests
{
    [ViewModel]
    public class Asset
    {
        [FieldNotify] public IEnumerable Items { get; set; } = new ArrayList();
    }

    [Fact]
    public async Task ReplacingSelectionPreservesInventoryRowsAndPendingCreation()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var list = new CollectionVm { Items = { new(), new() { Id = 1 } } };
        var owner = await Owner(ui, list);
        var target = new SerializedListView();
        var gate = new TaskCompletionSource();
        target.Gates.Enqueue(Task.CompletedTask);
        target.Gates.Enqueue(gate.Task);
        try
        {
            target.Bind(owner);
            var first = Assert.Single(target.Ordered);
            owner.SetViewModel("Selection", new ParameterVm());
            owner.CreateViewModel<ParameterVm>("Compare");
            ui.GetMvvm().FlushBindings();
            Assert.Same(first, Assert.Single(target.Ordered));
            Assert.Equal(2, target.Rows.Count);
            gate.SetResult();
            await ui.WhenMvvmIdleAsync();
            Assert.Same(first, target.Ordered[0]);
            Assert.Same(list.Items[1], target.Ordered[1].GetViewModel<ParameterVm>("Item"));
            Assert.Equal(2, target.Setups);
        }
        finally { gate.TrySetResult(); }
    }

    [Fact]
    public async Task NestedOwnerReplacementReusesPhysicalRowAndRebindsOnlyOnItemChange()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var old = new OwnedVm { Items = { new() } };
        var player = new OwnedVm { Other = old };
        var owner = await Owner(ui, player);
        var target = new SerializedListView();
        target.Bind(owner, "Player.Other.Items", "Gold");
        Assert.True(target.TryGetItemView(0, out var first, out long version));
        var next = new OwnedVm { Items = old.Items };
        player.Other = next;
        old.Items = new();
        ui.GetMvvm().FlushBindings();
        Assert.True(target.TryGetItemView(0, out var shared, out long same));
        Assert.Same(first, shared);
        Assert.Equal(version, same);
        var previousItems = next.Items;
        next.Items = new() { new OwnedVm() };
        ui.GetMvvm().FlushBindings();
        previousItems.Add(new OwnedVm());
        ui.GetMvvm().FlushBindings();
        Assert.True(target.TryGetItemView(0, out var reused, out long changed));
        Assert.Same(first, reused);
        Assert.NotEqual(version, changed);
        Assert.Same(next.Items[0], Assert.Single(target.Items));
        Assert.Equal(1, target.Setups);
        next.Items.Clear();
        ui.GetMvvm().FlushBindings();
        Assert.Empty(target.Ordered);
        Assert.Throws<KeyNotFoundException>(() => first.GetViewModel<object>("Item"));
    }

    [Fact]
    public async Task ReentrantReturnToOriginalCollectionDoesNotApplyAnOldAddTwice()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var vm = new CollectionVm();
        var owner = await Owner(ui, vm);
        var a = vm.Items;
        var target = new SerializedListView();
        int changes = 0;
        a.CollectionChanged += (_, _) =>
        {
            if (++changes != 1) return;
            vm.Items = new() { new ParameterVm { Id = 99 } };
            ui.GetMvvm().FlushBindings();
            vm.Items = a;
            ui.GetMvvm().FlushBindings();
        };
        target.Bind(owner);
        a.Add(new ParameterVm { Id = 1 });
        ui.GetMvvm().FlushBindings();
        Assert.Same(a[0], Assert.Single(target.Items));
        Assert.False(target.TryGetItemView(99, out _));
        a.Add(new ParameterVm { Id = 2 });
        ui.GetMvvm().FlushBindings();
        Assert.Equal(a, target.Items);
        Assert.Equal(2, target.Setups);
    }

    [Fact]
    public async Task ReplacingEnumerableOnlySourceDoesNotReuseAnOldSnapshot()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var a = new ArrayList { new ParameterVm { Id = 1 } };
        var vm = new Asset { Items = a };
        var owner = await Owner(ui, vm);
        var target = new SerializedListView();
        target.Bind(owner);
        vm.Items = new List<ParameterVm> { new() { Id = 2 } };
        ui.GetMvvm().FlushBindings();
        Assert.True(target.TryGetItemView(2, out _));
        a[0] = new ParameterVm { Id = 3 };
        vm.Items = a;
        ui.GetMvvm().FlushBindings();
        Assert.True(target.TryGetItemView(3, out _));
        Assert.Same(a[0], Assert.Single(target.Items));
    }
}
