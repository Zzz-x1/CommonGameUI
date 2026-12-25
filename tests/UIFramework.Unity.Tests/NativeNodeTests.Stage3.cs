using System.Collections;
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
                BindClick("Close", CloseSelfAsync);
            }

            protected override void OnSetArgs(int item)
            {
                this.GetControl<Text>("Label").text = item.ToString();
            }
        }

        [UnityTest, Timeout(20000)]
        public IEnumerator Stage3InventoryStackAndIndependentComparisonCards()
        {
            yield return Await(RunInventory());
        }

        private async Task RunInventory()
        {
            var mount = new GameObject("Pages", typeof(RectTransform));
            mount.transform.SetParent(_canvas.transform, false);
            var pages = await _ui.Root.CreateContainerAsync<StackContainerNode>("Pages", (RectTransform)mount.transform);
            var inventory = Views.Inventory;
            var item = Views.Comparison;
            var bag = await pages.PushAsync(inventory);
            var root = bag.View.GetRoot();
            var equipment = (EquipmentView)bag.View.Tabs.GetChild("Equipment");
            Assert.AreSame(root.Find("Body/Equipment"), equipment.GetRoot());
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
            await _windows.HideAsync(left);
            Assert.IsFalse(left.View.GetRoot().gameObject.activeInHierarchy);
            Assert.IsTrue(right.View.IsInteractive);
            await _windows.ShowAsync(left);
            right.View.GetControl<Button>("Close").onClick.Invoke();
            Assert.IsFalse(right.View.IsInteractive);
            var closeRight = _windows.CloseAsync(right);
            await _windows.CloseAsync(left);
            await closeRight;
            await pages.PopAsync();
            Assert.AreEqual(1, equipment.Closes);
            var again = await pages.PushAsync(inventory);
            Assert.AreSame(root, again.View.GetRoot());
            Assert.AreEqual(2, equipment.Opens);
            Assert.AreSame(selected, again.View.Tabs.GetChild("Materials"));
            Assert.IsFalse(materials.activeSelf);
            await pages.PopAsync();
            await pages.ClearCacheAsync<InventoryView>();
            Assert.AreEqual(4, _loader.Releases);
        }
    }
}
