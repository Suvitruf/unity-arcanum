using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A view onto a pack's cells (32 px each, like the engine): so many columns, so many rows on screen,
    /// and — for a pack with more rows than fit — the row the view starts at (inven_ui.c
    /// <c>dword_681508</c>). It only places icons and names the cell under the pointer; which cells are
    /// free is the pack's own business (<c>World.InventorySpace</c>). The RectTransform pivot must be
    /// top-left (0,1).
    /// </summary>
    public sealed class InventoryGridView : MonoBehaviour
    {
        public const int CellSize = 32;

        [SerializeField] private int _columns = 10;
        [SerializeField] private int _rows = 12;

        public int Columns => _columns;

        /// <summary>The rows on screen.</summary>
        public int Rows => _rows;

        /// <summary>The pack's row shown at the top.</summary>
        public int RowOffset { get; set; }

        public RectTransform Rect => (RectTransform)transform;

        public void Setup(int columns, int rows)
        {
            _columns = columns;
            _rows = rows;
        }

        /// <summary>Shows so many rows from now on, the view's height with them.</summary>
        public void SetVisibleRows(int rows)
        {
            _rows = rows;
            Rect.sizeDelta = new Vector2(_columns * CellSize, rows * CellSize);
        }

        /// <summary>Whether any row of a block that starts on this row of the pack is on screen.</summary>
        public bool Shows(int row, int height) => row + height > RowOffset && row < RowOffset + _rows;

        /// <summary>
        /// Position an item of <paramref name="iconSize"/> pixels centred within its fw×fh cell block
        /// (top-left anchored to the grid), the block's corner on a cell of the pack. The block occupies
        /// the cells; the icon is centred inside it. A block that lies partly above or below the view is
        /// cut by the view's mask.
        /// </summary>
        public void Place(RectTransform item, int col, int row, int fw, int fh, Vector2 iconSize)
        {
            item.anchorMin = item.anchorMax = item.pivot = new Vector2(0f, 1f);
            float blockW = fw * CellSize, blockH = fh * CellSize;
            float w = Mathf.Min(iconSize.x, blockW), h = Mathf.Min(iconSize.y, blockH);
            item.sizeDelta = new Vector2(w, h);
            item.anchoredPosition = new Vector2(col * CellSize + (blockW - w) * 0.5f,
                                                -((row - RowOffset) * CellSize + (blockH - h) * 0.5f));
        }

        /// <summary>The cell of the pack under a screen point (it may lie outside the pack).</summary>
        public Vector2Int CellAt(Vector2 screenPoint, Camera cam)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Rect, screenPoint, cam, out Vector2 local);
            return new Vector2Int(Mathf.FloorToInt(local.x / CellSize), Mathf.FloorToInt(-local.y / CellSize) + RowOffset);
        }

        public bool Contains(Vector2 screenPoint, Camera cam)
            => RectTransformUtility.RectangleContainsScreenPoint(Rect, screenPoint, cam);
    }
}
