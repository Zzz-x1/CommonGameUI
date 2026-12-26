# StackContainerNode: window history

Use it to show the current window and return to a previous history window: lobby → inventory → item details, or settings → graphics → advanced graphics. Business nodes may be named Window or View; no dedicated Page base type is required.

## Typed Back and return to inventory

Create a Stack named `pages` with the Unity or Godot adapter. Use the [inventory with embedded tabs](tabs.md) and [item detail](panels.md) Views below with your own resource paths. Godot scene paths start with `res://`.

```csharp
var inventory = new Window<InventoryView>("UI/Inventory", cacheMode: NodeCacheMode.KeepAlive);
var detail = new Window<ItemView, int>("UI/Item");
var bag = await pages.PushAsync(inventory);
await pages.PushAsync(detail, 1001);
await pages.PopToAsync(bag);
await pages.PopAsync();
await ui.ClearCacheAsync<InventoryView>();
```

Opening details covers the inventory. Returning restores the selected category, reference and lifetime without another `OnOpen`. Pushing the same parameterless single-instance inventory also returns to it. A Stack rejects replacement arguments on a live single instance. `PopToAsync(bag)` keeps the target and removes the entries above it. The final `PopAsync()` closes the inventory and makes it eligible for caching.

Bind `() => Self.CloseAsync()` for a detail button that can close only that opening at the top. Use `PopAsync()` for global Back. If an earlier queued push fails before publication, consecutive Back requests depending on it are canceled. A later explicit target remains independent.

The following registered-node examples select the animated overload explicitly with `playAnimation: true`. Keep one navigation style per Stack.

## Resource structure

Each window uses a separate Prefab/PackedScene with its business script on the root. All windows enter the same Stack mount:

```text
Project host
└─ PageMount              ← StackContainerNode mount

Separate resources: SettingsWindow, GraphicsWindow, AdvancedGraphicsWindow
```

Register the window resources and follow [Create and mount](concepts.md#create-and-mount) to create the Stack. In the following example, windows is an initialized `StackContainerNode`.

## Multiple menu levels and stepwise Back

```csharp
var settings = await windows.PushAsync<SettingsWindow>();
await windows.PushAsync<GraphicsWindow>();
await windows.PushAsync<AdvancedGraphicsWindow>();

await windows.PopAsync(playAnimation: true); // AdvancedGraphics → Graphics
await windows.PopAsync(playAnimation: true); // Graphics → Settings
```

After pushing advanced graphics, settings and graphics retain their original instances and are hidden. Back disposes advanced graphics and restores the original graphics instance. Back again restores the original settings instance, retaining state already stored in its node/controls.

## Return directly to a window

```csharp
var lobby = await pages.PushAsync<LobbyView>();
await pages.PushAsync<InventoryView>();
await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
await pages.PopToAsync(lobby);
```

`PopToAsync` cleans all windows above the target and restores the original lobby without showing intermediate windows. Passing a stale target or one from another stack is an error. If the target is already current when the request runs, the return succeeds without changes.

Both the typed and registered APIs keep the original destination. If the engine destroys the lobby before the first tick, while the request is queued, or during playback, the return is canceled. Reopening the lobby cannot redirect the request.

If the scene destroys the inventory during playback, the transition from item details to the lobby continues uninterrupted. The return succeeds with only the lobby left in the stack and input restored. The framework sends no further lifecycle notifications to the inventory and releases it only once.

If the scene destroys item details, the stack uses the surviving history to return to the original lobby. Destroying the stack or withdrawing the request before the final commit check cancels the return. Requests such as `CloseAsync` still go through the queue.

## Avoid duplicate pages

Registration defaults to `Single`. Each registered type has one open instance per container. The kernel reuses an instance already at the top when the request runs. Pushing a type already in history follows `PopToAsync`, closing pages above it without inserting another history entry.

```csharp
ui.Register<InventoryView>("inventory-resource");
var inventory = await pages.PushAsync<InventoryView>();
await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
var same = await pages.PushAsync<InventoryView>();
```

same is the original inventory; details is closed. Supplying creation arguments to an open Single instance fails; update its content through a business method. Register `windowMode: WindowInstanceMode.Multiple` for independent same-type history entries, such as following links between item details. KeepAlive reuses closed instances and is separate from open-instance deduplication.

## Behavior and boundaries

| Operation/query | Behavior |
| --- | --- |
| PushAsync&lt;T&gt; | Single reuses or returns to an open instance; otherwise creates or reuses a cached instance and adds it to history |
| PopAsync | Removes the current window, then disposes or caches it according to registration; restores the preceding instance |
| PopToAsync(target) | Closes windows above the target according to their cache policy and restores it directly |
| Current | Current window; null when the stack is empty |
| History | Instances from the earliest to the current window, including the current one |

- When no return is in progress, destroying the top page’s bound game object or scene reveals the previous page. The stack publishes changes in visibility and activation. This restoration skips return animations and the `OnEnteringAsync`/`OnEntered` pair. Use `OnActivated` for work that must run whenever a page becomes active again. Destroying a middle entry only removes that entry. Parent teardown does not reactivate pages.
- Only the current window is visible in a stable state; transitions may show both windows. Pass `playAnimation: false` to Push/Pop when no switching animation is needed.
- `PopAsync` can remove the last window, leaving an empty stack. Popping an empty stack succeeds. Two submitted Pop requests return two steps in order; they are not merged. Back from the first window of a modal menu usually closes the whole flow; see [Stack inside Modal](modals-and-dialogs.md#one-window-with-multiple-menu-levels-modal--stack).
- Popped windows are destroyed by default; KeepAlive enables [closed-instance caching](resources.md#closed-instance-caching). Cached windows are not history entries.
- Stack manages history and visibility. It does not create a backdrop or acquire modal input ownership; combine it with Modal for those features.

[Container selection](concepts.md#choose-by-the-flow) · [Lifecycle](lifecycle.md) · [Back and focus](input-and-focus.md)
