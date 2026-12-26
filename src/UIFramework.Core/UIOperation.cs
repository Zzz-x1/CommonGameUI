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
    // Keep one callback inline. Allocate a list only for a second registration.
    private object? _waiters;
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
        if (IsCompleted)
            continuation();
        else if (_waiters is List<Action> many)
            many.Add(continuation);
        else if (_waiters is Action first)
            _waiters = new List<Action> { first, continuation };
        else
            _waiters = continuation;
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

    internal void Resume(UIContext ui)
    {
        VerifyAccess();
        var waiters = _waiters;
        _waiters = null;
        if (waiters is Action single)
            Invoke(ui, single);
        else if (waiters is List<Action> many)
        {
            foreach (var callback in many)
                Invoke(ui, callback);
        }
    }

    private static void Invoke(UIContext ui, Action callback)
    {
        try
        {
            callback();
        }
        catch (Exception error)
        {
            ui.Report(error, "UIOperation.OnCompleted");
        }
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
