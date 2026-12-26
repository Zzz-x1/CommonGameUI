using Godot;
using System.Runtime.CompilerServices;

namespace UIFramework.Godot;

/// <summary>Owned scene root or borrowed embedded Control. All access belongs to the scene thread.</summary>
public sealed class UIElement : IWindowElement, IEmbeddedPages, IUIResourceNodeProvider, ITransitionLayout, IUIElementHierarchy
{
    private sealed class WindowButton(BaseButton button) : IWindowButtonGate
    {
        public void Protect(bool blocked)
        {
            if (!GodotObject.IsInstanceValid(button)) return;
            var state = GetState(button);
            state.Blocked = blocked;
            state.Apply();
        }

        public event Action Clicked
        {
            add { button.Pressed += value; }
            remove
            {
                if (GodotObject.IsInstanceValid(button)) button.Pressed -= value;
            }
        }
    }

    private sealed class ControlState(Control control)
    {
        internal Control.MouseFilterEnum Mouse = control.MouseFilter;
        internal Control.FocusModeEnum Focus = control.FocusMode;
        internal bool Interactive = true, Blocked;

        internal void Apply()
        {
            control.MouseFilter = Interactive && !Blocked ? Mouse : Control.MouseFilterEnum.Ignore;
            control.FocusMode = Interactive && !Blocked ? Focus : Control.FocusModeEnum.None;
        }
    }
    private static readonly ConditionalWeakTable<Control, ControlState> Defaults = new();
    private readonly bool _owned;
    private bool _disposed;
    private bool _lifetimeEnding;
    private readonly UIElement? _lifetimeOwner;
    internal bool IsLifetimeEnding => _lifetimeEnding || (_lifetimeOwner?.IsLifetimeEnding ?? false);
    internal void BeginLifetimeDisposal() => _lifetimeEnding = true;
    internal bool DisplayWasDestroyed => !_disposed && IsLifetimeEnding && (!GodotObject.IsInstanceValid(Control) || Control.IsQueuedForDeletion());
    private readonly string _name;

    public UIElement(Control control, bool owned = false) : this(control, owned, null) { }
    internal UIElement(Control control, bool owned, UIElement? lifetimeOwner)
    {
        _lifetimeOwner = lifetimeOwner;
        Control = control ?? throw new ArgumentNullException(nameof(control));
        _name = control.Name;
        _owned = owned;
        foreach (var child in Enumerate(control))
            GetState(child);
    }


    bool IUIElementHierarchy.IsNestedIn(IUIElement parent)
    {
        VerifyAlive();
        return !_owned && parent is UIElement mount && mount.Control.IsAncestorOf(Control);
    }

    IUIElement IUIElementHierarchy.CreateCacheRoot()
    {
        VerifyAlive();
        var root = new Control
        {
            Name = "CacheRoot",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ProcessMode = global::Godot.Node.ProcessModeEnum.Disabled
        };
        Control.GetTree().Root.AddChild(root, false, global::Godot.Node.InternalMode.Back);
        return new UIElement(root, owned: true);
    }

    void IUIElementHierarchy.Reparent(IUIElement? mount)
    {
        VerifyAlive();
        if (mount is not UIElement target)
            throw new InvalidOperationException("Expected a Godot Control mount.");
        target.VerifyAlive();
        Control.Reparent(target.Control, keepGlobalTransform: false);
    }

    public void PrepareLayout()
    {
        VerifyAlive();
        // A newly shown page can still have deferred container sorts before its first draw.
        foreach (var control in Enumerate(Control))
        {
            if (control is not global::Godot.Container container) continue;
            container.Notification((int)global::Godot.Container.NotificationPreSortChildren);
            container.Notification((int)global::Godot.Container.NotificationSortChildren);
        }
    }

    public void BindWindowLifetime(WindowViewBase view)
    {
        VerifyAlive();
        LifetimeRunner.Get(Control.GetTree()).BindIntrinsic(view, Control);
    }

    public IWindowButton GetButton(string path)
    {
        VerifyAlive();
        return new WindowButton(Control.GetNode<BaseButton>(path)
            ?? throw new KeyNotFoundException($"Missing window button '{path}'."));
    }

    public IEnumerable<KeyValuePair<string, IWindowElement>> Pages(string path)
    {
        VerifyAlive();
        var mount = Control.GetNodeOrNull<Control>(path)
            ?? throw new KeyNotFoundException($"Missing page mount '{path}'.");
        foreach (var child in mount.GetChildren())
        {
            if (child is not Control page) throw new InvalidOperationException($"Expected a Control under '{path}'.");
            yield return new(page.Name.ToString(), new UIElement(page, false, this));
        }
    }

    public IUINode GetNode(Type businessType)
    {
        VerifyAlive();
        if (Control is not IUINode owner || !businessType.IsInstanceOfType(owner))
            throw new InvalidOperationException($"UI scene root must use the business script {businessType.FullName}.");
        return owner;
    }
    public Control Control { get; }
    public T Get<T>(string path) where T : global::Godot.Node => Control.GetNode<T>(path);

    private void VerifyAlive()
    {
        if (_disposed || !GodotObject.IsInstanceValid(Control) || Control.IsQueuedForDeletion())
            throw new ObjectDisposedException(nameof(UIElement), $"Display '{_name}' is no longer available.");
    }

    public void SetVisible(bool visible) { if (DisplayWasDestroyed) return; VerifyAlive(); Control.Visible = visible; }
    public void SetInteractive(bool interactive)
    {
        if (DisplayWasDestroyed) return;
        VerifyAlive();
        foreach (var control in Enumerate(Control))
        {
            // Mouse/focus gating must not overwrite a business-controlled Button.Disabled value.
            var state = GetState(control);
            state.Interactive = interactive;
            state.Apply();
            // GetChildren() skips the internal scrollbars.
            if (control is ScrollContainer scroll)
            {
                ApplyScrollBar(scroll.GetVScrollBar(), interactive);
                ApplyScrollBar(scroll.GetHScrollBar(), interactive);
            }
        }
    }

    private static ControlState GetState(Control control)
    {
        return Defaults.GetValue(control, static c => new(c));
    }

    private static void ApplyScrollBar(ScrollBar bar, bool interactive)
    {
        var state = GetState(bar);
        if (state.Interactive == interactive) return;
        if (!interactive)
        {
            // The project can change navigation between page locks.
            state.Mouse = bar.MouseFilter;
            state.Focus = bar.FocusMode;
        }
        state.Interactive = interactive;
        state.Apply();
    }

    public void BringToFront() { if (DisplayWasDestroyed) return; VerifyAlive(); Control.MoveToFront(); }
    public object CaptureOrder() { VerifyAlive(); return Control.GetIndex(); }
    public void RestoreOrder(object order)
    {
        if (DisplayWasDestroyed) return;
        VerifyAlive();
        if (order is not int index) throw new ArgumentException("Expected a Godot sibling index.", nameof(order));
        Control.GetParent().MoveChild(Control, index);
    }
    public ValueTask DisposeAsync()
    {
        if (_disposed) return default;
        if (DisplayWasDestroyed) { _disposed = true; return default; }
        if (!GodotObject.IsInstanceValid(Control) || Control.IsQueuedForDeletion())
            throw new ObjectDisposedException(nameof(UIElement), "Display was destroyed before its logical owner.");
        if (_owned)
        {
            // Remove the disposed display from sibling ordering immediately. QueueFree alone
            // leaves a stale child until frame end while the next transition captures indices.
            var parent = Control.GetParent();
            if (parent != null) parent.RemoveChild(Control);
            Control.QueueFree();
        }
        _disposed = true;
        return default;
    }

    internal static IEnumerable<Control> Enumerate(global::Godot.Node root)
    {
        if (root is Control control) yield return control;
        foreach (var child in root.GetChildren())
            foreach (var nested in Enumerate(child)) yield return nested;
    }
}
