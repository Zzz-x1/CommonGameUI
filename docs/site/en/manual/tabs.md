# TabContainerNode: embedded category switching

Use it for audio/graphics in Settings or equipment/materials in Inventory. All pages are authored in one resource; runtime switching selects existing nodes. Tab does not record switching history. Use [Stack](stacks.md) to return to a previous history page.

For both `EmbeddedTabs` and `TabContainerNode`, call `tabs.SwitchAsync(name)` to select a page and `tabs.HideAsync()` to clear the selection. Calling `page.ShowAsync()` or `page.HideAsync()` queues a request that fails with `InvalidOperationException` when the kernel runs it. This applies even to the selected page or a request that would change nothing. Ordinary nodes inside a page keep their usual visibility controls.

Bound tab pages have `IsNested == true`. Release their owner to clean them up. A cached owner keeps the pages and their current selection.

## Discover pages in a typed window

Put Equipment and Materials directly under Body in the prefab or scene. Keep EquipmentButton, MaterialsButton and Back outside Body. Put Sort under Materials. The adapter borrows the existing controls. Bind an optional custom View using the exact child name.

```csharp
public sealed class InventoryView : WindowView
{
    protected override void OnCreate()
    {
        var tabs = BindTabs("Body", initial: "Equipment");
        tabs.BindView<MaterialsView>("Materials");
        BindClick("MaterialsButton", () => tabs.SwitchAsync("Materials"));
        BindClick("EquipmentButton", () => tabs.SwitchAsync("Equipment"));
        BindClick("Back", () => this.CloseAsync());
    }
}

public sealed class MaterialsView : TabView
{
    public bool SortByCount { get; private set; }

    protected override void OnCreate()
    {
        BindClick("Sort", () => SortByCount = !SortByCount);
    }
}
```

Equipment needs no script. It opens with Inventory, including any nested initial selections. The native Materials child already exists, hidden with input disabled. `BindView` records a factory. Only the first request to switch to Materials creates its C# View, binds Sort and starts preparation. Idle frames and reopening Inventory from cache leave an unused page untouched.

- Each View runs `OnCreate` once per instance and `OnOpen` when first prepared in each parent opening. Register `Prepare(load, apply)` in `OnOpen` for data needed before display.
- While loading, `CurrentName` keeps the committed selection. If the data load in `Prepare(load, apply)` fails, the old selection remains. Retrying the switch runs `OnOpen` again to load the data. Switching back reuses the prepared page. Selecting the current page again skips enter and exit.
- Closing the parent cancels pending work and calls `OnClose` once on every successfully prepared page.
- A missing mount, duplicate child name, unknown selection or duplicate View binding fails.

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
