using System.Threading;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace StarCourt.UnityDemo
{
    public sealed class ShopView : ClientView
    {
        protected override Task InitializeViewAsync(CancellationToken token)
        {
            var vm = this.CreateViewModel<ClientShopVm>("Shop");
            vm.Open = App.OpenPurchaseAsync;
            for (int i = 0; i < ClientStore.Items.Length; i++)
            {
                int id = i;
                vm.Items.Add(new ClientInventoryItemVm
                {
                    Id = id,
                    Text = ClientStore.Items[id] + "\n" + ClientStore.Prices[id] + " 金币\n查看与购买",
                    Open = () => vm.Select(id)
                });
            }
            this.GetBinder().Items(this.GetControl<ListView>("Cards"), vm.AsSource().Items,
                key: static item => item.Id, setup: SetupProduct);
            return Task.CompletedTask;
        }

        private void SetupProduct(IUINode row, BindingSource<ClientInventoryItemVm> source)
        {
            ViewBindings.SetupItem(row, source);
            row.GetBinder().Apply(row.GetRoot().GetComponent<Image>(), source.AsSource().Id, App.PlayerVm.AsSource().Gold,
                static (image, id, gold) => image.color = gold >= ClientStore.Prices[id] ? Color.white : new Color(.7f, .7f, .7f));
        }
    }
}
