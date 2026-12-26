using Button = UnityEngine.UI.Button;
using ListView = UIFramework.Mvvm.Unity.ListView;
using System;
using System.IO;
using System.Linq;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Unity;
using UIFramework.Mvvm.EditorUnity;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UIElements;
namespace NativeMvvm.Tests
{
    public static class ConverterEditorChecks
    {
        public static void Run()
        {
            Directory.CreateDirectory("Assets/ConverterChecks");
            var vm = ScriptableObject.CreateInstance<ConverterVm>();
            AssetDatabase.CreateAsset(vm, "Assets/ConverterChecks/Player.asset");
            Directory.CreateDirectory("Assets/Resources/UIFramework/Mvvm");
            var catalog = ScriptableObject.CreateInstance<GlobalViewModelCatalog>(); catalog.ViewModels.Add(vm);
            const string catalogPath = "Assets/Resources/UIFramework/Mvvm/ConverterChecks.asset";
            AssetDatabase.CreateAsset(catalog, catalogPath); AssetDatabase.SaveAssets();
            var root = new GameObject("Window", typeof(RectTransform), typeof(MvvmBindings));
            var child = new GameObject("Gold", typeof(RectTransform), typeof(Text)); child.transform.SetParent(root.transform, false);
            var label = child.GetComponent<Text>(); label.text = "before preview";
            var view = root.GetComponent<MvvmBindings>();
            view.Bindings.Add(new ViewBindingData { Target = label, Source = "Player.Gold", Converter = "FormatNumber" });
            MvvmEditorWindow.Inspect(view, label);
            var window = Resources.FindObjectsOfTypeAll<MvvmEditorWindow>().Single();
            var input = window.rootVisualElement.Query<DropdownField>().ToList().Single(f => f.label == "转换器输入");
            input.value = ConverterInput.Constant.ToString();
            var constant = window.rootVisualElement.Query<TextField>().ToList().Single(f => f.label == "输入常量");
            constant.value = "125";
            Undo.FlushUndoRecordObjects();
            Check(view.Bindings[0].ConverterInput == ConverterInput.Constant && view.Bindings[0].ConverterConstant == "125", "GUI did not save converter input");
            using (var preview = new BindingPreview(view)) Check(label.text == "125", "preview did not use constant converter input");
            Check(label.text == "before preview" && vm.Gold == 10, "preview did not restore or modified asset");
            var group = new GameObject("Group", typeof(RectTransform)); group.transform.SetParent(root.transform, false);
            child.transform.SetParent(group.transform, false); child.name = "RenamedGold";
            Check(view.Bindings[0].Target == label, "target reference after rename and reparent");
            PrefabUtility.SaveAsPrefabAsset(root, "Assets/ConverterChecks/Window.prefab");
            var loaded = PrefabUtility.LoadPrefabContents("Assets/ConverterChecks/Window.prefab");
            var saved = loaded.GetComponent<MvvmBindings>().Bindings[0];
            Check(saved.Converter == "FormatNumber" && saved.ConverterInput == ConverterInput.Constant && saved.ConverterConstant == "125", "converter configuration did not survive Prefab reload");
            Check(saved.Target == loaded.GetComponentInChildren<Text>(), "target reference did not remap to Prefab instance");
            var loadedView = loaded.GetComponent<MvvmBindings>();
            using (var preview = new BindingPreview(loadedView)) Check(loaded.GetComponentInChildren<Text>().text == "125", "Manual asset sample preview");
            Check(loadedView.Bindings[0].Source == "Player.Gold" && vm.Gold == 10, "Manual preview replaced original asset");
            PrefabUtility.UnloadPrefabContents(loaded);
            Undo.PerformUndo();
            Check(view.Bindings[0].ConverterInput == ConverterInput.ViewModel && view.Bindings[0].ConverterConstant == "", "Undo did not restore converter settings");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ConverterChecks/Window.prefab");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var instanceView = instance.GetComponent<MvvmBindings>();
            Undo.IncrementCurrentGroup();
            using (var serialized = new SerializedObject(instanceView))
            { serialized.FindProperty("Bindings.Array.data[0].ConverterConstant").stringValue = "300"; serialized.ApplyModifiedProperties(); }
            Check(PrefabUtility.HasPrefabInstanceAnyOverrides(instance, false), "serialized converter did not create Prefab Override");
            Undo.PerformUndo(); Check(instanceView.Bindings[0].ConverterConstant == "125", "Prefab Override Undo failed");
            UnityEngine.Object.DestroyImmediate(instance);
            var presentation = root.AddComponent<TargetPresentation>();
            view.Bindings.Add(new ViewBindingData { Target = presentation, Member = "Delay", Source = "Player.Gold", Converter = "IntToFloat" });
            var buy = new GameObject("Buy", typeof(RectTransform), typeof(Button)); buy.transform.SetParent(root.transform, false);
            view.Bindings.Add(new ViewBindingData { Kind = ViewBindingKind.Command, Target = buy.GetComponent<Button>(), Source = "Player.Purchase", ParameterMode = CommandParameterMode.Constant, ParameterConstant = "2" });
            MvvmEditorWindow.Inspect(view, presentation);
            Check(window.rootVisualElement.Query<DropdownField>().ToList().Single(f => f.label == "目标属性").choices.Contains("Delay"), "custom target is absent from GUI");
            MvvmEditorWindow.Inspect(view, buy.GetComponent<Button>());
            Check(window.rootVisualElement.Query<TextField>().ToList().Single(f => f.label == "参数常量").value == "2", "command parameter GUI");
            var items = new GameObject("Items", typeof(RectTransform), typeof(ScrollRect), typeof(ListView));
            items.transform.SetParent(root.transform, false);
            ((RectTransform)items.transform).sizeDelta = new Vector2(320, 960);
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(items.transform, false);
            var originalSize = content.sizeDelta;
            var scroll = items.GetComponent<ScrollRect>();
            scroll.content = content;
            var list = items.GetComponent<ListView>();
            list.CellSize = new Vector2(320, 32);

            var item = new GameObject("ItemTemplate", typeof(RectTransform), typeof(Text), typeof(MvvmBindings), typeof(TargetPresentation));
            item.SetActive(false);
            var row = item.GetComponent<MvvmBindings>();
            row.Bindings.Add(new ViewBindingData { Target = item.GetComponent<Text>(), Source = "Item.Gold", Converter = "FormatNumber" });
            row.Bindings.Add(new ViewBindingData { Target = item.GetComponent<TargetPresentation>(), Member = "Delay", Source = "Player.Gold", Converter = "IntToFloat" });
            list.RowPrefab = PrefabUtility.SaveAsPrefabAsset(item, "Assets/ConverterChecks/Row.prefab").GetComponent<RectTransform>();
            vm.Items.Add(vm);
            view.Bindings.Add(new ViewBindingData { Kind = ViewBindingKind.Collection, Target = list, Source = "Player.Items" });
            MvvmEditorWindow.Inspect(view, list);
            var key = window.rootVisualElement.Query<TextField>().ToList().Single(f => f.label == "条目键");
            Check(key.value == "Id", "default item key");
            key.value = "ProductId";
            Check(view.Bindings.Last().ItemKey == "ProductId", "configured item key");
            using (var preview = new BindingPreview(view))
            {
                Check(presentation.Delay == 10, "custom target preview");
                Check(content.childCount == 1 && content.GetChild(0).GetComponent<Text>().text == "10", "list item preview");
                buy.GetComponent<Button>().onClick.Invoke();
                Check(vm.Gold == 10, "preview executed parameter command");
            }
            Check(presentation.Delay == 7 && content.childCount == 0 && content.sizeDelta == originalSize && scroll.horizontal,
                "custom target / list preview restore");

            // Reopen the list with distinct item identities and the same physical row template.
            while (vm.Items.Count < 30)
            {
                var product = ScriptableObject.CreateInstance<ConverterVm>();
                product.ProductId = vm.Items.Count;
                product.Gold = 10 + product.ProductId;
                vm.Items.Add(product);
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using (var preview = new BindingPreview(view))
            {
                clock.Stop();
                Check(content.childCount == 30, "30 preview rows created");
                for (int i = 0; i < vm.Items.Count; i++)
                {
                    Check(list.TryGetItemView(i, out var product), "row lookup by authored item key");
                    var rect = ((UIFramework.Unity.UIElement)product.Element).Rect;
                    Check(rect.GetComponent<Text>().text == (10 + i).ToString(), "each row resolves its own item");
                    Check(rect.GetComponent<TargetPresentation>().Delay == 10, "each row inherits the parent source");
                }
            }
            Check(content.childCount == 0 && !list.TryGetItemView(1, out _), "30 preview rows released");
            var invalid = view.Bindings.Single(b => b.Kind == ViewBindingKind.Command);
            invalid.ParameterConstant = "bad";
            try { using (new BindingPreview(view)) { } throw new InvalidOperationException("invalid preview command accepted"); }
            catch (FormatException) { }
            Check(presentation.Delay == 7 && content.childCount == 0, "invalid command preview did not restore the view");
            invalid.ParameterConstant = "2";
            PrefabUtility.SaveAsPrefabAsset(root, "Assets/ConverterChecks/Extended.prefab");
            var extended = PrefabUtility.LoadPrefabContents("Assets/ConverterChecks/Extended.prefab");
            var reloaded = extended.GetComponent<MvvmBindings>().Bindings.Last();
            Check(reloaded.ItemKey == "ProductId" && reloaded.Target == extended.GetComponentInChildren<ListView>()
                && ((ListView)reloaded.Target).RowPrefab == list.RowPrefab, "ListView reference, prefab and item key reload");
            Check(extended.GetComponent<MvvmBindings>().Bindings.Single(b => b.Kind == ViewBindingKind.Command).ParameterConstant == "2", "command constant Prefab reload");
            PrefabUtility.UnloadPrefabContents(extended);
            foreach (var product in vm.Items.Skip(1)) UnityEngine.Object.DestroyImmediate(product);
            vm.Items.Clear();
            UnityEngine.Object.DestroyImmediate(item);
            AssetDatabase.DeleteAsset(catalogPath); window.Close(); UnityEngine.Object.DestroyImmediate(root);
            File.WriteAllText("converter-checks.txt", $"30 preview rows created/released, first open {clock.Elapsed.TotalMilliseconds:F2} ms. Passed: GUI constant configuration, preview, restoration, source asset, Prefab reload, target reference, Undo");
        }
        private static void Check(bool result, string message) { if (!result) throw new InvalidOperationException(message); }
    }
}
