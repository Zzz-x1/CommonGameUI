using System.Collections.ObjectModel;
using System.Globalization;
using UIFramework.Mvvm;

namespace ListLab
{
    [ViewModel]
    public sealed class InventoryVm
    {
#if LISTLAB_OBSERVABLE_COLLECTION
        [FieldNotify] public ObservableCollection<ItemVm> Items { get; set; } = new();
#else
        [FieldNotify] public ObservableList<ItemVm> Items { get; set; } = new();
#endif
    }

    [ViewModel]
    public sealed class ItemVm
    {
        private static readonly string[] Titles =
        {
            "Solar Relay", "Aether Drive", "Signal Coil", "Flux Capacitor", "Orbit Lens",
            "Nova Battery", "Polar Circuit", "Fusion Core", "Vector Chip", "Pulse Sensor",
            "Lunar Optics", "Photon Cell", "Prism Array", "Phase Module", "Ion Filter",
            "Plasma Regulator", "Arc Emitter", "Quantum Lens", "Helix Engine", "Echo Beacon"
        };

        [FieldNotify] public int Id { get; }
        [FieldNotify] public string Code { get; }
        [FieldNotify] public string Title { get; }
        [FieldNotify] public int Stock { get; set; }
        [FieldNotify] public int Price { get; set; }

        public ItemVm(int id)
        {
            Id = id;
            Code = "#" + id.ToString("D6", CultureInfo.InvariantCulture);
            Title = Titles[(id - 1) % Titles.Length];
            Stock = id * 17 % 101;
            Price = 1000 + id * 37 % 1000;
        }
    }
}
