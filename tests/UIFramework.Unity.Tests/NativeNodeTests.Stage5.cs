using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using Effects = UIFramework.Transitions;
using Native = UIFramework.Unity.Transitions;

namespace UIFramework.Tests.Unity
{
    public sealed partial class NativeNodeTests
    {
        private sealed class TestClip : PlayableAsset
        {
            public override double duration => 30;

            public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
            {
                var clip = Playable.Create(graph);
                clip.SetDuration(duration);
                var output = ScriptPlayableOutput.Create(graph, "Item");
                output.SetSourcePlayable(clip);
                return clip;
            }
        }

        private sealed class AnimatedItem : WindowView
        {
            internal TestClip Clip;
            internal PlayableDirector Director;

            protected override void OnCreate()
            {
                Director = this.GetRoot().gameObject.AddComponent<PlayableDirector>();
                Director.playOnAwake = false;
                Director.playableAsset = Clip;
            }
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator Stage5DirectorStopsBeforeGroupCleanupAndReturn()
        {
            var clip = ScriptableObject.CreateInstance<TestClip>();
            try
            {
                yield return Await(RunTransitions(clip));
            }
            finally
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        private async Task RunTransitions(TestClip clip)
        {
            var mount = new GameObject("AnimationPages", typeof(RectTransform));
            mount.transform.SetParent(_canvas.transform, false);
            var pages = await _ui.Root.CreateContainerAsync<StackContainerNode>("AnimationPages", (RectTransform)mount.transform);
            var bag = await pages.PushAsync(new Window<InventoryView>("Tests/Inventory"));
            var icon = bag.View.GetRoot().Find("MaterialsButton");
            var detail = new AnimatedItem { Clip = clip };
            var item = new Window<AnimatedItem>("Tests/Item", () => detail);
            var hold = new TaskCompletionSource<bool>();
            int cleanups = 0, arrivals = 0, returns = 0;
            var shared = Effects.Async(context =>
            {
                Assert.AreSame(icon, ((InventoryView)context.Source).GetRoot().Find("MaterialsButton"));
                Assert.IsFalse(bag.View.IsInteractive);
                arrivals++;
                return hold.Task;
            });
            var pair = Effects.Pair(
                open: Effects.Group(enter: Native.Timeline(null, null, _ => cleanups++), shared: shared),
                close: Effects.Group(shared: Effects.Async(context =>
                {
                    Assert.AreSame(icon, ((InventoryView)context.Target).GetRoot().Find("MaterialsButton"));
                    Assert.AreSame(bag.View, context.Target);
                    returns++;
                    return Task.CompletedTask;
                })));

            var opening = pages.PushAsync(item, transition: pair);
            while (arrivals == 0 && !opening.IsCompleted)
                await Task.Yield();
            if (opening.IsCompleted) opening.GetResult();
            Assert.AreEqual(PlayState.Playing, detail.Director.state);
            Assert.IsFalse(detail.IsInteractive);
            detail.Director.Stop();
            await Task.Yield();
            await Task.Yield();
            Assert.AreEqual(0, cleanups);
            Assert.IsFalse(opening.IsCompleted);
            hold.SetResult(true);
            await opening;
            Assert.AreEqual(1, cleanups);
            Assert.IsTrue(detail.IsInteractive);
            await pages.PopAsync();
            Assert.AreEqual(1, returns);
            Assert.IsTrue(bag.View.IsInteractive);

            detail = new AnimatedItem { Clip = clip };
            hold = new TaskCompletionSource<bool>();
            using var cancel = new CancellationTokenSource();
            var canceled = pages.PushAsync(item, cancel.Token, transition: pair);
            while (arrivals < 2 && !canceled.IsCompleted)
                await Task.Yield();
            cancel.Cancel();
            await Task.Yield();
            await Task.Yield();
            Assert.IsFalse(canceled.IsCompleted);
            Assert.AreEqual(1, cleanups);
            hold.SetResult(true);
            try
            {
                await canceled;
                Assert.Fail("Canceled push committed");
            }
            catch (OperationCanceledException)
            {
                Assert.AreEqual(2, cleanups);
                Assert.IsTrue(bag.View.IsInteractive);
                Assert.AreSame(bag.View, pages.Current);
            }
            detail = new AnimatedItem { Clip = clip };
            var original = new InvalidOperationException("Shared effect failed");
            var broken = Effects.Group(
                enter: Native.Timeline(null, null, _ => cleanups++),
                shared: Effects.Async(_ => Task.FromException(original)));
            try
            {
                await pages.PushAsync(item, transition: broken);
                Assert.Fail("Failed transition committed");
            }
            catch (InvalidOperationException error)
            {
                Assert.AreSame(original, error);
                CollectionAssert.AreEqual(new[] { original }, _errors);
                _errors.Clear();
                Assert.AreEqual(3, cleanups);
                Assert.IsTrue(bag.View.IsInteractive);
                Assert.AreSame(bag.View, pages.Current);
            }
            var player = bag.View.GetRoot().Find("Body/Materials").gameObject.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = clip;
            var animation = Native.Timeline(null, null, _ => cleanups++);
            hold = new TaskCompletionSource<bool>();
            var child = bag.View.Tabs.SwitchAsync("Materials",
                transition: Effects.Group(enter: animation, shared: Effects.Async(_ =>
                {
                    arrivals++;
                    return hold.Task;
                })));
            while (arrivals < 3 && !child.IsCompleted)
                await Task.Yield();
            if (child.IsCompleted) child.GetResult();
            var pop = pages.PopAsync(transition: Effects.Async(_ =>
            {
                Assert.IsTrue(cleanups == 4 && bag.View.Tabs.CurrentName == "Equipment", "Parent exited before child rollback");
                return Task.CompletedTask;
            }));
            await Task.Yield();
            await Task.Yield();
            Assert.IsTrue(!pop.IsCompleted && cleanups == 3, "A pending child writer lost its page");
            hold.SetResult(true);
            try
            {
                await child;
                throw new InvalidOperationException("Child committed during parent exit");
            }
            catch (OperationCanceledException)
            {
                Assert.IsTrue(cleanups == 4, "Child cleanup did not run exactly once");
            }
            await pop;
        }
    }
}
