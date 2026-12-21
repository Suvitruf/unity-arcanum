using System.Text;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Lightweight render-stats overlay (toggle with F3) for measuring draw-call batching before/after a change.
    /// Reads Unity's built-in render counters via <see cref="ProfilerRecorder"/> (works in the editor and
    /// development builds; release builds return 0) plus our own proxy: the count of active and on-screen
    /// <see cref="SpriteRenderer"/>s — today each unique-texture sprite is its own draw call, so this tracks
    /// closely with batches. Auto-bootstraps; no scene wiring. Recounts sprites ~2×/sec (FindObjects isn't free).
    /// The readout is a UGUI text built in code (<see cref="PlainUi"/>) — it adds its own batch to the count.
    /// </summary>
    public sealed class RenderStatsOverlay : MonoBehaviour
    {
        private const int CanvasOrder = 1000; // over the game's interface and the other panels
        private const float RefreshInterval = 0.25f;

        private bool _visible;
        private float _fps, _fpsAccum;
        private int _fpsFrames;
        private int _spriteTotal, _spriteVisible;
        private float _recountIn;

        private ProfilerRecorder _drawCalls, _batches, _setPass, _verts;
        private readonly StringBuilder _text = new StringBuilder();
        private GameObject _box;
        private TMP_Text _label;
        private float _refreshAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject(nameof(RenderStatsOverlay));
            DontDestroyOnLoad(go);
            go.AddComponent<RenderStatsOverlay>();
        }

        private void OnEnable()
        {
            // Built-in profiler stat names under the Render category.
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            _setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            _verts = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
        }

        private void OnDisable()
        {
            _drawCalls.Dispose();
            _batches.Dispose();
            _setPass.Dispose();
            _verts.Dispose();
        }

        private void Update()
        {
            if (Controls.InputMap.Instance.DownGlobal(Controls.GameAction.ToggleRenderStats)) _visible = !_visible;
            if (!_visible) return;

            _fpsAccum += Time.unscaledDeltaTime;
            _fpsFrames++;
            if (_fpsAccum >= 0.5f) { _fps = _fpsFrames / _fpsAccum; _fpsAccum = 0f; _fpsFrames = 0; }

            _recountIn -= Time.unscaledDeltaTime;
            if (_recountIn <= 0f)
            {
                _recountIn = 0.5f;
                var srs = FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
                _spriteTotal = srs.Length;
                int vis = 0;
                for (int i = 0; i < srs.Length; i++)
                    if (srs[i].enabled && srs[i].isVisible) vis++;
                _spriteVisible = vis;
            }
        }

        // The readout, four times a second: a text rebuilt every frame would itself be work to measure.
        private void LateUpdate()
        {
            if (_box && _box.activeSelf != _visible) _box.SetActive(_visible);
            if (!_visible) return;
            if (!_box) Build();
            if (Time.unscaledTime < _refreshAt) return;
            _refreshAt = Time.unscaledTime + RefreshInterval;

            _text.Clear();
            _text.Append("<b>Render stats (F3)</b>\n");
            _text.Append("FPS: ").Append(Mathf.RoundToInt(_fps)).Append('\n');
            _text.Append("SpriteRenderers: ").Append(_spriteVisible).Append(" on-screen / ").Append(_spriteTotal).Append(" total\n");
            _text.Append("Batches: ").Append(Stat(_batches)).Append('\n');
            _text.Append("Draw calls: ").Append(Stat(_drawCalls)).Append('\n');
            _text.Append("SetPass calls: ").Append(Stat(_setPass)).Append('\n');
            _text.Append("Vertices: ").Append(Stat(_verts));
            _label.SetText(_text);
        }

        // A box in the top-left corner, on a canvas over everything else; it takes no clicks.
        private void Build()
        {
            Canvas canvas = PlainUi.Canvas("RenderStats", transform, CanvasOrder, interactive: false);
            _box = canvas.gameObject;
            RectTransform panel = PlainUi.Column("Panel", canvas.transform, padding: 8);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0f, 1f);
            panel.anchoredPosition = new Vector2(8f, -8f);
            panel.sizeDelta = new Vector2(250f, 0f);
            panel.GetComponent<Image>().raycastTarget = false;
            panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _label = PlainUi.Label(panel, "", 12f);
        }

        private static string Stat(ProfilerRecorder r) => r.Valid ? r.LastValue.ToString() : "n/a (dev build only)";
    }
}
