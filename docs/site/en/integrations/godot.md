# Godot integration

Follow [Godot Getting Started](../getting-started/godot.md) for setup.

Create `UIContext` on Godot’s scene thread and use CommonGameUI only there. After loading data, [return to that thread](../manual/async-and-errors.md#resuming-on-the-ui-thread) before updating a bound ViewModel or opening a window.

## Resources and controls

- Attach a business script inheriting the adapter UINode (Control) to the PackedScene root; register res:// paths.
- Empty mounts/full-screen roots use MouseFilter.Ignore; actual panels receive input.
- AttachToAsync/BindAsync borrow Controls. GetControl accesses widgets by relative path.

```csharp
var ui = UI.Create(this);
ui.Register<InventoryView>("res://UI/Inventory.tscn");
var windows = await ui.Root.CreateContainerAsync<PanelContainerNode>("Windows", mount);
var inventory = await windows.OpenAsync<InventoryView>();
Button close = inventory.GetControl<Button>("Content/Close");
```

When `BindClick("Save", SaveAsync, protect: this)` locks the View, the Godot adapter also blocks mouse input and focus on both internal scrollbars of each `ScrollContainer`, including `ListView`. When the View unlocks, each bar regains the `MouseFilter` and `FocusMode` it had just before that lock. For example, a scrollbar disabled after the first save stays disabled after the second save.

## Native button events

Configure focus neighbors and Tab order for keyboard and controller navigation. Select or restore the intended control with `GrabFocus()`. If Tab reaches a background button, Enter can still trigger its native signal or toggle its state.

In a typed View, prefer `BindClick("Content/Sell", SellItem)`. If you subscribe directly with `button.Pressed += OnSellRequested`, manage the subscription yourself and [check the owning View](../manual/input-and-focus.md#native-events-and-custom-handlers) in the handler. Remove the listener when the owning View is disposed.

## Key points

- Use `ui.BindLifetime(sceneRoot)` for a scene, or `node.BindLifetime(owner)` for a node; see [Lifecycle](../manual/lifecycle.md).
- Call Create on the scene thread after owner enters the tree. Replace loader/logger as needed.
- Animate independent content wrappers so layout Containers do not overwrite Slide/Scale positions.
- The framework disposes dynamic scenes; original scenes own borrowed controls. Transfer new-control ownership with owned: true.
- The default loader calls `ResourceLoader.Load` synchronously on the scene thread; `LoadAsync` returns a completed task and does not mean background loading. Loading cannot be interrupted, but cancellation is checked after it returns. Await `ui.DisposeAsync()` before releasing scenes.

[Godot API](../api/godot.md) · [Resources](../manual/resources.md)
