using System.Collections.Concurrent;

namespace UIFramework.Tests;

// A single-thread game loop for integration tests that await registered operations.
// ManualHost remains available for tests controlling individual frame boundaries.
internal sealed class FrameTest : SynchronizationContext
{
    private sealed class HostContext(FrameTest loop) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            loop._work.Add(() => loop.Execute(this, callback, state));
        }
    }

    [ThreadStatic] private static FrameTest? _current;
    private readonly BlockingCollection<Action> _work = new();
    private readonly UIFrameClock _clock = new();
    private readonly HostContext _host;

    private FrameTest()
    {
        _host = new HostContext(this);
    }

    private static FrameTest Loop => _current ?? throw new InvalidOperationException("Use FrameTest.Run for frame-driven operations.");
    internal static UIFrameClock Clock => Loop._clock;

    public override void Post(SendOrPostCallback callback, object? state)
    {
        _work.Add(() => Execute(this, callback, state));
    }

    private void Execute(SynchronizationContext context, SendOrPostCallback callback, object? state)
    {
        var previous = Current;
        SetSynchronizationContext(context);
        try { callback(state); }
        finally { SetSynchronizationContext(previous); }
    }

    internal static void Tick()
    {
        var loop = Loop;
        loop.Execute(loop._host, _ => loop._clock.Advance(0), null);
    }

    internal static Task Run(Func<Task> test)
    {
        var loop = new FrameTest();
        var previous = Current;
        _current = loop;
        SetSynchronizationContext(loop);
        try
        {
            var timeout = Environment.TickCount64 + 15000;
            var task = test();
            while (!task.IsCompleted)
            {
                if (Environment.TickCount64 >= timeout) throw new TimeoutException("Test did not finish while advancing UI frames.");
                Tick();
                if (!task.IsCompleted && loop._work.TryTake(out var action, 1)) action();
            }
            return task;
        }
        finally
        {
            SetSynchronizationContext(previous);
            _current = null;
        }
    }
}

public interface ITestFrameHost : IUIFrameHost
{
    UIFrameClock IUIFrameHost.Clock => FrameTest.Clock;

    void IUIFrameHost.Observe(Task task, Action completed)
    {
        task.GetAwaiter().OnCompleted(completed);
    }

    CancellationTokenRegistration IUIFrameHost.RegisterCancellation(CancellationToken token, Action wake)
    {
        var context = SynchronizationContext.Current!;
        return token.Register(() => context.Post(_ => wake(), null));
    }
}
