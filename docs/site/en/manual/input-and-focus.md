# Input and focus

Esc handles the top modal, then comparison windows, page history and finally quit confirmation.

## Check whether a control can accept new input

For custom key handlers, check `IsInteractive` on the node that owns the control. `BindClick`, MVVM commands and two-way writes check it automatically. A hidden, entering or closing node rejects new actions, as does a node with an input lock on itself or an ancestor. Hiding one comparison card leaves the other clickable. If the second card also requests a close, it stops accepting input when the kernel starts closing it. Canceling one request leaves any other input locks in place.

When a shop opens a purchase dialog, the shop can remain active while its `IsInteractive` is `false`. Only the dialog identified by `UIContext.InputOwner` and its descendants can accept new actions. Escape and backdrop clicks reach only that dialog while it is interactive. Other containers can still [close their dialogs programmatically](modals-and-dialogs.md#closing-a-dialog-after-it-loses-input).

## Typed window buttons

Bind once in `OnCreate`. Use `BindClick("Sort", Sort)` for a synchronous action and `BindClick("Close", CloseSelfAsync)` for a direct `UIOperation`. A method returning `Task` can await business work and then await its own close. The close completes independently of the callback.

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
    if (!lifetime.IsCancellationRequested) await CloseSelfAsync();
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
    else if (modals.Current is { } modal) await modals.CloseAsync(modal);
    else if (compareWindows.Count > 0)
    {
        var window = compareWindows[^1];
        await windows.CloseAsync(window);
        compareWindows.Remove(window);
    }
    else if (pages.History.Count > 1) await pages.PopAsync(playAnimation: true);
    else await AskQuitAsync();
}
// Call only after the project verifies that the current layer is interactive.
```

## Preferred focus and returning to a page

Drag a uGUI Selectable (Unity) or Control (Godot) into **Preferred Focus** on the window's root script. For a dynamic choice, override `GetPreferredFocus()` on the native node. The selected control must belong to the page.

When a Stack page takes focus for the first time, it selects its preferred control. Returning from equipment details first tries the original inventory row. If the row was removed or disabled, focus moves to the preferred control, then to the first usable control on the page. A cached window starts a new focus history on reopening. A modal has priority, and displaying a HUD preserves focus elsewhere. A tab switch transfers focus when it was inside the outgoing content and preserves it on the category button otherwise.

## Key points

- Maintain compareWindows and remove closed references. Cancel confirmation through a business answer.
- If the current Modal hosts a menu history, pop its internal Stack first and close the Modal at the first window. SettingsFlowWindow is shown in [Modal + Stack](modals-and-dialogs.md#one-window-with-multiple-menu-levels-modal--stack).
- Input gates preserve business Disabled/interactable state; focus restores to valid visible usable controls.
- Configure keyboard navigation in the engine. Tutorials show complete input/task handling.

[Godot tutorial](../getting-started/godot.md) · [Unity tutorial](../getting-started/unity.md)
