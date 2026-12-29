using System.Globalization;
using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace ListLab
{
    public sealed class RowDisplay : MonoBehaviour
    {
        private static readonly Color32[] Categories =
        {
            new Color32(100, 233, 188, 255), new Color32(128, 173, 255, 255),
            new Color32(185, 154, 254, 255), new Color32(255, 184, 132, 255),
            new Color32(244, 141, 177, 255)
        };

        // Format bounded values once, outside the measured loop.
        private static readonly string[] Quantities = Labels(0, 101);
        private static readonly string[] Prices = Labels(1000, 1000);

        public Text Index, Title, Stock, Price;
        public Image Meter, Badge;

        private FrameMetrics _metrics;
        private bool _pooled;

        private void OnDisable()
        {
            // SetReady(false) deactivates the row itself. Hiding a parent is not recycling.
            if (!gameObject.activeSelf && _metrics != null) _pooled = true;
        }

        private void OnEnable()
        {
            if (!_pooled) return;
            _pooled = false;
            _metrics.Recycled();
        }

        private static string[] Labels(int start, int count)
        {
            var result = new string[count];
            for (int i = 0; i < count; i++)
                result[i] = (start + i).ToString(CultureInfo.InvariantCulture);
            return result;
        }

        // CommonGameUI calls this once per physical row. The source follows the recycled slot.
        internal static void Bind(IUINode row, BindingSource<ItemVm> source, FrameMetrics metrics)
        {
            var display = row.GetRoot().GetComponent<RowDisplay>();
            display._metrics = metrics;
            var bind = row.GetBinder();
            var item = source.AsSource();
            bind.Apply(display.Index, item.Code, static (text, code) => text.text = code);
            bind.Apply(display.Title, item.Title, static (text, name) => text.text = name);
            bind.Apply(display.Badge, item.Id, static (image, id) => image.color = Categories[(id - 1) % Categories.Length]);
            bind.Apply(display.Price, item.Price, static (text, value) => text.text = Prices[value - 1000]);
            bind.Apply(display, item.Stock, static (view, value) =>
            {
                view.Stock.text = Quantities[value];
                view.Meter.fillAmount = value / 100f;
            });
        }

        internal bool Displays(ItemVm item)
        {
            return Index.text == item.Code && Title.text == item.Title &&
                Stock.text == Quantities[item.Stock] && Price.text == Prices[item.Price - 1000] &&
                Mathf.Approximately(Meter.fillAmount, item.Stock / 100f) &&
                Badge.color == (Color)Categories[(item.Id - 1) % Categories.Length];
        }
    }
}
