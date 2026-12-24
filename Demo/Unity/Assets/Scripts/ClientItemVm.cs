using System;
using UIFramework.Mvvm;
namespace StarCourt.UnityDemo
{
    [ViewModel]
    public class ClientItemVm : IDisposable
    {
        private ClientStore _store;
        private int _id;
        [FieldNotify] public string Name { get; set; } = "";
        [FieldNotify] public string FavoriteLabel { get; set; } = "";
        [FieldNotify] public string Description { get; set; } = "";
        public void Initialize(ClientStore store, int id) { _store = store; SelectItem(id); _store.Changed += Refresh; }
        public void SelectItem(int id) { _id = id; Name = ClientStore.Items[id]; Refresh(); }
        [Command]
        public void ToggleFavorite()
        {
            _store.Change(state => state.Favorites[_id] = !state.Favorites[_id]);
        }

        private void Refresh()
        {
            FavoriteLabel = _store.State.Favorites[_id] ? "取消收藏" : "收藏";
            Description = "攻击 +" + (80 + _id * 15) + "\n\n持有 " + _store.State.Inventory[_id] + " 份\n\n装备可在角色档案中更换。";
        }
        public void Dispose() => _store.Changed -= Refresh;
    }
    [ViewModel]
    public class ClientPurchaseVm : IDisposable
    {
        private UnityClient _app;
        private Func<System.Threading.Tasks.Task> _close;
        private int _id;
        [FieldNotify] public int Quantity { get; set; } = 1;
        [FieldNotify(nameof(Quantity))] public bool CanBuy => _app.Store.State.Gold >= ClientStore.Prices[_id] * Quantity;
        public void Initialize(UnityClient app, int id, Func<System.Threading.Tasks.Task> close)
        {
            _app = app;
            _id = id;
            _close = close;
            _app.Store.Changed += RefreshBudget;
        }
        private void RefreshBudget() => this.NotifyChanged(nameof(CanBuy));
        public void Dispose() => _app.Store.Changed -= RefreshBudget;
        [Command] public System.Threading.Tasks.Task Close() => _close();
        [Command(CanExecute = nameof(CanBuy))] public async System.Threading.Tasks.Task Buy()
        {
            int quantity = Quantity;
            if (!await _app.AskAsync("花费 " + ClientStore.Prices[_id] * quantity + " 金币购买？")) return;
            _app.Store.Buy(_id, quantity);
            await _app.RewardAsync(ClientStore.Items[_id] + " × " + quantity + "\n\n已保存至背包");
        }
    }
}
