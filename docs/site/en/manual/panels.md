# PanelContainerNode: independent windows and instances

Use it to open, hide or close independent windows: retain inventory filters and scroll while hidden, or show two equipment comparison cards together. Opening one window does not hide other windows or create return history.

## Optional window generator

Mark `ItemView : WindowView<int>` with `[Window("UI/Item")]` to generate `Views.Item` in the same namespace. Call `await windows.OpenAsync(Views.Item, 42)`. The generator also infers dialog result types. Specify `WindowMode` and `CacheMode` on the attribute when needed. Omit the matching hand-written definition.

For Unity run `dotnet build src/UIFramework.Generators -c Release -p:UnityProject=/absolute/path/to/project` from the repository root. For Godot reference `src/UIFramework.Generators/UIFramework.Generators.csproj` from the game project with `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"`. Use a scene path such as `res://Item.tscn`. This generator works independently of MVVM and the Weaver.

## Typed window definitions

On a host that implements `IUIFrameHost`, define each single-instance window with a plain C# View and a resource path. Here `windows` is an attached Panel. The resource supplies the controls. No generator or MVVM package is required.

The Unity and Godot adapters drive window operations automatically when you use `UI.Create`. Use a Resources prefab path on Unity or a scene path such as `res://Item.tscn` on Godot. In `OnCreate()`, call `BindClick("Close", () => this.CloseAsync())` to bind a child button named Close. The root needs a Unity RectTransform or a Godot Control. No business script is required on the root.

```csharp
public sealed class SettingsView : WindowView { }

public sealed class ItemView : WindowView<int>
{
    public int ItemId { get; private set; }

    protected override void OnSetArgs(int id)
    {
        ItemId = id;
    }
}

public static class Views
{
    public static readonly Window<SettingsView> Settings = new Window<SettingsView>("UI/Settings");
    public static readonly Window<ItemView, int> Item = new Window<ItemView, int>("UI/Item");
}
```

```csharp
await windows.OpenAsync(Views.Settings);
var item = await windows.OpenAsync(Views.Item, 1001);
await windows.OpenAsync(Views.Item, 1002);
await item.CloseAsync();
```

A new instance runs `OnCreate()`. The framework writes `Parameters`, calls `OnSetArgs`, then calls `OnOpen()`. A parameterless View skips argument delivery. Results registered with `Prepare(load, apply)` apply only after both callbacks return. For animated entry, the framework refreshes the entering page’s bindings with this delivery, prepares layout and plays the animation. Successful playback commits the window and enables interaction subject to input protection. Use `OnEntered` for work that requires successful entry.

Within one Panel, opening the same View type again with arguments calls only `OnSetArgs`. It preserves `Self` and `OpenLifetime`. Failure or cancellation restores `Parameters`. The framework cannot undo business code that already changed controls. Access the live instance through `item.View`. Closing invalidates the reference, cancels the token and calls `OnClose()` once. Bind an `IWindowButton` with `BindClick(button, () => this.CloseAsync())` in `OnCreate`. Each close request has its own result. If all callers cancel before the final commit check, the window and `Self` remain valid.

## Compare two items

Here `cards` is a separate Panel. Use the same instance policy for a given View type in each container. New cards retain request order even if their resources arrive out of order.

```csharp
var card = new Window<ItemView, int>("UI/Item", windowMode: WindowInstanceMode.Multiple);
var left = await cards.OpenAsync(card, 1001);
var right = await cards.OpenAsync(card, 1002);
await left.HideAsync();
await left.ShowAsync();
await right.CloseAsync();
```

To close every comparison together, use `await cards.CloseAllAsync()`. The caller cannot cancel this clear. It includes hidden cards and cancels earlier pending opens. The Panel stays attached. Typed and registered windows close in one commit. A later open through either API runs independently, even in the same frame.

Hiding keeps the opening and its token. Each card processes its own requests in order. A slow close on the left leaves the right card usable. To close both together, issue both calls before awaiting either result.

Closing normally destroys the View. With `cacheMode: NodeCacheMode.KeepAlive`, another Panel in the same context can reuse an idle closed instance. Reopening creates a new reference and token. Access through the old reference fails. If a registered callback is still running, reopening creates a fresh instance. Use `await ui.ClearCacheAsync<ItemView>()` to evict the cached card. A busy instance releases when its callback ends.

Typed windows support [enter and exit effects](transitions.md). Updating a visible single instance keeps its current presentation. The following examples use registered nodes.

## Resource structure

Each window uses a separate Prefab/PackedScene. Mount the Panel on the project's window area to manage its instances:

```text
WindowMount              ← PanelContainerNode mount
├─ InventoryView         ← single instance, visible or hidden
├─ CompareView(item A)   ← multiple instances
└─ CompareView(item B)   ← multiple instances
```

## Usage

Follow [Create and mount](concepts.md#create-and-mount) to create a `PanelContainerNode`, named windows below. Single is the default registration mode; reopening reuses an existing instance.

```csharp
ui.Register<InventoryView>("inventory-resource");
var inventory = await windows.OpenAsync<InventoryView>();
await inventory.HideAsync();
var same = await windows.OpenAsync<InventoryView>();
bool exists = windows.TryGet<InventoryView>(out var existing);
await inventory.CloseAsync();
```

same, existing and inventory are the same instance. Hide retains node/control state; Open or Show restores visibility. By default Close disposes it and the next Open creates another; KeepAlive enables [closed-instance caching](resources.md#closed-instance-caching). Replace resource strings with Godot res:// paths or Unity Resources paths.

## Open multiple instances together

```csharp
ui.Register<CompareView>("compare-resource", windowMode: WindowInstanceMode.Multiple);
var left = await windows.OpenAsync<CompareView>(new ItemArgs("sword-01"));
var right = await windows.OpenAsync<CompareView>(new ItemArgs("shield-01"));
await left.CloseAsync();
await right.CloseAsync();
```

CompareView inherits `UINode<ItemArgs>`; each card receives its own item ID.

## Behavior and boundaries

- Open reuses an existing Single instance, showing it if hidden.
- Hide/Show retain the instance. Close destroys by default; KeepAlive removes the window from the open list and caches it.
- TryGet includes hidden instances and fails on multiple matches.
- Hide on a hidden window and Show on a shown window complete without replaying lifecycle or animation. Foreign-container targets still fail; the project sets count limits.
- Repeated closes of the same opening share one exit. Each request can be canceled independently. Cancel all requests before the final commit check to keep the window open. Closing a successfully closed opening again succeeds. Close failures propagate the original error.
- Use [Stack](stacks.md) for automatic hiding and stepwise menu history, and [Modal](modals-and-dialogs.md) for a confirmation that blocks background actions bound through the framework. Panel does not automatically restore input or focus to a previous window.

[Container selection](concepts.md#choose-by-the-flow) · [Resources](resources.md) · [Recipes](../samples/game-ui-recipes.md)
