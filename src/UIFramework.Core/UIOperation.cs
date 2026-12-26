using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace UIFramework;

// UI-thread only. This is the one record a caller can retain beyond slot reuse.
public class UIOperation : INotifyCompletion
{
    internal UIOperation()
    {
    }

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private Action? _waiters;
    private ExceptionDispatchInfo? _failure;
    private bool _completed;
    public bool IsCompleted
    {
        get
        {
            VerifyAccess();
            return _completed;
        }
    }

    internal void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _thread)
            throw new InvalidOperationException("UI operation accessed outside its UI thread.");
    }

    public UIOperation GetAwaiter()
    {
        VerifyAccess();
        WindowRequest.Awaiting(this);
        return this;
    }

    /// <summary>Adapt the completion signal to callbacks that require a Task.</summary>
    public async Task AsTask()
    {
        await this;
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
        VerifyAccess();
        _failure = failure;
        _completed = true;
    }

    internal void Resume()
    {
        VerifyAccess();
        var waiters = _waiters;
        _waiters = null;
        waiters?.Invoke();
    }
}

public sealed class UIOperation<T> : UIOperation
{
    internal UIOperation()
    {
    }

    internal T Result = default!;

    public new async Task<T> AsTask()
    {
        return await this;
    }

    public new UIOperation<T> GetAwaiter()
    {
        VerifyAccess();
        WindowRequest.Awaiting(this);
        return this;
    }

    public new T GetResult()
    {
        base.GetResult();
        return Result;
    }
}
