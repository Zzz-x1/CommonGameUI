# Unity integration

Follow [Unity Getting Started](../getting-started/unity.md) for setup.

Create `UIContext` on Unity’s main thread and use CommonGameUI only there. After loading data, [return to that thread](../manual/async-and-errors.md#resuming-on-the-ui-thread) before updating a bound ViewModel or opening a window.

## Resources and controls

- Prefab roots use RectTransform and a business script inheriting the adapter UINode (MonoBehaviour) under Resources; register paths without extensions.
- Mounts/roots have no raycastable full-screen Graphic. Modal creates the backdrop.
- Tabs bind existing RectTransforms without cloning. GetRoot/GetControl access native controls.

```csharp
var ui = UI.Create(canvas, eventSystem);
ui.Register<InventoryView>("UI/Inventory");
var pages = await ui.Root.CreateContainerAsync<StackContainerNode>("Pages", pageMount);
pages.DefaultTransition = UIFramework.Unity.Transitions.SlideHorizontal(targetPath: "Content");
var inventory = await pages.PushAsync<InventoryView>();
Button close = inventory.GetControl<Button>("Content/Close");
```

## Native button events

Use uGUI Navigation and the EventSystem to configure keyboard and controller navigation, select the initial control and restore focus. A direct submit to a background button can still invoke a native listener.

In a typed View, prefer `BindClick("Content/Sell", SellItem)`. If you subscribe directly with `button.onClick.AddListener(OnSellRequested)`, manage the subscription yourself and [check the owning View](../manual/input-and-focus.md#native-events-and-custom-handlers) in the handler. Remove the listener when the owning View is disposed.

## Lifecycle and animation

- Create configures a hidden persistent frame pump. Use BindLifetime for a Scene or GameObject; see [Lifecycle](../manual/lifecycle.md).
- Input protection preserves the button’s business-defined `interactable` setting.
- Supports Timeline/PlayableDirector and non-looping legacy AnimationClips, both using unscaled time.
- Resources requests cannot be canceled directly; releasing references does not immediately clear engine caches.

## Debugging the framework in Visual Studio

Generate and synchronize Debug DLLs and matching PDBs from the repository root:

```powershell
./scripts/Prepare-Mvvm.ps1 -Configuration Debug
```

After Unity reloads the assemblies, open this repository's source in VS, set breakpoints, select **Debug → Attach Unity Debugger**, connect to the project using the package, and trigger a UI operation. Disable Just My Code if stepping skips framework code; use Debug code optimization in the Unity Editor.

DLLs and PDBs are copied into the existing packages' Plugins directories; no source package is required. Source must match the compiled version. Rerun the command after changes. Also pass `-Configuration Debug` when using `Run-UnityDemo.ps1` so it does not prepare Release assemblies instead. Use `-Configuration Release` to restore Release; both configurations synchronize matching PDBs.

## Verification status

Current environment: Unity 6000.3.24f1/uGUI 2.0.0. The client, adapters, lifetime, saved Timeline and AnimationClip resources passed 31 native Play Mode tests. MVVM editor Undo/Prefab overrides and preview were verified. The standalone tutorial scripts compile in Unity 6000.3.24f1 batch mode; native UI execution of the tutorial remains unverified. Unity uses handwritten node resource registration. The optional MVVM package includes a separate generator for [control bindings](../manual/mvvm.md#declare-control-bindings).

[Unity API](../api/unity.md) · [Timelines](../manual/timeline-animation.md)
