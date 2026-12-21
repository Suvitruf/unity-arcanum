using System;
using Arcanum.Runtime.World;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// An inventory item view that can be dragged to a new cell or to the other panel. While dragging it
    /// reparents to a drag layer (so it renders on top) and stops blocking raycasts; on release it calls
    /// back to the window, which resolves the drop and rebuilds the grids.
    /// </summary>
    public sealed class DraggableItem : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler,
        IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [NonSerialized] public WorldObject Item;
        [NonSerialized] public WorldObject Holder;
        [NonSerialized] public Vector2Int Footprint = Vector2Int.one;
        [NonSerialized] public Action<DraggableItem, PointerEventData> Dropped;
        [NonSerialized] public Action<DraggableItem> DragStarted; // e.g. barter shows its price preview
        [NonSerialized] public Action<DraggableItem> Used;        // right-click — use the item (read a blueprint, …)
        [NonSerialized] public Action<DraggableItem> Clicked;     // left-click without a drag (NPC item services)
        [NonSerialized] public Action<DraggableItem, bool> Hovered; // the cursor entered (true) / left (false)
        [NonSerialized] public bool CanDrag = true;

        private RectTransform _rt;
        private CanvasGroup _cg;
        private Transform _dragLayer;
        private InventoryGridView _sourceGrid;
        private Vector2 _grabOffset;
        internal Vector2Int GrabCell { get; private set; }

        public void Configure(WorldObject item, WorldObject holder, Vector2Int footprint, Transform dragLayer,
            Action<DraggableItem, PointerEventData> dropped, Action<DraggableItem> dragStarted = null,
            Action<DraggableItem> used = null, InventoryGridView grid = null)
        {
            Item = item; Holder = holder; Footprint = footprint; _dragLayer = dragLayer; Dropped = dropped;
            DragStarted = dragStarted;
            Used = used;
            _sourceGrid = grid;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.dragging) return;
            if (e.button == PointerEventData.InputButton.Right) Used?.Invoke(this);
            else if (e.button == PointerEventData.InputButton.Left) Clicked?.Invoke(this);
        }

        public void OnPointerEnter(PointerEventData e) => Hovered?.Invoke(this, true);

        public void OnPointerExit(PointerEventData e) => Hovered?.Invoke(this, false);

        public void OnBeginDrag(PointerEventData e)
        {
            if (!CanDrag || e.button != PointerEventData.InputButton.Left) return;
            _rt = (RectTransform)transform;
            _grabOffset = Vector2.zero;
            GrabCell = Vector2Int.zero;
            if (_sourceGrid)
            {
                _grabOffset = (Vector2)_rt.position - e.pressPosition;
                Vector2Int pressed = _sourceGrid.CellAt(e.pressPosition, e.pressEventCamera);
                int cols = _sourceGrid.Columns;
                GrabCell = new Vector2Int(Mathf.Clamp(pressed.x - Item.InvLocation % cols, 0, Footprint.x - 1),
                    Mathf.Clamp(pressed.y - Item.InvLocation / cols, 0, Footprint.y - 1));
            }
            else if (Item && Item.Icon)
            {
                var image = GetComponent<UnityEngine.UI.Image>();
                if (image) image.sprite = Item.Icon;
                _rt.sizeDelta = Item.Icon.rect.size;
            }
            if (!_cg) _cg = gameObject.AddComponent<CanvasGroup>();
            _cg.blocksRaycasts = false; // let the grid under the cursor be hit-tested
            if (_dragLayer != null) transform.SetParent(_dragLayer, true);
            DragStarted?.Invoke(this);
        }

        public void OnDrag(PointerEventData e)
        {
            if (CanDrag && _rt && e.button == PointerEventData.InputButton.Left) _rt.position = e.position + _grabOffset; // screen-space (overlay canvas)
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (!_rt || e.button != PointerEventData.InputButton.Left) return;
            _rt = null;
            if (_cg) _cg.blocksRaycasts = true;
            Dropped?.Invoke(this, e); // window resolves placement/transfer and rebuilds either way
        }
    }
}
