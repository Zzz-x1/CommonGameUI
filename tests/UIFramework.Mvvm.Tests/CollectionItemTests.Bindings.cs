using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class CollectionItemTests
{
    private sealed class Button : ICommandTarget
    {
        public event Action? Invoked;
        internal Action? Click => Invoked;

        public void SetEnabled(bool enabled)
        {
        }

        public void Dispose()
        {
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReusedRowTracksCurrentItemAndParentWithReadOnlyPreview(bool preview)
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var first = new ListViewTests.Item { Id = 1, Count = 11 };
        var next = new ListViewTests.Item { Id = 2, Count = 22 };
        var vm = new ListViewTests.Catalog { Items = { first, next } };
        var owner = await Owner(ui, vm);
        var parent = new ParameterVm { Id = 5 };
        owner.SetViewModel("Shop", parent);
        var count = new TestControl();
        var id = new TestControl();
        var parentId = new TestControl();
        var itemButton = new Button();
        var shopButton = new Button();
        var template = new TestSlots(
            (new(ViewBindingKind.Property, "Item.Count", "Value", BindingMode.TwoWay), count),
            (new(ViewBindingKind.Property, "Item.Id", "Display", BindingMode.OneTime), id),
            (new(ViewBindingKind.Property, "Shop.Id", "Display"), parentId),
            (new(ViewBindingKind.Command, "Item.Select"), itemButton),
            (new(ViewBindingKind.Command, "Shop.Buy", parameterMode: CommandParameterMode.SourcePath,
                parameterPath: "Item.Id"), shopButton));
        var list = new SerializedListView { ViewportSize = 10, Template = _ => template };
        list.Bind(owner, preview: preview);
        Assert.Equal(preview, list.State.IsPreview);
        Assert.True(list.TryGetItemView(1, out var row, out long original));
        Assert.Equal((11, 1, 5), (count.Value, id.Value, parentId.Value));
        var stale = itemButton.Click;
        first.Count = 101;
        var scroll = list.ScrollToAsync(2);
        ui.GetMvvm().FlushBindings();
        Assert.True(await scroll);
        Assert.True(list.TryGetItemView(2, out var reused, out long current));
        Assert.Same(row, reused);
        Assert.NotEqual(original, current);
        Assert.Equal(1, list.Setups);
        Assert.Same(next, row.GetViewModel<object>("Item"));
        Assert.Equal((22, 2), (count.Value, id.Value));
        stale?.Invoke();
        Assert.Equal((0, 0), (first.Clicks, next.Clicks));

        var replacement = new ParameterVm { Id = 8 };
        owner.SetViewModel("Shop", replacement);
        parent.Id = 9;
        next.Count = 23;
        ui.GetMvvm().FlushBindings();
        Assert.Equal((23, 8), (count.Value, parentId.Value));
        Assert.Equal(preview ? 0 : 1, count.Listeners);
        Assert.Equal(preview, itemButton.Click == null);
        count.Edit(42);
        itemButton.Click?.Invoke();
        shopButton.Click?.Invoke();
        Assert.Equal(0, parent.Received);
        Assert.Equal(preview ? 0 : 2, replacement.Received);
        Assert.Equal(preview ? 23 : 42, next.Count);
        Assert.Equal(preview ? 0 : 1, next.Clicks);
        vm.Items.Clear();
        ui.GetMvvm().FlushBindings();
        Assert.Equal(0, count.Listeners);
        Assert.Null(itemButton.Click);
        Assert.Null(shopButton.Click);
        Assert.Throws<KeyNotFoundException>(() => row.GetViewModel<object>("Item"));
        list.State.Dispose();
        Assert.False(list.State.IsPreview);
        Assert.Equal(0, ui.GetMvvm().SubscriptionCount);
    }

    [Fact]
    public async Task SerializedKeysRejectMissingAndDuplicateMembersAndCanBeRebound()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var vm = new CollectionVm { Items = { new(), new() } };
        var owner = await Owner(ui, vm);
        var list = new SerializedListView();
        Assert.Throws<ArgumentException>(() => list.Bind(owner, key: ""));
        Assert.Throws<KeyNotFoundException>(() => list.Bind(owner, key: "Missing"));
        Assert.Throws<InvalidOperationException>(() => list.Bind(owner));
        Assert.Empty(list.Rows);
        Assert.Null(list.State.Binding);
        vm.Items.RemoveAt(0);
        list.Bind(owner);
        Assert.True(list.TryGetItemView(0, out _));
    }

    [Fact]
    public async Task LateCreationFromReplacedSourceCannotPublishAfterReturningToOriginal()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var vm = new CollectionVm { Items = { new() { Id = 1 } } };
        var owner = await Owner(ui, vm);
        var a = vm.Items;
        var list = new SerializedListView();
        var gate = new TaskCompletionSource();
        list.Gates.Enqueue(gate.Task);
        try
        {
            list.Bind(owner);
            var seek = list.ScrollToAsync(1);
            vm.Items = new() { new() { Id = 2 } };
            ui.GetMvvm().FlushBindings();
            Assert.False(await seek);
            Assert.True(list.TryGetItemView(2, out var second));
            vm.Items = a;
            ui.GetMvvm().FlushBindings();
            gate.SetResult();
            await ui.WhenMvvmIdleAsync();
            Assert.Equal(NodeState.Disposed, list.Rows[0].State);
            Assert.Same(second, Assert.Single(list.Ordered));
            Assert.Same(a[0], Assert.Single(list.Items));
            Assert.Equal(1, list.Setups);
        }
        finally { gate.TrySetResult(); }
    }
}
