using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>How much of a fight is told over the heads (the "Floats" option).</summary>
    public enum FloatLevel { Never, Minimal, Verbose }

    /// <summary>Shows the <see cref="TextFloaters"/> of one object over its head. It goes with the object and is gone
    /// with it.</summary>
    public sealed class FloatingLines : MonoBehaviour
    {
        // The engine's TF_TYPE_* colours (0x5B8E6C).
        public static readonly Color Red = new Color32(255, 0, 0, 255);
        public static readonly Color Green = new Color32(0, 255, 0, 255);
        public static readonly Color Yellow = new Color32(255, 255, 0, 255);

        private const float ScreenHeight = 600f;   // the original's, whatever the zoom
        private const float HeadHeight = 0.9f;     // 90 pixels of art (0x4D591B)
        private const float FontSize = 130f;       // about the 12-pixel letters of the original
        private const int SortingOrder = 6000;     // above the world

        private readonly TextFloaters _lines = new TextFloaters();
        private Camera _camera;
        private ClientSettings _settings;
        private float _sinceStep;

        public IEnumerable<string> Texts => _lines.All.Select(line => line.Text);

        public static void Add(Transform over, string text, Color color, ClientSettings settings)
        {
            if (!over || !over.gameObject.activeInHierarchy || string.IsNullOrEmpty(text)) return;
            FloatingLines lines = Of(over);
            if (!lines)
            {
                var go = new GameObject("FloatingLines");
                go.transform.SetParent(over, false);
                lines = go.AddComponent<FloatingLines>();
                lines._camera = Camera.main;
                lines._settings = settings;
            }
            lines.Add(text, color);
        }

        /// <summary>The dying say only what is already seen.</summary>
        public static void Silence(Transform over)
        {
            FloatingLines lines = Of(over);
            if (lines) lines._lines.DropWaiting(Discard);
        }

        public static void Remove(Transform over)
        {
            FloatingLines lines = Of(over);
            if (lines) lines.Close();
        }

        public static void RemoveAll()
        {
            foreach (FloatingLines lines in FindObjectsByType<FloatingLines>(FindObjectsSortMode.None)) lines.Close();
        }

        // Detached first: whoever adds a line before the frame ends must not find a box that is going away.
        private void Close()
        {
            transform.SetParent(null, false);
            Destroy(gameObject);
        }

        private static FloatingLines Of(Transform over)
        {
            for (int i = 0; over && i < over.childCount; i++)
                if (over.GetChild(i).TryGetComponent(out FloatingLines lines)) return lines;
            return null;
        }

        private static void Discard(TextFloaters.Line line)
        {
            var view = (TMP_Text)line.View;
            if (view) Destroy(view.gameObject);
        }

        private void Add(string text, Color color)
        {
            var go = new GameObject("Line");
            go.transform.SetParent(transform, false);
            var view = go.AddComponent<TextMeshPro>();
            view.richText = false;
            view.text = text;
            view.fontSize = FontSize;
            view.color = color;
            view.alignment = TextAlignmentOptions.Center;
            view.textWrappingMode = TextWrappingModes.NoWrap;
            view.rectTransform.sizeDelta = new Vector2(200f, TextFloaters.LineHeight);
            view.GetComponent<MeshRenderer>().sortingOrder = SortingOrder;
            _lines.Add(text).View = view;
            Place();
        }

        // In real time, at most one step a frame, as tf_ping goes.
        private void Update()
        {
            _sinceStep += Time.unscaledDeltaTime * 1000f;
            if (_sinceStep < TextFloaters.StepMs) return;
            _sinceStep = 0f;
            _lines.Rise(_settings.FloatSpeed, Discard);
            if (_lines.All.Count == 0) Close();
        }

        private void LateUpdate() => Place();

        private void OnDisable()
        {
            if (gameObject.activeSelf) Destroy(gameObject); // the object went off or away, and its lines with it
        }

        private void Place()
        {
            if (!_camera) return;
            float pixel = 2f * _camera.orthographicSize / ScreenHeight;
            Transform over = transform.parent;
            if (!over) return;
            transform.position = over.position + Vector3.up * HeadHeight;
            transform.rotation = _camera.transform.rotation;
            pixel /= Mathf.Max(0.01f, over.lossyScale.x); // a shrunk creature speaks in letters of the same size
            transform.localScale = new Vector3(pixel, pixel, pixel);
            foreach (TextFloaters.Line line in _lines.All)
            {
                var view = (TMP_Text)line.View;
                if (!view) continue;
                view.transform.localPosition = new Vector3(0f, TextFloaters.BoxHeight - line.Offset - TextFloaters.LineHeight / 2f, 0f);
                view.alpha = _settings.Floats == FloatLevel.Never ? 0f : line.Opacity;
            }
        }
    }
}
