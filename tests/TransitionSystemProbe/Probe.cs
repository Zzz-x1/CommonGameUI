#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace TransitionSystemProbe
{
    internal static class Probe
    {
        private sealed class Target
        {
            internal int Value;
            internal int Cleanups;
            internal Action? OnProcess;
            internal Exception? PrepareError, ProcessError, CleanupError;
        }

        private readonly struct Args
        {
            internal readonly Target Target;
            internal readonly int Step;

            internal Args(Target target, int step)
            {
                Target = target;
                Step = step;
            }
        }

        private sealed class Counter : TransitionSystem<int, Args>
        {
            public override void Prepare(in TransitionContext context, ref int state, in Args args)
            {
                if (args.Target.PrepareError != null) throw args.Target.PrepareError;
            }

            public override void Process(float progress, ref int state, in Args args)
            {
                args.Target.OnProcess?.Invoke();
                if (args.Target.ProcessError != null) throw args.Target.ProcessError;
                state += args.Step;
                args.Target.Value = state;
            }

            public override void Cleanup(ref int state, in Args args)
            {
                ++args.Target.Cleanups;
                if (args.Target.CleanupError != null) throw args.Target.CleanupError;
            }
        }

        private static readonly Action<PlaybackHandle, Exception?> OnStopped = Observe;
        private static int _reports;

        private static void Observe(PlaybackHandle handle, Exception? error)
        {
            if (error != null) throw new InvalidOperationException("Unexpected animation failure.", error);
            ++_reports;
        }

        private static void Check(bool ok, [CallerLineNumber] int line = 0)
        {
            if (!ok) throw new Exception($"Assertion failed at Probe.cs line {line}.");
        }

        private static PlaybackHandle Start(Counter system, Target target, int step, float duration)
        {
            var h = system.WithArgs(new Args(target, step)).Reserve();
            Check(h.Prepare(default, duration));
            return h;
        }

        private static void CheckReuseAndRemoval()
        {
            var system = new Counter();
            var x = new Target();
            var y = new Target();
            var z = new Target();
            var a = Start(system, x, 1, 4);
            var b = Start(system, y, 2, 4);
            var c = Start(system, z, 3, 4);
            system.Advance(1, OnStopped);
            Check(x.Value == 1 && y.Value == 2 && z.Value == 3);
            Check(b.Stop() && !b.Stop());
            Check(y.Cleanups == 0 && system.ActiveCount == 2);
            Check(b.FinishGroup() && y.Cleanups == 1);
            var d = Start(system, y, 5, 4);
            Check(!b.Stop() && !b.FinishGroup() && !b.Prepare(default, 1));
            system.Advance(1, OnStopped);
            Check(x.Value == 2 && y.Value == 5 && z.Value == 6);
            Check(c.Stop() && c.FinishGroup() && z.Cleanups == 1);
            Check(a.Stop() && a.FinishGroup() && d.Stop() && d.FinishGroup());
            Check(!a.FinishGroup() && x.Cleanups == 1 && y.Cleanups == 2);
        }

        private static void CheckGroupBarrier()
        {
            var system = new Counter();
            var x = new Target();
            var y = new Target();
            var z = new Target();
            var a = Start(system, x, 5, 0);
            var b = Start(system, y, 3, 3);
            var c = Start(system, z, 2, 1);
            _reports = 0;
            system.Advance(1, OnStopped);
            Check(_reports == 2 && system.ActiveCount == 1);
            Check(x.Value == 5 && y.Value == 3 && z.Value == 2);
            Check(!b.FinishGroup());
            var newTarget = new Target();
            var d = Start(system, newTarget, 10, 6);
            system.Advance(2, OnStopped);
            Check(_reports == 3 && system.ActiveCount == 1);
            Check(newTarget.Value == 10 && y.Value == 6 && x.Value == 5 && z.Value == 2);
            Check(x.Cleanups + y.Cleanups + z.Cleanups == 0);
            Check(a.FinishGroup() && c.FinishGroup() && b.FinishGroup());
            Check(x.Cleanups == 1 && y.Cleanups == 1 && z.Cleanups == 1);
            system.Advance(4, OnStopped);
            Check(newTarget.Value == 20 && d.FinishGroup());
            Check(_reports == 4 && system.ActiveCount == 0);
        }

        private static void CheckFailures()
        {
            var system = new Counter();
            var sentinel = new ApplicationException();
            var x = new Target { PrepareError = sentinel };
            var a = system.WithArgs(new Args(x, 2)).Reserve();
            bool threw = false;
            try
            {
                a.Prepare(default, 1);
            }
            catch (ApplicationException error)
            {
                threw = ReferenceEquals(error, sentinel);
            }
            Check(threw && a.FinishGroup() && x.Cleanups == 1);

            var y = new Target { ProcessError = sentinel };
            var z = new Target();
            var b = Start(system, y, 1, 4);
            var c = Start(system, z, 1, 4);
            int failures = 0;
            PlaybackHandle receipt = default;
            system.Advance(1, (handle, error) =>
            {
                Check(ReferenceEquals(sentinel, error));
                receipt = handle;
                failures++;
            });
            Check(failures == 1 && z.Value == 1 && receipt.FinishGroup());
            Check(!b.FinishGroup());
            var replacement = Start(system, new Target(), 1, 4);
            Check(replacement.Slot == receipt.Slot && !receipt.Stop());
            Check(replacement.Stop() && !receipt.FinishGroup() && replacement.FinishGroup());
            Check(y.Cleanups == 1 && c.Stop());
            z.CleanupError = sentinel;
            threw = false;
            try
            {
                c.FinishGroup();
            }
            catch (ApplicationException error)
            {
                threw = ReferenceEquals(error, sentinel);
            }
            Check(threw && z.Cleanups == 1 && !c.FinishGroup());
            var d = Start(system, new Target(), 1, 0);
            system.Advance(0, OnStopped);
            Check(d.FinishGroup() && system.Count == 0);
        }

        private static void CheckOwnership()
        {
            var system = new Counter();
            var other = new Counter();
            var x = new Target();
            var a = Start(system, x, 2, 1);
            var y = new Target();
            var b = Start(other, y, 3, 1);
            bool blocked = false;
            x.OnProcess = () =>
            {
                try
                {
                    system.WithArgs(new Args(x, 4)).Reserve();
                }
                catch (InvalidOperationException)
                {
                    blocked = true;
                }
            };
            bool threadBlocked = false;
            var worker = new Thread(() =>
            {
                try
                {
                    a.Stop();
                }
                catch (InvalidOperationException)
                {
                    threadBlocked = true;
                }
            });
            worker.Start();
            worker.Join();
            system.Advance(1, OnStopped);
            Check(threadBlocked && blocked && x.Value == 2 && y.Value == 0);
            Check(a.FinishGroup() && b.Stop() && b.FinishGroup());
            var unused = system.WithArgs(new Args(x, 1)).Reserve();
            Check(unused.FinishGroup() && x.Cleanups == 1);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] ReleaseReferences(Counter system, Slide slide)
        {
            var heldInArgs = new Target();
            var heldInState = new Control();
            var a = Start(system, heldInArgs, 2, 1);
            var b = slide.WithArgs(new SlideArgs(4)).Reserve();
            Check(b.Prepare(new TransitionContext(heldInState, true), 1));
            Check(a.Stop() && a.FinishGroup() && b.Stop() && b.FinishGroup());
            return new[] { new WeakReference(heldInArgs), new WeakReference(heldInState) };
        }

        private static void CheckReferences()
        {
            var system = new Counter();
            var slide = new Slide();
            var refs = ReleaseReferences(system, slide);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Check(!refs[0].IsAlive && !refs[1].IsAlive);
            GC.KeepAlive(system);
            GC.KeepAlive(slide);
        }

        private static void Wave(Slide system, PlaybackHandle[] handles, Control[] controls)
        {
            for (int i = 0; i < handles.Length; i++)
            {
                handles[i] = system.WithArgs(new SlideArgs(i)).Reserve();
                Check(handles[i].Prepare(new TransitionContext(controls[i], true), 1));
            }
            system.Advance(.5f, OnStopped);
            Check(controls[0].X == 0 && controls[7].X == 3.5f && controls[31].X == 15.5f);
            for (int i = 0; i < handles.Length; i++)
                Check(handles[i].Stop());
            for (int i = 0; i < handles.Length; i++)
                Check(handles[i].FinishGroup());
            Check(controls[7].X == 0 && controls[31].X == 0 && system.Count == 0);
        }

        private static void CheckGrowth()
        {
            var slide = new Slide();
            var handles = new PlaybackHandle[32];
            var controls = new Control[32];
            for (int i = 0; i < controls.Length; i++)
                controls[i] = new Control();
            Wave(slide, handles, controls);
            long start = GC.GetAllocatedBytesForCurrentThread();
            Wave(slide, handles, controls);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Console.WriteLine($"Warmed 32 overlapping segments: {bytes} B.");
            Check(bytes == 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlayPair(Slide system, Control left, Control right)
        {
            var a = system.WithArgs(new SlideArgs(-20f)).Reserve();
            var b = system.WithArgs(new SlideArgs(40f)).Reserve();
            Check(a.Prepare(new TransitionContext(left, true), 1));
            Check(b.Prepare(new TransitionContext(right, false), 2));
            system.Advance(0, OnStopped);
            Check(left.X == 80 && right.X == 200);
            system.Advance(.5f, OnStopped);
            Check(left.X == 90 && right.X == 210);
            system.Advance(1.5f, OnStopped);
            Check(left.X == 100 && right.X == 240);
            Check(a.FinishGroup() && b.FinishGroup());
            Check(left.X == 100 && right.X == 200);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long MeasureBatch(Slide system, Control left, Control right)
        {
            _reports = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50000; i++)
                PlayPair(system, left, right);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private static void Main()
        {
            Console.WriteLine(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            CheckGrowth();
            CheckReuseAndRemoval();
            CheckGroupBarrier();
            CheckFailures();
            CheckOwnership();
            CheckReferences();
            Console.WriteLine("PASS growth, compaction, concurrent state, stale handles, delayed cleanup, failures, ownership and reference release.");
            var system = new Slide();
            var left = new Control { X = 100f };
            var right = new Control { X = 200f };
            // Exercise the same loop as the measured runs, including the reporting path.
            long warmBytes = MeasureBatch(system, left, right);
            Console.WriteLine($"Warm-up: {_reports} plays, {warmBytes} B including first array allocation.");
            for (int trial = 1; trial <= 3; trial++)
            {
                long bytes = MeasureBatch(system, left, right);
                Console.WriteLine($"Trial {trial}: {_reports} plays, 300000 Process calls, {bytes} B allocated.");
                Check(_reports == 100000 && bytes == 0);
            }
        }
    }
}
