using Godot;
using UIFramework.Godot;

namespace UIFramework.Mvvm.Godot;

/// <summary>Fixed-size cells in a native scroll container. The viewport owns its content control.</summary>
[Tool, GlobalClass]
public partial class ListView : ScrollContainer, ISerializedListViewport
{
    internal sealed class Row(Control control) : global::UIFramework.UINode
    {
        private bool _ready;

        internal void SetReady(bool ready)
        {
            _ready = ready;
            // The native parent reveals a prepared page before logical visibility and input commit.
            if (State == NodeState.Ready) control.Visible = ready;
        }

        protected override void OnApplyState()
        {
            // A parent can be shown again while this physical row is still in the pool.
            if (!_ready) control.Hide();
        }
    }

    [Export] public PackedScene RowTemplate { get; set; } = null!;
    [Export] public Vector2 CellSize { get; set; } = new(240, 96);
    /// <summary>Columns for vertical scrolling, rows for horizontal scrolling.</summary>
    [Export(PropertyHint.Range, "1,64,1,or_greater")] public int Lanes { get; set; } = 1;
    [Export] public bool Horizontal { get; set; }
    [Export] public Vector2 Spacing { get; set; }
    /// <summary>Left, top, right and bottom padding in pixels.</summary>
    [Export] public Vector4 Padding { get; set; }
    /// <summary>Extra lines on either side of the visible cells.</summary>
    [Export(PropertyHint.Range, "0,64,1,or_greater")] public int Buffer { get; set; } = 1;
    /// <summary>Maximum new cells created per frame.</summary>
    [Export(PropertyHint.Range, "1,256,1,or_greater")] public int Budget { get; set; } = 32;

    private Control _content = null!;
    private ScrollBar _bar = null!;
    private Vector2? _themeMargins;
    private bool _drawFocusBorder;

    public ListViewState State { get; } = new();
    public ListLayout Layout => new(CellSize.X, CellSize.Y, Lanes, Horizontal, Spacing.X, Spacing.Y,
        Padding.X, Padding.Y, Padding.Z, Padding.W, Buffer, Budget);

    public float ViewportSize
    {
        get
        {
            if (_drawFocusBorder != DrawFocusBorder)
                _themeMargins = null;
            var margins = _themeMargins ??= MeasureMargins();
            return Math.Max(0f, Horizontal ? Size.X - margins.X : Size.Y - margins.Y);
        }
    }

    public float Offset
    {
        get => (float)Bar.Value;
        set => Bar.Value = value;
    }

    private ScrollBar Bar => Horizontal ? GetHScrollBar() : GetVScrollBar();

    internal Control Content
    {
        get
        {
            if (_content != null) return _content;
            _content = new Control { Name = "Content", MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_content);
            return _content;
        }
    }

    public override void _Ready()
    {
        // Keep the editor's authored scrolling options intact outside playback.
        if (!Engine.IsEditorHint())
        {
            HorizontalScrollMode = Horizontal ? ScrollMode.Auto : ScrollMode.Disabled;
            VerticalScrollMode = Horizontal ? ScrollMode.Disabled : ScrollMode.Auto;
        }
        _ = Content;
        _bar = Bar;
        _bar.ValueChanged += Scrolled;
        _bar.Changed += RangeChanged;
        Resized += State.Invalidate;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationThemeChanged)
        {
            _themeMargins = null;
            State.Invalidate();
        }

        // Reparenting a cached window exits and re-enters the tree without a second _Ready.
        // The viewport, its native subscriptions and its bound rows have one shared lifetime.
        if (what != NotificationPredelete) return;
        if (_bar != null)
        {
            Resized -= State.Invalidate;
            if (GodotObject.IsInstanceValid(_bar))
            {
                _bar.ValueChanged -= Scrolled;
                _bar.Changed -= RangeChanged;
            }
        }
        State.Dispose();
    }

    private Vector2 MeasureMargins()
    {
        // ScrollContainer reserves the larger of the panel and focus margins on each side.
        _drawFocusBorder = DrawFocusBorder;
        var panel = GetThemeStylebox("panel");
        var focus = _drawFocusBorder ? GetThemeStylebox("focus") : null;

        float Margin(Side side)
        {
            float value = panel.GetMargin(side);
            return focus == null ? value : Math.Max(value, focus.GetMargin(side));
        }

        return new Vector2(Margin(Side.Left) + Margin(Side.Right),
            Margin(Side.Top) + Margin(Side.Bottom));
    }

    private void RangeChanged()
    {
        // Toggling the focus border can resize the page without changing the theme or offset.
        if (_drawFocusBorder != DrawFocusBorder) State.Invalidate();
    }

    private void Scrolled(double value)
    {
        State.Invalidate();
    }

    public void SetExtent(float extent)
    {
        Content.CustomMinimumSize = Horizontal ? new Vector2(extent, 0) : new Vector2(0, extent);
        // Godot normally updates the scrollbar on a deferred layout pass. A simultaneous
        // ScrollTo request must clamp against the new content size immediately.
        var bar = Bar;
        float page = ViewportSize;
        bar.MaxValue = Math.Max(page, extent);
        bar.Page = page;
    }

    IViewBindingSlots ISerializedListViewport.GetRowBindings(IUINode row)
    {
        return row.GetRoot().GetChildren().OfType<MvvmBindings>().SingleOrDefault()
            ?? throw new InvalidOperationException("Add MvvmBindings under the ListView row scene root.");
    }

    public async Task<IUINode> CreateRowAsync(IUINode owner, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (RowTemplate == null) throw new InvalidOperationException("Set the ListView row scene.");
        var instance = RowTemplate.Instantiate();
        if (instance is not Control control)
        {
            instance.Free();
            throw new InvalidOperationException("A ListView row scene needs a Control root.");
        }

        control.Hide();
        control.SetAnchorsPreset(LayoutPreset.TopLeft);
        Content.AddChild(control);
        var row = new Row(control);
        var display = new UIElement(control, owned: true);
        try
        {
            await row.AttachAsync(owner, $"Row_{control.GetInstanceId()}", display, token, initiallyVisible: true);
            return row;
        }
        catch
        {
            if (row.State == NodeState.Detached) await display.DisposeAsync();
            throw;
        }
    }

    public void Place(IUINode row, float x, float y, float width, float height)
    {
        var control = row.GetRoot();
        control.Position = new Vector2(x, y);
        control.Size = new Vector2(width, height);
    }

    public void SetReady(IUINode row, bool ready)
    {
        ((Row)row).SetReady(ready);
    }
}
