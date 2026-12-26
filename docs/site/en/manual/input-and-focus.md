# Input and focus

Esc handles the top modal, then comparison windows, page history and finally quit confirmation.

## Check whether a control can accept new input

CommonGameUI manages modal input ownership and protects `BindClick`, `BindDismiss`, MVVM commands and two-way writes. Check the owning View’s `IsInteractive` to see whether it can start a new action. A hidden, entering or closing node rejects new actions, as does a node with an input lock on itself or an ancestor. Protection starts when the kernel starts the operation. Canceling one request leaves other locks in place.

When a shop opens a purchase dialog, the shop can remain active while its `IsInteractive` is `false`. Only the dialog identified by `UIContext.InputOwner` and its descendants can start new actions through framework bindings. Escape and backdrop clicks reach only that dialog while it is interactive. Other containers can still [close their dialogs programmatically](modals-and-dialogs.md#closing-a-dialog-after-it-loses-input).

## Native events and custom handlers

A native button behind a nested dialog can still receive an engine event or change its own toggle state. Use `BindClick("Sell", SellItem)` in a typed View to protect the sale. If you subscribe directly to [Unity `onClick`](../integrations/unity.md#native-button-events) or [Godot `Pressed`](../integrations/godot.md#native-button-events), or handle a shortcut yourself, check the owning View before running the action.

```csharp
private void OnSellRequested()
{
    if (!IsInteractive)
        return;

    SellItem();
}
```

This check protects the sale. Configure native navigation and control behavior in the engine if the control itself must also stay unchanged.

## Typed window buttons

Bind once in `OnCreate`. Use `BindClick("Sort", Sort)` for a synchronous action and `BindClick("Close", () => this.CloseAsync())` for a direct `UIOperation`. A method returning `Task` can await business work and then await its own close. The close completes independently of the callback.

By default an asynchronous action blocks repeats on its own button. To protect the whole page, bind `BindClick("Equip", EquipAsync, protect: this)`. A separate card remains interactive. A completed callback releases only its own protection. Keep all UI access and UI operation awaits on the host UI thread. Return background data through the host before touching a View.

## Share a gate across Close, Back and Escape

Create one `InputGroup` per set of mutually exclusive actions in `OnCreate`. The example assumes the project supplies `_modals`, `Views.Confirm` and the draft flag `_dirty`.

```csharp
protected override void OnCreate()
{
    var leave = CreateInputGroup();
    BindClick("Panel/Close", TryCloseAsync, protect: leave);
    BindClick("Panel/Back", TryCloseAsync, protect: leave);
    BindDismiss(source => source == DismissSource.Escape
        ? TryCloseAsync() : Task.CompletedTask, protect: leave);
}

private async Task TryCloseAsync()
{
    var lifetime = OpenLifetime;
    if (_dirty && !await _modals.ShowDialogAsync(Views.Confirm, "Discard changes?", lifetime))
        return;
    if (!lifetime.IsCancellationRequested) await this.CloseAsync();
}
```

The group blocks before entering the callback. Repeated input is consumed without replay. Synchronous return, success, cancellation and failure release only this gate. The framework logs callback failures and preserves business-disabled buttons. Use `protect: this` for the entire page or omit `protect` for independent bindings. A typed modal receives `DismissSource.Escape` or `DismissSource.Backdrop` only on the interactive top. A press and release across different tops never dismisses the new top. Choose native focus in `OnActivated` when needed.

The following navigation example uses registered windows.

## Usage

The project sets the return order. The shell gates external buttons and global keys.

```csharp
async Task BackAsync()
{
    if (modals.Current is ConfirmView confirm) confirm.Complete(false);
    else if (modals.Current is SettingsFlowWindow flow && flow.Pages.History.Count > 1)
        await flow.Pages.PopAsync(playAnimation: true);
    else if (modals.Current is { } modal) await modal.CloseAsync();
    else if (compareWindows.Count > 0)
    {
        var window = compareWindows[^1];
        await window.CloseAsync();
        compareWindows.Remove(window);
    }
    else if (pages.History.Count > 1) await pages.PopAsync(playAnimation: true);
    else await AskQuitAsync();
}
// Call only after the project verifies that the current layer is interactive.
```

## Preferred focus and returning to a page

The engine and project choose and restore native focus and configure keyboard and controller navigation. For a registered native window, you can supply a preferred control through **Preferred Focus** in the Inspector or override `GetPreferredFocus()`. Use a uGUI Selectable in Unity or a Control in Godot that belongs to the page.

For a typed inventory View, remember the selected item ID. When the inventory regains control, look up its current row and select it using the engine API. If it was removed or disabled, choose a visible fallback such as the category button.

## Key points

- Maintain compareWindows and remove closed references. Cancel confirmation through a business answer.
- If the current Modal hosts a menu history, pop its internal Stack first and close the Modal at the first window. SettingsFlowWindow is shown in [Modal + Stack](modals-and-dialogs.md#one-window-with-multiple-menu-levels-modal--stack).
- Adapter input protection preserves the button’s business-defined Disabled or interactable setting.
- Test native focus movement separately from whether a business action runs.

[Godot tutorial](../getting-started/godot.md) · [Unity tutorial](../getting-started/unity.md)
