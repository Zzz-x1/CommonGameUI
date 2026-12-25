namespace UIFramework.Tests;

internal sealed class ManualHost : IUIHost, IUIFrameHost, IUILog
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _signals = new();
    internal readonly int ThreadId = Environment.CurrentManagedThreadId;

    internal readonly List<Exception> Errors = new();
    internal Action? Reported;
    internal IUIHost? FocusHost { get; set; }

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

    public UIFrameClock Clock { get; } = new();

    internal void Tick(float deltaSeconds = 0)
    {
        Pump();
        Clock.Advance(deltaSeconds);
    }

    public void Observe(Task task, Action completed)
    {
        VerifyAccess();
        task.GetAwaiter().UnsafeOnCompleted(() => Post(completed));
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
        return FocusHost?.CaptureFocus();
    }

    public bool ContainsFocus(IUIElement scope, object target)
    {
        return FocusHost?.ContainsFocus(scope, target) == true;
    }

    public bool TryFocus(IUIElement? scope, object? target)
    {
        return FocusHost?.TryFocus(scope, target) == true;
    }

    public void ClearFocus()
    {
        FocusHost?.ClearFocus();
    }
}
