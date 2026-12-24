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

The call overrides the target View’s `Transition`, which overrides the container’s `DefaultTransition`. Use `UIFramework.Transitions.None` to skip playback. A direct return to the same opening reuses the pair unless the return call supplies an override. Returning across multiple entries selects again for the actual destination. A single closing effect plays on the departing page. A group can animate both endpoints. A configured `shared` segment runs with the actual `context.Source` and `context.Target`. Either can be null. Use `context.Entering` to choose the direction. If the item is gone, let the project skip drawing and cleaning up that icon, or select `Transitions.None` for that segment. Omit `shared` when no icon effect is needed. Tab effects can read declaration order through `context.SourceIndex` and `context.TargetIndex`.

At the first sample of an opening animation, the incoming window has applied asynchronous results, refreshed its bindings and prepared layout. Visible `ListView` rows are ready to read. Input is still protected. The current window and external argument bindings have yet to switch. Failure or cancellation discards the prepared display. Clean up any animation objects your project created.

### Share a custom effect

Two cards in one UIContext can share a single `TransitionSystem<TState, TArgs>`. Bind a settings struct implementing `ITransitionTiming` with `slide.WithArgs(settings)` and reuse that effect. Duration is in seconds. Each playback has its own state.

1. Once content is applied and both endpoints have layout, capture the target and its initial values in `Prepare`.
2. Update the display in `Process(float progress, ref TState state, in TArgs args)`. Override `Evaluate` to apply a curve. A zero duration samples only the end.
3. A finished segment receives no more samples. Once every writer has stopped, `Cleanup` runs before the window commits. Check for partial initialization because preparation can fail.

See `Demo/Godot/Scripts/CompareView.cs` and `Demo/Unity/Assets/Scripts/CompareView.cs` in the repository. For async players, use `UIFramework.Transitions.Async(play, cleanup)`. Observe `context.CancellationToken` in `play` and wait until the player has stopped writing.

## Registered nodes

## Usage

Priority: node Transition → direct container ChildTransition → Context.DefaultTransition. The default is Instant; configuration does not cross descendant containers.

```csharp
var fade = Transitions.Fade(.15);
var slide = Transitions.SlideHorizontal(.20, targetPath: "Content");
ui.DefaultTransition = fade;
pages.ChildTransition = Transitions.Select(context =>
    context.Direction == TransitionDirection.Backward ? fade :
    context.Source is ShopView ? slide : fade);
var inventory = await pages.PushAsync<InventoryView>();
// The ordering/state properties are available on every node:
inventory.TransitionOrder = 10;
inventory.TransitionChanged += state => decoration.Update(state.Progress);
await pages.PopAsync(playAnimation: true);
```

## Key points

- Select synchronously chooses a recipe from Phase, Source/Target, Direction or settings, without framework mutation.
- playAnimation=false skips animation only; resources, lifecycle and cleanup still run.
- Higher TransitionOrder temporarily draws above its partner, then restores order.
- Progress measures animation time. Await the operation for its final result; see engine APIs for easing.

[Timelines](timeline-animation.md) · [Godot API](../api/godot.md) · [Unity API](../api/unity.md)
