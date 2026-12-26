using EngineUI = global::UIFramework.Unity;
using System.Threading;
using System.Threading.Tasks;
using UIFramework;
using UIFramework.Unity;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UnityEngine.UI;

namespace StarCourt.UnityDemo
{
    public sealed class PurchaseView : EngineUI.UINode<int>
    {
        private UnityClient App => UnityClient.Instance;

        protected override Task OnInitializeAsync(CancellationToken token)
        {
            this.GetControl<Text>("Panel/Title").text = ClientStore.Items[Parameters];
            var purchase = this.CreateViewModel<ClientPurchaseVm>("Purchase");
            purchase.Initialize(App, Parameters, () => this.CloseAsync().AsTask());
            var quantityPicker = this.GetControl<Dropdown>("Panel/Quantity");
            this.GetBinder().TwoWay(quantityPicker, purchase.AsSource().Quantity,
                apply: static (picker, quantity) => picker.SetValueWithoutNotify(quantity - 1),
                subscribe: static (picker, edited) =>
                {
                    void SelectQuantity(int index)
                    {
                        edited(index + 1);
                    }
                    var changed = picker.onValueChanged;
                    changed.AddListener(SelectQuantity);
                    return () => changed.RemoveListener(SelectQuantity);
                });
            int unitPrice = ClientStore.Prices[Parameters];
            this.Bind("Purchase.Quantity", "Player.Gold", this.GetControl<Text>("Panel/Text").Bindable().Text,
                (int quantity, int gold) =>
                {
                    int total = unitPrice * quantity;
                    string detail = gold >= total ? "购买将增加背包库存，推进整装待发任务。" : $"还差 {total - gold} 金币。";
                    return $"数量 {quantity} · 合计 {total} 金币\n\n{detail}";
                });
            this.BindCommand("Purchase.Close", this.GetControl<Button>("Panel/Close").Bindable().Click);
            this.GetBinder().Command(this.GetControl<Button>("Panel/Buy"), purchase.AsSource().Buy);
            DismissRequested = _ => this.CloseAsync().AsTask();
            return Task.CompletedTask;
        }
    }
}
