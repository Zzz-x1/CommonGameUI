using System.Diagnostics;

namespace UIFramework;

/// <summary>One per native frame pump. All contexts run current work before any starts background creation.</summary>
public sealed class UIFrameClock
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private TimeSpan _budget = TimeSpan.FromMilliseconds(1);
    private int _overruns;
    private long _start;
    private bool _running;
    internal event Action<float>? Frame;
    internal event Action<UIFrameClock>? Warmup;

    public TimeSpan PrewarmBudget
    {
        get { VerifyAccess(); return _budget; }
        set
        {
            VerifyAccess();
            if (value < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value));
            _budget = value;
        }
    }

    /// <summary>Number of synchronous creation steps that exhausted the remaining frame budget.</summary>
    public int PrewarmOverruns
    {
        get { VerifyAccess(); return _overruns; }
    }

    public void Advance(float deltaSeconds)
    {
        VerifyAccess();
        if (!(deltaSeconds >= 0) || float.IsInfinity(deltaSeconds))
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (_running) throw new InvalidOperationException("Recursive frame advancement.");
        _running = true;
        try
        {
            _start = Stopwatch.GetTimestamp();
            Frame?.Invoke(deltaSeconds);
            Warmup?.Invoke(this);
        }
        finally { _running = false; }
    }

    internal bool HasTime()
    {
        return Stopwatch.GetTimestamp() - _start < _budget.TotalSeconds * Stopwatch.Frequency;
    }

    internal void EndStep()
    {
        if (!HasTime()) _overruns++;
    }

    private void VerifyAccess()
    {
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Frame clock accessed outside its UI thread.");
    }
}
