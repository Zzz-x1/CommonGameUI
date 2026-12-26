using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Tests;

public sealed class KernelBaselineTests(ITestOutputHelper output)
{
    private readonly record struct Write(int Frame, string Page, string Property, bool Value, bool Changed);

    private sealed class Display(Replay replay, string page) : IUIElement
    {
        public bool Visible, Interactive;
        public int Releases;
        public Exception? ShowFailure;

        public void SetVisible(bool value)
        {
            if (value && ShowFailure != null) throw ShowFailure;
            replay.Writes.Add(new(replay.Frame, page, "visible", value, Visible != value));
            Visible = value;
        }

        public void SetInteractive(bool value)
        {
            replay.Writes.Add(new(replay.Frame, page, "input", value, Interactive != value));
            Interactive = value;
        }

        public void BringToFront() { }
        public object CaptureOrder() => 0;
        public void RestoreOrder(object order) { }

        public ValueTask DisposeAsync()
        {
            Releases++;
            return default;
        }
    }

    private sealed class Resource(Display display) : IUIResource
    {
        public IUIElement Instantiate(IUIElement? mount) => display;
        public void Dispose() { }
    }

    private sealed class Playback : IUITransition, IUITransitionRun
    {
        public readonly TaskCompletionSource Finished = new();
        public int Plays, Restores;
        public IUITransitionRun Create(TransitionContext context) => this;

        public Task PlayAsync(CancellationToken token)
        {
            Plays++;
            return Finished.Task.WaitAsync(token);
        }

        public void Restore()
        {
            Restores++;
        }
    }

    private sealed class Replay : IUIResourceLoader
    {
        public readonly List<Write> Writes = new(128);
        public readonly Dictionary<string, Display> Displays = new();
        public readonly Dictionary<string, TaskCompletionSource> Loads = new();
        public int Frame { get; private set; }

        public void Advance()
        {
            Frame++;
        }

        public async Task<IUIResource> LoadAsync(string resource, CancellationToken token)
        {
            if (Loads.TryGetValue(resource, out var pending))
                await pending.Task.WaitAsync(token);
            var display = new Display(this, resource);
            Displays.Add(resource, display);
            return new Resource(display);
        }
    }

    private Replay replay = new();

    // Use a fresh context and displays for each run so warmup cannot prime a window cache.
    private async Task ReplayTwice(Func<Task> scenario)
    {
        await scenario();
        replay = new Replay();
        output.WriteLine("Warm replay");
        await scenario();
    }

    private static async Task<T> Attach<T>(UIContext ui) where T : ContainerNode, new()
    {
        var container = new T();
        await container.AttachAsync(ui.Root, typeof(T).Name);
        return container;
    }

    private UIContext Create()
    {
        var host = new TestHost();
        return new UIContext(host, replay, host);
    }

    private async Task MeasureAsync(Func<Task> input)
    {
        replay.Writes.Clear();
        replay.Advance();
        int thread = Environment.CurrentManagedThreadId;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var operation = input();
        bool inline = operation.IsCompleted;
        await operation;
        var elapsed = Stopwatch.GetElapsedTime(start);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        string allocation = inline && thread == Environment.CurrentManagedThreadId ? allocated.ToString() : "async";
        output.WriteLine($"frame={replay.Frame} calls={replay.Writes.Count} changes={replay.Writes.Count(w => w.Changed)} bytes={allocation} us={elapsed.TotalMicroseconds:F1}");
        foreach (var write in replay.Writes.Where(w => w.Changed))
            output.WriteLine($"{write.Frame} {write.Page}.{write.Property}={write.Value}");
    }

    [Fact]
    public Task SwitchPreparedTabs()
    {
        return FrameTest.Run(() => ReplayTwice(SwitchPreparedTabsAsync));
    }

    private async Task SwitchPreparedTabsAsync()
    {
        await using var ui = Create();
        var tabs = await Attach<TabContainerNode>(ui);
        var equipment = new Display(replay, "装备");
        var materials = new Display(replay, "材料");
        var target = new CounterView();
        await tabs.BindAsync("装备", new CounterView(), equipment);
        await tabs.BindAsync("材料", target, materials);
        await tabs.SwitchAsync("装备", false);
        await MeasureAsync(() => tabs.SwitchAsync("材料", false));
        Assert.Same(target, tabs.Current);
        Assert.False(equipment.Visible || equipment.Interactive);
        Assert.True(materials.Visible && materials.Interactive);
        Assert.Empty(replay.Displays);
        Assert.Equal(4, replay.Writes.Count(w => w.Changed));
    }

    [Fact]
    public Task ReturnFromDetails()
    {
        return FrameTest.Run(() => ReplayTwice(ReturnFromDetailsAsync));
    }

    private async Task ReturnFromDetailsAsync()
    {
        await using var ui = Create();
        ui.Register(() => new CounterView(), "inventory");
        ui.Register(() => new ArgumentView(), "details");
        var stack = await Attach<StackContainerNode>(ui);
        var inventory = await stack.PushAsync<CounterView>();
        await stack.PushAsync<ArgumentView>("shield");
        await MeasureAsync(() => stack.PopAsync(false));
        Assert.Same(inventory, stack.Current);
        Assert.True(inventory.IsInteractive);
        Assert.Equal(1, inventory.Initialized);
        Assert.Equal(1, replay.Displays["details"].Releases);
    }

    [Fact]
    public Task ConfirmPurchase()
    {
        return FrameTest.Run(() => ReplayTwice(ConfirmPurchaseAsync));
    }

    private async Task ConfirmPurchaseAsync()
    {
        await using var ui = Create();
        ui.Register(() => new BoolDialog(), "confirm");
        var modal = await Attach<ModalContainerNode>(ui);
        Task<bool>? answer = null;
        await MeasureAsync(() =>
        {
            answer = modal.ShowDialogAsync<BoolDialog, bool>(playAnimation: false);
            return Task.CompletedTask;
        });
        Assert.False(answer!.IsCompleted);
        FrameTest.Tick();
        var dialog = Assert.IsType<BoolDialog>(modal.Current);
        await MeasureAsync(() =>
        {
            dialog.Complete(true);
            return answer;
        });
        Assert.True(await answer);
        Assert.Null(modal.Current);
        Assert.Equal(1, replay.Displays["confirm"].Releases);
    }

    [Fact]
    public Task ReopenCachedWindow()
    {
        return FrameTest.Run(() => ReplayTwice(ReopenCachedWindowAsync));
    }

    private async Task ReopenCachedWindowAsync()
    {
        await using var ui = Create();
        ui.Register(() => new ArgumentView(), "item", cacheMode: NodeCacheMode.KeepAlive);
        var panels = await Attach<PanelContainerNode>(ui);
        var page = await panels.OpenAsync<ArgumentView>("shield");
        var closed = page.WaitForCloseAsync();
        await MeasureAsync(() => page.CloseAsync(false).AsTask());
        await closed;
        await MeasureAsync(() => panels.OpenAsync<ArgumentView>("potion", false));
        Assert.True(panels.TryGet<ArgumentView>(out var current));
        Assert.Same(page, current);
        Assert.Equal("potion", page.Parameters);
        Assert.True(page.IsInteractive);
        Assert.Equal(0, replay.Displays["item"].Releases);
    }

    [Fact]
    public Task FailedShowPreservesPreviousTabAndOriginalError() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var tabs = await Attach<TabContainerNode>(ui);
        var equipment = new Display(replay, "装备");
        var materials = new Display(replay, "材料");
        await tabs.BindAsync("装备", new CounterView(), equipment);
        await tabs.BindAsync("材料", new CounterView(), materials);
        await tabs.SwitchAsync("装备", false);
        var failure = new IOException("show");
        materials.ShowFailure = failure;
        replay.Advance();
        var error = await Assert.ThrowsAsync<IOException>(() => tabs.SwitchAsync("材料", false));
        Assert.Same(failure, error);
        Assert.Equal("装备", tabs.CurrentName);
        Assert.True(equipment.Visible && equipment.Interactive);
        Assert.False(materials.Visible || materials.Interactive);
    });

    [Fact]
    public Task LatePlaybackAfterCancellationCannotChangeRetriedTab() => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var tabs = await Attach<TabContainerNode>(ui);
        var old = new Playback();
        var equipment = new CounterView();
        var materials = new CounterView { Transition = old };
        await tabs.BindAsync("装备", equipment, new Display(replay, "装备"));
        await tabs.BindAsync("材料", materials, new Display(replay, "材料"));
        await tabs.SwitchAsync("装备", false);
        using var cancellation = new CancellationTokenSource();
        replay.Advance();
        var switching = tabs.SwitchAsync("材料", cancellationToken: cancellation.Token);
        FrameTest.Tick();
        Assert.Equal(1, old.Plays);
        Assert.False(equipment.IsInteractive);
        replay.Advance();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => switching);
        Assert.Same(equipment, tabs.Current);
        Assert.True(equipment.IsInteractive);
        replay.Advance();
        await tabs.SwitchAsync("材料", false);
        int writes = replay.Writes.Count;
        replay.Advance();
        old.Finished.SetResult();
        Assert.Equal(writes, replay.Writes.Count);
        Assert.Same(materials, tabs.Current);
        Assert.True(materials.IsInteractive);
        Assert.Equal(1, old.Restores);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task IndependentLoadsAndTransitionsCanFinishInEitherOrder(bool leftFirst) => FrameTest.Run(async () =>
    {
        await using var ui = Create();
        var left = await Attach<PanelContainerNode>(ui);
        var right = await Attach<StackContainerNode>(ui);
        var a = new Playback();
        var b = new Playback();
        ui.Register(() => new CounterView { Transition = a }, "left");
        ui.Register(() => new ArgumentView { Transition = b }, "right");
        replay.Loads["left"] = new();
        replay.Loads["right"] = new();
        var opening = left.OpenAsync<CounterView>();
        var pushing = right.PushAsync<ArgumentView>("shield");
        Assert.Empty(replay.Writes);
        replay.Advance();
        replay.Loads[leftFirst ? "left" : "right"].SetResult();
        FrameTest.Tick();
        Assert.Equal(1, (leftFirst ? a : b).Plays);
        Assert.All(replay.Writes, w => Assert.Equal(leftFirst ? "left" : "right", w.Page));
        replay.Advance();
        replay.Loads[leftFirst ? "right" : "left"].SetResult();
        Assert.False(opening.IsCompleted || pushing.IsCompleted);
        replay.Advance();
        (leftFirst ? b : a).Finished.SetResult();
        await (leftFirst ? (Task)pushing : opening);
        Assert.Equal(!leftFirst, opening.IsCompletedSuccessfully);
        Assert.Equal(leftFirst, pushing.IsCompletedSuccessfully);
        replay.Advance();
        (leftFirst ? a : b).Finished.SetResult();
        Assert.True((await opening).IsInteractive && (await pushing).IsInteractive);
        Assert.Equal(1, a.Restores);
        Assert.Equal(1, b.Restores);
        Assert.Equal(new[] { 3, 4 }, replay.Writes.Where(w => w.Property == "input" && w.Value && w.Changed).Select(w => w.Frame));
    });
}
