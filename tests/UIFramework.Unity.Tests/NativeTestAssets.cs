using System.IO;
using UnityEditor;
using UnityEngine;
namespace UIFramework.Tests.Unity
{
    public static class NativeTestAssets
    {
        public static void Build()
        {
            Directory.CreateDirectory("Assets/Resources/Tests");
            Window("Window", true); Window("InactiveWindow", false);
            Save(new GameObject("Dialog", typeof(RectTransform), typeof(NativeDialog)), "Dialog");
            Save(new GameObject("Parameter", typeof(RectTransform), typeof(NativeParameterWindow)), "Parameter");
            var details = new GameObject("Item", typeof(RectTransform));
            var close = new GameObject("Close", typeof(RectTransform), typeof(UnityEngine.UI.Button));
            close.transform.SetParent(details.transform, false);
            new GameObject("Back", typeof(RectTransform), typeof(UnityEngine.UI.Button)).transform.SetParent(details.transform, false);
            var label = new GameObject("Label", typeof(RectTransform), typeof(UnityEngine.UI.Text));
            label.transform.SetParent(details.transform, false);
            label.GetComponent<UnityEngine.UI.Text>().text = "stale";
            Save(details, "Item");
            var inventory = new GameObject("Inventory", typeof(RectTransform));
            var body = new GameObject("Body", typeof(RectTransform));
            body.transform.SetParent(inventory.transform, false);
            var equipment = new GameObject("Equipment", typeof(RectTransform));
            equipment.transform.SetParent(body.transform, false);
            new GameObject("Sort", typeof(RectTransform), typeof(UnityEngine.UI.Button)).transform.SetParent(equipment.transform, false);
            new GameObject("Materials", typeof(RectTransform)).transform.SetParent(body.transform, false);
            new GameObject("MaterialsButton", typeof(RectTransform), typeof(UnityEngine.UI.Button)).transform.SetParent(inventory.transform, false);
            Save(inventory, "Inventory");
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        }
        private static void Window(string name, bool active)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(NativeWindow));
            var button = new GameObject("Close", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            button.transform.SetParent(root.transform, false);
            ((RectTransform)button.transform).sizeDelta = new Vector2(140, 44);
            var serialized = new SerializedObject(root.GetComponent<NativeWindow>());
            serialized.FindProperty("closeButton").objectReferenceValue = button.GetComponent<UnityEngine.UI.Button>();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(active); Save(root, name);
        }
        private static void Save(GameObject root, string name)
        {
            PrefabUtility.SaveAsPrefabAsset(root, "Assets/Resources/Tests/" + name + ".prefab");
            Object.DestroyImmediate(root);
        }
    }
}
