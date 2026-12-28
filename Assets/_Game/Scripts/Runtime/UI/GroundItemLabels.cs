using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>Screen-space item names behind the HUD. The pool keeps no references to map objects.</summary>
    internal sealed class GroundItemLabels
    {
        private const float CanvasHeight = 720f, LineHeight = 20f, Gap = 2f, Padding = 6f;
        private const uint Hidden = 0x103; // destroyed, off or OF_DONTDRAW
        private const uint InInventory = 0x1000;
        private static readonly Color Parchment = new Color32(255, 242, 215, 255);
        private static readonly Color Gold = new Color32(255, 208, 95, 255);

        private readonly List<Plate> _pool = new List<Plate>();
        private readonly List<Rect> _placed = new List<Rect>();
        private Canvas _canvas;

        /// <summary>Return true if the hover target already has a name above it.</summary>
        internal bool Show(IReadOnlyList<WorldObject> anchors, Camera camera, WorldObject hovered)
        {
            int previous = _placed.Count;
            _placed.Clear();
            float scale = CanvasHeight / Screen.height;
            float width = Screen.width * scale;
            Rect viewport = camera.pixelRect;
            bool labeled = false;
            for (int i = 0; i < anchors.Count; i++)
            {
                WorldObject anchor = anchors[i];
                if (!CanShow(anchor)) continue;
                SpriteRenderer view = anchor.View;
                if (!view || !view.enabled || view.forceRenderingOff || !view.gameObject.activeInHierarchy || !view.sprite || view.color.a <= 0f) continue;
                Bounds bounds = anchor.PictureBounds;
                Vector3 center = camera.WorldToScreenPoint(bounds.center);
                if (center.z < camera.nearClipPlane || center.z > camera.farClipPlane || !viewport.Contains(center)) continue;
                Vector2 point = camera.WorldToScreenPoint(bounds.center + Vector3.up * bounds.extents.y);
                point *= scale;
                bool hot = anchor == hovered;
                int before = _placed.Count;
                if (anchor.Type == ObjectType.Container)
                {
                    // Dropping another item on the same tile moves both into a junk pile.
                    // Its children have disabled renderers and share the pile's visible sprite.
                    if (anchor.Inventory == null) continue;
                    foreach (WorldObject item in anchor.Inventory)
                    {
                        if (item && item.ParentOid == anchor.Oid && Interaction.IsItemType(item.Type)
                            && !item.Off && !item.IsDead && (item.ObjectFlags & Hidden) == 0)
                            Add(item.EffectiveName, point, width, hot);
                    }
                }
                else Add(anchor.EffectiveName, point, width, hot);
                if (hot && _placed.Count > before) labeled = true;
            }
            for (int i = _placed.Count; i < previous; i++) _pool[i].Box.gameObject.SetActive(false);
            return labeled;
        }

        internal static bool CanShow(WorldObject obj)
            => obj && !obj.IsDead && !obj.Off && !obj.ClickThrough && (obj.ObjectFlags & (Hidden | InInventory)) == 0
               && string.IsNullOrEmpty(obj.ParentOid) && obj.PendingThrow == null
               && WorldState.IsGroundItemOrPile(obj);

        private void Add(string name, Vector2 point, float width, bool hot)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!_canvas) _canvas = PlainUi.Canvas("GroundItemLabels", null, -10, CanvasHeight, interactive: false);
            if (_pool.Count == _placed.Count) _pool.Add(new Plate(_canvas.transform));
            Plate plate = _pool[_placed.Count];
            if (plate.Text.text != name)
            {
                plate.Text.text = name;
                plate.Width = Mathf.Ceil(plate.Text.preferredWidth) + 2f * Padding;
            }
            if (!TryPlace(_placed, point, width, plate.Width, out Rect rect)) return;
            _placed.Add(rect);
            if (!plate.Box.gameObject.activeSelf) plate.Box.gameObject.SetActive(true);
            plate.Text.color = hot ? Gold : Parchment;
            if (plate.Box.sizeDelta != rect.size) plate.Box.sizeDelta = rect.size;
            if (plate.Box.anchoredPosition != rect.position) plate.Box.anchoredPosition = rect.position;
        }

        // Prefer a short stack near the item. Large piles can use the space alongside it.
        internal static bool TryPlace(List<Rect> placed, Vector2 point, float width, float textWidth, out Rect rect)
        {
            float w = Mathf.Min(width, textWidth);
            float x = Mathf.Clamp(point.x - w * 0.5f, 0f, width - w);
            float y = Mathf.Clamp(point.y + 4f, 0f, CanvasHeight - LineHeight);
            rect = new Rect(x, y, w, LineHeight);
            if (TryColumn(placed, ref rect, y, 6)) return true;
            for (float offset = w + Gap; offset < width; offset += w + Gap)
            {
                rect.x = x + offset;
                if (rect.xMax <= width && TryColumn(placed, ref rect, y, 6)) return true;
                rect.x = x - offset;
                if (rect.xMin >= 0f && TryColumn(placed, ref rect, y, 6)) return true;
            }
            rect.x = x;
            return TryColumn(placed, ref rect, y, 1 + placed.Count);
        }

        private static bool TryColumn(List<Rect> placed, ref Rect rect, float y, int rows)
        {
            for (int direction = 1; direction >= -1; direction -= 2)
            {
                rect.y = y;
                for (int row = 0; row < rows && rect.yMin >= 0f && rect.yMax <= CanvasHeight; row++)
                {
                    int i = placed.Count - 1;
                    for (; i >= 0; i--)
                    {
                        Rect other = placed[i];
                        if (rect.xMax + Gap <= other.xMin || rect.xMin >= other.xMax + Gap
                            || rect.yMin <= other.yMin - Gap - LineHeight || rect.yMin >= other.yMax + Gap) continue;
                        rect.y = direction > 0 ? other.yMax + Gap : other.yMin - Gap - LineHeight;
                        break;
                    }
                    if (i < 0) return true;
                }
            }
            return false;
        }

        internal void Hide()
        {
            // The label canvas can be destroyed before HoverController.OnDisable on scene exit.
            for (int i = 0; i < _placed.Count; i++)
            {
                RectTransform box = _pool[i].Box;
                if (box) box.gameObject.SetActive(false);
            }
            _placed.Clear();
        }

        internal void Dispose()
        {
            if (_canvas) Object.Destroy(_canvas.gameObject);
        }

        private sealed class Plate
        {
            internal readonly RectTransform Box;
            internal readonly TMP_Text Text;
            internal float Width;

            internal Plate(Transform parent)
            {
                Box = PlainUi.Rect("Plate", parent);
                Box.anchorMin = Box.anchorMax = Box.pivot = Vector2.zero;
                var background = Box.gameObject.AddComponent<Image>();
                background.color = new Color32(0, 0, 0, 208);
                background.raycastTarget = false;
                Text = PlainUi.Label(Box, "", 14f, wrap: false);
                Text.richText = false;
                Text.fontStyle = FontStyles.SmallCaps;
                Text.characterSpacing = 2f;
                Text.alignment = TextAlignmentOptions.Midline;
                PlainUi.Stretch(Text.rectTransform);
            }
        }
    }
}
