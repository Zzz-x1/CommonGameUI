# Async, cancellation and errors

Await opening, transitions, answers and closure. Registration, queries and configuration are synchronous.

## When requests run

Calling `OpenAsync`, `CloseAsync`, `CloseAllAsync`, `SwitchAsync` or a return method only queues the request. Even with cached resources the call itself leaves animation, input and the current page untouched. The Unity and Godot adapters advance the kernel on the UI thread. Once per frame the kernel collects requests, starts eligible work in order and protects the affected input. Requests made from callbacks during that update can start on the next frame. Use [button protection](input-and-focus.md) to block repeated actions before then.

Each call has its own result. Calls to `CloseAsync` can be canceled independently. If two callers request the same close, the exit plays once. Before the final commit check, either caller can cancel while the other still closes the window. If both cancel, the kernel stops the exit, restores the window and input, and skips `OnClose()`. Cancellation after the check cannot undo the commit. Dropping an awaitable leaves the request active.

`CloseAllAsync()` takes no cancellation token. Once queued, the caller cannot withdraw the clear. Container disposal or context shutdown can still interrupt it. Await the operation to observe cleanup and any errors.

When `CloseAllAsync()` cancels a pending `OpenAsync()`, awaiting the open throws `OperationCanceledException`. The framework skips error logging for normal request cancellation and still reports separate cleanup failures.

Several callers can await the same `UIOperation`. The framework runs pending `OnCompleted` callbacks in registration order. If a callback throws synchronously, the framework logs the error and continues notifying the other callers. The operation keeps its original outcome. A callback registered manually after completion runs immediately and any exception goes directly to the caller.

## When one request fails

Suppose two stacks open pages in the same frame.

```csharp
var inventory = left.PushAsync<InventoryView>();
var equipment = right.PushAsync<EquipmentView>();
await Task.WhenAll(inventory, equipment);
```

If the engine throws while enabling a child control in Equipment and the previous state can be restored, the right stack keeps its previous page. Inventory still opens. The first entry notification sees both stacks in their final state. `Task.WhenAll` reports the failure to the caller. The `inventory` task still succeeds.

A single `CloseAllAsync()` or `PopToAsync()` can affect several windows. Those changes succeed or roll back together, including a clear that covers both typed and registered windows. A later open has its own outcome. If several callers share one close, each caller still waiting receives the outcome of that close.

## Usage

Await tasks directly or observe them from the frame entry. Dispose Context before destroying engine mounts.

```csharp
await pages.PushAsync<InventoryView>(cancellationToken: token);
await modals.CloseToAsync(shop, playAnimation: false, cancellationToken: token);
await ui.DisposeAsync();
// When handling an exception at an application boundary, secondary cleanup
// failures remain available as original exceptions:
// IReadOnlyList<Exception> secondary = UIFailure.GetSecondaryExceptions(error);
```

## Resuming on the UI thread

**CommonGameUI supports a single UI thread only.** Use the thread that created `UIContext` for every framework call, including queries, awaiting `UIOperation`, reading completed results and releasing resources. Several requests can be pending across frames on that same thread.

For example, after fetching match results, return to the UI thread before updating a bound ViewModel or opening the results window. Your code is responsible for resuming there after an external `await`. Use `this.CloseAsync()` to close the opening current at the time of the call.

If a save must close only the window that started it, capture `Self` before the first `await`. Here the game’s save operation resumes on the UI thread. If the cached View has reopened, the saved handle cannot close its new opening.

```csharp
var opening = Self;
await SaveAsync();
await opening.CloseAsync();
```

## Open a page and continue after it closes

For example, the caller refreshes the lobby after the player closes inventory. `OpenAsync/PushAsync` waits only for opening; `WaitForCloseAsync` waits for the player or other code to end that opening:

```csharp
using UIFramework;

var inventory = await pages.PushAsync<InventoryView>();
await inventory.WaitForCloseAsync(token);
// Continue the caller's flow after inventory closes.
```

The same extension works for Panel, Stack and Modal in both engines. It includes exit animation, close notifications and cache return or disposal cleanup. Hide, covering and deactivation do not complete it. Closing into KeepAlive does complete it; Lifetime is not a substitute.

The call captures the current opening session. Cache reopening starts a new session without changing old waits. Repeated Single opens share a session. Cancellation stops only this wait; it does not close the window or cancel other waits. Failed close preparation leaves the window open and the wait pending. Cleanup errors after closure commits propagate unchanged. Direct disposal and parent cleanup also finish the wait after this window's cleanup.

Wait from an external flow, not from the window's own, ancestor or descendant active lifecycle. Root, structural containers and embedded Tabs not opened through Panel/Stack/Modal have no opening session. Use `ShowDialogAsync` when a business answer is required.

## Submit several close requests

When leaving equipment details, request both registered comparison windows to close and use `WhenAll` to observe both tasks.

```csharp
var closeLeft = left.CloseAsync();
var closeRight = right.CloseAsync();
await Task.WhenAll(closeLeft.AsTask(), closeRight.AsTask());
```

## Key points

- Conflicting requests in a container run in submission order. Independent containers can progress separately. Each request waits for its own outcome and required cleanup.
- Requesting the active operation’s container or an ancestor from its lifecycle still fails. Initializing and awaiting child containers is allowed.
- Requests canceled in the queue never start. Withdrawing the last ordinary close request during exit allows the window to recover unless [required dialog cleanup](modals-and-dialogs.md#when-an-answer-takes-effect) remains. Disposing a parent still cleans up its subtree.
- If Shop closes while Details is opening in a child stack, the framework cancels the pending open and waits for the animation to stop and clean up. A cached Shop reopens on its last committed page. This works with any combination of typed and registered containers. New child requests during the exit are also canceled. The framework rejects attempts to open a dialog under an inactive parent.
- If a callback registered with `CancellationToken.Register` throws when the framework cancels an operation token, the framework logs the original exception. The operation still reports cancellation and other requests continue.
- [Transition effects](transitions.md) are optional. If an effect fails or cancels itself, the framework logs the original exception. Other effects and the window operation continue.
- If loading, required layout or native writes fail, the affected operation reports the original error after cleanup. If the framework cannot safely restore visibility, input or hierarchy, dispose and rebuild the affected `UIContext`.
- After publication, synchronous notification exceptions are logged and the remaining notifications continue. Required cleanup failures still reach the caller. Neither undoes the published change. Use `UIFailure.GetSecondaryExceptions(error)` to inspect additional errors.
- Avoid Wait/Result and unobserved tasks. Frame observers read only completed results.
- External duplicate Dispose shares its outcome. Lifecycle callbacks cannot dispose their node/ancestors.

[Lifecycle](lifecycle.md) · [Troubleshooting](../troubleshooting.md)
