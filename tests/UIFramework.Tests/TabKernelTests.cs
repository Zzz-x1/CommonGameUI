using Xunit;
using Xunit.Abstractions;

namespace UIFramework.Tests;

public sealed class TabKernelTests(ITestOutputHelper output)
{
    private sealed class Display : IUIElement
    {
        internal bool Visible, Input;
        internal int Calls, Changes;
        internal Action<bool, bool>? Write;

        public void SetVisible(bool value)
        {
            Calls++;
            if (Visible != value) Changes++;
            Visible = value;
            Write?.Invoke(false, value);
        }

        public void SetInteractive(bool value)
        {
            Calls++;
            if (Input != value) Changes++;
            Input = value;
            Write?.Invoke(true, value);
        }

        public void BringToFront()
        {
        }

        public object CaptureOrder()
        {
            return 0;
        }

        public void RestoreOrder(object order)
        {
        }

        public ValueTask DisposeAsync()
        {
            return default;
        }
    }

    private sealed class Page : UINode, IUINode
    {
        internal int Reads;
        UINode IUINode.Node
        {
            get
            {
                Reads++;
                return this;
            }
        }


        internal Action? Enter, Exit, Activate;
        protected override void OnEntered(LifecycleContext context)
        {
            Enter?.Invoke();
        }

        protected override void OnExited(LifecycleContext context)
        {
            Exit?.Invoke();
        }

        protected override void OnActivated(StateChangeContext context)
        {
            Activate?.Invoke();
        }
    }

    private sealed class Handler(Action action) : NodeLifecycle
    {
        public override void Entered(LifecycleContext context)
        {
            action();
        }
    }

    private sealed class HeldPosts : SynchronizationContext
    {
        internal int Posts;
        public override void Post(SendOrPostCallback d, object? state)
        {
            Posts++;
        }
    }

    private sealed class Pair
    {
        internal readonly TabContainerNode Tabs = new();
        internal readonly Page Old = new(), Target = new();
        internal readonly Display A = new(), B = new();
    }

    private sealed class ManualHost : IUIHost, ITabCancellationHost, IUILog
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _signals = new();
        internal readonly int ThreadId = Environment.CurrentManagedThreadId;

        internal readonly List<Exception> Errors = new();
        internal Action? Reported;

        public void Exception(Exception error, string context)
        {
            VerifyAccess();
            Errors.Add(error);
            Reported?.Invoke();
        }

        public void Error(string message)
        {
            VerifyAccess();
            throw new InvalidOperationException(message);
        }

        public void VerifyAccess()
        {
            if (Environment.CurrentManagedThreadId != ThreadId)
                throw new InvalidOperationException("Outside the host UI thread.");
        }

        public CancellationTokenRegistration RegisterCancellation(CancellationToken token, Action wake)
        {
            VerifyAccess();
            return token.Register(() => Post(wake));
        }

        internal void Post(Action signal)
        {
            _signals.Enqueue(signal);
        }

        internal int Pump()
        {
            VerifyAccess();
            int count = 0;
            while (_signals.TryDequeue(out var signal))
            {
                signal();
                count++;
            }
            return count;
        }

        public object? CaptureFocus()
        {
            return null;
        }

        public bool ContainsFocus(IUIElement scope, object target)
        {
            return false;
        }

        public bool TryFocus(IUIElement? scope, object? target)
        {
            return false;
        }

        public void ClearFocus()
        {
        }
    }

    private readonly ManualHost adapter = new();

    private UIContext Create()
    {
        return new UIContext(adapter, new TestHost(), adapter);
    }

    private static async Task<Pair> Bind(UIContext ui, string first = "Equipment", string next = "Materials",
        params Action[] handlers)
    {
        var pair = new Pair();
        foreach (var action in handlers)
            pair.Target.AddLifecycle(new Handler(action));
        await pair.Tabs.AttachAsync(ui.Root, first);
        await pair.Tabs.BindAsync(first, pair.Old, pair.A);
        await pair.Tabs.BindAsync(next, pair.Target, pair.B);
        await pair.Tabs.SwitchAsync(first, false);
        pair.Old.Reads = pair.Target.Reads = 0;
        pair.A.Calls = pair.A.Changes = pair.B.Calls = pair.B.Changes = 0;
        return pair;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishTogetherInAcceptanceOrder(bool reversed)
    {
        await using var ui = Create();
        var k = ui.Kernel;
        var trace = new List<string>();
        var viewError = new Exception();
        var handlerError = new Exception();
        var a = await Bind(ui, "Equipment", "Materials", () => throw handlerError, () => trace.Add("handler"));
        var b = await Bind(ui, "Audio", "Graphics");
        TabKernel.Receipt left = default, right = default;
        UIOperation? follow = null;
        a.Old.Exit = () => trace.Add($"exit {a.Tabs.CurrentName} {b.Tabs.CurrentName} {b.Target.IsInteractive}");
        a.Target.Activate = () => trace.Add("active");
        a.Target.Enter = () =>
        {
            trace.Add("enter");
            follow = k.SwitchAsync(b.Tabs, "Audio");
            throw viewError;
        };
        b.Old.Exit = () => trace.Add("exit audio");
        b.Target.Enter = () => trace.Add($"enter {b.Tabs.CurrentName} {b.B.Input}");
        var first = k.SwitchAsync(a.Tabs, "Materials", prepare: r => left = r);
        var second = k.SwitchAsync(b.Tabs, "Graphics", prepare: r => right = r);
        Assert.False(a.A.Input || b.A.Input || a.Old.IsInteractive || b.Old.IsInteractive);
        Assert.Same(a.Old, a.Tabs.Current);
        Assert.Same(b.Old, b.Tabs.Current);
        b.B.Write = (input, value) =>
        {
            if (input && value) trace.Add($"write {a.Tabs.CurrentName} {b.Tabs.CurrentName} {a.Old.IsVisible}");
        };
        (reversed ? right : left).Complete();
        (reversed ? left : right).Complete();
        async Task Observe(UIOperation result)
        {
            await result;
            trace.Add($"resume {first.IsCompleted} {second.IsCompleted}");
        }
        var one = Observe(first);
        var two = Observe(second);
        k.Advance(() => trace.Add("refresh"));
        Assert.Equal(new[] { "write Equipment Audio True", "active", "exit Materials Graphics True", "enter", "handler",
            "exit audio", "enter Graphics False", "resume True True", "resume True True", "refresh" }, trace);
        Assert.Equal(new[] { viewError, handlerError }, adapter.Errors);
        Assert.False(follow!.IsCompleted);
        k.Advance();
        Assert.Same(b.Old, b.Tabs.Current);
        await follow;
        await one;
        await two;
    }

    [Fact]
    public async Task RollbackIncludesThrowingSetterAndDeliversAfterIndividualCleanup()
    {
        await using var ui = Create();
        var k = ui.Kernel;
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        var trace = new List<string>();
        var error = new Exception();
        var secondary = new Exception();
        TabKernel.Receipt cleanup = default;
        a.Target.Enter = b.Target.Enter = () => trace.Add("unexpected");
        var left = k.SwitchAsync(a.Tabs, "Materials");
        var right = k.SwitchAsync(b.Tabs, "Graphics", cleanup: r => cleanup = r);
        a.A.Write = (input, value) => trace.Add($"A{input}{value}");
        a.B.Write = (input, value) => trace.Add($"B{input}{value}");
        b.A.Write = (input, value) => trace.Add($"C{input}{value}");
        b.B.Write = (input, value) =>
        {
            trace.Add($"D{input}{value}");
            if (input && value) throw error;
        };
        var frames = new List<int>();
        int frame = 10;
        async Task<Exception?> Read(UIOperation result)
        {
            try { await result; }
            catch (Exception ex)
            {
                frames.Add(frame);
                return ex;
            }
            return null;
        }
        var one = Read(left);
        var two = Read(right);
        void Refresh()
        {
            frames.Add(-frame++);
        }
        k.Advance(Refresh);
        Assert.Equal(new[] { "AFalseFalse", "BFalseTrue", "BTrueTrue", "CFalseFalse", "DFalseTrue", "DTrueTrue",
            "DTrueFalse", "DFalseFalse", "CFalseTrue", "BTrueFalse", "BFalseFalse", "AFalseTrue", "ATrueTrue", "CTrueTrue" }, trace);
        Assert.Same(a.Old, a.Tabs.Current);
        Assert.Same(b.Old, b.Tabs.Current);
        Assert.True(a.A.Visible && b.A.Visible && a.A.Input && b.A.Input);
        Assert.False(a.B.Visible || b.B.Visible || a.B.Input || b.B.Input);
        Assert.False(right.IsCompleted);
        Assert.Same(error, await one);
        Assert.Contains("SetInteractive", error.StackTrace);
        var retry = k.SwitchAsync(a.Tabs, "Materials");
        k.Advance(Refresh);
        await retry;
        cleanup.Complete(secondary);
        k.Advance(Refresh);
        Assert.Same(error, await two);
        Assert.Same(error, await Assert.ThrowsAsync<Exception>(async () => await left));
        Assert.Equal(new[] { 10, -10, -11, 12, -12 }, frames);
        Assert.Equal(new[] { error, secondary }, adapter.Errors);
        Assert.Same(secondary, Assert.Single(UIFailure.GetSecondaryExceptions(error)));
    }

    [Fact]
    public async Task FailedRestoreStopsOnlyOneContextAndStillCleansUp()
    {
        await using var ui = Create();
        await using var other = Create();
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        var c = await Bind(other);
        var primary = new Exception();
        var restore = new Exception();
        var cleaned = 0;
        a.B.Write = (input, value) =>
        {
            if (!input) throw value ? primary : restore;
        };
        var failed = ui.Kernel.SwitchAsync(a.Tabs, "Materials", cleanup: _ =>
        {
            cleaned++;
            throw new FormatException();
        });
        var pending = ui.Kernel.SwitchAsync(b.Tabs, "Graphics", prepare: _ => { });
        var good = other.Kernel.SwitchAsync(c.Tabs, "Materials");
        ui.Kernel.Advance();
        other.Kernel.Advance();
        Assert.True(pending.IsCompleted);
        Assert.Same(primary, await Assert.ThrowsAsync<Exception>(async () => await failed));
        Assert.Same(primary, await Assert.ThrowsAsync<Exception>(async () => await pending));
        Assert.Contains(restore, UIFailure.GetSecondaryExceptions(primary));
        Assert.Equal(1, cleaned);
        Assert.Throws<InvalidOperationException>(() => { ui.Kernel.SwitchAsync(a.Tabs, "Materials"); });
        await good;
        Assert.True(c.B.Input);
        a.B.Write = null;
    }

    [Fact]
    public async Task CancellationAndReceiptsRespectBothCutoffs()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        var k = ui.Kernel;
        using var before = new CancellationTokenSource();
        TabKernel.Receipt stale = default, current = default, cleanup = default;
        var cancelled = k.SwitchAsync(a.Tabs, "Materials", before.Token, r => stale = r);
        var independent = k.SwitchAsync(b.Tabs, "Graphics");
        before.Cancel();
        Assert.Equal(1, adapter.Pump());
        k.Advance();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await cancelled);
        await independent;
        Assert.True(a.A.Input && b.B.Input);
        // Reuse both slots. A receipt arriving inside a write misses this frame's collection.
        using var after = new CancellationTokenSource();
        var waiting = k.SwitchAsync(a.Tabs, "Materials", prepare: r => current = r, cleanup: r => cleanup = r);
        var ready = k.SwitchAsync(b.Tabs, "Audio");
        stale.Complete();
        b.A.Write = (_, _) => current.Complete();
        k.Advance();
        await ready;
        Assert.Same(a.Old, a.Tabs.Current);
        var later = k.SwitchAsync(b.Tabs, "Graphics", after.Token);
        a.B.Write = (_, _) => after.Cancel();
        k.Advance();
        a.B.Write = b.A.Write = null;
        await later;
        Assert.True(a.B.Input && b.B.Input);
        current.Complete(new Exception());
        k.Advance();
        Assert.False(waiting.IsCompleted);
        cleanup.Complete();
        k.Advance();
        await waiting;
        Assert.Empty(adapter.Errors);
    }

    [Fact]
    public async Task RepeatWaitersBypassPostsAndResumeBeforeRefresh()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var k = ui.Kernel;
        var first = k.SwitchAsync(a.Tabs, "Materials");
        var saved = first;
        var trace = new List<string>();
        UIOperation? second = null;
        async Task Read(bool request)
        {
            await saved;
            trace.Add("wait");
            if (request) second = k.SwitchAsync(a.Tabs, "Equipment");
        }
        var held = new HeldPosts();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(held);
            var left = Read(true);
            var right = Read(false);
            k.Advance(() => trace.Add("refresh"));
            Assert.True(left.IsCompletedSuccessfully && right.IsCompletedSuccessfully);
            Assert.False(second!.IsCompleted);
            Assert.Same(a.Target, a.Tabs.Current);
            Assert.False(a.B.Input);
            await saved;
            k.Advance();
            await second;
            await saved;
            Assert.Equal(0, held.Posts);
            Assert.Equal(new[] { "wait", "wait", "refresh" }, trace);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    [Fact]
    public async Task FifoReleasesBeforeCleanupAndRevalidatesTargetLifetime()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var k = ui.Kernel;
        TabKernel.Receipt finish = default;
        var first = k.SwitchAsync(a.Tabs, "Materials", cleanup: r => finish = r);
        var second = k.SwitchAsync(a.Tabs, "Equipment");
        k.Advance();
        Assert.Same(a.Target, a.Tabs.Current);
        Assert.False(a.B.Input || second.IsCompleted);
        k.Advance();
        await second;
        Assert.True(a.A.Input);
        Assert.False(first.IsCompleted);
        finish.Complete();
        var invalid = k.SwitchAsync(a.Tabs, "Materials", prepare: _ => { });
        await a.Target.DisposeAsync();
        k.Advance();
        await first;
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await invalid);
        Assert.True(a.A.Input);
    }

    [Fact]
    public async Task WriteFollowUpWaitsForNextFrameAndCleanupFailureDoesNotUndoPublication()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var k = ui.Kernel;
        var error = new Exception();
        UIOperation? follow = null;
        a.B.Write = (input, enabled) =>
        {
            if (input && enabled) follow = k.SwitchAsync(a.Tabs, "Equipment");
        };
        var first = k.SwitchAsync(a.Tabs, "Materials", cleanup: _ => throw error);
        k.Advance();
        Assert.Same(error, await Assert.ThrowsAsync<Exception>(async () => await first));
        Assert.Same(error, Assert.Single(adapter.Errors));
        Assert.Same(a.Target, a.Tabs.Current);
        Assert.False(a.B.Input || a.Target.IsInteractive || follow!.IsCompleted);
        k.Advance();
        await follow;
        Assert.Same(a.Old, a.Tabs.Current);
        Assert.True(a.A.Input);
    }

    [Fact]
    public async Task PreparationFailureDoesNotJoinReadyBatch()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        var error = new Exception();
        var failed = ui.Kernel.SwitchAsync(a.Tabs, "Materials", prepare: r => r.Complete(error));
        var good = ui.Kernel.SwitchAsync(b.Tabs, "Graphics");
        ui.Kernel.Advance();
        Assert.Same(error, await Assert.ThrowsAsync<Exception>(async () => await failed));
        await good;
        Assert.True(a.A.Input && b.B.Input);
        Assert.Equal(0, a.B.Calls);
        Assert.Same(error, Assert.Single(adapter.Errors));
    }

    private static void Worker(Action action)
    {
        Exception? failure = null;
        var worker = new Thread(() => failure = Record.Exception(action));
        worker.Start();
        worker.Join();
        Assert.Null(failure);
    }

    [Fact]
    public async Task WrongThreadFailsBeforeAccessEvenAfterDelivery()
    {
        await using var ui = Create();
        var pair = await Bind(ui);
        var k = ui.Kernel;
        var tabs = pair.Tabs;
        int calls = 0;
        void Touch()
        {
            calls++;
        }

        Worker(() =>
        {
            Assert.Throws<InvalidOperationException>(() => { _ = ui.Kernel; });
            Assert.Throws<InvalidOperationException>(() => { _ = ui.Root; });
            Assert.Throws<InvalidOperationException>(() => { _ = ui.InputOwner; });
            Assert.Throws<InvalidOperationException>(() => { _ = tabs.CurrentName; });
            Assert.Throws<InvalidOperationException>(() => { _ = tabs.Current; });
            Assert.Throws<InvalidOperationException>(() => { _ = tabs.Items; });
            Assert.Throws<InvalidOperationException>(() => { _ = pair.Old.IsInteractive; });
            Assert.Throws<InvalidOperationException>(() => { _ = pair.Target.State; });
            Assert.Throws<InvalidOperationException>(() => { _ = pair.Target.IsVisible; });
            Assert.Throws<InvalidOperationException>(() => { _ = tabs.SwitchAsync("Materials"); });
            Assert.Throws<InvalidOperationException>(() => { _ = k.SwitchAsync(tabs, "Materials", prepare: _ => Touch()); });
            Assert.Throws<InvalidOperationException>(() => { _ = tabs.DisposeAsync(); });
            Assert.Throws<InvalidOperationException>(() => { _ = ui.DisposeAsync(); });
        });
        Assert.True(pair.A.Input);
        Assert.Equal(0, pair.A.Calls + pair.B.Calls);
        TabKernel.Receipt prepare = default, cleanup = default;
        var op = k.SwitchAsync(tabs, "Materials", prepare: r => prepare = r, cleanup: r => cleanup = r);
        void CheckAwaiter()
        {
            Assert.Throws<InvalidOperationException>(() => { _ = op.GetAwaiter(); });
            Assert.Throws<InvalidOperationException>(() => { _ = op.IsCompleted; });
            Assert.Throws<InvalidOperationException>(() => op.OnCompleted(Touch));
            Assert.Contains("thread", Assert.Throws<InvalidOperationException>(op.GetResult).Message);
            Assert.Throws<InvalidOperationException>(() => op.Finish(null));
            Assert.Throws<InvalidOperationException>(op.Resume);
        }
        Worker(() =>
        {
            CheckAwaiter();
            Assert.Throws<InvalidOperationException>(() => prepare.Complete());
            Assert.Throws<InvalidOperationException>(() => k.Advance(Touch));
        });
        k.Advance();
        Assert.False(op.IsCompleted);
        Assert.Same(pair.Old, tabs.Current);
        prepare.Complete();
        k.Advance();
        Worker(() => Assert.Throws<InvalidOperationException>(() => cleanup.Complete()));
        k.Advance();
        Assert.False(op.IsCompleted);
        cleanup.Complete();
        k.Advance();
        Assert.True(op.IsCompleted);
        Worker(CheckAwaiter);
        await op;
        Assert.Equal(0, calls);
        Assert.Empty(adapter.Errors);
    }

    [Fact]
    public async Task HostWakesSuspendedPreparationWithoutLoaderOrSynchronizationContext()
    {
        await using var ui = Create();
        var pair = await Bind(ui);
        var k = ui.Kernel;
        using var source = new CancellationTokenSource();
        TabKernel.Receipt loader = default;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            int worker = 0, delivered = 0, cleanupThread = 0, resumed = 0;
            var op = k.SwitchAsync(pair.Tabs, "Materials", source.Token, r => loader = r,
                r =>
                {
                    cleanupThread = Environment.CurrentManagedThreadId;
                    r.Complete();
                });
            op.OnCompleted(() =>
            {
                delivered = Environment.CurrentManagedThreadId;
                resumed++;
            });
            k.Advance();
            Worker(() =>
            {
                worker = Environment.CurrentManagedThreadId;
                source.Cancel();
            });
            k.Advance();
            Assert.False(pair.A.Input || op.IsCompleted);
            Assert.Equal(0, cleanupThread);
            Assert.Equal(1, adapter.Pump());
            Assert.False(pair.A.Input);
            k.Advance();
            Assert.True(pair.A.Input);
            Assert.False(op.IsCompleted);
            k.Advance();
            Assert.True(op.IsCompleted);
            var cancelled = Assert.Throws<OperationCanceledException>(op.GetResult);
            Assert.Equal(source.Token, cancelled.CancellationToken);
            Assert.NotEqual(worker, adapter.ThreadId);
            Assert.Equal(adapter.ThreadId, delivered);
            Assert.Equal(adapter.ThreadId, cleanupThread);
            output.WriteLine($"ui={adapter.ThreadId} worker={worker} cleanup={cleanupThread} delivery={delivered}");

            TabKernel.Receipt retry = default;
            var next = k.SwitchAsync(pair.Tabs, "Materials", prepare: r => retry = r);
            Worker(() => adapter.Post(() => loader.Complete()));
            Assert.Equal(1, adapter.Pump());
            k.Advance();
            Assert.False(next.IsCompleted);
            retry.Complete();
            k.Advance();
            await next;
            Assert.True(pair.B.Input);
            var calls = pair.A.Calls + pair.B.Calls;
            loader.Complete();
            k.Advance();
            Assert.Equal(calls, pair.A.Calls + pair.B.Calls);
            Assert.Equal(1, resumed);
            Assert.Empty(adapter.Errors);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    [Fact]
    public async Task LastValidationReadsCancellationEvenWhenWakeIsStillAtHost()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        using var source = new CancellationTokenSource();
        var error = new Exception();
        var left = ui.Kernel.SwitchAsync(a.Tabs, "Materials", source.Token, r => r.Complete());
        var right = ui.Kernel.SwitchAsync(b.Tabs, "Graphics", prepare: r => Worker(() => adapter.Post(() => r.Complete(error))));
        Worker(source.Cancel);
        ui.Kernel.Advance();
        Assert.Throws<OperationCanceledException>(left.GetResult);
        Assert.True(a.A.Input);
        Assert.False(right.IsCompleted);
        var next = ui.Kernel.SwitchAsync(a.Tabs, "Materials");
        Assert.Equal(2, adapter.Pump());
        ui.Kernel.Advance();
        Assert.Same(error, Assert.Throws<Exception>(right.GetResult));
        Assert.Same(error, Assert.Single(adapter.Errors));
        await next;
        Assert.True(a.B.Input && b.A.Input);
    }

    [Fact]
    public async Task CancellationDuringValidationStillRemovesAnEarlierCandidate()
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var b = await Bind(ui, "Audio", "Graphics");
        using var source = new CancellationTokenSource();
        var first = ui.Kernel.SwitchAsync(a.Tabs, "Materials", source.Token);
        var second = ui.Kernel.SwitchAsync(b.Tabs, "Graphics");
        await b.Target.DisposeAsync();
        // Reporting the invalid second candidate occurs after collection and before cutoff.
        adapter.Reported = source.Cancel;
        ui.Kernel.Advance();
        adapter.Reported = null;
        Assert.Throws<OperationCanceledException>(first.GetResult);
        Assert.Throws<ObjectDisposedException>(second.GetResult);
        Assert.True(a.A.Input && b.A.Input);
        Assert.Equal(0, a.B.Calls);
    }

    [Fact]
    public async Task DisposalDrainsSuspendedAndQueuedWorkBeforeLateHostSignals()
    {
        var ui = Create();
        var pair = await Bind(ui);
        var k = ui.Kernel;
        using var source = new CancellationTokenSource();
        TabKernel.Receipt loader = default, cleanup = default;
        int cleaned = 0;
        var first = k.SwitchAsync(pair.Tabs, "Materials", source.Token, r => loader = r, r =>
        {
            cleaned++;
            cleanup = r;
        });
        var second = k.SwitchAsync(pair.Tabs, "Equipment");
        Worker(source.Cancel);
        var disposal = ui.DisposeAsync();
        Assert.False(disposal.IsCompleted);
        Assert.Equal(1, cleaned);
        Assert.Throws<ObjectDisposedException>(second.GetResult);
        Assert.False(first.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() => { _ = k.SwitchAsync(pair.Tabs, "Materials"); });
        cleanup.Complete();
        Assert.True(disposal.IsCompletedSuccessfully);
        await disposal;
        Assert.Throws<ObjectDisposedException>(first.GetResult);
        var calls = pair.A.Calls + pair.B.Calls;
        Worker(() =>
        {
            adapter.Post(() => loader.Complete());
            adapter.Post(() => cleanup.Complete());
        });
        Assert.Equal(3, adapter.Pump());
        k.Advance();
        Assert.Equal(1, cleaned);
        Assert.Equal(calls, pair.A.Calls + pair.B.Calls);
        Assert.Empty(adapter.Errors);
    }

    [Fact]
    public async Task SynchronousShutdownCleanupSettlesWithoutAnotherFrame()
    {
        var ui = Create();
        var pair = await Bind(ui);
        int cleanups = 0, deliveries = 0;
        var op = ui.Kernel.SwitchAsync(pair.Tabs, "Materials", prepare: _ => { }, cleanup: r =>
        {
            cleanups++;
            r.Complete();
        });
        op.OnCompleted(() => deliveries++);
        var disposal = ui.DisposeAsync();
        Assert.True(disposal.IsCompletedSuccessfully);
        Assert.Equal(1, cleanups);
        Assert.Equal(1, deliveries);
        Assert.Throws<ObjectDisposedException>(op.GetResult);
        await disposal;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishedSwitchFinishesCleanupDuringShutdown(bool alreadyPosted)
    {
        var ui = Create();
        var pair = await Bind(ui);
        TabKernel.Receipt cleanup = default;
        int delivered = 0;
        var op = ui.Kernel.SwitchAsync(pair.Tabs, "Materials", cleanup: r => cleanup = r);
        op.OnCompleted(() => delivered++);
        ui.Kernel.Advance();
        Assert.Same(pair.Target, pair.Tabs.Current);
        if (alreadyPosted) cleanup.Complete();
        Assert.False(op.IsCompleted);
        var disposal = ui.DisposeAsync();
        if (!alreadyPosted)
        {
            Assert.False(disposal.IsCompleted);
            Assert.Throws<ObjectDisposedException>(() => { _ = ui.Kernel.SwitchAsync(pair.Tabs, "Equipment"); });
            Worker(() => adapter.Post(() => cleanup.Complete()));
            Assert.False(disposal.IsCompleted);
            Assert.Equal(1, adapter.Pump());
        }
        Assert.True(disposal.IsCompletedSuccessfully);
        Assert.Equal(1, delivered);
        op.GetResult();
        await disposal;
        Assert.Empty(adapter.Errors);
    }

    [Fact]
    public void MeasureHostHandoffSeparately()
    {
        int received = 0;
        long posted = 0;
        Action signal = () => received++;
        Worker(() =>
        {
            adapter.Post(signal);
            long start = GC.GetAllocatedBytesForCurrentThread();
            adapter.Post(signal);
            posted = GC.GetAllocatedBytesForCurrentThread() - start;
        });
        Assert.Equal(2, adapter.Pump());
        using var source = new CancellationTokenSource();
        long start = GC.GetAllocatedBytesForCurrentThread();
        using var registration = adapter.RegisterCancellation(source.Token, signal);
        long registered = GC.GetAllocatedBytesForCurrentThread() - start;
        long cancelled = 0;
        Worker(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            source.Cancel();
            cancelled = GC.GetAllocatedBytesForCurrentThread() - before;
        });
        start = GC.GetAllocatedBytesForCurrentThread();
        var count = adapter.Pump();
        long pumped = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(1, count);
        Assert.Equal(3, received);
        output.WriteLine($"host bytes post={posted} register={registered} cancel+post={cancelled} pump={pumped}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task SparseReplay(int unrelated)
    {
        await using var ui = Create();
        var a = await Bind(ui);
        var others = new List<Pair>();
        for (int i = 0; i < unrelated; i++)
            others.Add(await Bind(ui, i.ToString()));
        var k = ui.Kernel;
        for (int i = 0; i < 32; i++)
        {
            var result = k.SwitchAsync(a.Tabs, i % 2 == 0 ? "Materials" : "Equipment");
            k.Advance();
            await result;
        }
        a.Old.Reads = a.Target.Reads = 0;
        a.A.Calls = a.B.Calls = a.A.Changes = a.B.Changes = 0;
        var start = GC.GetAllocatedBytesForCurrentThread();
        var op = k.SwitchAsync(a.Tabs, "Materials");
        k.Advance();
        await op;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(4, a.A.Calls + a.B.Calls);
        Assert.Equal(4, a.A.Changes + a.B.Changes);
        Assert.True(a.Old.Reads > 0 && a.Target.Reads > 0);
        Assert.All(others, pair =>
        {
            Assert.Equal(0, pair.A.Calls + pair.B.Calls);
            Assert.Equal(0, pair.Old.Reads + pair.Target.Reads);
        });
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            k.Advance();
            await op;
        }
        long idle = GC.GetAllocatedBytesForCurrentThread() - start;
        TabKernel.Receipt pending = default;
        var waiting = k.SwitchAsync(a.Tabs, "Equipment", prepare: r => pending = r);
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            k.Advance();
        long suspended = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.False(waiting.IsCompleted);
        pending.Complete();
        k.Advance();
        await waiting;
        Assert.Equal(0, suspended);
        output.WriteLine($"suspended x1000={suspended} unrelated={unrelated} calls=4 changes=4 bytes={bytes} idle+read x1000={idle}");
        Assert.Equal(0, idle);
    }
}
