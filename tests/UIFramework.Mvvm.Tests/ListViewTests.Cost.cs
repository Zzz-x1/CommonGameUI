using System.Diagnostics;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed partial class ListViewTests
{
    [Fact]
    public async Task HiddenAndVisibleEditsReadOnlyTheCoalescedRangeAtFlush()
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        var runtime = ui.GetMvvm();
        var view = new View();
        var data = Data(10000);
        int reads = 0;
        using var binding = page.GetBinder().Items(view, data.AsSource().Items, item =>
        {
            reads++;
            return item.Id;
        }, view.Configure);
        Assert.Equal(data.Items.Count, reads);
        reads = 0;
        data.Items[0] = new Item { Id = 10000 };
        data.Items.Move(1, 2);
        Assert.Equal(0, reads);
        runtime.FlushBindings();
        Assert.Equal(3, reads);
        Assert.Equal(10, view.Get(2).Y);

        await Advance(ui, page.HideAsync().AsTask());
        reads = 0;
        data.Items.Move(2, 1);
        runtime.FlushBindings();
        data.Items[1] = new Item { Id = 1, Count = 55 };
        runtime.FlushBindings();
        Assert.Equal(0, reads);
        await Advance(ui, page.ShowAsync().AsTask());
        runtime.FlushBindings();
        Assert.Equal(2, reads);
        Assert.Equal(55, view.Get(1).Count);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(10000)]
    public async Task OnlyBufferedItemsAreLiveAndIdleFramesDoNotAllocate(int count)
    {
        await using var ui = Context();
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Inventory", initiallyVisible: true);
        var runtime = ui.GetMvvm();
        var driver = new MvvmFrameDriver();
        driver.Attach(runtime);
        var view = new View { ViewportSize = 200, Offset = 100, Layout = new(100, 10, buffer: 2) };
        long before = GC.GetAllocatedBytesForCurrentThread();
        var catalog = Data(count);
        long data = GC.GetAllocatedBytesForCurrentThread() - before;
        var index = new ListIndex<Item, int>(static item => item.Id);
        before = GC.GetAllocatedBytesForCurrentThread();
        index.Reset(catalog.Items);
        long firstIndex = GC.GetAllocatedBytesForCurrentThread() - before;
        index.Reset(catalog.Items);
        long both = GC.GetAllocatedBytesForCurrentThread() - before;
        index.Clear();
        before = GC.GetAllocatedBytesForCurrentThread();
        var binding = view.Bind(page, catalog);
        long setup = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"N={count} data={data} index={firstIndex} both={both} binding+index={setup} bytes");
        var label = view.Get(10);
        var baseline = label.Writes;
        for (int pass = 0; pass < 2; pass++)
        {
            Measure("idle", driver.Tick, 1000, pass == 1);
            Measure("sparse", () =>
            {
                catalog.Items[10].Count++;
                catalog.Items[count - 1].Count++;
                driver.Tick();
            }, 1000, pass == 1);
            int step = 0;
            Measure("scroll", () =>
            {
                view.Offset = ++step % 2 == 0 ? 100 : 110;
                view.State.Invalidate();
                driver.Tick();
            }, 1000, pass == 1);
            Measure("move", () =>
            {
                catalog.Items.Move(count - 1, count - 2);
                driver.Tick();
            }, 20, false);
            Assert.Equal(24, view.Created);
            Assert.Equal(24, view.Setup);
            Assert.Equal(25, runtime.SubscriptionCount);
            Assert.Equal(24, page.Children.Count);
            Assert.Equal(baseline + 1000 * (pass + 1), label.Writes);
        }
        // Keep just the two boundary VMs observed to isolate first/last observer costs.
        using (page.GetBinder().Apply(label, catalog.Items[8].AsSource().Count, static (_, _) => { }))
        using (page.GetBinder().Apply(label, catalog.Items[32].AsSource().Count, static (_, _) => { }))
        {
            int step = 0;
            Measure("scroll-observed", () =>
            {
                view.Offset = ++step % 2 == 0 ? 100 : 110;
                view.State.Invalidate();
                driver.Tick();
            }, 1000, false);
        }
        binding.Dispose();
        Assert.Equal(0, runtime.SubscriptionCount);
        Assert.Empty(page.Children);
    }

    private void Measure(string name, Action work, int iterations, bool allocationFree)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
            work();
        long elapsed = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"{name} x{iterations} {elapsed * 1e6 / Stopwatch.Frequency / iterations:N3} us/op {bytes} bytes total");
        if (allocationFree) Assert.Equal(0, bytes);
    }
}
