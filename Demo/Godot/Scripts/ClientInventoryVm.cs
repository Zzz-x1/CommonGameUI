using System.Collections.ObjectModel;
using Godot;
using UIFramework.Mvvm;

namespace HierarchyDemo;
[ViewModel]
public class ClientInventoryVm
{
    [FieldNotify] public ObservableCollection<ClientInventoryItemVm> Equipment { get; set; } = new();
    [FieldNotify] public ObservableCollection<ClientInventoryItemVm> Materials { get; set; } = new();
}
[ViewModel]
public class ClientInventoryItemVm
{
    [FieldNotify] public int Id { get; set; }
    [FieldNotify] public string Title { get; set; } = "";
    [FieldNotify] public string Info { get; set; } = "";
    [FieldNotify] public Texture2D Icon { get; set; } = null!;
    public Func<Task> Open { get; set; } = null!;
    [Command] public Task Select() => Open();
}
