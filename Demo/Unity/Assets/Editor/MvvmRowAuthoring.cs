using UnityEditor;
using UnityEngine;

namespace StarCourt.UnityDemo.Editor
{
    public static class MvvmRowAuthoring
    {
        public static void Build()
        {
            var card = ClientSceneAuthoring.CreateItemCard();
            PrefabUtility.SaveAsPrefabAsset(card, "Assets/Resources/MVVM/InventoryRow.prefab");
            Object.DestroyImmediate(card);
        }
    }
}
