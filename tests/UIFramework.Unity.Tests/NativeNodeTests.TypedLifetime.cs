using System;
using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityObject = UnityEngine.Object;

namespace UIFramework.Tests.Unity
{
    public sealed partial class NativeNodeTests
    {
        private sealed class LifetimePanel : WindowView
        {
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator DestroyingExplicitOwnerDisposesTypedWindow()
        {
            var panel = new LifetimePanel();
            yield return OpenForLifetimeTest(panel);
            var owner = CreateBattleOwner();
            var binding = panel.BindLifetime(owner);
            UnityObject.Destroy(owner);
            yield return Await(binding.Completion);
            AssertReleasedOnce(panel);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator UnloadingBoundSceneDisposesPersistentTypedWindow()
        {
            var panel = new LifetimePanel();
            yield return OpenForLifetimeTest(panel);
            var scene = SceneManager.CreateScene("Battle");
            try
            {
                var binding = panel.BindLifetime(scene);
                yield return SceneManager.UnloadSceneAsync(scene);
                yield return Await(binding.Completion);
                AssertReleasedOnce(panel);
            }
            finally
            {
                if (scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
            }
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator DestroyingTypedWindowCompletesBindingAndPreservesOwner()
        {
            var panel = new LifetimePanel();
            yield return OpenForLifetimeTest(panel);
            var owner = CreateBattleOwner();
            var binding = panel.BindLifetime(owner);
            UnityObject.Destroy(panel.GetRoot().gameObject);
            yield return Await(binding.Completion);
            Assert.IsTrue(owner);
            UnityObject.Destroy(owner);
            yield return null;
            AssertReleasedOnce(panel);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator DestroyingTypedWindowAndOwnerTogetherReleasesOnce()
        {
            var panel = new LifetimePanel();
            yield return OpenForLifetimeTest(panel);
            var owner = CreateBattleOwner();
            var binding = panel.BindLifetime(owner);
            UnityObject.Destroy(panel.GetRoot().gameObject);
            UnityObject.Destroy(owner);
            yield return Await(binding.Completion);
            yield return null;
            AssertReleasedOnce(panel);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator DisconnectingOnlyExplicitOwnerPreservesNativeObservation()
        {
            var panel = new LifetimePanel();
            yield return OpenForLifetimeTest(panel);
            var owner = CreateBattleOwner();
            var binding = panel.BindLifetime(owner);
            LogAssert.Expect(LogType.Error, "[UI] Bind Unity lifetime");
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: Node already has a lifetime binding"));
            Assert.Throws<InvalidOperationException>(() => panel.BindLifetime(_canvas));

            binding.Dispose();
            Assert.IsTrue(binding.Completion.IsCompleted);
            Assert.IsTrue(owner);
            UnityObject.Destroy(owner);
            yield return null;
            Assert.AreEqual(NodeState.Ready, panel.State);
            UnityObject.Destroy(panel.GetRoot().gameObject);
            while (panel.State != NodeState.Disposed)
                yield return null;
            AssertReleasedOnce(panel);
        }

        private IEnumerator OpenForLifetimeTest(LifetimePanel panel)
        {
            var window = new Window<LifetimePanel>("Tests/Item", () => panel);
            yield return Await(_windows.OpenAsync(window).AsTask());
        }

        private GameObject CreateBattleOwner()
        {
            var owner = new GameObject("Battle");
            owner.transform.SetParent(_canvas.transform, false);
            return owner;
        }

        private void AssertReleasedOnce(LifetimePanel panel)
        {
            Assert.AreEqual(NodeState.Disposed, panel.State);
            Assert.IsEmpty(_windows.Children);
            Assert.AreEqual(1, _loader.Releases);
        }
    }
}
