# Transitions and conditions

Fade inventory in from the lobby, slide it in from the shop, and use a short return animation.

## Typed windows and embedded tabs

Open an item from inventory. Fade the inventory, slide in the details and move the item icon beside the title. On return, fade out the details and fly the icon back if it still matches. Configure the individual effects in your project and combine them with `UIFramework.Transitions`.

Define project arguments for the icon effect. Read the duration in seconds from editable settings.

```csharp
public readonly struct IconArgs : ITransitionTiming
{
    public int ItemId { get; }
    public float DurationSeconds { get; }

    public IconArgs(int itemId, float seconds)
    {
        ItemId = itemId;
        DurationSeconds = seconds;
    }
}
```

Here `flyIcon` is a project `TransitionSystem<IconState, IconArgs>`. Its `Prepare` can use the inventory page and the item ID to resolve the current icon. Check again on return, when the inventory is the target.

```csharp
var args = new IconArgs(itemId, settings.FlightSeconds);
var flight = flyIcon.WithArgs(args);
var open = UIFramework.Transitions.Group(
    exit: fadeInventory, enter: slideDetails, shared: flight);
var close = UIFramework.Transitions.Group(exit: fadeDetails, shared: flight);
var pair = UIFramework.Transitions.Pair(open, close);
await pages.PushAsync(itemDetails, itemId, transition: pair);
await pages.PopAsync();
```

The kernel uses the first configured effect in this order — request, View, direct container, UI context. The context starts with `Transitions.None`. A direct return reuses the selected effect, including an explicit `Transitions.None`. A return request can override that choice. If the original opening had no configured effect, the return can pick up a newly configured default. Returning across multiple entries selects again for the actual destination.

Each direction in a `Pair` takes one effect or a `Group`. A single closing effect plays on the departing page. Each group segment (`exit`, `enter`, `shared`) takes one effect. Either `context.Source` or `context.Target` can be null. Use `context.Entering` for direction. Tab effects can read declaration order through `SourceIndex` and `TargetIndex`.

### Choose an effect based on settings or controls

- To skip playback based on motion settings, use `UIFramework.Transitions.Select` on the window or the relevant direction of a `Pair`. The selector runs once after the window applies its asynchronous results. Returning `Transitions.None` has the same effect as passing it directly. The window can commit without waiting for visible rows needed by an animation.
- To find an item icon, use `UIFramework.Transitions.Select` in the `shared` segment or look it up in the effect’s `Prepare`. Bindings, layout and visible rows are ready by then. A configured `shared` segment runs even if an endpoint is missing. If the item is gone, the selector can return `Transitions.None` to skip just the icon animation.

The window has its correct draw order before the first sample, even on a cache hit. Panels use request order. Input is still protected during playback. The current window and external argument bindings have yet to switch. If the window operation is cancelled or required layout fails, the framework discards the incoming display and preserves the order of the existing pages. Clean up any animation objects your project created.

### Share a custom effect

Two cards in one UIContext can share a single `TransitionSystem<TState, TArgs>`. Bind a settings struct implementing `ITransitionTiming` with `slide.WithArgs(settings)` and reuse that effect. Duration is in seconds. Each playback has its own state.

1. Once content is applied and both endpoints have layout, capture the target and its initial values in `Prepare`.
2. Update the display in `Process(float progress, ref TState state, in TArgs args)`. Override `Evaluate` to apply a curve. A zero duration samples only the end.
3. A finished segment receives no more samples. Once every writer has stopped, `Cleanup` runs before the window commits. Check for partial initialization because preparation can fail.

See `Demo/Godot/Scripts/CompareView.cs` and `Demo/Unity/Assets/Scripts/CompareView.cs` in the repository. Typed windows and registered nodes both support `UIFramework.Transitions.Async(play, cleanup)`. If the window operation is cancelled, its parent exits or a participant becomes invalid, the framework signals all affected effects through `context.CancellationToken`. Complete the task only after the player has stopped writing.

## What a custom transition can change

Animate the position, scale or opacity of the participating Views. Create and clean up temporary effects inside those Views. For example, make a shadow a child of Tab B’s content node. A flying icon can also use an existing dedicated effects layer that leaves the window hierarchy untouched.

The framework manages window parents, sibling order and visibility. It restores any temporary ordering changes it makes during playback. This version does not support custom transitions that insert temporary siblings alongside managed windows, such as a shadow beside Tab B, or that reparent, reorder, show or hide those windows.

## When one effect fails

If the flying icon fails while opening item details, the page can still fade in. The same rules apply to typed windows, embedded tabs and registered nodes.

- If selection, creation, preparation, sampling or playback fails, the host receives the original exception. The framework skips or ends only that effect. The same applies when an effect cancels itself. Other effects keep playing with input protected.
- Once all writers stop, the framework runs each cleanup. If a project’s `Cleanup` or `Restore` throws, it logs the error and continues with the remaining cleanup. The window can enter or exit once it meets the commit requirements.
- On registered nodes, `TransitionStage.Failed` can describe a failed effect. The framework logs exceptions from `TransitionChanged` observers and playback continues. Await the window operation for its result.

## Registered nodes

## Usage

Both APIs inherit `ui.DefaultTransition`. Set `Transitions.None` at any level to stop inheritance. For registered nodes, `playAnimation: false` skips playback for that call. Use the Core selector with effects from either engine. This example uses Unity.

```csharp
var fade = UIFramework.Unity.Transitions.Fade();
var slide = UIFramework.Unity.Transitions.SlideHorizontal(targetPath: "Content");
ui.DefaultTransition = fade;
pages.DefaultTransition = UIFramework.Transitions.Select(context =>
    context.Direction == TransitionDirection.Backward ? fade :
    context.Source is ShopView ? slide : fade);
var inventory = await pages.PushAsync<InventoryView>();
inventory.TransitionOrder = 10;
inventory.TransitionChanged += state => decoration.Update(state.Progress);
var snapshot = inventory.TransitionState;
float progress = snapshot?.Progress ?? 0;
TransitionPhase? phase = snapshot != null && snapshot.IsRunning
    ? snapshot.Context.Phase
    : (TransitionPhase?)null;
await pages.PopAsync(playAnimation: true);
```

## Key points

- Select synchronously chooses a recipe from Phase, Source/Target, Direction or settings, without framework mutation.
- playAnimation=false skips animation only; resources, lifecycle and cleanup still run.
- Higher TransitionOrder temporarily draws above its partner, then restores order.
- Progress measures animation time. Await the operation for its final result; see engine APIs for easing.

[Timelines](timeline-animation.md) · [Godot API](../api/godot.md) · [Unity API](../api/unity.md)
