# Getting started with MVVM

MVVM is optional. Keep currency, settings and inventory data in a VM and update controls through bindings. Existing framework setup remains unchanged when the module is not installed.

## Typed price display

Pass the player and price when opening the shop. Show whether the player can buy the item from the first frame of the opening animation. The view updates when the balance or price changes. Install MVVM as described below and import `UIFramework` and `UIFramework.Mvvm`.
```csharp
[ViewModel]
public class WalletVm
{
    [FieldNotify] public int Gold { get; set; }
}

[ViewModel]
public readonly struct PriceArgs
{
    public readonly WalletVm Player;
    public int Price { get; }

    public PriceArgs(WalletVm player, int price)
    {
        Player = player;
        Price = price;
    }
}

public sealed partial class PriceView : WindowView<PriceArgs>
{
    public bool Affordable { get; private set; }

    protected override void OnCreate()
    {
        var args = this.ArgsSource();
        Bind.Apply(this, args.Player.Gold, args.Price,
            static (view, gold, price) => view.Affordable = gold >= price);
    }
}
```

Top-level `partial` windows get a generated `Bind` property. Other views use `this.GetBinder()`. Use `player.AsSource()` for a fixed player or call `AsSource()` on a `new BindingSource<WalletVm>()` and set its `Value` for the first display. Generated sources keep the full model name, so `WalletVm` generates `WalletVmSource`. A window receiving a VM directly uses `this.ArgsSource().Gold`. The provider owns the VM.

Add `[ViewModel]` to a non-generic argument struct when binding it through `ArgsSource()`. The generator exposes public instance fields and readable properties as read-only snapshot members. A new window delivery updates `args.Price`. Two-way input cannot write it. A referenced class VM retains its notifications, writable properties and commands, so changes to `Player.Gold` still update the price display directly. The struct itself gets no notification or command weaving and has no `AsSource()` or `BindingSource<T>` entry point.

Windows using only `Parameters` or `OnSetArgs` can keep unmarked structs. Core-only projects need no MVVM reference. Read this delivery through `Parameters` in `OnSetArgs` and `OnOpen`. Once asynchronous preparation finishes, the entering page uses `ArgsSource()` to draw the new values before layout and playback. A cached detail page switching from a shield to a sword shows the sword on the first frame. Commit skips a repeat draw for that delivery.

Bindings on other pages see the new arguments when the kernel publishes the successful window change. The same rule applies to an in-place update of a visible Panel. Each successful replacement refreshes its argument bindings once, even for equal values. If the window operation fails or is cancelled, the framework restores `Parameters` and discards the prepared display. A transition effect can fail while the window still commits the new arguments. Display callbacks can run before commit. Use `OnEntered` for work that requires a successful entry. Changing gold alone updates only dependent members. Use `args.Player.Gold.WhenNull(0)` for an optional intermediate VM. Computed properties can declare `[FieldNotify("Player.Gold", nameof(Price))]`. Mark each VM property along that path.

## Editing a price range

Two `WalletVm` instances named `low` and `high` hold the minimum and maximum gold amounts. The project's `PricePicker` displays two integers and emits one pair. Apply both writes in one synchronous edit so an immediate quote only sees the final range.

```csharp
var range = this.GetBinder();
range.TwoWay(picker, low.AsSource().Gold, high.AsSource().Gold,
    static (control, min, max) => control.Display(min, max),
    static (PricePicker control, Action<(int Min, int Max)> edit) =>
    {
        control.Edited += edit;
        return () => control.Edited -= edit;
    },
    static (left, right, value) =>
    {
        left.Gold = value.Min;
        right.Gold = value.Max;
    });
```

With one generated writable member, omit the final callback to use its setter. For a float member, Unity Slider and Godot Range also support `this.GetBinder().TwoWay(slider, settings.AsSource().Volume)`. A scalar window argument is read-only. Use an explicit commit to change business data.

For Unity uGUI `Toggle` and `InputField`, or Godot `CheckButton` and `LineEdit`, use `Bind.TwoWay(toggle, vm.Fullscreen)` and `Bind.TwoWay(input, vm.PlayerName)` with generated bool and string members. Use `Bind.Command(buyButton, vm.Buy)` to bind a purchase button. The command rechecks its guard when clicked.

Typed input defaults to `Immediate`. Repeated edits are separate commits. An edit that fails after a write still displays the accepted value and propagates the original error. A synchronous edit caused by displaying a value is ignored. For display work, `EndOfFrame` coalesces updates in declaration order. If a callback changes a binding already visited, its next display runs on the next frame. Immediate feedback runs in rounds and raises an error after 128 rounds without settling.

**Upgrading existing VMs.** A command guard must be a public `bool` property with `[FieldNotify]`. Declare its inputs, for example `[FieldNotify(nameof(Gold))] public bool CanBuy => Gold >= 100;`. When you override a read-only computed property, its declared dependencies replace all dependencies of the base property. The Weaver rejects hiding a notifying property and overriding a writable one. Move custom write logic into the base setter or an explicit commit.

**Choosing properties.** Bindings can read an item ID declared as `public int Id { get; init; }`. Use a public `set` for editable values. Properties that return by reference, pointers and stack-only types such as `Span<T>` are unavailable for binding. Expose a number or text instead. Using an unsupported type explicitly in a notification, command parameter or converter fails the build.

## Install

- **Unity**: run `scripts/Prepare-Mvvm.ps1`, then install `src/UIFramework.Mvvm.Unity` as a local UPM package. Reference `UIFramework.Mvvm.Unity` from your asmdef and import that namespace for uGUI. For TextMeshPro controls, also reference `Unity.TextMeshPro` and import `UIFramework.Mvvm.Unity.TMP`. Unity's ILPostProcessor automatically weaves project assemblies.
- **Godot**: run `scripts/Prepare-GodotMvvm.ps1 -Project <project directory>` to install the source plugin. Reference `UIFramework.Mvvm.csproj` and the existing Godot adapter, then import `build/UIFramework.Mvvm.targets`. Enable **UIFramework MVVM** in project settings.
- **Plain .NET**: reference `UIFramework.Mvvm.csproj` and import the same targets. The build tool requires the .NET 10 SDK; the game runtime module targets `netstandard2.1`.

Cecil is a build dependency only. Plain VMs need no framework base class. Unity global assets derive from `GlobalViewModel`; Godot assets derive from `Resource`.

## First binding

```csharp
[ViewModel]
public class PlayerVm
{
    [FieldNotify]
    public int Gold { get; set; }

    [FieldNotify(nameof(Gold))]
    public bool CanBuy => Gold >= 100;

    [Command(CanExecute = nameof(CanBuy))]
    public void Buy() => Gold -= 100;
}
```

Create your UIContext as usual. MVVM initializes and releases automatically:

```csharp
var ui = UI.Create(this); // Unity: UI.Create(canvas, events)
```

Provide sources and bindings during node initialization:

```csharp
this.SetViewModel("Player", player);
this.Bind("Player.Gold", goldLabel.Bindable().Text, new BindingOptions
{
    Convert = Converters.Find("FormatNumber")
});
this.BindCommand("Player.Buy", buyButton.Bindable().Click);
```

Import `UIFramework.Mvvm.Godot` or `UIFramework.Mvvm.Unity` and type `.Bindable().` after a control to see its available members. A label's `Text` displays a value and a button's `Click` invokes a command. Plain C# projects provide their own target interfaces.

### Refresh a value owned by a service

A health bar can read its value from the combat service through a VM property. Handle the service's health event on the UI thread and call `NotifyChanged` to refresh the bar and any dependent properties.

```csharp
[FieldNotify]
public int Health => combat.Health;

[FieldNotify(nameof(Health))]
public bool IsDefeated => Health <= 0;

private void OnHealthChanged() => this.NotifyChanged(nameof(Health));
```

Pass the name of a single `[FieldNotify]` property on this VM. Every manual call publishes a change. Assigning through a marked setter already publishes when its value changes.

## Automatic source resolution

`GetViewModel`, code bindings and GUI bindings use the same rule: use the current node's local source first, then resolve the provider name. Global VMs need no prior injection. A serialized list supplies `Item` to each row. A local instance with the wrong type raises an error instead of selecting a global instance.

An inventory can bind its list to `Inventory.Items` and its details to `Selection`. Calling `SetViewModel("Selection", next)` refreshes the details and keeps both visible rows and pending row loads. Replacing a nested VM updates subscriptions to the new object. Rows are reused if it exposes the same collection. A new collection instance or a collection `Reset` rebuilds the key index and reconciles the visible and buffered rows.

```csharp
var shop = this.GetViewModel<ShopVm>("Shop");
```

Resolution only retrieves instances; business preparation remains project code. The Context releases shared instances. A later `SetViewModel` can supply a local instance with the same name and update existing bindings.

## Unity global VM catalogs

Create a `GlobalViewModelCatalog` SO under `Assets/Resources/UIFramework/Mvvm/` and add SO VM references. The default provider uses asset names as keys (for example `Player`). Rows store `Player.Gold` without VM asset references: no per-view source list, Creation setting, or Provider initialization code. Context initialization registers catalogs and first use creates a clone. Originals remain unchanged; global instances survive view closure and are released with the Context. Item and local injected objects are not catalog entries.

Business code can retrieve the Context instance when needed:

```csharp
var player = ui.GetGlobalViewModel<PlayerVm>("Player");
```

## Unity global SO VMs

Unity SO VMs inherit `GlobalViewModel`; no additional `[ViewModel]` marker or initializer registration is needed. Use them for player, shop, or settings state shared within a Context. Use plain C# VMs for independent details, purchase flows, and list items.

```csharp
using System.Threading.Tasks;
using UnityEngine;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;

[CreateAssetMenu(menuName = "Game/ViewModels/Player")]
public sealed class PlayerVm : GlobalViewModel
{
    [SerializeField] private int gold;
    [FieldNotify] public int Gold { get => gold; set => gold = value; }

    protected override void OnInitialize()
    {
        // Prepare shared business state and subscribe to events.
    }

    protected override ValueTask OnDisposeAsync()
    {
        // Unsubscribe and await cleanup if needed.
        return default;
    }
}
```

Add the asset to a global catalog and resolve it by name. First use clones it, prepares initial data, and calls `OnInitialize` before returning or binding it. Closing, hiding, and caching a window do not reinitialize or release the shared VM. Final Context disposal awaits `OnDisposeAsync`, then destroys the SO.

Original assets and editor previews do not run business callbacks. Initialization failures propagate unchanged; partially initialized instances still receive cleanup. Callbacks may subscribe to business events. Do not use `async void` or replace these callbacks with Unity `OnEnable`/`OnDisable`. Cyclic asset references do not guarantee initialized cyclic business dependencies.

Template values follow Unity serialization rules; use SerializeField or SerializeReference for configuration. Nested VM references are remapped in cloned serialized fields, so public read-only properties also see the correct shared instances.

The framework rejects independent SO creation, SO factory results, and direct shared lookup of unregistered templates. `SetViewModel` may only borrow an existing shared SO clone owned by the current Runtime, not original assets, external instances, or another Runtime's instances. The framework owns creation and destruction; there are no public manual initialization or disposal entry points.


## Plain C# and Godot instance ownership

| Mode | Typical use | Released by |
|---|---|---|
| Create Instance | Equipment details and purchase flows | Node disposal |
| Manual | Player state already created by gameplay services | Project |
| Shared Asset | Currency or settings shared across windows | Last sharing Context closes |

Call `CreateViewModel<T>` directly for a plain C# or Godot `Resource` class marked `[ViewModel]` with a public parameterless constructor. If your inventory needs a service, supply it through `RegisterFactory` before creating the first instance.

```csharp
ui.GetMvvm().RegisterFactory(() => new InventoryVm(inventoryService));
var inventory = this.CreateViewModel<InventoryVm>("Inventory");
var player = ui.GetGlobalViewModel<PlayerVm>("Player");
this.SetViewModel("Player", player);
```

The last line borrows the reference; the Runtime still owns the shared clone. Original assets provide initial values and remain unchanged. Fully hidden views track changes and catch up on show. Visible modal backgrounds continue updating. KeepAlive retains VMs and binding definitions, detaches listeners and input, and renders the new delivery on reopen; disposal detaches bindings and releases private VMs. See [closed-instance caching](resources.md#closed-instance-caching).

To share asset clones across contexts, call `second.ShareMvvm(first)` before creating nodes. The last Context automatically releases their Runtime. No Runtime construction, initialization or disposal is required.

## Two-way and nested paths

```csharp
this.Bind("Settings.Volume", volumeSlider.Bindable().Value, BindingMode.TwoWay);
this.Bind("Player.Selected.Name", nameLabel.Bindable().Text, new BindingOptions
{
    HasNullValue = true,
    NullValue = "No selection"
});
```

A two-way binding initially displays the VM value. Player input writes to the VM immediately. Set forward and reverse conversions separately with `Convert` and `ConvertBack`.

### Choose when the control updates

When a tab first appears, `OneTime` reads the VM and `OneWayToViewModel` writes the initial control value to the VM. Reopening a cached page preserves these values and drafts after the initial sync. Calling `ResumeBinding` explicitly reads the latest VM value immediately. Subsequent property changes default to `EndOfFrame`. At the UI frame boundary each dirty binding reads its latest source values once and updates the control once. Manual notifications and the display of a value corrected by a setter use the same timing.

Use `Immediate` when the control must be up to date before the current call returns, such as disabling order confirmation when the budget changes. Windows on the same UI thread display the final values after a synchronous edit completes, even across separate runtimes. The background keeps updating behind a modal. Both the background and pages being replaced or closed ignore late clicks and edits.

During an in-place argument update on a visible Panel, bindings keep reading the last committed data. The window ignores new clicks, commands and edits, even with `KeepAlive` enabled. Commands already running can continue. New input targets the new data after commit or the original data once a failed or canceled update rolls back.

```csharp
this.Bind<bool>("Order.CanConfirm", SetConfirmEnabled,
    timing: BindingUpdateTiming.Immediate);
```

Replacing an intermediate VM rebuilds subscriptions. Intermediate reactive properties also require `FieldNotify`. Null paths throw by default. Explicit null presentation neither hides missing members or wrong types nor creates missing objects.

## Calculate a quote from multiple VMs

When quantity, price and wallet balance change in the same frame, this binding calculates the quote once. List the source paths in lambda parameter order. The label shows the total when affordable and the shortfall as a negative number otherwise.

```csharp
this.Bind("Player.Gold", "Offer.Price", "Cart.Quantity", quoteLabel.Bindable().Text,
    (int gold, int price, int quantity) =>
    {
        long total = (long)price * quantity;
        return gold >= total ? $"{total}" : $"-{total - gold}";
    });

this.Bind<int>("Cart.Quantity", quantityBadge.ShowCount);
```

Pass a target and a function returning its value to update a control property. Pass a synchronous callback for custom presentation, such as the badge's `ShowCount` method. Both run when connected. If a VM along a path is replaced, the binding reads all sources from the current instances.

## Connect a custom input control

A **quantity picker** edits one property. Pass the control's display method to `apply`. In `subscribe`, connect its input event and return a callback that disconnects it. The methods and events on these controls belong to the project.

```csharp
this.BindTwoWay<int>("Cart.Quantity",
    apply: quantityPicker.SetValueWithoutNotify,
    subscribe: edited =>
    {
        quantityPicker.ValueEdited += edited;
        return () => quantityPicker.ValueEdited -= edited;
    }, timing: BindingUpdateTiming.Immediate);
```

When the window opens, the picker immediately displays `Cart.Quantity`. If a player enters 120 and the setter caps the value at 99, the picker displays 99. The binding subscribes to input once and ignores synchronous input events from initialization or display updates.

A **price range slider** displays two properties. Let the control preview changes during a drag and emit a project-defined `PriceRange` on release. Use one `commit` call to set both limits. Looking up the current VM inside the callback sends future edits to the new instance if the filter is replaced.

```csharp
this.BindTwoWay<int, int, PriceRange>("Filter.MinPrice", "Filter.MaxPrice",
    apply: rangeSlider.SetRangeWithoutNotify,
    subscribe: committed =>
    {
        rangeSlider.RangeCommitted += committed;
        return () => rangeSlider.RangeCommitted -= committed;
    },
    commit: range => this.GetViewModel<FilterVm>("Filter")
                         .SetPriceRange(range.Min, range.Max));
```

With the default timing, edits within one UI frame yield a single redraw with the final range. Other bindings use their own timing. A failing commit propagates the original exception immediately. Changes already applied to the VM are displayed at the selected time. For editor configuration, see [Declare control bindings](#declare-control-bindings).

## Pause bindings for animation

After character training saves a new power value, pause its binding while the control displays the count-up animation, then resume:

```csharp
this.PauseBinding(nameof(HeroVm.Power));
// Commit the business value, then animate the control.
// The application decides completion, cancellation and cleanup timing.
this.ResumeBinding(nameof(HeroVm.Power));
```

The VM can keep updating while paused. Bindings neither overwrite animation nor write control changes back to the VM. Resume immediately displays the latest VM value, including conversion and explicit null handling. OneTime also synchronizes once on resume.

All controls bound to the same source property pause together. Other properties, child nodes, commands and lists continue. If the name matches different source paths, specify the full path, such as `"Hero.Power"` or `"Selected.Gold"`. If distinct roots still share a path, bind their controls on separate nodes. Ambiguous paths, repeated pause, resume without pause and missing bindings raise errors.

Use any participating path to pause the whole multi-source binding. It ignores input while paused and redraws once with the latest values on resume. The project decides when to resume after animation completion, cancellation or failure. Disposing a binding or its node disconnects the input event.

## Lists and commands

### Virtualized cards

Use a Unity uGUI `ScrollRect` with a viewport, content and `UIFramework.Mvvm.Unity.ListView`. Assign a `RowPrefab` with a root Button and a child Text named Text. In Godot, use `UIFramework.Mvvm.Godot.ListView` (a ScrollContainer) and assign a Control scene to `RowTemplate`. Set `CellSize`, `Horizontal`, `Lanes` (columns for vertical scrolling, rows for horizontal), `Spacing` and `Padding`. `Buffer` adds lines on each side. `Budget` limits only the number of new physical rows per refresh. Existing rows move into place during the same refresh when you insert or move items. Before drawing, the host processes visible rows across lists first, then spends the remaining `Clock.PrewarmBudget` on buffered rows. Lists on the same frame pump share this time budget (1 ms by default). Setting it to zero pauses buffer fills. Visible rows still follow each list’s `Budget`, and tab selection proceeds normally. `Clock.PrewarmOverruns` counts synchronous buffer creation steps that exhausted the remaining time.

For new list bindings, **use `ObservableList<T>` by default**. Declare and initialize it on the ViewModel that owns the items.

```csharp
using UIFramework.Mvvm;

[ViewModel]
public class InventoryVm
{
    [FieldNotify]
    public ObservableList<ItemVm> Items { get; set; } = new();
}
```

In this Unity example, mark `ItemVm` with `[ViewModel]`. Give each item a stable, unique `Id`, a `[FieldNotify]` property named `Text` and a `[Command]` method named `Select`. Call `BindCards` once on the UI thread.

```csharp
private static void BindCards(IUINode page, UIFramework.Mvvm.Unity.ListView list, InventoryVm inventory)
{
    page.GetBinder().Items(list, inventory.AsSource().Items,
        key: static item => item.Id, setup: SetupItem);
}

private static void SetupItem(IUINode row, BindingSource<ItemVm> source)
{
    var item = source.AsSource();
    var bind = row.GetBinder();
    bind.Text(row.GetControl<Text>("Text"), item.Text);
    bind.Command(row.GetRoot().GetComponent<Button>(), item.Select);
}
```

Existing `ObservableCollection<T>` bindings still work. Keep that type if other code subscribes to `CollectionChanged` or uses `ApplySnapshot`. The same `BindCards` method works with either collection.

With an opening animation, the framework checks the viewport again after layout and waits only for visible rows. Buffer rows can still be loading. A collapsed viewport adds no wait. Without a transition, typed windows attach rows at the pre-draw flush after commit. Asynchronous rows may still be loading when the open operation completes.

Each physical row runs SetupItem once. Keep the bindings on the supplied source so reuse switches the command and text together. Unity checks for stale presses only inside reusable rows. Fixed buttons in the list still use `onClick`. The Godot inventory and shop share a card scene. Shop cards also observe the player’s gold to indicate affordability.

After awaiting an icon, repeat `list.TryGetItemView(id, out var current, out var version)` and compare both row reference and version with those captured before the wait. Skip stale results even when the same item has returned. Keep effects and selection in the project. To reveal an item explicitly, use `if (await list.ScrollToAsync(id))` and query it again. The call returns `false` if the collection or item is missing, the collection changes identity, or the player scrolls while waiting.

### Updating a list

Start with an empty inventory and two `ItemVm` instances, `sword` and `shield`, with different IDs. After calling `BindCards`, update the items directly on the UI thread.

```csharp
inventory.Items.Add(sword);
inventory.Items.Add(shield);
inventory.Items.Move(1, 0);
sword.Text = "Iron Sword +1";
```

`ObservableList<T>` reports additions and moves by value, avoiding a new event argument object for each edit. `[FieldNotify]` on `ItemVm.Text` updates the sword’s label. `[FieldNotify]` on `InventoryVm.Items` lets you replace the entire collection without rebinding.

If the server supplies a complete ordered inventory and you want to **apply a snapshot by key**, declare `Equipment` as an `ObservableCollection<EquipmentRowVm>` from `System.Collections.ObjectModel`. Call `ApplySnapshot` on the UI thread. Use an instance ID to distinguish two items of the same type.

```csharp
Equipment.ApplySnapshot(sortedItems,
    row => row.InstanceId, item => item.InstanceId,
    item => new EquipmentRowVm(item), (row, item) => row.UpdateFrom(item));
```

`create` builds and populates a VM for each new key. `update` refreshes retained rows, preserving their controls and pending loads. Missing keys trigger removal.

Commands support `void` and `Task`, at most one business parameter, and an optional `CancellationToken` for asynchronous work. `async void` is rejected. `CanExecute` and execution state control buttons; completion posts a receipt that the UI thread processes to release tracking. Save business changes before presenting rewards. Cancelled confirmations do not commit.

A command can await closure of its own window or an ancestor. Bindings detach during disposal; its VM stays alive until the command finishes. Disposal requests cancellation. Typed windows can finish closing before those commands settle so that commands awaiting the same close can return. `ui.WhenMvvmIdleAsync()` also waits for deferred VM release. When a command awaits Runtime shutdown, it ends bindings first; full shutdown completes after that command returns.

Await cleanup before exiting:

```csharp
await ui.DisposeAsync();
```

When node disposal or `WhenMvvmIdleAsync()` waits for several tasks, it waits for all of them even if one fails. The caller receives the original exception. Read `UIFailure.GetSecondaryExceptions(error)` for other failures and cancellations. Each exception appears once. Faults take precedence over cancellation within a batch.

Commands and bindings log the original errors. UI bindings and notifications run on the engine thread. Direct field writes do not notify.

Related: [GUI configuration](mvvm-editor.md) · [MVVM API](../api/mvvm.md) · [Lifecycle](lifecycle.md)

## Declare control bindings

### Adapt an additional engine control

For a quest log with a Unity `Scrollbar`, the project can expose its scroll position. Put the declaration in a C# file compiled by the project. Import its namespace at the call site.

```csharp
using UIFramework.Mvvm;
using UnityEngine.UI;

namespace Game.UI.Bindings
{
    [ControlAdapter(typeof(Scrollbar))]
    [BindProperty(nameof(Scrollbar.value),
        Write = nameof(Scrollbar.SetValueWithoutNotify),
        Changed = nameof(Scrollbar.onValueChanged))]
    internal static class QuestScrollbarAdapter { }
}
```

With `using Game.UI.Bindings;`, call `this.Bind("Quest.ScrollPosition", scrollbar.Bindable().Value, BindingMode.TwoWay)`. The getter reads `value`, VM updates use the silent setter, and a native change event makes the binding read the current value back. A display-only property can omit `Changed`. The GUI exposes the registered key `value`.

### Extend an existing adapter

Unity already supplies an adapter for `Slider`. A settings page can add a binding for the minimum allowed volume by extending that adapter.

```csharp
using UIFramework.Mvvm;
using UnityEngine.UI;

namespace Game.UI.Bindings
{
    [ExtendControlAdapter(typeof(Slider))]
    [BindProperty(nameof(Slider.minValue))]
    internal static class SettingsSliderAdapter { }
}
```

Import `UIFramework.Mvvm.Unity` and `Game.UI.Bindings` in the view:

```csharp
this.Bind("Settings.MinVolume", slider.Bindable().MinValue());
this.Bind("Settings.Volume", slider.Bindable().Value, BindingMode.TwoWay);
```

The primary adapter exposes **properties** such as `Value`. An additional declaration exposes **extension methods** such as `MinValue()`. In View Bindings select the same slider and choose `minValue` or `value`. Each native control type has one primary declaration. The declared C# type determines completion: a variable typed as `Slider` exposes `Value`, while a `Selectable` variable exposes members of `Selectable` and its adapted bases.

Godot uses the same declarations. Its built-in `Range.Value` target exposes a `float` and writes through `SetValueNoSignal`. The Godot demo extends `Godot.Range` with `[BindProperty(nameof(Godot.Range.MinValue))]`, which exposes `slider.Bindable().MinValue()` and the GUI key `MinValue`.

### Build and registration

When a Godot or .NET project changes its output directory with `BaseOutputPath` or `dotnet build --artifacts-path`, MSBuild locates the Weaver produced by that build automatically.

Roslyn generates the typed C# surface and a strongly typed property provider. Cecil weaves VM access and emits the provider registration entry points. Both are build tools. Unity includes the generator as a `RoslynAnalyzer` in the MVVM UPM package. Godot and .NET projects import `build/UIFramework.Mvvm.targets` in the application and in each library declaring VMs, marked argument structs, adapters or providers. Reference these libraries as copy-local dependencies so their registrations are available at startup and in preview. For shared arguments, see the [assembly migration steps](../api/mvvm.md#generated-binding-members).

For members known only at runtime, use the engine's `BindingTargets.Property(control, member)`. A handwritten `IBindingTargetProvider` can also supply definitions to the same registry. Code bindings, the property picker and preview share the resolved definition. Each control instance owns its subscription.

## Row commands

A command binding can use a typed constant or a source path. The source is read when clicked, without implicit conversion. GUI constants support text, boolean, numbers and enums. CancellationToken remains framework-managed.

On a saved row template, choose `Shop.Buy` as the command and `Item.Id` as its source parameter. `Shop` resolves from the parent. Scrolling the same button to a different item changes its argument.

Outside a list, the same command can read the current selection.

```csharp
node.BindCommand("Shop.Buy", buyButton.Bindable().Click,
    new CommandBindingOptions { ParameterPath = "Selection.ProductId" });
```

## Migrating lists

1. Replace `BindCollection` and its target with [`Binder.Items`](#virtualized-cards). Keep the existing VM collection. Use an immutable instance key when multiple rows share a product ID.
2. For a saved [Collection binding](mvvm-editor.md#commands-and-collections), replace the old mount with a `ListView`. Assign its row template, collection path and key. Remove the old factory and source mappings. Update row paths to use the parent’s original source names. Existing assets require manual edits.
3. Use one row root per list. Switch badges or child content from the current item’s data. For a custom layout or custom row creation, implement `IListViewport`.

If the old binding was one-time, give the list a fixed collection. The list borrows each VM and releases row bindings when the list is disposed. The project still owns the data.

`ui.WhenMvvmIdleAsync()` awaits the entire Runtime, including commands and deferred releases. Use it for an external synchronization point rather than window initialization.
