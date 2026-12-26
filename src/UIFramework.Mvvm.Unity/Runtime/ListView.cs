using System;
using System.Threading;
using System.Threading.Tasks;
using UIFramework.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace UIFramework.Mvvm.Unity
{
    [DisallowMultipleComponent, RequireComponent(typeof(ScrollRect))]
    public sealed class ListView : MonoBehaviour, ISerializedListViewport
    {
        internal sealed class Row : global::UIFramework.UINode
        {
            internal readonly RectTransform Rect;
            internal bool Ready;

            internal Row(RectTransform rect)
            {
                Rect = rect;
            }

            protected override void OnApplyState()
            {
                // Parent visibility changes must not expose a recycled or unfinished row.
                if (!Ready && Rect) Rect.gameObject.SetActive(false);
            }
        }

        public RectTransform RowPrefab;
        public bool Horizontal;
        [Min(1), Tooltip("Columns for vertical scrolling, rows for horizontal scrolling.")]
        public int Lanes = 1;
        [Tooltip("Fixed cell size in canvas units.")]
        public Vector2 CellSize = new Vector2(240, 60);
        public Vector2 Spacing;
        public RectOffset Padding = new RectOffset();
        [Min(0), Tooltip("Extra lines on each side of the viewport.")]
        public int Buffer = 1;
        [Min(1), Tooltip("Maximum new rows to build per refresh.")]
        public int Budget = 32;

        private ScrollRect _scroll;
        private int _created;

        public ListViewState State { get; } = new ListViewState();

        public ListLayout Layout => new ListLayout(CellSize.x, CellSize.y, Lanes, Horizontal,
            Spacing.x, Spacing.y, Padding.left, Padding.top, Padding.right, Padding.bottom, Buffer, Budget);

        private ScrollRect Scroll
        {
            get
            {
                if (!_scroll) _scroll = GetComponent<ScrollRect>();
                return _scroll;
            }
        }

        private RectTransform Content => Scroll.content ? Scroll.content :
            throw new InvalidOperationException("ListView needs a ScrollRect content transform.");

        public float ViewportSize
        {
            get
            {
                var viewport = Scroll.viewport ? Scroll.viewport : (RectTransform)transform;
                return Horizontal ? viewport.rect.width : viewport.rect.height;
            }
        }

        public float Offset
        {
            get
            {
                var position = Content.anchoredPosition;
                return Horizontal ? -position.x : position.y;
            }
            set
            {
                Scroll.StopMovement();
                Content.anchoredPosition = Horizontal ? new Vector2(-value, 0) : new Vector2(0, value);
            }
        }

        private void OnEnable()
        {
            Scroll.onValueChanged.AddListener(Scrolled);
            State.Invalidate();
        }

        private void OnDisable()
        {
            if (_scroll) _scroll.onValueChanged.RemoveListener(Scrolled);
        }

        private void OnDestroy()
        {
            State.Dispose();
        }

        private void OnRectTransformDimensionsChange()
        {
            State.Invalidate();
        }

        private void Scrolled(Vector2 position)
        {
            State.Invalidate();
        }

        public void SetExtent(float extent)
        {
            Scroll.horizontal = Horizontal;
            Scroll.vertical = !Horizontal;
            var content = Content;
            content.pivot = Vector2.up;
            content.anchorMin = Horizontal ? Vector2.zero : Vector2.up;
            content.anchorMax = Horizontal ? Vector2.up : Vector2.one;
            content.sizeDelta = Horizontal ? new Vector2(extent, 0) : new Vector2(0, extent);
        }

        IViewBindingSlots ISerializedListViewport.GetRowBindings(IUINode row)
        {
            if (((Row)row).Rect.TryGetComponent<MvvmBindings>(out var bindings)) return bindings;
            throw new InvalidOperationException("Add MvvmBindings to the ListView row prefab root.");
        }

        public async Task<IUINode> CreateRowAsync(IUINode owner, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!RowPrefab) throw new InvalidOperationException("Assign a ListView row prefab.");
            var host = (UIHost)owner.Context.Host;
            var rect = Instantiate(RowPrefab, Content, false);
            rect.gameObject.SetActive(false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            var row = new Row(rect);
            try
            {
                if (State.IsPreview)
                {
                    foreach (var child in rect.GetComponentsInChildren<Transform>(true))
                        child.gameObject.hideFlags = HideFlags.HideAndDontSave;
                }
                rect.gameObject.AddComponent<ListRowRoot>();
                var element = new UIElement(host, rect, owned: true);
                var local = rect.GetComponent<CanvasGroup>();
                bool interactive = local.interactable;
                bool raycasts = local.blocksRaycasts;
                await row.AttachAsync(owner, name + "_" + _created++, element, token, initiallyVisible: true);

                // In-place argument preparation locks and unlocks only the window's group.
                // Keep that lock inherited. Do not restore ignoreParentGroups while locked.
                if (!owner.IsInteractive && owner.Element is UIElement parent && rect.IsChildOf(parent.Rect) &&
                    parent.Rect.TryGetComponent<CanvasGroup>(out var gate) && gate.enabled &&
                    !gate.interactable && !gate.blocksRaycasts)
                {
                    local.interactable = interactive;
                    local.blocksRaycasts = raycasts;
                }
                return row;
            }
            catch
            {
                if (row.Element == null && rect)
                {
                    if (Application.isPlaying) Destroy(rect.gameObject);
                    else DestroyImmediate(rect.gameObject);
                }
                throw;
            }
        }

        public void Place(IUINode row, float x, float y, float width, float height)
        {
            var rect = ((Row)row).Rect;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        public void SetReady(IUINode row, bool ready)
        {
            var item = (Row)row;
            item.Ready = ready;
            // The native parent reveals a prepared page before logical visibility and input commit.
            if (item.Rect) item.Rect.gameObject.SetActive(ready);
        }
    }
}
