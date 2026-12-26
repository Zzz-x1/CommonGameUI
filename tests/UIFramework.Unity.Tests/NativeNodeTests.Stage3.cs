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
        private sealed class EquipmentView : TabView
        {
            internal int Sorts, Opens, Closes;

            protected override void OnCreate()
            {
                BindClick("Sort", () => Sorts++);
            }

            protected override void OnOpen()
            {
                Opens++;
            }

            protected override void OnClose()
            {
                Closes++;
            }
        }

        [UIFramework.Window("Tests/Inventory", CacheMode = NodeCacheMode.KeepAlive)]
        internal sealed class InventoryView : WindowView
        {
            internal EmbeddedTabs Tabs;
            internal UIOperation Switch;

            protected override void OnCreate()
            {
                Tabs = BindTabs("Body", initial: "Equipment");
                Tabs.BindView<EquipmentView>("Equipment");
                BindClick("MaterialsButton", SelectMaterials);
            }

            private UIOperation SelectMaterials()
            {
                Switch = Tabs.SwitchAsync("Materials");
                return Switch;
            }
        }

        [UIFramework.Window("Tests/Item", WindowMode = WindowInstanceMode.Multiple)]
        internal sealed class ComparisonView : WindowView<int>
        {
            protected override void OnCreate()
            {
                BindClick("Close", () => Self.CloseAsync());
            }

            protected override void OnSetArgs(int item)
            {
                this.GetControl<Text>("Label").text = item.ToString();
            }
        }

        private Task<StackContainerNode> CreateStack()
        {
            var mount = new GameObject("Pages", typeof(RectTransform));
            mount.transform.SetParent(_canvas.transform, false);
            return _ui.Root.CreateContainerAsync<StackContainerNode>("Pages", (RectTransform)mount.transform);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator PopToContinuesWhenUnityDestroysTheMiddlePage()
        {
            yield return Await(ReturnPastDestroyedPage());
        }

        private async Task ReturnPastDestroyedPage()
        {
            var pages = await CreateStack();
            var bag = await pages.PushAsync(Views.Inventory);
            var middle = await pages.PushAsync(Views.Comparison, 1001);
            var top = await pages.PushAsync(Views.Comparison, 1002);
            await DestroyDuringReturn(pages, top.View, middle.View.GetRoot().gameObject,
                async effect => await pages.PopToAsync(bag, transition: effect), () => _loader.Releases);
            Assert.AreSame(bag.View, pages.Current);
            Assert.IsTrue(bag.View.GetControl<Button>("MaterialsButton").IsInteractable());
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator RegisteredPopToContinuesWhenUnityDestroysTheMiddlePage()
        {
            yield return Await(ReturnPastDestroyedNativeWindow());
        }

        private async Task ReturnPastDestroyedNativeWindow()
        {
            _ui.Register<NativeWindow>("Tests/Window", view => view.Configured = true, WindowInstanceMode.Multiple);
            var pages = await CreateStack();
            var target = await pages.PushAsync<NativeWindow>();
            var middle = await pages.PushAsync<NativeWindow>();
            var top = await pages.PushAsync<NativeWindow>();
            await DestroyDuringReturn(pages, top, middle.gameObject, effect =>
            {
                top.Transition = effect;
                return pages.PopToAsync(target);
            }, () => middle.Disposals + top.Disposals);
            Assert.AreSame(target, pages.Current);
            Assert.IsTrue(target.CloseControl.IsInteractable());
            Assert.AreEqual(1, middle.Disposals);
            Assert.AreEqual(1, top.Disposals);
        }

        private async Task DestroyDuringReturn(StackContainerNode pages, IUINode top, GameObject middle,
            Func<IUITransition, Task> popTo, Func<int> releases)
        {
            var hold = new TaskCompletionSource<bool>();
            int starts = 0;
            CancellationToken playback = default;
            var returning = popTo(UIFramework.Transitions.Async(context =>
            {
                starts++;
                playback = context.CancellationToken;
                return hold.Task;
            }));
            try
            {
                for (int frame = 0; frame < 90 && starts == 0 && !returning.IsCompleted; frame++)
                    await Task.Yield();
                Assert.AreEqual(1, starts);
                UnityEngine.Object.Destroy(middle);
                for (int frame = 0; frame < 90 && pages.History.Count != 2 && !returning.IsCompleted; frame++)
                    await Task.Yield();
                Assert.AreEqual(1, releases());
                Assert.AreSame(top, pages.Current);
                Assert.AreEqual(2, pages.History.Count);
                Assert.IsFalse(returning.IsCompleted);
                Assert.IsFalse(playback.IsCancellationRequested);
            }
            finally
            {
                hold.SetResult(true);
            }
            await returning;
            Assert.AreEqual(1, starts);
            Assert.AreEqual(2, releases());
            Assert.AreEqual(1, pages.History.Count);
            Assert.IsTrue(pages.Current.IsInteractive);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator Stage3InventoryStackAndIndependentComparisonCards()
        {
            yield return Await(RunInventory());
        }

        private async Task RunInventory()
        {
            var pages = await CreateStack();
            var inventory = Views.Inventory;
            var item = Views.Comparison;
            var bag = await pages.PushAsync(inventory);
            var root = bag.View.GetRoot();
            var equipment = (EquipmentView)bag.View.Tabs.GetChild("Equipment");
            Assert.AreSame(root.Find("Body/Equipment"), equipment.GetRoot());
            Assert.IsFalse(bag.View.IsNested);
            Assert.IsTrue(bag.View.Tabs.IsNested && equipment.IsNested);
            var materials = root.Find("Body/Materials").gameObject;
            await Task.Yield();
            Assert.AreEqual(1, bag.View.Tabs.Children.Count);
            Assert.IsFalse(materials.activeSelf);
            equipment.GetControl<Button>("Sort").onClick.Invoke();
            Assert.AreEqual(1, equipment.Sorts);
            var button = bag.View.GetControl<Button>("MaterialsButton");
            button.onClick.Invoke();
            Assert.IsFalse(button.IsInteractable());
            await bag.View.Switch;
            var selected = bag.View.Tabs.GetChild("Materials");
            Assert.AreSame(materials.transform, selected.GetRoot());
            Assert.IsTrue(button.IsInteractable() && materials.activeInHierarchy);
            Assert.IsFalse(equipment.GetRoot().gameObject.activeInHierarchy);
            await pages.PushAsync(item, 1001);
            Assert.IsFalse(root.gameObject.activeInHierarchy);
            await pages.PopToAsync(bag);
            Assert.AreEqual("Materials", bag.View.Tabs.CurrentName);
            Assert.IsTrue(materials.activeInHierarchy);

            var a = _windows.OpenAsync(item, 1001);
            var b = _windows.OpenAsync(item, 1002);
            var left = await a;
            var right = await b;
            Assert.Less(left.View.GetRoot().GetSiblingIndex(), right.View.GetRoot().GetSiblingIndex());
            Assert.AreEqual("1002", right.View.GetControl<Text>("Label").text);
            await left.HideAsync();
            Assert.IsFalse(left.View.GetRoot().gameObject.activeInHierarchy);
            Assert.IsTrue(right.View.IsInteractive);
            await left.ShowAsync();
            right.View.GetControl<Button>("Close").onClick.Invoke();
            Assert.IsTrue(right.View.IsInteractive);
            var closeRight = right.CloseAsync();
            Assert.IsFalse(closeRight.IsCompleted);
            Assert.IsTrue(right.View.IsInteractive);
            await left.CloseAsync();
            await closeRight;
            await pages.PopAsync();
            Assert.AreEqual(1, equipment.Closes);
            Assert.IsEmpty(pages.Children);
            Assert.AreEqual("CacheRoot", root.parent.name);
            Assert.IsFalse(root.gameObject.activeInHierarchy || equipment.IsInteractive);
            var previous = pages.GetRoot();
            await pages.DestroyAsync();
            UnityEngine.Object.Destroy(previous.gameObject);
            await Task.Yield();
            pages = await CreateStack();
            var again = await pages.PushAsync(inventory);
            Assert.AreNotSame(bag, again);
            Assert.AreSame(pages, again.View.Parent);
            Assert.AreSame(pages.GetRoot(), root.parent);
            Assert.AreSame(root, again.View.GetRoot());
            Assert.AreEqual(2, equipment.Opens);
            Assert.AreSame(selected, again.View.Tabs.GetChild("Materials"));
            Assert.IsFalse(materials.activeSelf);
            await pages.PopAsync();
            await _ui.ClearCacheAsync<InventoryView>();
            Assert.AreEqual(4, _loader.Releases);
            Assert.AreEqual(NodeState.Disposed, equipment.State);
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator BorrowedPrefabKeepsItsAuthoredChild()
        {
            yield return Await(ReleaseBorrowedPrefab());
        }

        private async Task ReleaseBorrowedPrefab()
        {
            var prefab = Resources.Load<GameObject>("Tests/Inventory");
            var instance = UnityEngine.Object.Instantiate(prefab, _canvas.transform, false);
            var root = (RectTransform)instance.transform;
            var original = (RectTransform)root.Find("Body/Equipment");
            var owner = new UIFramework.UINode();
            var card = new UIFramework.UINode();
            await owner.AttachToAsync(_ui.Root, "Room", root);
            await card.AttachToAsync(owner, "Equipment", original);
            Assert.IsTrue(card.IsNested);
            await owner.DestroyAsync();
            await Task.Yield();
            Assert.AreEqual(NodeState.Disposed, card.State);
            Assert.IsTrue(original);
            Assert.AreSame(original, root.Find("Body/Equipment"));
        }
    }
}
