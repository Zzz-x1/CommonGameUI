using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

/// <summary>Advances all MVVM runtimes attached to one engine UI frame loop.</summary>
public sealed class MvvmFrameDriver
{
    private readonly List<MvvmRuntime> _runtimes = new();
    private readonly List<UIFrameClock> _clocks = new();

    public bool IsEmpty => _runtimes.Count == 0;

    public void Attach(MvvmRuntime runtime)
    {
        if (runtime == null) throw new ArgumentNullException(nameof(runtime));
        if (!_runtimes.Contains(runtime)) _runtimes.Add(runtime);
    }

    internal void FlushBindings()
    {
        Exception? first = null;
        MvvmRuntime.FlushBindings(_runtimes, _clocks, ref first);
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    public void Tick()
    {
        Exception? first = null;
        // A binding can open another context. Its new runtime starts on the next tick.
        int count = _runtimes.Count;
        MvvmRuntime.FlushBindings(_runtimes, _clocks, ref first);
        int index = 0;
        for (int remaining = count; remaining > 0; remaining--)
        {
            var runtime = _runtimes[index];
            try { runtime.ObserveTasks(); } catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            if (runtime.IsDisposed) _runtimes.RemoveAt(index);
            else index++;
        }
        if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
    }
}
