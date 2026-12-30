# MVVM editor

Add `MvvmBindings` to the view root. In Unity open **Window → UIFramework → View Bindings**. In Godot enable the plugin and use the bottom **View Bindings** panel.

## 1. Configure VM sources

**Unity**: create a catalog through Create → UIFramework → MVVM → Global ViewModel Catalog and save it under `Assets/Resources/UIFramework/Mvvm/`. Add SO VMs inheriting GlobalViewModel to its ViewModels list; other SO types cannot be selected. Context initialization loads all catalogs and registers their assets. Instances are cloned on first use, shared within a Context, and independent across Contexts by default.

Views no longer store a ViewModels list or select Creation. The Global Viewmodels panel browses catalog assets. Drag a member into the table to store only `AssetName.Member`, or select a provider name in binding details. Runtime uses local instances first, then resolves provider names; no global/local switch is required. Names are case-sensitive; duplicate asset names fail. Update binding paths after renaming an asset.

For collection items, use `Item.Title`; the list supplies `Item` on each assignment. Business objects also use local sources and `SetViewModel` during initialization. Local rows store no asset or type reference; injected objects supply runtime members. Without a sample, the editor explicitly reports a missing preview source.

**Godot**: retain named sources with Resource and CreateInstance / Manual / SharedAsset. Business code supplies Manual instances during initialization. VM Resources require `[Tool]`; plain C# VMs use code creation and binding.

## 2. Create View Bindings

Select the control and target property, then drag a member or enter a path such as `Player.Gold`.

| Scenario | Configuration |
|---|---|
| Currency text | OneWay, FormatNumber |
| Volume slider | TwoWay, separate forward/reverse conversions when needed |
| Buy button | Command, `Shop.Buy` |
| Inventory list | Collection on a `ListView`, source `Inventory.Items`, key `Id` |

For volume, select the slider, choose `value` in Unity or `Value` in Godot, set the source to `Settings.Volume`, and choose `TwoWay`. This uses the definition behind `slider.Bindable().Value`. A label's text offers OneTime and OneWay. Slider values publish changes, so they also offer TwoWay and OneWayToViewModel. If a saved row has an unsupported direction, the panel shows the reason and lets you choose a valid direction.

For a OneWay or TwoWay property row with VM input, the timing field defaults to `EndOfFrame`. A price label displays the final value once per UI frame. Select `Immediate` when a control must reflect changes inside the current input handler. The first preview value appears immediately.

Converters are filtered by input and output types. Set cell size, spacing, scrolling direction and buffer on the `ListView`.

The table supports search, deletion and reordering. Unity disables reordering while searching; clear search to change the full order. Unity controls provide an Inspector entry. Godot provides binding buttons beneath common control properties.

Configure `Item.Price` once on the shop row template. Only visible and buffered rows need controls. Reusing a row connects the price label to its new product.

## Configure converters

To display the integer `Player.Gold` as currency text, select **OneWay → Forward converter → FormatNumber**. The input is bound to `Player.Gold`; currency changes update the text.

Selecting a function shows its input and output types. **Converter input** supports two choices:

- **ViewModel**: enter a source member path. Nested members and object replacement are supported.
- **Constant**: enter a literal such as `125`. It is parsed as the function's input type; no VM is required. Text, booleans, numbers and enums are supported. Numbers use a decimal point without thousands separators.

Constants support OneWay / OneTime. For TwoWay, the forward input comes from the VM and the reverse input comes from the control. Select each function separately; the framework does not infer an inverse. Invalid literals, missing functions and conversion failures raise errors directly.

Custom functions are static methods marked `[Converter]`, with one argument and one return value. Cecil generates direct calls. The picker filters compatible types. Preview and runtime execute the same converter configuration.

## 3. Preview initial values

Select **Preview initial values**. The preview checks the saved direction, converter types and command parameters against temporary VM instances. A TwoWay slider displays the VM value and ignores edits. A View→VM row leaves the control untouched. Buttons stay disconnected. Stopping the preview restores the original controls and list. If a row fails, its error identifies the node, source and target. The preview releases the rows it already connected.

Unity global preview resolves templates from the provider catalog and clones them independently. Local sources without samples cannot preview. Godot Manual sources still use explicit preview assets; runtime requires `SetViewModel`.

## Save

Unity stores configuration in the component and saves it with the Prefab / scene, including Undo and Prefab Overrides. Godot stores binding Resources and a native control reference array on the scene component; the editor edits both together with native Undo. Targets do not depend on framework-maintained hierarchy paths. Renaming, reparenting and reopening preserve references.

Saving persists the configured rows. Use preview to validate the complete set against sample VMs. When a Manual VM is supplied only at runtime, the framework checks its members against the actual instance as the view connects.

Preview does not save the scene. Stop preview before editing configuration so display values remain separate from authored values.

Related: [Setup and ownership](mvvm.md) · [API](../api/mvvm.md)

## Commands and collections

For commands, choose None, Constant or SourcePath; the editor shows the business parameter type and checks compatibility. Commands without a business parameter have no parameter fields.

For a new `Inventory.Items` source, use `ObservableList<ItemVm>` by default. Existing `ObservableCollection<ItemVm>` sources use the same **Collection** settings.

1. Add a `ListView`. In Unity, assign `RowPrefab` and put `MvvmBindings` on the prefab root. In Godot, assign `RowTemplate` and add an `MvvmBindings` child directly under the scene root.
2. In the parent binding table, choose **Collection**, select the **ListView** control and enter `Inventory.Items`. Set **ItemKey** to the row VM member name, such as `Id` or `InstanceId`. Expose the key to the generated accessor, for example `[FieldNotify] public int Id { get; set; }`. Every row needs a stable, unique, non-null value. Set manual sources in `OnInitializeAsync`. You can replace them later.
3. Bind the row’s label to `Item.Title`. A button can use the parent command `Inventory.Select` with source parameter `Item.Id`. Preview displays sample data and skips command execution and writeback.

Project members added with `[BindProperty]` appear in the picker after compilation. For example, Unity's `slider.Bindable().MinValue()` appears as `minValue`. The row saves the native control reference and case-sensitive member key. Preview uses the same property definition. See [Declare control bindings](mvvm.md#declare-control-bindings).

When changing a command to one without a business parameter, explicitly clear any old parameter configuration using the editor action.
