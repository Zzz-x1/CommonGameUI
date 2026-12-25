using UIFramework.Tests;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public sealed class TypedInputTests : IUIResourceLoader
{
    [ViewModel]
    public sealed class QuoteVm
    {
        public int Reads;
        [FieldNotify] public int Price => ++Reads;
    }

    private sealed class Picker
    {
        internal Action<int>? Edit;
        internal readonly List<int> Displays = new();

        internal static Action Subscribe(Picker control, Action<int> edit)
        {
            control.Edit = edit;
            edit(-1);
            return () => control.Edit = null;
        }

        internal static void Apply(Picker control, int value)
        {
            control.Displays.Add(value);
            control.Edit?.Invoke(value);
        }
    }

    public Task<IUIResource> LoadAsync(string path, CancellationToken token)
    {
        throw new NotSupportedException();
    }

    [Fact]
    public async Task GeneratedSetterEchoesCorrectionsWithoutWritingAgain()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var picker = new Picker();
        var selected = new BindingSource<PlayerVm>();
        var binding = page.GetBinder().TwoWay(picker, selected.AsSource().Selected.Amount.WhenNull(0),
            Picker.Apply, Picker.Subscribe);
        Assert.Null(picker.Edit);
        var vm = new PlayerVm { Amount = 5 };
        selected.Value = new PlayerVm { Selected = vm };
        Assert.Equal(1, vm.SetterCalls);
        picker.Edit!(120);
        picker.Edit!(120);
        Assert.Equal(new[] { 5, 100, 100 }, picker.Displays);
        Assert.Equal(3, vm.SetterCalls);
        var stale = picker.Edit;
        binding.Dispose();
        Assert.Null(picker.Edit);
        stale!(30);
        Assert.Equal(100, vm.Amount);
    }

    [Fact]
    public async Task ReadOnlyArgumentAndPrivateSetterRejectedBeforeSubscribing()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop");
        var picker = new Picker();
        var bind = page.GetBinder();
        Assert.Throws<InvalidOperationException>(() => bind.TwoWay(picker,
            new OfferView().ArgsSource().ItemId, Picker.Apply, Picker.Subscribe));
        Assert.Throws<InvalidOperationException>(() => bind.TwoWay(picker,
            new PlayerVm().AsSource().SetterCalls, Picker.Apply, Picker.Subscribe));
        Assert.Null(picker.Edit);
        Assert.Empty(picker.Displays);
    }

    [Fact]
    public async Task RangeCommitResolvesOwnersInOrderAndDisplaysOnlyFinalValues()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Range", initiallyVisible: true);
        var bind = page.GetBinder();
        var lower = new PlayerVm { Gold = 1 };
        var upper = new PlayerVm { Gold = 8 };
        var range = new List<(int, int)>();
        var seen = new List<(int, int)>();
        Action<string>? edit = null;
        bind.Apply(seen, lower.AsSource().Gold, upper.AsSource().Gold,
            static (target, a, b) => target.Add((a, b)), BindingUpdateTiming.Immediate);
        bind.TwoWay(range, lower.AsSource().Gold, upper.AsSource().Gold,
            static (target, a, b) => target.Add((a, b)),
            (List<(int, int)> _, Action<string> listener) =>
            {
                edit = listener;
                return () => edit = null;
            },
            static (a, b, value) =>
            {
                a.Gold = int.Parse(value);
                b.Gold = a.Gold * 2;
            });
        edit!("10");
        Assert.Equal(new[] { (1, 8), (10, 20) }, range);
        Assert.Equal(range, seen);
    }

    [Fact]
    public async Task CommitUsesLatestPathAndCanDisposeItselfBeforeEcho()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var picker = new Picker();
        var old = new PlayerVm();
        var selected = new BindingSource<PlayerVm> { Value = old };
        var current = new PlayerVm();
        var a = new PlayerVm();
        var b = new PlayerVm();
        IDisposable? binding = null;
        binding = page.GetBinder().TwoWay(picker, a.AsSource().Gold, b.AsSource().Gold, selected.AsSource().Gold,
            static (target, i, j, k) => Picker.Apply(target, i + j + k),
            Picker.Subscribe, (PlayerVm x, PlayerVm y, PlayerVm z, int edit) =>
            {
                x.Gold = edit;
                y.Gold = edit + 1;
                z.Gold = edit + 2;
                binding!.Dispose();
            }, BindingUpdateTiming.EndOfFrame);
        selected.Value = current;
        picker.Edit!(42);
        ui.GetMvvm().FlushBindings();
        Assert.Equal((42, 43, 44, 0), (a.Gold, b.Gold, current.Gold, old.Gold));
        Assert.Null(picker.Edit);
        Assert.Single(picker.Displays);
    }

    [Fact]
    public async Task WriteFailureWinsOverEchoFailureAndOtherTargetsStillRefresh()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var picker = new Picker();
        var vm = new PlayerVm();
        var writes = new List<int>();
        var failure = new IOException("write");
        var echo = new IOException("echo");
        page.GetBinder().TwoWay(picker, vm.AsSource().Gold,
            (_, value) => { if (value != 0) throw echo; }, Picker.Subscribe,
            (PlayerVm owner, int value) =>
            {
                owner.Gold = value;
                throw failure;
            });
        page.GetBinder().Apply(writes, vm.AsSource().Gold, static (list, n) => list.Add(n),
            BindingUpdateTiming.Immediate);
        Assert.Same(failure, Assert.Throws<IOException>(() => picker.Edit!(4)));
        Assert.Equal(new[] { 0, 4 }, writes);
        Assert.Contains(echo, host.Errors);
        Assert.Same(echo, Assert.Single(UIFailure.GetSecondaryExceptions(failure)));
    }

    [Fact]
    public async Task DeferredReplacementDoesNotAllocateNewSubscriberSnapshots()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop");
        var a = new PlayerVm();
        var b = new PlayerVm();
        var selected = new BindingSource<PlayerVm> { Value = a };
        var picker = new Picker();
        var source = selected.AsSource().Gold;
        var bind = page.GetBinder();
        bind.TwoWay(picker, source, Picker.Apply, Picker.Subscribe, BindingUpdateTiming.EndOfFrame);
        bind.Apply(picker, source, static (_, _) => { });
        selected.Value = b;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++)
            selected.Value = i % 2 == 0 ? a : b;
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        ui.GetMvvm().FlushBindings();
        Assert.Equal(2, picker.Displays.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArgumentEditsWaitForCommitOrRollback(bool rollback)
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer");
        var old = new PlayerVm { Gold = 3 };
        var next = new PlayerVm { Gold = 7 };
        var open = panel.OpenAsync(offer, new OfferArgs(old, next, 1));
        host.Tick();
        var view = open.GetResult().View;
        var picker = new Picker();
        view.GetBinder().TwoWay(picker, view.ArgsSource().Player.Gold, Picker.Apply, Picker.Subscribe);
        var gate = new TaskCompletionSource<int>();
        view.Pending = gate.Task;
        var update = panel.OpenAsync(offer, new OfferArgs(next, old, 2));
        host.Tick();
        Assert.Same(next, view.Parameters.Player);
        Assert.False(view.IsInteractive);
        picker.Edit!(4);
        Assert.Equal(3, old.Gold);
        Assert.Equal(7, next.Gold);
        Assert.Equal(3, Assert.Single(picker.Displays));
        if (rollback) gate.SetException(new IOException());
        else gate.SetResult(1);
        host.Tick();
        if (rollback) Assert.Throws<IOException>(() => update.GetResult());
        else update.GetResult();
        Assert.Same(rollback ? old : next, view.Parameters.Player);
        Assert.True(view.IsInteractive);
        ui.GetMvvm().FlushBindings();
        picker.Edit!(8);
        Assert.Equal(rollback ? (8, 7) : (3, 8), (old.Gold, next.Gold));
        Assert.Equal(rollback ? new[] { 3, 8 } : new[] { 3, 7, 8 }, picker.Displays);
    }

    [Fact]
    public async Task StaleInputCannotWriteToReopenedWindow()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, new TypedSourceTests.Loader(), host);
        var panel = new PanelContainerNode();
        await panel.AttachAsync(ui.Root, "Shop");
        var offer = new Window<OfferView, OfferArgs>("Offer", cacheMode: NodeCacheMode.KeepAlive);
        var old = new PlayerVm { Gold = 3 };
        var open = panel.OpenAsync(offer, new OfferArgs(old, old, 1));
        host.Tick();
        var window = open.GetResult();
        var picker = new Picker();
        var view = window.View;
        view.GetBinder().TwoWay(picker, view.ArgsSource().Player.Gold, Picker.Apply, Picker.Subscribe);
        var stale = picker.Edit!;
        var hide = panel.HideAsync(window);
        host.Tick();
        hide.GetResult();
        stale(42);
        Assert.Equal(3, old.Gold);
        var close = panel.CloseAsync(window);
        host.Tick();
        close.GetResult();
        Assert.Null(picker.Edit);
        var next = new PlayerVm { Gold = 7 };
        var reopen = panel.OpenAsync(offer, new OfferArgs(next, next, 2));
        host.Tick();
        Assert.Same(view, reopen.GetResult().View);
        stale(100);
        Assert.Equal(7, next.Gold);
        picker.Edit!(10);
        Assert.Equal(10, next.Gold);
        Assert.Equal(new[] { 3, 7, 10 }, picker.Displays);
    }

    [Fact]
    public async Task RepeatedLeafIsReadOncePerBindingAndPerRefresh()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var vm = new QuoteVm();
        var source = vm.AsSource().Price;
        var picker = new Picker();
        var bind = page.GetBinder();
        bind.Apply(picker, source, source, static (target, a, b) => target.Displays.Add(a + b));
        bind.TwoWay(picker, source, vm.AsSource().Price, source,
            static (target, a, b, c) => target.Displays.Add(a + b + c),
            Picker.Subscribe, static (QuoteVm a, QuoteVm b, QuoteVm c, int edit) => { });
        picker.Edit!(1);
        Assert.Equal(new[] { 2, 6, 9 }, picker.Displays);
        Assert.Equal(3, vm.Reads);
    }

    [Fact]
    public async Task ThrowingGeneratedSetterRefreshesAllObserversBeforeReturning()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var picker = new Picker();
        var vm = new IndexedNotificationTests.BaseVm { Fault = new IOException("setter") };
        var value = vm.AsSource().Value;
        var writes = new List<int>();
        var bind = page.GetBinder();
        bind.TwoWay(picker, value, Picker.Apply, Picker.Subscribe);
        bind.Apply(writes, value, static (list, n) => list.Add(n), BindingUpdateTiming.Immediate);
        Assert.Same(vm.Fault, Assert.Throws<IOException>(() => picker.Edit!(42)));
        Assert.Equal(new[] { 0, 42 }, picker.Displays);
        Assert.Equal(picker.Displays, writes);
    }

    [Fact]
    public async Task RepeatedTypedInputAllocatesNothingAfterWarmup()
    {
        var host = new ManualHost();
        await using var ui = new UIContext(host, this, host);
        var page = new UINode();
        await page.AttachAsync(ui.Root, "Shop", initiallyVisible: true);
        var picker = new Picker();
        picker.Displays.Capacity = 512;
        var vm = new PlayerVm();
        page.GetBinder().TwoWay(picker, vm.AsSource().Gold, Picker.Apply, Picker.Subscribe);
        picker.Edit!(1);
        picker.Edit!(2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 3; i < 503; i++)
            picker.Edit!(i);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(503, picker.Displays.Count);
        Assert.Equal(0, allocated);
    }
}
