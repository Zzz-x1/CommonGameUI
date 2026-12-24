# TabContainerNode: embedded category switching

Use it for audio/graphics in Settings or equipment/materials in Inventory. All pages are authored in one resource; runtime switching selects existing nodes. Tab does not record switching history. Use [Stack](stacks.md) to return to a previous history page.

## Discover pages in a typed window

Put Equipment and Materials directly under Body in the prefab or scene. Keep EquipmentButton, MaterialsButton and Back outside Body. Put Sort under Equipment. The adapter borrows the existing controls. Bind an optional custom View using the exact child name.

```csharp
public sealed class InventoryView : WindowView
{
    protected override void OnCreate()
    {
        var tabs = BindTabs("Body", initial: "Equipment");
        tabs.BindView<EquipmentView>("Equipment");
        BindClick("MaterialsButton", () => tabs.SwitchAsync("Materials"));
        BindClick("EquipmentButton", () => tabs.SwitchAsync("Equipment"));
        BindClick("Back", CloseSelfAsync);
    }
}

public sealed class EquipmentView : TabView
{
    public bool SortByPower { get; private set; }

    protected override void OnCreate()
    {
        BindClick("Sort", () => SortByPower = !SortByPower);
    }
}
```

A missing mount, duplicate child name, unknown selection or duplicate View binding fails. The parent and its selected subtree prepare and publish together. Materials needs no script. Each View runs `OnCreate` once per instance and `OnOpen` when first prepared in each parent opening. A child can register `Prepare(load, apply)` in `OnOpen`. Switching back uses the prepared page. Repeated selection skips enter and exit. `CurrentName` stays on the committed selection while loading. `HideAsync()` clears selection. Closing the parent cancels pending work and calls `OnClose` once on every prepared page.

Declare `tabs.Prewarm("Materials")` during `OnCreate` to prepare the hidden page after the parent appears. All contexts on a pump process requested work first and share the remaining time. `((IUIFrameHost)ui.Host).Clock.PrewarmOverruns` counts creation steps that exhausted it. `((IUIFrameHost)ui.Host).Clock.PrewarmBudget` limits starting additional background pages per frame. With virtual lists, visible rows take priority. Buffered rows and tab prewarming share the remaining time. A zero budget pauses background work while selected pages still load. Selecting a page already warming uses the same work.

The following example binds registered nodes explicitly.

## Resource structure

```text
Settings                  ← parent business resource
├─ CategoryButtons        ← category buttons
└─ Body                   ← TabContainerNode mount
   ├─ Audio               ← existing page control
   └─ Graphics            ← existing page control
```

Body mounts the category pages; place selectors outside it. Pages can be basic controls or have business UINode scripts. A View class per page is not required.

## Usage

Put this example in the parent window's initialization/category operations. settings is a mounted parent node. Godot uses Control; Unity uses RectTransform.

```csharp
var tabs = await settings.CreateContainerAsync<TabContainerNode>("Categories", bodyControl);
await tabs.BindAsync("Audio", audioControl);
await tabs.BindAsync("Graphics", graphicsControl);
await tabs.SwitchAsync("Audio", playAnimation: false);
await tabs.SwitchAsync("Graphics");
await tabs.HideAsync();
await tabs.SwitchAsync("Audio");
string? category = tabs.CurrentName;
```

SwitchAsync("Graphics") hides Audio and shows Graphics, retaining both instances. HideAsync folds the current category and clears CurrentName. Another SwitchAsync restores a retained page.

## Behavior and boundaries

- Bind does not load or clone resources; categories need no custom View.
- Switch retains unselected pages; Hide clears selection but retains all instances.
- Duplicate bound names and missing switch targets fail. Switching to Current or hiding without a selection completes without replaying notifications or animation.
- If selectors are outside Body, disable them and Close together during switching.
- Switch does not add history. Returning to previously visited categories needs project-owned history, or a Stack-based flow.

[Container selection](concepts.md#choose-by-the-flow) · [Godot tutorial](../getting-started/godot.md) · [Input](input-and-focus.md)
