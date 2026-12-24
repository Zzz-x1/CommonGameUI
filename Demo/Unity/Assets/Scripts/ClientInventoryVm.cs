using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using UIFramework.Mvvm;

namespace StarCourt.UnityDemo
{
    [ViewModel]
    public class ClientInventoryVm
    {
        [FieldNotify] public ObservableCollection<ClientInventoryItemVm> Items { get; set; } = new ObservableCollection<ClientInventoryItemVm>();
    }

    [ViewModel]
    public class ClientInventoryItemVm
    {
        [FieldNotify] public int Id { get; set; }
        [FieldNotify] public string Text { get; set; } = "";
        public Func<Task> Open { get; set; }

        [Command]
        public Task Select()
        {
            return Open();
        }
    }
}
