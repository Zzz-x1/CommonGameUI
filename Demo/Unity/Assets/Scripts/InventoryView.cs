using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UnityEngine;
using UINode = global::UIFramework.UINode;
using EngineUI = global::UIFramework.Unity;

namespace StarCourt.UnityDemo
{
    public sealed class InventoryView : ClientView
    {
        private ClientInventoryVm _inventory;
        private bool _favoritesOnly;
        public TabContainerNode Tabs { get; private set; }

        protected override async Task InitializeViewAsync(CancellationToken token)
        {
            Tabs = await this.CreateContainerAsync<TabContainerNode>("Categories", this.GetControl<RectTransform>("Pages"), token);
            foreach (var name in new[] { "装备", "材料" })
            {
                await Tabs.BindAsync(name, new UINode { Transition = EngineUI.Transitions.Fade(.2) }, this.GetControl<RectTransform>("Pages/" + name), token);
                var item = name;
                Bindings.Button("Tabs/" + name, () => Tabs.CurrentName == item ? Task.CompletedTask : Tabs.SwitchAsync(item));
            }
            await Tabs.SwitchAsync("装备", false, token);
            _inventory = this.CreateViewModel<ClientInventoryVm>("Inventory");
            var list = this.GetControl<ListView>("Pages/装备");
            Bindings.Button("Tabs/Favorites", () =>
            {
                _favoritesOnly = !_favoritesOnly;
                Refresh();
                return Tabs.CurrentName == "装备" ? Task.CompletedTask : Tabs.SwitchAsync("装备");
            });
            this.GetBinder().Items(list, _inventory.AsSource().Items, key: static item => item.Id, setup: ViewBindings.SetupItem);
        }

        protected override void Refresh()
        {
            var ids = Enumerable.Range(0, ClientStore.Items.Length).Where(id => !_favoritesOnly || Data.Favorites[id]).ToArray();
            _inventory.Items.ApplySnapshot(ids, static item => item.Id, static id => id,
                id => new ClientInventoryItemVm { Id = id, Text = Describe(id), Open = () => App.OpenItemAsync(id) },
                (item, id) => item.Text = Describe(id));
            Bindings.Text("Tabs/Favorites/Text", _favoritesOnly ? "显示全部" : "只看收藏");
            Bindings.Text("Pages/材料/Text", "经验手记 × " + Data.Materials + "\n\n角色每次培养消耗 2 份手记与 300 金币。");
        }

        private string Describe(int id)
        {
            string favorite = Data.Favorites[id] ? " · 已收藏" : "";
            return $"{ClientStore.Items[id]}{favorite}\n拥有 {Data.Inventory[id]} · 攻击 +{80 + id * 15}";
        }
    }
}
