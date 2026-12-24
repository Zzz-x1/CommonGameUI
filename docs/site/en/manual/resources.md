# Resources and instance prewarming

Load the shop while a level loads. If cloning its prefab also takes time, prepare one inactive instance before the player opens it.

## Choose when to create the instance

Both `PreloadAsync<T>(token)` and `PreloadAsync(type, token)` load only the resource. Keep the lease until the first open or until the scene ends. To move cloning into the loading screen, call `PrewarmInstance()` on the UI thread.

```csharp
using var inventory = await ui.PreloadAsync<InventoryView>(token);
inventory.PrewarmInstance();
var view = await windows.OpenAsync<InventoryView>(cancellationToken: token);
```

Skip `PrewarmInstance()` to defer instantiation to the first open. With a list of types, preload resources early and call the synchronous method on selected leases over several frames.

- Unity clones the prefab under an inactive parent. Godot keeps the hidden scene outside the tree. No window is registered in the container, no arguments are needed, and no bindings, input or transitions start.
- A shared resource keeps at most one unused instance. Repeated calls before it is taken reuse it. The next creation mounts it in the requested container and runs the usual initialization with the actual arguments. Restoring an open or cached window leaves it available.
- An open window has its own resource reference. Releasing the last hold also destroys any unused instance. Custom loaders need [instance prewarming support](../integrations/custom-engine.md) for the explicit call.

## Key points

- A Context shares loading by path. Leases/instances hold independent references; the last release returns the resource.
- Canceling one waiter does not affect others. A resource path is required for preload; null, unregistered and resource-less types fail explicitly.
- Context disposal awaits load completion and resource cleanup. Non-cancelable native requests may delay cancellation.
- Disposing a container (for example when switching scenes) returns its instance and resource holds, so caches do not survive a scene switch; hold preload leases yourself to keep resources across scenes.
- Godot's default loader calls `ResourceLoader.Load` synchronously on the scene thread; `LoadAsync` does not mean background loading. Loading cannot be interrupted; cancellation is checked afterward.
- Releasing framework references does not guarantee immediate texture/cache reclamation.

[Custom engine](../integrations/custom-engine.md) · [Async shutdown](async-and-errors.md)

## Closed-instance caching

Reopen inventory with its category, scroll position, and subtree intact, or reuse equipment details to display another item. Register `NodeCacheMode.KeepAlive`; container calls stay the same. The default `None` destroys instances on close.

```csharp
ui.Register<InventoryView>("inventory-resource", cacheMode: NodeCacheMode.KeepAlive);
ui.Register<ItemDetailsView>("item-resource", cacheMode: NodeCacheMode.KeepAlive);

var inventory = await pages.PushAsync<InventoryView>();
await pages.PopAsync(playAnimation: true);
var same = await pages.PushAsync<InventoryView>();

var details = await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
await pages.PopAsync(playAnimation: true);
var reused = await pages.PushAsync<ItemDetailsView>(new ItemArgs("shield-01"));
await pages.PopAsync(playAnimation: true);
await pages.PopAsync(playAnimation: true);

await pages.ClearCacheAsync<ItemDetailsView>();
await pages.ClearCacheAsync();
await ui.ClearCacheAsync();
```

`same` and `inventory`, and `reused` and `details`, respectively refer to the same instances. Details derive from `UINode<ItemArgs>`. Refresh each opening’s content in `OnEnteringAsync`; create control subscriptions and bindings once during initialization.

- Panel Close, Stack Pop/PopTo, and Modal Close/CloseTo share the policy. Each container retains only the last closed instance of each registered type. Instances never move between containers.
- Cached instances leave TryGet, History, and Current, but remain children owned by their original container. `IsCached` is true throughout their subtree; they are invisible and noninteractive. Hidden windows are still open.
- Reopening updates arguments and runs entry without repeating initialization. `LifecycleContext.IsCacheReuse` is true and `IsFirstEnter` is false. Embedded tabs, history, VMs, and bindings retain their state.
- Cached views disconnect MVVM listeners and input. On reopen, reactive bindings read the latest values and dynamic collections rebuild. Running commands remain observed. Close does not cancel Lifetime. Stop display-only tasks or animations in exit/deactivation callbacks. Final disposal releases bindings, tasks, VMs, and resources.
- Each Dialog opening has a separate result session. Closing an unanswered session cancels its wait. Modal backdrops follow normal release rules and are not cached with the window.
- ClearCache does not close current or hidden windows. Parent, Context, or bound engine-object destruction also releases caches. Failed or canceled reuse preparation disposes that instance and propagates the original error.

LRU, capacity budgets, and a general object pool are deferred. This version does not automatically evict caches of other types.
