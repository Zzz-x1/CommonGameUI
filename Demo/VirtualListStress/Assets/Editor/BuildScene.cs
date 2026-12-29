using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ListView = UIFramework.Mvvm.Unity.ListView;

namespace ListLab.Editor
{
    // One-time authoring tool. The player loads a normal uGUI scene and one reusable row prefab.
    public static class BuildScene
    {
        private const string ScenePath = "Assets/Scenes/VirtualListStress.unity";
        private const string RowPath = "Assets/Prefabs/InventoryRow.prefab";
        private const int RowWidth = 868;
        private const int RowHeight = 50;
        private const int ViewHeight = 12 * RowHeight;
        private const int Ink = 0x0E141B;
        private const int Panel = 0x19212C;
        private const int Line = 0x2D3947;
        private const int White = 0xF0F6FA;
        private const int Muted = 0xACBECE;
        private const int Mint = 0x64E9BC;
        private const int Surface = 0x283342;
        private static Font _font;
        private static Sprite _fill;

        public static void Create()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
                AssetDatabase.CreateFolder("Assets", "Scenes");
            if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
                AssetDatabase.CreateFolder("Assets", "Prefabs");

            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _fill = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            if (!_font || !_fill)
                throw new InvalidOperationException("Missing the built-in uGUI font or fill sprite.");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Background camera", typeof(Camera)).GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.cullingMask = 0;
            camera.backgroundColor = ColorOf(Ink);

            var root = new GameObject("Virtual list", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(StressLab));
            var lab = root.GetComponent<StressLab>();
            lab.Canvas = root.GetComponent<Canvas>();
            lab.Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            lab.Events = new GameObject("EventSystem", typeof(EventSystem),
                typeof(StandaloneInputModule)).GetComponent<EventSystem>();

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 900);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var page = Box(root.transform, "Dashboard", 0, 0, 1440, 900);
            page.anchorMin = page.anchorMax = page.pivot = new Vector2(.5f, .5f);
            page.anchoredPosition = Vector2.zero;
            Header(page, lab);
            Inventory(page, lab, SaveRow());
            Controls(page, lab);
            Metrics(page, lab);

            lab.Hint = Label(page, "Hint", "Scroll the inventory or run the benchmark.", 52, 844, 930, 38, 17, Muted);
            Label(page, "Footer", "uGUI    /    MVVM    /    LIST VIEW", 990, 844, 398, 38, 14, Muted, TextAnchor.MiddleRight, true);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
        }

        private static void Header(RectTransform page, StressLab lab)
        {
            var mark = Box(page, "List mark", 52, 42, 58, 52);
            Paint(mark, "First", 0, 2, 43, 10, Mint);
            Paint(mark, "Second", 10, 20, 43, 10, Mint);
            Paint(mark, "Third", 0, 38, 33, 10, Mint);
            Label(page, "Overline", "COMMON GAME UI     /     BINDING LAB", 130, 26, 680, 25, 15, Mint, bold: true);
            Label(page, "Title", "Virtual list", 128, 49, 760, 56, 44, White, bold: true);
            Label(page, "Status label", "SESSION", 1048, 49, 150, 38, 15, Muted, TextAnchor.MiddleRight, true);
            var state = Paint(page, "Session", 1218, 47, 170, 42, 0x1B3736).rectTransform;
            Paint(state, "Indicator", 19, 17, 8, 8, Mint);
            lab.Status = Label(state, "Status", "Idle", 41, 0, 120, 42, 18, Mint, bold: true);
        }

        private static RectTransform SaveRow()
        {
            var row = Box(null, "InventoryRow", 0, 0, RowWidth, RowHeight);
            row.gameObject.SetActive(false);
            row.gameObject.AddComponent<CanvasGroup>();
            var display = row.gameObject.AddComponent<RowDisplay>();
            display.Index = Label(row, "ID", "#000001", 24, 0, 116, RowHeight, 17, Muted);
            display.Badge = Paint(row, "Category", 155, 18, 14, 14, Mint);
            display.Badge.rectTransform.pivot = new Vector2(.5f, .5f);
            display.Badge.rectTransform.anchoredPosition = new Vector2(162, -25);
            display.Badge.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
            display.Title = Label(row, "Name", "Solar Relay", 190, 0, 312, RowHeight, 19, White, bold: true);
            display.Stock = Label(row, "Stock", "75", 504, 0, 48, RowHeight, 18, White, TextAnchor.MiddleRight);
            display.Meter = Meter(row, "Stock level", 568, 22, 130, 6, .75f);
            display.Price = Label(row, "Price", "2490", 718, 0, 126, RowHeight, 19, White, TextAnchor.MiddleRight);
            Paint(row, "Divider", 24, RowHeight - 1, 820, 1, Line);

            var prefab = PrefabUtility.SaveAsPrefabAsset(row.gameObject, RowPath);
            UnityEngine.Object.DestroyImmediate(row.gameObject);
            if (!prefab)
                throw new InvalidOperationException("Could not save " + RowPath);
            return prefab.GetComponent<RectTransform>();
        }

        private static void Inventory(RectTransform page, StressLab lab, RectTransform row)
        {
            var panel = Paint(page, "Inventory", 52, 124, 888, 704, Panel).rectTransform;
            Label(panel, "Heading", "Inventory", 24, 0, 404, 62, 24, White, bold: true);
            lab.Top = ActionButton(panel, "Top", "Top", 674, 12, 90, 38);
            lab.End = ActionButton(panel, "End", "End", 774, 12, 90, 38);

            var columns = Paint(panel, "Columns", 0, 62, 888, 42, 0x202B38).rectTransform;
            Label(columns, "ID", "ITEM ID", 24, 0, 115, 42, 14, Muted, bold: true);
            Label(columns, "Name", "ITEM NAME", 155, 0, 300, 42, 14, Muted, bold: true);
            Label(columns, "Stock", "STOCK", 508, 0, 152, 42, 14, Muted, bold: true);
            Label(columns, "Price", "PRICE", 714, 0, 130, 42, 14, Muted, TextAnchor.MiddleRight, true);

            var list = Box(panel, "List", 0, 104, 888, ViewHeight);
            list.gameObject.SetActive(false);
            var scroll = list.gameObject.AddComponent<ScrollRect>();
            var viewport = Paint(list, "Viewport", 0, 0, RowWidth, ViewHeight, Panel);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport.rectTransform;
            scroll.content = Box(scroll.viewport, "Content", 0, 0, 0, 0);
            scroll.content.anchorMax = Vector2.one;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = RowHeight;
            scroll.verticalScrollbar = ScrollbarFor(list);

            lab.List = list.gameObject.AddComponent<ListView>();
            lab.List.CellSize = new Vector2(RowWidth, RowHeight);
            lab.List.RowPrefab = row;
            lab.List.Buffer = 2;
            lab.List.Budget = 32;
            list.gameObject.SetActive(true);
        }

        private static Scrollbar ScrollbarFor(RectTransform list)
        {
            var track = Paint(list, "Scroll track", RowWidth, 0, 20, ViewHeight, Panel);
            track.raycastTarget = true;
            var bar = track.gameObject.AddComponent<Scrollbar>();
            Paint(track.rectTransform, "Rail", 7, 0, 6, ViewHeight, Line);
            // Padding gives the thumb a minimum height even for a hundred thousand records.
            var area = Box(track.rectTransform, "Slide area", 6, 13, 8, ViewHeight - 26);
            var thumb = Paint(area, "Thumb", 0, 0, 0, 26, 0x7891A2);
            thumb.raycastTarget = true;
            thumb.rectTransform.pivot = new Vector2(.5f, .5f);
            thumb.rectTransform.anchoredPosition = Vector2.zero;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.targetGraphic = thumb;
            bar.handleRect = thumb.rectTransform;
            bar.value = 1f;
            return bar;
        }

        private static void Controls(RectTransform page, StressLab lab)
        {
            var panel = Paint(page, "Workload", 964, 124, 424, 346, Panel).rectTransform;
            Label(panel, "Heading", "Workload", 24, 0, 360, 62, 24, White, bold: true);
            Label(panel, "Size label", "SOURCE SIZE", 24, 64, 370, 24, 14, Muted, bold: true);
            lab.Sizes = new[]
            {
                ActionButton(panel, "Small", "1K", 24, 98, 120, 44),
                ActionButton(panel, "Medium", "10K", 152, 98, 120, 44, 0x265047),
                ActionButton(panel, "Large", "100K", 280, 98, 120, 44)
            };
            lab.Live = ActionButton(panel, "Live", "Start live updates", 24, 157, 376, 46);
            lab.Run = ActionButton(panel, "Run", "Run benchmark", 24, 215, 376, 50, Mint, Ink);
            lab.Progress = Label(panel, "Progress", "Ready", 24, 277, 376, 30, 16, Muted);
            lab.ProgressFill = Meter(panel, "Benchmark progress", 24, 316, 376, 6, 0f);
        }

        private static void Metrics(RectTransform page, StressLab lab)
        {
            var panel = Paint(page, "Metrics", 964, 490, 424, 338, Panel).rectTransform;
            Label(panel, "Heading", "Metrics", 24, 0, 176, 46, 23, White, bold: true);
            Label(panel, "Averages", "FRAME AVERAGES", 205, 0, 195, 46, 14, Mint, TextAnchor.MiddleRight, true);
            Paint(panel, "Divider", 24, 46, 376, 1, Line);
            Label(panel, "Source label", "ITEMS", 24, 53, 170, 21, 14, Muted, bold: true);
            Label(panel, "Pool label", "ROW OBJECTS", 226, 53, 174, 21, 14, Muted, bold: true);
            lab.Count = Label(panel, "Count", "10,000", 23, 74, 192, 34, 27, White, bold: true);
            lab.Pool = Label(panel, "Pool", "0", 225, 74, 175, 34, 27, Mint, bold: true);
            Paint(panel, "Rule", 24, 113, 376, 1, Line);
            lab.Range = Reading(panel, "Visible range", 0);
            lab.Frame = Reading(panel, "Frame interval", 1);
            lab.MvvmCpu = Reading(panel, "MVVM CPU", 2);
            lab.CanvasCpu = Reading(panel, "Canvas CPU", 3);
            lab.FrameAlloc = Reading(panel, "GC per frame", 4);
            lab.Alloc = Reading(panel, "GC per step", 5);
            lab.Recycled = Reading(panel, "Recycled per frame", 6);
        }

        private static Text Reading(RectTransform panel, string name, int row)
        {
            int y = 119 + 29 * row;
            Label(panel, name + " label", name, 24, y, 181, 29, 17, Muted);
            return Label(panel, name, "-", 207, y, 193, 29, 18, White, TextAnchor.MiddleRight, true);
        }

        private static Button ActionButton(RectTransform parent, string name, string caption,
            int x, int y, int width, int height, int fill = Surface, int color = White)
        {
            var panel = Paint(parent, name, x, y, width, height, fill);
            panel.raycastTarget = true;
            var button = panel.gameObject.AddComponent<Button>();
            button.targetGraphic = panel;
            var colors = button.colors;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f);
            colors.pressedColor = new Color(.8f, .8f, .8f);
            colors.selectedColor = Color.white;
            button.colors = colors;
            Label(panel.rectTransform, "Label", caption, 0, 0, width, height, 18, color, TextAnchor.MiddleCenter, true);
            return button;
        }

        private static Image Meter(RectTransform parent, string name, int x, int y, int width, int height, float amount)
        {
            var track = Paint(parent, name, x, y, width, height, 0x374453);
            var fill = Paint(track.rectTransform, "Fill", 0, 0, width, height, Mint);
            fill.sprite = _fill;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = amount;
            return fill;
        }

        private static Text Label(RectTransform parent, string name, string value, int x, int y,
            int width, int height, int size, int color, TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false)
        {
            var text = Box(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = _font;
            text.fontSize = size;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.alignment = alignment;
            text.color = ColorOf(color);
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        private static Image Paint(RectTransform parent, string name, int x, int y, int width, int height, int color)
        {
            var image = Box(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = ColorOf(color);
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform Box(Transform parent, string name, int x, int y, int width, int height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, -y);
            return rect;
        }

        private static Color32 ColorOf(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
    }
}
