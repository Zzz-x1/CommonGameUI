using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace UIFramework.Tests.Unity
{
    public sealed partial class NativeNodeTests
    {
        private sealed class ItemView : WindowView<int>
        {
            internal readonly TaskCompletionSource<string> NameReady = new TaskCompletionSource<string>();
            internal Text Label;
            internal int Applied, Closed;

            protected override void OnCreate()
            {
                Label = this.GetControl<Text>("Label");
                BindClick("Close", CloseSelfAsync);
            }

            protected override void OnSetArgs(int item)
            {
                Prepare(token => NameReady.Task, name =>
                {
                    Applied++;
                    Label.text = item + " " + name;
                });
            }

            protected override void OnClose()
            {
                Closed++;
            }
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator TypedPanelDisplaysPreparedDataAndClosesOnce()
        {
            var view = new ItemView();
            var item = new Window<ItemView, int>("Tests/Item", () => view);
            var open = _windows.OpenAsync(item, 1001);
            Assert.AreEqual(0, _loader.Loads);
            Assert.IsFalse(open.IsCompleted);
            while (!view.Label && !open.IsCompleted)
                yield return null;
            if (open.IsCompleted) open.GetResult();
            Assert.IsFalse(view.Label.gameObject.activeInHierarchy);
            view.NameReady.SetResult("Shield");
            while (!open.IsCompleted)
            {
                if (view.Label.gameObject.activeInHierarchy) Assert.AreEqual("1001 Shield", view.Label.text);
                yield return null;
            }
            var reference = open.GetResult();
            Assert.AreSame(view, reference.View);
            Assert.IsTrue(view.Label.gameObject.activeInHierarchy);
            Assert.AreEqual("1001 Shield", view.Label.text);
            var update = _windows.OpenAsync(item, 1002);
            while (!update.IsCompleted)
                yield return null;
            Assert.AreSame(reference, update.GetResult());
            Assert.AreEqual("1002 Shield", view.Label.text);
            Assert.AreEqual(0, view.Closed);
            Assert.IsTrue(view.IsInteractive);
            var close = view.GetControl<Button>("Close");
            using var cancel = new CancellationTokenSource();
            var stop = new TaskCompletionSource<bool>();
            bool playing = false;
            var transition = UIFramework.Transitions.Async(_ =>
            {
                playing = true;
                return stop.Task;
            });
            var pending = _windows.CloseAsync(reference, cancel.Token, transition);
            Assert.IsFalse(playing || pending.IsCompleted);
            Assert.IsTrue(view.IsInteractive && close.IsInteractable());
            while (!playing && !pending.IsCompleted)
                yield return null;
            Assert.IsTrue(playing);
            Assert.IsFalse(view.IsInteractive || close.IsInteractable());
            cancel.Cancel();
            stop.SetResult(true);
            while (!pending.IsCompleted)
                yield return null;
            Assert.Catch<OperationCanceledException>(() => pending.GetResult());
            Assert.AreSame(view, reference.View);
            Assert.AreEqual(0, view.Closed);
            Assert.AreEqual(0, _loader.Releases);
            Assert.IsTrue(view.IsInteractive && close.IsInteractable());
            close.onClick.Invoke();
            Assert.IsTrue(view.IsInteractive);
            Assert.IsFalse(close.IsInteractable(), "The click binding protects only its own button until scheduling.");
            var joined = _windows.CloseAsync(reference);
            while (!joined.IsCompleted)
                yield return null;
            joined.GetResult();
            Assert.AreEqual(1, view.Closed);
            Assert.AreEqual(1, _loader.Releases);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator DestroyingPreparedRootPreventsLateApplication()
        {
            var view = new ItemView();
            var open = _windows.OpenAsync(new Window<ItemView, int>("Tests/Item", () => view), 1002);
            while (!view.Label && !open.IsCompleted)
                yield return null;
            if (open.IsCompleted) open.GetResult();
            UnityEngine.Object.Destroy(view.GetRoot().gameObject);
            while (!open.IsCompleted)
                yield return null;
            var failure = Assert.Throws<ObjectDisposedException>(() => open.GetResult());
            CollectionAssert.AreEqual(new[] { failure }, _errors);
            _errors.Clear();
            view.NameReady.SetResult("Late");
            yield return null;
            yield return null;
            Assert.AreEqual(0, view.Applied);
            Assert.AreEqual(0, view.Closed);
            Assert.AreEqual(1, _loader.Releases);
        }
    }
}
