# API Reference

## Entry points

| API | Typical use |
| --- | --- |
| [Core](core.md) | Context, Node, four Containers, Dialog, lifecycle and adapter contracts |
| [Godot](godot.md) | Control/PackedScene, AnimationPlayer, Tween recipes and backdrop |
| [Unity](unity.md) | RectTransform/Resources, legacy AnimationClip and backdrop |
| [MVVM](mvvm.md) | Optional sources, bindings, commands, collections and editor configuration |

Look up signatures/defaults by type; see the [Manual](../manual/concepts.md) for workflows.

## Choose an operation

| Intent | API |
| --- | --- |
| Open an independent window and hide/restore it | `panel.OpenAsync` · `window.HideAsync` · `window.ShowAsync` · `window.CloseAsync` |
| Close all windows in a Panel, Stack or Modal | `container.CloseAllAsync()` |
| Advance and return through pages | Stack.PushAsync/PopAsync/PopToAsync |
| Select authored categories | Tab.BindAsync/SwitchAsync(name)/HideAsync |
| Nest modals and return across layers | `modals.OpenAsync` · `window.CloseAsync` · `modals.CloseToAsync` |
| Await a business answer | Modal.ShowDialogAsync + Dialog.Complete |
| Prepare resources without displaying | Context.PreloadAsync |
| Create an inactive instance in advance | UIResourceLease.PrewarmInstance |
| Choose animation by source | Transitions.Select(context => recipe) |
