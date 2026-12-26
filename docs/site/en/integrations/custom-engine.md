# Custom engine integration

Implement these contracts to connect Core to another C# engine or resource backend.

## Responsibilities

- IUIHost: UI-thread checks and focus restoration.
- IUIElement: visibility, input, drawing order and instance disposal.
- IUIResourceLoader/IUIResource: load, instantiate and release resources.
- IUILog: log original errors.

For native hierarchies, implement `IUIElementHierarchy`. Place the hidden cache mount outside the screen being replaced. Move only the window root and preserve its children, bindings and lifetime.

```csharp
public interface IUIElement : IAsyncDisposable
{
    void SetVisible(bool visible);
    void SetInteractive(bool interactive);
    void BringToFront();
    object CaptureOrder();
    void RestoreOrder(object order);
}
public interface IUIElementHierarchy : IUIElement
{
    bool IsNestedIn(IUIElement parent);
    IUIElement CreateCacheRoot();
    void Reparent(IUIElement? mount);
}
public interface IUIResourceLoader
{
    Task<IUIResource> LoadAsync(string resource, CancellationToken cancellationToken);
}
public interface IUIResource : IDisposable
{
    IUIElement Instantiate(IUIElement? mount);
}
public interface IPrewarmableUIResource : IUIResource
{
    void PrewarmInstance();
}
public interface IUIHost
{
    void VerifyAccess();
    object? CaptureFocus();
    bool ContainsFocus(IUIElement scope, object target);
    bool TryFocus(IUIElement? scope, object? target);
    void ClearFocus();
}
public interface IUILog
{
    void Error(string message);
    void Exception(Exception exception, string context);
}
```

Implement `IPrewarmableUIResource` to support `lease.PrewarmInstance()`. Keep one unmounted, inactive instance. On `Instantiate`, take it once and mount it at the requested location. Dispose any unused instance when releasing the resource. A resource that implements only `IUIResource` can still be preloaded. Explicit prewarming then throws `NotSupportedException`.

## Connect

```csharp
var ui = new UIContext(host, loader, logger);
var pages = new StackContainerNode();
await pages.AttachAsync(ui.Root, "Pages", mountElement);
ui.Register<LobbyView>("lobby");
await pages.PushAsync<LobbyView>();
await ui.DisposeAsync();
```

host, loader, logger and mountElement are project implementations.

## Deliver asynchronous results

Use one UI thread for the entire lifetime of `UIContext`. Your host must deliver external results on that thread. If the host has no UI `SynchronizationContext` and needs to dispatch callbacks, implement `IUIFrameHost`.

In `IUIFrameHost.Observe`, deliver the completion callback on the UI thread that created the `UIContext` even if the task fails or is canceled. Run the wake callback from `RegisterCancellation` on that thread too. The framework handles the result and [invokes subsequent lifecycle callbacks](../manual/async-and-errors.md#resuming-on-the-ui-thread) there.

Without a `SynchronizationContext`, keep processing callbacks from **the same host** on that thread during waits and shutdown until cleanup finishes. If MVVM is enabled, keep calling `frames.Tick()` as shown below. Blocking the UI thread can stall cleanup.

## Drive the optional MVVM module

Choose one UI-thread point after game logic and before UI layout. In this example the engine exposes a `BeforeUILayout` event that also runs while the pause menu is open. Register one driver per engine loop.

```csharp
var frames = new MvvmFrameDriver();
MvvmModule.RegisterAdapter(typeof(GameUIHost), assets, findBindings, frames.Attach);
gameLoop.BeforeUILayout += frames.Tick;
```

`Attach` deduplicates shared runtimes. Each `Tick` flushes pending property bindings and observes asynchronous errors. Unity and Godot install their drivers automatically. [MVVM API](../api/mvvm.md)

## Required behavior

- Instantiate hidden displays on the UI thread; borrowed instances do not destroy parent resources.
- Preserve business button state while gating input; restore drawing order and focus.
- Propagate original window loading, required layout and native restoration errors. Release native objects. On cancellation, wait for players to stop writing.
- Closing one instance must not release resources still held by another.

Custom animation implements IUITransition/IUITransitionRun. Backdrops implement IUIBackdropFactory/IUIBackdrop and observe dismiss tasks. See [Core API](../api/core.md).

Verify loading, cancellation, input, focus, animation restoration and resource release in the engine. Core tests do not replace native tests.

Error records error messages; Exception records original exceptions and operation context. Unity uses Debug.LogException for exceptions. Operation errors still propagate to callers. For [optional transition effects](../manual/transitions.md), the framework logs the exception and continues the window operation.
