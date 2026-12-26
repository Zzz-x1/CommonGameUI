# ModalContainerNode: modals and result dialogs

During a purchase or quit confirmation, the top modal owns framework input. **Lower modals retain their instances and remain visible.** For direct engine events, [check the owning View](input-and-focus.md#native-events-and-custom-handlers) before acting. The engine and project control keyboard and controller navigation and native focus.

Use `await` to let the parent panel finish showing or the tab finish switching before opening a modal. Opening fails with `InvalidOperationException` if the container's `IsActive` is `false` or another modal container owns input. `EnqueueDialogAsync` checks when the request reaches the front of the queue.

## Closing a dialog after it loses input

Hiding the shop, covering it with another page or switching tabs keeps the purchase dialog open and releases input. Returning to the shop lets the same dialog receive input again. If another modal owns input, the purchase dialog waits until that modal closes. Canceling a hide or switch preserves the original focus.

You can call `CloseAsync` on the top of the shop's modal stack even while the shop is hidden or another container owns input. Cancellation, expiry and disposal still follow the normal lifecycle. Cleanup never shows a hidden shop or takes input or focus from another modal.

For example, open a purchase dialog, hide the shop, then show a reconnect prompt in the root container. Before the player answers, cancel the token you passed to `ShowDialogAsync`. The caller receives `OperationCanceledException` after cleanup. The reconnect prompt keeps input and focus even if you show the shop again before cancellation.

## Typed dialogs on the UI thread

Use `ShowDialogAsync` for a question that the current window must resolve, such as resetting settings. Supply a resource and a View with matching argument and result types. This example uses Godot controls and `using UIFramework.Godot;`. In Unity supply a prefab path and update its label with the Unity adapter. Set [`Transition`](transitions.md) in the View’s `OnCreate` or pass `transition` to this call.

```csharp
public sealed class ConfirmView : Dialog<string, bool>
{
    protected override void OnCreate()
    {
        BindClick("Center/Confirm", () => Complete(true));
        BindClick("Center/Cancel", () => Complete(false));
        BindClick("Center/Close", Cancel);
        BindDismiss(source =>
        {
            if (source == DismissSource.Escape) Complete(false);
        });
    }

    protected override void OnSetArgs(string message)
    {
        this.GetControl<Godot.Label>("Center/Body").Text = message;
    }
}
```

```csharp
var confirm = new UIFramework.Window<ConfirmView, string, bool>("res://Confirm.tscn");
bool reset = await modals.ShowDialogAsync(confirm, "Restore defaults?", cancellationToken: token);
```

In this example Escape answers `false`, the close button calls `Cancel()` and backdrop clicks leave the question open. The dialog’s button callback can call `Complete` while holding its own `protect: this` lock. Multiple callers may await the same operation. A second direct request for the same typed Single question fails independently.

Use `EnqueueDialogAsync` for an unrelated invitation. Each call has its own answer. Waiting requests reserve no view or input and may expire individually. Cancelling a covered question removes only that opening. Even during final validation, the framework revokes child operations and waits for child pages to stop writing before recycling the dialog or delivering its result. The upper window’s exit plays only once. Cancelling that return still lets the expired invitation close independently. If a native write fails during independent removal, the framework disposes the expired view and reports the original exception to the caller. The next invitation waits until the container is empty, cleanup has completed and direct waiters have resumed. A reward opened immediately by a close waiter therefore appears first.

```csharp
var answer = modals.EnqueueDialogAsync(confirm, invite.Message, cancellationToken: invite.ExpirationToken);
bool accepted = await answer;
```

Use `var page = await modals.OpenAsync(Views.Settings)` for a regular modal. To return to a lower Single opening use `await modals.CloseToAsync(page)`. Only the top can close itself. Each ordinary close request can be withdrawn independently before the final commit check. Route Escape through `modals.RequestDismiss(DismissSource.Escape)` and stop processing when it returns `true`. See [input protection](input-and-focus.md).

Suppose A, B and C are open with C on top. You request `CloseToAsync(a)`, then `b.CloseAsync()` and `c.CloseAsync()`. Cancel only the return to A before the final check and both B and C still close. Cancel the close of B as well and only C closes, revealing the original B. The container must be active when a new modal is scheduled to open.

## When an answer takes effect

Both typed `ShowDialogAsync(window, ...)` and registered `ShowDialogAsync<T, TResult>(...)` follow the same rule. **The first valid answer or cancellation decides the outcome for this opening.** Call `Complete(value)` on the UI thread. It checks the caller’s token and records an accepted answer immediately, before any posted callback runs. Further answers for that opening are ignored.

| Events in order | What the caller receives after cleanup |
| --- | --- |
| The room token is already canceled when the player confirms | `OperationCanceledException`, even if the cancellation callback is still pending |
| The player confirms, then the room token is canceled before the next tick or during exit | `true` |
| The dialog accepts `Complete(false)`, then a second click calls `Complete(true)` | `false` |
| A typed dialog calls `Cancel()`, or an unanswered dialog closes | `OperationCanceledException` |

The kernel queues the close for that exact opening. You do not need to call `CloseAsync` after answering. If a close is underway, cleanup runs once. Canceling a separate `CloseAsync` request cannot withdraw the required cleanup. Reopening a cached View starts a fresh question.

`ShowDialogAsync` waits for the close and required cleanup. If either fails, the original error reaches the caller even when cancellation won. The framework processes external cancellation on the host’s UI thread, including on hosts without a synchronization context.

## Registered windows with transitions

The remaining examples use the registered API. Keep each open stack on one API. For a registered return, pass `playAnimation` explicitly.

Use [Stack](stacks.md) for one current window with stepwise history. Combine one Modal shell with an internal Stack when you need both a backdrop and history, as shown below.

## Resources and backdrops

Put window content in the resource. The container creates the backdrop; do not recreate it inside each window. modals is a mounted `ModalContainerNode`; `Observe` is the project's asynchronous task observer.

```csharp
ui.DefaultBackdropFactory = Backdrops.Dim(Observe, duration: .2);

// Most Modal containers inherit this configuration automatically.
var details = await modals.OpenAsync<ProductDetailsView>();
var confirm = await modals.OpenAsync<PurchaseConfirmView>();
await confirm.CloseAsync();
```

Confirmation is destroyed by default or cached with KeepAlive; product details retain the same instance. `Shared` reuses one backdrop beneath the current modal. `PerModal` creates a backdrop per window, allowing the background to become darker at each level. Neither mode automatically hides lower windows.

### Override or disable

`Backdrops` comes from your engine namespace. The Factory defines appearance and animation together; the default is scoped to this Context. New containers inherit it, using Shared mode. To override, disable, or restore defaults, configure an empty, idle container:

```csharp
modals.ConfigureBackdrop(Backdrops.Dim(Observe, duration: .35), ModalBackdropMode.PerModal);
modals.DisableBackdrop();
modals.UseDefaultBackdrop(ModalBackdropMode.Shared);
```

Disable explicitly prevents a backdrop; otherwise the container override takes precedence over the Context default. A null default creates no backdrop. Defaults are captured when an opening starts; updates affect new opening requests only: an existing Shared backdrop remains until the last modal closes. A Shared backdrop first created midway through a flow also serves its remaining lower modals.

### Animation timing

After window initialization, backdrop creation and entry preparation, the window and new backdrop play their entry animations together. On close, the window and any backdrop being removed also animate together. The operation waits for both before committing input/focus or disposing resources.

A Shared backdrop remains when a lower modal still uses it, without replaying its fade. `playAnimation: false` disables both window and backdrop animations. Window and backdrop animations run independently. If one fails, the framework logs the original exception and the other keeps playing. If the backdrop animation fails, the framework sets its required visibility directly. Failure to set that state, including when animations are disabled, fails the window operation.

Window visibility and the initial pose of built-in transitions start in the same frame as the new backdrop. Visibility is separate from interaction: input and focus are committed after both animations finish. Unity simple transitions settle layout synchronously without an initial frame wait; custom animations should also apply their initial pose before the first await.

## Layered menus: step back

Settings → graphics → advanced graphics keeps lower windows visible. Back/Esc calls `CloseCurrentAsync` without looking up the current instance:

```csharp
await modals.OpenAsync<SettingsWindow>();
await modals.OpenAsync<GraphicsWindow>();
await modals.OpenAsync<AdvancedGraphicsWindow>();
await modals.CloseCurrentAsync(playAnimation: true); // AdvancedGraphics → Graphics
await modals.CloseCurrentAsync(playAnimation: true); // Graphics → Settings
```

Each call awaits the exit animation and release according to the cache policy. If the closing modal owned input, the lower modal regains input and the adapter attempts to restore focus. Closing the last modal leaves the container empty. Calling this method on an empty container throws. Normal closure does not replay the lower window's entry animation.

## One window with multiple menu levels: Modal + Stack

Settings → graphics → advanced graphics shows only the current content, and each Back restores one history window. Open one Modal for the whole flow. Each menu window uses a separate resource and is pushed into its internal Stack.

```text
ModalContainerNode
└─ SettingsFlowWindow              ← one Modal shell
   └─ PageMount                    ← StackContainerNode mount
      ├─ SettingsWindow            ← retained history, hidden
      ├─ GraphicsWindow            ← retained history, hidden
      └─ AdvancedGraphicsWindow    ← current window
```

Attach the business script to the SettingsFlowWindow resource root and place an empty PageMount inside it. Each window resource has its own root business script and defines its own background/content styling. The shell does not need a visible panel.

In Godot, set the full-screen shell and PageMount to `MouseFilter.Ignore`; actual window panels receive input. In Unity, do not add a raycast-blocking Graphic to empty mounts. This lets clicks outside the window reach the container's backdrop.

Godot shell script:

```csharp
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UIFramework;
using UIFramework.Godot;
using UINode = UIFramework.Godot.UINode;

public partial class SettingsFlowWindow : UINode
{
    public StackContainerNode Pages { get; private set; } = null!;

    protected override async Task OnInitializeAsync(CancellationToken token)
    {
        Pages = await this.CreateContainerAsync<StackContainerNode>(
            "Pages", this.GetControl<Control>("PageMount"), token);
        await Pages.PushAsync<SettingsWindow>(
            playAnimation: false, cancellationToken: token);
    }
}
```

Unity uses the same property and initialization method. Import `UnityEngine` and `UIFramework.Unity`, point the UINode alias to `UIFramework.Unity.UINode`, and replace the mount lookup with:

```csharp
Pages = await this.CreateContainerAsync<StackContainerNode>(
    "Pages", this.GetControl<RectTransform>("PageMount"), token);
```

After registering the shell and the three window resources, the flow is:

```csharp
var window = await modals.OpenAsync<SettingsFlowWindow>();
await window.Pages.PushAsync<GraphicsWindow>();
await window.Pages.PushAsync<AdvancedGraphicsWindow>();
await window.Pages.PopAsync(playAnimation: true); // AdvancedGraphics → Graphics
await window.Pages.PopAsync(playAnimation: true); // Graphics → Settings
```

The project routes Back/Esc according to history, either stepping back or closing the whole flow:

```csharp
if (window.Pages.History.Count > 1)
    await window.Pages.PopAsync(playAnimation: true);
else
    await window.CloseAsync();
```

Internal switching reuses the outer backdrop without adding Modal layers. Closing the shell cleans the Stack and all history windows. Only the current window is visible in a stable state. Stack transitions may show both windows; pass `playAnimation: false` when no animation is needed.

## Await confirmation and return across layers

To return an answer, ConfirmView inherits the engine's `DialogNode<bool>`. Confirm/Cancel buttons call `Complete(true)`/`Complete(false)` respectively.

```csharp
var shop = await modals.OpenAsync<ShopView>();
await modals.OpenAsync<PurchaseView>();
bool confirmed = await modals.ShowDialogAsync<ConfirmView, bool>();
if (confirmed) player.BuySelectedItem();
await modals.CloseToAsync(shop);
```

ShowDialogAsync returns the answer after the confirmation window closes and cleanup completes. CloseToAsync retains the original shop and cleans the modals above it; skipped intermediate layers do not regain input one by one.

## Avoid duplicate modals

A BattlePass opened from both the lobby and an event entry can use the default Single registration:

```csharp
ui.Register<BattlePassWindow>("UI/BattlePass");
var first = await modals.OpenAsync<BattlePassWindow>();
var same = await modals.OpenAsync<BattlePassWindow>();
```

Identity is per container and registered type. When the request runs, it reuses an instance already on top. A lower instance follows `CloseToAsync`: close upper modals and restore the original instance, input and focus. Its initialization and entry animation do not repeat. Open Single instances reject new creation arguments; use business methods to update content. Register `windowMode: WindowInstanceMode.Multiple` for independent modals.

Repeated calls to registered `ShowDialogAsync<T, TResult>` without new arguments share the open Single dialog’s session. If a participating caller cancels before the dialog accepts an answer, the shared question is canceled. Use Multiple for independent questions.

## Behavior and boundaries

- `OpenAsync` follows Single/Multiple registration. New modals layer over existing ones; there is no automatic hide-previous-layer option.
- `CloseCurrentAsync` closes the top without an instance argument; `CloseAsync` explicitly closes the current top instance. `CloseToAsync` requires a live instance in the same container; the current target completes without changes.
- Lower windows retain their display and state but cannot trigger framework-bound actions. Restoration does not replay entry lifecycle or animation.
- Call `Complete` while the dialog is interactive. A second answer for the same opening has no effect.
- Configure `DismissRequested` for backdrop dismissal. The project handles Esc and its Back action.
- Independent Modal containers cannot own input simultaneously. Put related modals in the same container.

[Container selection](concepts.md#choose-by-the-flow) · [Stack history](stacks.md) · [Input and focus](input-and-focus.md) · [Async shutdown](async-and-errors.md)

`KeepAlive` enables [closed-instance caching](resources.md#closed-instance-caching). Backdrops follow the normal release rules. An earlier close cannot remove a reopened dialog.

Ordinary `CloseAsync` requests for one opening share a single exit. If all are withdrawn before the final commit check and the dialog has no required cleanup, the window stays open. Closing an already closed instance succeeds. A failed close preserves the original error. `ShowDialogAsync` releases the container queue while waiting for an answer. See [operation coordination](async-and-errors.md).
