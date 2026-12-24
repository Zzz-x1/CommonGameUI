using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace UIFramework.Unity
{
    // Completion runs in Update on Unity's thread; no worker-thread polling or async void.
    public sealed class FramePump : MonoBehaviour
    {
        private UIFrameClock _clock;
        internal UIFrameClock Clock => _clock ??= new UIFrameClock();
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _signals =
            new System.Collections.Concurrent.ConcurrentQueue<Action>();

        internal void Post(Action signal)
        {
            _signals.Enqueue(signal);
        }

        private readonly List<TaskCompletionSource<bool>> _pending = new List<TaskCompletionSource<bool>>();
        public Task NextFrameAsync()
        {
            if (!this || !isActiveAndEnabled)
                throw new InvalidOperationException("The UI frame pump must be alive and enabled.");
            var completion = new TaskCompletionSource<bool>();
            _pending.Add(completion);
            return completion.Task;
        }
        private void Update()
        {
            var pending = _pending.ToArray();
            _pending.Clear();
            foreach (var completion in pending) completion.SetResult(true);
            while (_signals.TryDequeue(out var signal))
                signal();
            Clock.Advance(Time.unscaledDeltaTime);
        }
        private void OnDisable()
        {
            var pending = _pending.ToArray();
            _pending.Clear();
            foreach (var completion in pending)
                completion.SetException(new ObjectDisposedException(nameof(FramePump)));
        }
    }
}
