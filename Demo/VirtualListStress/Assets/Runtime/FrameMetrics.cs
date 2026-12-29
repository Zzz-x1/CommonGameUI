using System;
using System.Collections.Generic;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Stopwatch = System.Diagnostics.Stopwatch;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("UIFramework.Mvvm.Tests")]

namespace ListLab
{
    // The scene has one inventory. Observe its normal player loop without forcing another flush.
    internal sealed class FrameMetrics
    {
        internal struct Window
        {
            internal int Frames, Recycled, Steps;
            internal long FrameTicks, MvvmTicks, CanvasTicks, FrameBytes, StepBytes;
        }

        private Window _window;
        private long _previousUpdate, _start, _flushTicks;
        private int _recycled;
        private long _stepBytes = -1;
        private long _previousBytes = -1;

        internal void Attach()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            int phase = Array.FindIndex(loop.subSystemList, system => system.type == typeof(PostLateUpdate));
            var systems = new List<PlayerLoopSystem>(loop.subSystemList[phase].subSystemList);
            int canvas = systems.FindIndex(system => system.type == typeof(PostLateUpdate.PlayerUpdateCanvases));
            if (canvas < 1 || systems[canvas - 1].type?.FullName != "UIFramework.Mvvm.Unity.MvvmObserver")
                throw new InvalidOperationException("Expected the CommonGameUI observer immediately before PlayerUpdateCanvases.");
            systems.Insert(canvas + 1, Marker(EndCanvas));
            systems.Insert(canvas, Marker(BeginCanvas));
            systems.Insert(canvas - 1, Marker(BeginMvvm));
            loop.subSystemList[phase].subSystemList = systems.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
        }

        internal void Detach()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            int phase = Array.FindIndex(loop.subSystemList, system => system.type == typeof(PostLateUpdate));
            var systems = new List<PlayerLoopSystem>(loop.subSystemList[phase].subSystemList);
            if (systems.RemoveAll(system => system.type == typeof(FrameMetrics) &&
                ReferenceEquals(system.updateDelegate?.Target, this)) > 0)
            {
                loop.subSystemList[phase].subSystemList = systems.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
            }
            _previousUpdate = _flushTicks = 0;
            _previousBytes = -1;
            _recycled = 0;
            _stepBytes = -1;
            _window = default;
        }

        private static PlayerLoopSystem Marker(PlayerLoopSystem.UpdateFunction callback)
        {
            return new PlayerLoopSystem { type = typeof(FrameMetrics), updateDelegate = callback };
        }

        private void BeginMvvm()
        {
            _start = Stopwatch.GetTimestamp();
        }

        private void BeginCanvas()
        {
            long now = Stopwatch.GetTimestamp();
            _flushTicks += now - _start;
            _start = now;
        }

        private void EndCanvas()
        {
            long elapsed = Stopwatch.GetTimestamp() - _start;
            if (_previousUpdate != 0)
            {
                _window.MvvmTicks += _flushTicks;
                _window.CanvasTicks += elapsed;
                _window.Recycled += _recycled;
                if (_stepBytes >= 0)
                {
                    _window.StepBytes += _stepBytes;
                    _window.Steps++;
                }
                _window.Frames++;
            }
            _flushTicks = 0;
            _recycled = 0;
            _stepBytes = -1;
        }

        // With no completed samples Unity 2022.3 can expose a cumulative CurrentValue.
        // Use only calibrated readings, and invalidate the window if the counter resets.
        internal static long FrameBytes(long previous, long current, long completed)
        {
            if (completed >= 0) return completed;
            return previous >= 0 && current >= previous ? current - previous : -1;
        }

        internal void BeginFrame(long currentBytes, long completedBytes)
        {
            long now = Stopwatch.GetTimestamp();
            if (_previousUpdate != 0)
            {
                _window.FrameTicks += now - _previousUpdate;
                long bytes = FrameBytes(_previousBytes, currentBytes, completedBytes);
                if (_window.FrameBytes >= 0)
                    _window.FrameBytes = bytes < 0 ? -1 : _window.FrameBytes + bytes;
            }
            _previousBytes = currentBytes;
            _previousUpdate = now;
        }

        internal Window Take()
        {
            var result = _window;
            _window = default;
            return result;
        }

        internal void Flushed(long start)
        {
            _flushTicks += Stopwatch.GetTimestamp() - start;
        }

        internal void MeasuredStep(long bytes)
        {
            _stepBytes = bytes;
        }

        internal void Recycled()
        {
            _recycled++;
        }
    }
}
