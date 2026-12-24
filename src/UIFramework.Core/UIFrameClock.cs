using System.Diagnostics;

namespace UIFramework;

/// <summary>One per native frame pump. All contexts run current work before any starts background creation.</summary>
public sealed class UIFrameClock
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private TimeSpan _budget = TimeSpan.FromMilliseconds(1);
    private int _overruns;
    private long _start;
    private long _elapsed;
    private int _presentations;
    private readonly List<Action> _background = new();
    private bool _running;
    internal event Action<float>? Frame;
    internal event Action<UIFrameClock>? BeforeWarmup;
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
            BeforeWarmup?.Invoke(this);
            if (_presentations == 0) RunBackground();
            else _elapsed = Stopwatch.GetTimestamp() - _start;
        }
        finally { _running = false; }
    }

    // The rendering hook can be later than the structural tick. Count only UI work in between.
    internal void AwaitPresentation()
    {
        _presentations++;
    }

    internal void BeginPresentation()
    {
        _running = true;
        _start = Stopwatch.GetTimestamp() - _elapsed;
    }

    internal void EndPresentation()
    {
        try
        {
            if (--_presentations == 0) RunBackground();
            else _elapsed = Stopwatch.GetTimestamp() - _start;
        }
        finally { _running = false; }
    }

    internal bool Defer(Action work)
    {
        if (!_running && _presentations == 0) return false;
        _background.Add(work);
        return true;
    }

    private void RunBackground()
    {
        try
        {
            for (int i = 0; i < _background.Count; i++)
                _background[i]();
        }
        finally { _background.Clear(); }
        Warmup?.Invoke(this);
    }

    internal bool HasTime()
    {
        // Standalone initialization has no frame timer, but a zero budget still pauses background work.
        if (!_running) return _budget > TimeSpan.Zero;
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
