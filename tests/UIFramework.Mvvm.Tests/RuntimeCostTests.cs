using UIFramework.Tests;
using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Mvvm.Tests;

public sealed class RuntimeCostTests(ITestOutputHelper output)
{
    private sealed class Control
    {
        internal int Writes;
        internal Action<int>? Edit;

        internal static void Apply(Control control, int value)
        {
            control.Writes++;
        }

        internal static Action Connect(Control control, Action<int> edit)
        {
            control.Edit = edit;
            return () => control.Edit = null;
        }
    }

    [Fact]
    public async Task TypedSparseDispatchEditsIdleAndReconnectHaveBoundedRetention()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var node = new UINode();
        await node.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var runtime = ui.GetMvvm();
        var driver = new MvvmFrameDriver();
        driver.Attach(runtime);
        var bind = node.GetBinder();
        var player = new PlayerVm();
        var other = new PlayerVm();
        var source = player.AsSource();
        var label = new Control();
        var idle = new Control();
        var picker = new Control();
        var selection = new BindingSource<PlayerVm> { Value = player };
        var detail = new Control();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++)
            bind.Apply(idle, source.Amount, Control.Apply);
        bind.Apply(label, source.Gold, Control.Apply);
        bind.TwoWay(picker, source.Gold, Control.Apply, Control.Connect);
        bind.Apply(detail, selection.AsSource().Amount, Control.Apply);
        output.WriteLine($"Setup 1027 bindings including capacity growth {GC.GetAllocatedBytesForCurrentThread() - before} B");
        Assert.Equal(1027, runtime.SubscriptionCount);
        const int count = 1000;
        for (int pass = 0; pass < 2; pass++)
        {
            int writes = label.Writes;
            int edits = picker.Writes;
            int switches = detail.Writes;
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
                driver.Tick();
            long empty = GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
            {
                player.Gold++;
                driver.Tick();
            }
            long sparse = GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
                picker.Edit!(player.Gold + 1);
            driver.Tick();
            long input = GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
            {
                selection.Value = i % 2 == 0 ? other : player;
                driver.Tick();
            }
            long churn = GC.GetAllocatedBytesForCurrentThread() - before;
            using var anchor = bind.Apply(idle, other.AsSource().Gold, Control.Apply);
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
            {
                selection.Value = i % 2 == 0 ? other : player;
                driver.Tick();
            }
            long retained = GC.GetAllocatedBytesForCurrentThread() - before;
            anchor.Dispose();
            output.WriteLine($"Pass {pass} per 1000 in bytes idle {empty}, sparse {sparse}, edit {input}, first/last {churn}, already observed {retained}");
            Assert.Equal(1025 + pass, idle.Writes);
            Assert.Equal(count + 1, label.Writes - writes);
            Assert.Equal(count * 2, picker.Writes - edits);
            Assert.Equal(count * 2, detail.Writes - switches);
            Assert.Equal(1027, runtime.SubscriptionCount);
            if (pass == 1) Assert.Equal((0L, 0L, 0L, 0L), (empty, sparse, input, retained));
        }
        await node.DisposeAsync();
        Assert.Equal(0, runtime.SubscriptionCount);
    }
}
