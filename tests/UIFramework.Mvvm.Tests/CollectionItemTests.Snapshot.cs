using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class CollectionItemTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Scenario", "KernelBaseline")]
    public async Task SnapshotReversesOneHundredRowsWithoutRebuildingDisplays()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var owner = new UINode();
        await owner.AttachAsync(ui.Root, "Inventory");
        var vm = new CollectionVm();
        owner.SetViewModel("Player", vm);
        var target = new SerializedListView();
        target.Bind(owner);
        var ids = Enumerable.Range(1, 100).ToArray();
        void Apply(int[] ordered) => vm.Items.ApplySnapshot(ordered, row => row.Id, id => id,
            id => new ParameterVm { Id = id }, (row, id) => row.Received = id * 2);

        Apply(ids);
        ui.GetMvvm().FlushBindings();
        await ui.WhenMvvmIdleAsync();
        var original = target.Ordered.ToArray();
        var reversed = ids.Reverse().ToArray();
        for (int frame = 1; frame <= 3; frame++)
        {
            int placements = target.Placements;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Apply(frame == 2 ? ids : reversed);
            ui.GetMvvm().FlushBindings();
            var idle = ui.WhenMvvmIdleAsync();
            bool inline = idle.IsCompleted;
            await idle;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            string allocation = inline ? allocated.ToString() : "async";
            output.WriteLine($"frame={frame} placements={target.Placements - placements} bytes={allocation} us={elapsed.TotalMicroseconds:F1}");
            Assert.Equal(frame == 2 ? original : original.Reverse(), target.Ordered);
        }
        Assert.Equal(100, target.Rows.Count);
        Assert.Equal(100, target.Setups);
        Assert.All(vm.Items, row => Assert.Equal(row.Id * 2, row.Received));
    }

    [Fact]
    public async Task SnapshotMovesPendingItemAndDisposesOnlyTheRemovedLateItem()
    {
        await using var ui = new UIContext(new Host(), new Loader());
        var owner = new UINode();
        await owner.AttachAsync(ui.Root, "Shop");
        var vm = new CollectionVm();
        owner.SetViewModel("Player", vm);
        var target = new SerializedListView();
        target.Bind(owner);
        var moved = new ParameterVm { Id = 1 };
        var removed = new ParameterVm { Id = 2 };
        var ready = new ParameterVm { Id = 3 };
        var moveGate = new TaskCompletionSource<bool>();
        var removeGate = new TaskCompletionSource<bool>();
        target.Gates.Enqueue(moveGate.Task);
        target.Gates.Enqueue(removeGate.Task);
        try
        {
            vm.Items.Add(moved);
            vm.Items.Add(removed);
            vm.Items.Add(ready);
            ui.GetMvvm().FlushBindings();
            var originalDisplay = Assert.Single(target.Ordered);
            vm.Items.ApplySnapshot(new[] { 3, 1 }, row => row.Id, id => id,
                _ => throw new InvalidOperationException("Unexpected creation"), (row, id) => row.Received = id);
            ui.GetMvvm().FlushBindings();
            removeGate.SetResult(true);
            moveGate.SetResult(true);
            await ui.WhenMvvmIdleAsync();

            Assert.Equal(3, target.Rows.Count);
            Assert.Equal(NodeState.Disposed, target.Rows[1].State);
            Assert.Same(originalDisplay, target.Ordered[0]);
            Assert.Equal(new[] { ready, moved }, target.Ordered.Select(node => node.GetViewModel<ParameterVm>("Item")));
        }
        finally { moveGate.TrySetResult(true); removeGate.TrySetResult(true); }
    }
}
