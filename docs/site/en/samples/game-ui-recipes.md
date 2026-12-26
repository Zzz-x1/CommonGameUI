# Game UI recipes

Put these snippets in project async methods with initialized containers. Views, models and instance lists belong to your project.

## Settings→graphics→advanced graphics→stepwise Back

One Modal shell hosts a Stack, with a separate resource for each window. The complete SettingsFlowWindow initialization script is in [Modal + Stack](../manual/modals-and-dialogs.md#one-window-with-multiple-menu-levels-modal--stack).

```csharp
var window = await modals.OpenAsync<SettingsFlowWindow>();
await window.Pages.PushAsync<GraphicsWindow>();
await window.Pages.PushAsync<AdvancedGraphicsWindow>();
await window.Pages.PopAsync(playAnimation: true); // AdvancedGraphics → Graphics
await window.Pages.PopAsync(playAnimation: true); // Graphics → Settings
```

Only the current window is visible in a stable state. Each Pop steps back one level and restores the original instance. Back again from settings closes the outer Modal through project code. Audio/graphics categories inside Settings still use Tab and do not join the menu history.

## Lobby→inventory→details→home

```csharp
var lobby = await pages.PushAsync<LobbyView>();
await pages.PushAsync<InventoryView>();
await pages.PushAsync<ItemDetailsView>(new ItemArgs("sword-01"));
await pages.PopToAsync(lobby);
```

PopToAsync restores the retained lobby and cleans intermediate pages. Use PopAsync for ordinary Back.

## Purchase confirmation and rewards

```csharp
bool accepted = await modals.ShowDialogAsync<ConfirmView, bool>();
if (accepted)
{
    player.BuySelectedItem(); // Save currency/items before presentation.
    var reward = await modals.OpenAsync<RewardView>();
    // The reward close button closes this instance; purchase is not repeated.
}
```

Save the purchase before opening rewards. Its Close button calls `this.CloseAsync()`, restoring the details beneath it. See [Transitions](../manual/transitions.md) for source-based animation.

## Two equipment comparison cards

```csharp
if (comparisons.Count < 2)
    comparisons.Add(await windows.OpenAsync<CompareView>(new ItemArgs(selectedId)));
```

CompareView inherits `UINode<ItemArgs>` and registers as Multiple. Disable the third-card action and remove list references after closing.

## Fold and restore event goals

```csharp
string selected = tabs.CurrentName!; // Project offers Fold only while selected.
await tabs.HideAsync();
await tabs.SwitchAsync(selected);
```

Retain selected for restoration. Disable Fold/Close controls outside the mount during the operation.

[Modal](../manual/modals-and-dialogs.md) · [Panel](../manual/panels.md) · [Transitions](../manual/transitions.md)

## Close match menus and open results

Keep the HUD on a separate layer. In its `OnCreate()`, bind the inventory button to a Panel. The binding observes the open request, including cancellation.

```csharp
BindClick("Inventory", () => panels.OpenAsync(Views.Inventory));
```

Suppose the player clicks Inventory just before the match ends. In the same frame, the match-end handler queues a clear, opens the result and shows a registered notification.

```csharp
var clear = panels.CloseAllAsync();
var showResult = panels.OpenAsync(Views.Result, result);
var notify = panels.OpenAsync<NotificationView>();
await Task.WhenAll(clear.AsTask(), showResult.AsTask(), notify);
```

The kernel cancels the pending inventory open. The caller cannot cancel the clear. It can finish while the result is loading. The result and notification can each succeed, fail or be canceled independently. If both opens fail after a successful clear, the Panel stays empty. `Task.WhenAll` lets the game observe all three outcomes.

## Start a match while inventory is open

Keep the loading modal and its host alive across scene changes, outside `screens`. The game supplies `PrepareBattleAsync`. It loads a scene when needed, waits for initialization and returns the active battle panel on the UI thread. The loading modal keeps input until the battle UI is ready.

```csharp
var loading = await persistentModals.OpenAsync(Views.Loading);
await screens.CloseAllAsync();
var battlePanel = await game.PrepareBattleAsync(match);
await battlePanel.OpenAsync(Views.Battle, match);
await loading.CloseAsync();
```

Keep the loading View available if preparation fails. Use the game’s error handler to replace the spinner with Retry or Return. Close it after the chosen destination is ready.
