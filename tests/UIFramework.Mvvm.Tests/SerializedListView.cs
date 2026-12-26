namespace UIFramework.Mvvm.Tests;

internal sealed class TestSlots(params (BindingRule Rule, object Target)[] rows) : IViewBindingSlots
{
    public int Count => rows.Length;
    public Type CommandTargetType => typeof(ICommandTarget);

    public bool IsEnabled(int slot)
    {
        return true;
    }

    public BindingRule GetRule(int slot)
    {
        return rows[slot].Rule;
    }

    public object GetTarget(int slot)
    {
        return rows[slot].Target;
    }

    public ICommandTarget CreateCommandTarget(object target)
    {
        return (ICommandTarget)target;
    }
}

internal sealed class SerializedListView : ISerializedListViewport
{
    public ListViewState State { get; } = new();
    public ListLayout Layout { get; } = new(100, 10, buffer: 0, budget: 128);
    public float Offset { get; set; }
    public float ViewportSize { get; set; } = 1000;
    internal readonly List<UINode> Rows = new();
    internal readonly Queue<Task> Gates = new();
    internal Action<UINode>? Configure;
    internal Func<IUINode, IViewBindingSlots>? Template;
    internal int Placements, Setups, LayoutChanges;
    internal IReadOnlyList<IUINode> Ordered
    {
        get
        {
            var rows = new List<IUINode>();
            this.ForEachVisibleItem((node, _) => rows.Add(node));
            return rows;
        }
    }
    internal IEnumerable<object> Items => Ordered.Select(row => row.GetViewModel<object>("Item"));

    internal void Bind(IUINode owner, string path = "Player.Items", string key = "Id", bool preview = false)
    {
        var rule = new BindingRule(ViewBindingKind.Collection, path, itemKey: key);
        ViewBindingPlans.Apply(owner.Node, new TestSlots((rule, this)), preview);
    }

    public IViewBindingSlots GetRowBindings(IUINode row)
    {
        Setups++;
        return Template?.Invoke(row) ?? new TestSlots();
    }

    public void SetExtent(float extent)
    {
        LayoutChanges++;
    }

    public async Task<IUINode> CreateRowAsync(IUINode owner, CancellationToken token)
    {
        var row = new UINode();
        Rows.Add(row);
        Configure?.Invoke(row);
        await row.AttachAsync(owner, "Item" + Rows.Count, initiallyVisible: true);
        // Deliberately allow native work to finish after its cancellation.
        if (Gates.Count != 0) await Gates.Dequeue();
        return row;
    }

    public void Place(IUINode row, float x, float y, float width, float height)
    {
        Placements++;
    }

    public void SetReady(IUINode row, bool ready)
    {
    }
}
