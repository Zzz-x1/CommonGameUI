# Unity API Reference

Namespace UIFramework.Unity; engine types come from that engine. Signatures omit implementation bodies.

## Native business nodes

Attach the window script to the resource root and inherit one of these bases. Containers return that script instance after loading. Shared lifecycle and transition contracts are in [Core API](core.md).

```csharp
// UIFramework.Unity
abstract class UINode : MonoBehaviour, IUINode, IPreferredFocus
abstract class UINode<TArgs> : UINode, IParameterizedNode<TArgs>
abstract class DialogNode<TResult> : UINode, IDialogNode<TResult>
string UIName { get; }
bool IsUIVisible { get; }
protected virtual Selectable? GetPreferredFocus()
protected void Observe(Task task)
void Complete(TResult result) // DialogNode<TResult>
Task<TResult> WaitForResultAsync(CancellationToken token) // DialogNode<TResult>
```

## Setup and control access

```csharp
UIContext UI.Create(Canvas canvas, EventSystem events, IUIResourceLoader loader = null, IUILog logger = null)
// UIExtensions:
Task AttachToAsync(this UINode node, IUINode parent, string name, CancellationToken token = default)
Task BindAsync(this TabContainerNode tabs, string name, UINode node, CancellationToken token = default)
Task AttachToAsync(this IUINode node, IUINode parent, string name, RectTransform rect, CancellationToken token = default)
Task<T> CreateContainerAsync<T>(this IUINode parent, string name, RectTransform mount = null, CancellationToken token = default) where T : ContainerNode, new()
Task BindAsync(this TabContainerNode tabs, string name, RectTransform page, CancellationToken token = default)
Task BindAsync(this TabContainerNode tabs, string name, IUINode node, RectTransform page, CancellationToken token = default)
RectTransform GetRoot(this IUINode node)
T GetControl<T>(this IUINode node, string path) where T : Component
```

## Lifetime bindings

Each attached node can bind one GameObject or loaded Scene. A typed window automatically tracks its root RectTransform and still accepts `opened.View.BindLifetime(scene)`. Destroying either object or unloading the bound scene starts cleanup. `Completion` waits for cleanup. `Dispose()` disconnects only the explicit binding. See [Lifecycle](../manual/lifecycle.md).

```csharp
// LifetimeExtensions:
LifetimeBinding BindLifetime(this IUINode node, GameObject owner)
LifetimeBinding BindLifetime(this IUINode node, UnityEngine.SceneManagement.Scene scene)
LifetimeBinding BindLifetime(this UIContext ui, GameObject owner)
LifetimeBinding BindLifetime(this UIContext ui, UnityEngine.SceneManagement.Scene scene)
// LifetimeBinding:
Task Completion { get; }
void Dispose()
```

## Transitions and backdrops

Use `UIFramework.Transitions.Select` to choose among these effects. See [transition settings](../manual/transitions.md).

```csharp
IUITransition Transitions.Fade(double duration = .18, string targetPath = null)
IUITransition Transitions.ScaleFade(double duration = .22, string targetPath = null)
IUITransition Transitions.SlideHorizontal(double duration = .28, string targetPath = null)
IUITransition Transitions.Simple(TransitionFrame from, TransitionFrame to, double duration = .25, string targetPath = null, AnimationCurve easing = null)
IUITransition Transitions.Animation(string playerPath, string enterClip, string exitClip, Action<RectTransform> restore)
IUITransition Transitions.Timeline(string enterDirectorPath, string exitDirectorPath, Action<RectTransform>? restore = null)
IUIBackdropFactory Backdrops.Dim(Action<Task> observe, Color? color = null, double duration = .15)
TransitionFrame(Vector2 offset = default, Vector2 relativeOffset = default, float scale = 1, float alpha = 1)
// Frame get-only properties: Vector2 Offset, Vector2 RelativeOffset, float Scale, float Alpha.
```

## Low-level adapter types

```csharp
UIHost(EventSystem events, FramePump frames, RectTransform rootMount = null)
RectTransform RootMount { get; }
UIFrameClock UIHost.Clock { get; }
void UIHost.VerifyAccess()
Task UIHost.NextFrameAsync()
object UIHost.CaptureFocus()
bool UIHost.ContainsFocus(IUIElement scope, object target)
bool UIHost.TryFocus(IUIElement? scope, object? target)
void UIHost.ClearFocus()
void UIHost.Error(string message)
void UIHost.Exception(Exception exception, string context)
// FramePump : MonoBehaviour
Task FramePump.NextFrameAsync()
UIResourceLoader(UIHost host)
Task<IUIResource> UIResourceLoader.LoadAsync(string resource, CancellationToken token)
static IPrewarmableUIResource UIResourceLoader.FromPrefab(GameObject prefab, Action release)
UIElement(UIHost host, RectTransform rect, bool owned = false)
RectTransform UIElement.Rect { get; }
UIHost UIElement.Host { get; }
void UIElement.SetVisible(bool visible)
void UIElement.SetInteractive(bool interactive)
void UIElement.BringToFront()
object UIElement.CaptureOrder()
void UIElement.RestoreOrder(object order)
ValueTask UIElement.DisposeAsync()
```

## Parameter notes

- A custom loader can return `UIResourceLoader.FromPrefab(prefab, release)` to reuse inactive cloning and mounting. The resource calls `release` once when its final hold ends.
- Create requires valid Canvas/EventSystem, configures a frame pump and defaults to Resources loading.
- targetPath is relative to the root; null means root. Attach/bind borrow RectTransforms.
- Simple uses from→to and AnimationCurve, default EaseInOut. Offset uses pixels, RelativeOffset uses rect size, and Scale/Alpha multiply authored values.
- ScaleFade starts at .85 scale; there is no delay parameter.
- Animation uses non-looping legacy Clips and unscaled time. Empty playerPath means root; restore resets all tracks.
- Dim observe must inspect returned tasks. See [Unity integration](../integrations/unity.md) for status.

Timeline paths are relative to the node root; null selects the root director. Directors require an enabled component, an asset with finite duration, Play On Awake disabled, and no existing graph. Restore must reset every property owned by the tracks.

[Integration](../integrations/unity.md) · [Timelines](../manual/timeline-animation.md)

With `using UIFramework`, engine nodes support `node.WaitForCloseAsync(token)` through the Core extension. See [waiting for closure](../manual/async-and-errors.md#open-a-page-and-continue-after-it-closes).
