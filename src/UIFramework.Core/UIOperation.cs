using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace UIFramework;

// UI-thread only. This is the one record a caller can retain beyond slot reuse.
internal sealed class UIOperation : INotifyCompletion
{
    private Action? _waiters;
    private ExceptionDispatchInfo? _failure;
    public bool IsCompleted { get; private set; }

    public UIOperation GetAwaiter()
    {
        return this;
    }

    public void OnCompleted(Action continuation)
    {
        if (IsCompleted) continuation();
        else _waiters += continuation;
    }

    public void GetResult()
    {
        if (!IsCompleted) throw new InvalidOperationException("Result not yet delivered.");
        _failure?.Throw();
    }

    internal void Finish(ExceptionDispatchInfo? failure)
    {
        _failure = failure;
        IsCompleted = true;
    }

    internal void Resume()
    {
        var waiters = _waiters;
        _waiters = null;
        waiters?.Invoke();
    }
}
