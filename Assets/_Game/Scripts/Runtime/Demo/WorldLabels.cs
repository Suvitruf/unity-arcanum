using System.Collections.Generic;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEngine;

namespace Arcanum.Runtime.Demo
{
    /// <summary>
    /// Text that follows points of the world, for the gallery test scenes: every cell of a gallery gets
    /// its name under it. The labels are UGUI text on a screen-space canvas, moved each frame to where
    /// their world point is on the screen, so they keep one size whatever the zoom. A label's object is
    /// made the first time its point comes into view, and switched off while it is out of it — a gallery
    /// of thousands of cells only ever carries the labels that were looked at.
    /// </summary>
    public sealed class WorldLabels : MonoBehaviour
    {
        /// <summary>Where a label's text sits relative to its point.</summary>
        public enum Anchor
        {
            Centre,
            Below, // the point is the middle of the text's top edge
            Right, // the point is the middle of the text's left edge
        }

        private const float Margin = 120f; // screen pixels beyond the edge a label may still be drawn at

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<bool> _groupShown = new List<bool>();
        private Camera _cam;
        private RectTransform _layer;

        /// <summary>Makes the label layer for a camera, on a canvas of its own under the other
        /// interface.</summary>
        public static WorldLabels Create(Camera cam)
        {
            // 1080 units tall: a text size is its height in pixels at 1080p, and grows with the screen
            // as the gallery's cells do.
            Canvas canvas = PlainUi.Canvas("WorldLabels", null, -100, 1080f);
            var labels = canvas.gameObject.AddComponent<WorldLabels>();
            labels._cam = cam;
            labels._layer = (RectTransform)canvas.transform;
            return labels;
        }

        /// <summary>Adds a label at a world point. Labels of one <paramref name="group"/> are shown and
        /// hidden together (<see cref="ShowGroup"/>).</summary>
        public void Add(Vector3 world, string text, float size, Anchor anchor = Anchor.Centre, int group = 0, bool bold = false)
        {
            while (_groupShown.Count <= group) _groupShown.Add(true);
            _entries.Add(new Entry { World = world, Text = text, Size = size, Anchor = anchor, Group = group, IsBold = bold });
        }

        public void ShowGroup(int group, bool shown)
        {
            while (_groupShown.Count <= group) _groupShown.Add(true);
            _groupShown[group] = shown;
        }

        private void LateUpdate()
        {
            if (!_cam) return;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                Vector3 screen = _cam.WorldToScreenPoint(entry.World);
                bool visible = _groupShown[entry.Group] && screen.z >= 0f
                    && screen.x > -Margin && screen.x < Screen.width + Margin
                    && screen.y > -Margin && screen.y < Screen.height + Margin;
                if (!visible)
                {
                    if (entry.Label && entry.Label.gameObject.activeSelf) entry.Label.gameObject.SetActive(false);
                    continue;
                }
                if (!entry.Label)
                {
                    entry.Label = Make(entry);
                    _entries[i] = entry;
                }
                if (!entry.Label.gameObject.activeSelf) entry.Label.gameObject.SetActive(true);
                entry.Label.rectTransform.position = new Vector3(screen.x, screen.y, 0f); // overlay canvas: pixels
            }
        }

        private TMP_Text Make(Entry entry)
        {
            TMP_Text label = PlainUi.Label(_layer, entry.Text, entry.Size, wrap: false);
            label.overflowMode = TextOverflowModes.Overflow;
            if (entry.IsBold) label.fontStyle = FontStyles.Bold;
            RectTransform rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.sizeDelta = new Vector2(10f, 10f); // the text overflows around its pivot
            switch (entry.Anchor)
            {
                case Anchor.Below:
                    rect.pivot = new Vector2(0.5f, 1f);
                    label.alignment = TextAlignmentOptions.Top;
                    break;
                case Anchor.Right:
                    rect.pivot = new Vector2(0f, 0.5f);
                    label.alignment = TextAlignmentOptions.MidlineLeft;
                    break;
                default:
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    label.alignment = TextAlignmentOptions.Center;
                    break;
            }
            return label;
        }

        private struct Entry
        {
            public Vector3 World;
            public string Text;
            public float Size;
            public Anchor Anchor;
            public int Group;
            public bool IsBold;
            public TMP_Text Label;
        }
    }
}
