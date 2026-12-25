using System.Collections.Concurrent;

namespace UIFramework.Mvvm.Tests;

internal sealed class UiPump : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _posts = new();

    public override void Post(SendOrPostCallback callback, object? state)
    {
        _posts.Add((callback, state));
    }

    internal static Task Run(Func<Task> scenario)
    {
        var previous = Current;
        var pump = new UiPump();
        SetSynchronizationContext(pump);
        try
        {
            var task = scenario();
            while (!task.IsCompleted)
            {
                if (!pump._posts.TryTake(out var post, TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("UI callback did not arrive.");
                post.Callback(post.State);
            }
            return task;
        }
        finally
        {
            SetSynchronizationContext(previous);
            pump._posts.Dispose();
        }
    }
}
