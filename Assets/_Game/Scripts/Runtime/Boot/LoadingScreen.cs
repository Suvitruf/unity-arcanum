using System;
using System.Text;
using ApanasikDI;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.Boot
{
    /// <summary>
    /// Full-screen overlay shown while <see cref="GameBoot"/> initialises: a progress bar + each system's
    /// status. Builds its own top-most canvas (so it covers the world as it streams in) and hides itself —
    /// revealing the game — when boot completes. When a system fails it says why and waits for a key, which
    /// leads back to the title. Created and bound by <c>GameInitializer</c>.
    /// </summary>
    public sealed class LoadingScreen : MonoBehaviour
    {
        [Inject] private GameInput _input;
        [Inject] private UI.ScreenFader _fader;

        private const float BarWidth = 460f, BarHeight = 14f;

        private GameBoot _boot;
        private RectTransform _barFill;
        private TextMeshProUGUI _status;
        private Func<bool> _canGoToTitle;
        private Action _leave;
        private string _failure;

        /// <param name="canGoToTitle">Whether a failed start can be left for the title; if not, the game ends.</param>
        /// <param name="leave">Leaves a failed start one way or the other.</param>
        public void Bind(GameBoot boot, Func<bool> canGoToTitle, Action leave)
        {
            _boot = boot;
            _canGoToTitle = canGoToTitle;
            _leave = leave;
            BuildUi();
            boot.ProgressChanged += OnProgress;
            boot.SystemStatusChanged += (_, __) => Refresh();
            boot.Ready += Hide;
            boot.SystemFailed += (_, error) => ShowFailure(error);
            Refresh();
            OnProgress(boot.Progress);
        }

        private void OnProgress(float p)
        {
            if (_barFill != null) _barFill.sizeDelta = new Vector2(BarWidth * Mathf.Clamp01(p), BarHeight);
        }

        // The start may break off behind a menu, a film or a fade, all of which hide this screen.
        private void ShowFailure(Exception error)
        {
            _failure = $"\n<color=#FF9A7A>The game cannot be loaded: {error.Message}</color>\n\nThe saved game was not touched. "
                + (_canGoToTitle() ? "Press any key to go back to the title." : "Press any key to leave.");
            _fader.Release();
            gameObject.SetActive(true);
            Refresh();
        }

        private void Update()
        {
            if (_failure == null || !_input.AnyDown) return;
            _failure = null;
            _leave();
        }

        private void Refresh()
        {
            if (_status == null || _boot == null) return;
            var sb = new StringBuilder();
            foreach (IGameSystem s in _boot.Systems)
                sb.AppendLine($"{Glyph(_boot.StatusOf(s))}  {s.Name}");
            _status.text = sb.Append(_failure).ToString();
        }

        private static string Glyph(SystemStatus st)
        {
            switch (st)
            {
                case SystemStatus.Ready: return "<color=#7CFC7C>OK</color>";
                case SystemStatus.Initializing: return "<color=#FFD24A>..</color>";
                case SystemStatus.Failed: return "<color=#FF5A5A>!!</color>";
                default: return "<color=#666666>--</color>";
            }
        }

        private void Hide() => gameObject.SetActive(false);

        private void BuildUi()
        {
            var go = new GameObject("LoadingCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000; // above everything, incl. the world-map window
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            var root = (RectTransform)go.transform;
            Stretch(root);

            var bg = Child("Bg", root, typeof(Image));
            Stretch((RectTransform)bg.transform);
            bg.GetComponent<Image>().color = new Color(0.03f, 0.03f, 0.05f, 1f);

            var title = Text("Title", root, "ARCANUM", 34, new Vector2(0, 90));
            title.alignment = TextAlignmentOptions.Center;
            title.color = new Color(0.85f, 0.78f, 0.5f);

            // Progress bar: a dark track with a left-anchored fill whose width tracks progress.
            var track = Child("BarTrack", root, typeof(Image));
            var trackRt = (RectTransform)track.transform;
            trackRt.anchorMin = trackRt.anchorMax = trackRt.pivot = new Vector2(0.5f, 0.5f);
            trackRt.sizeDelta = new Vector2(BarWidth, BarHeight);
            trackRt.anchoredPosition = new Vector2(0, 30);
            track.GetComponent<Image>().color = new Color(0.12f, 0.12f, 0.14f, 1f);

            var fill = Child("BarFill", trackRt, typeof(Image));
            _barFill = (RectTransform)fill.transform;
            _barFill.anchorMin = new Vector2(0f, 0.5f);
            _barFill.anchorMax = new Vector2(0f, 0.5f);
            _barFill.pivot = new Vector2(0f, 0.5f);
            _barFill.anchoredPosition = Vector2.zero;
            _barFill.sizeDelta = new Vector2(0f, BarHeight);
            fill.GetComponent<Image>().color = new Color(0.55f, 0.78f, 0.5f, 1f);

            _status = Text("Status", root, "", 16, new Vector2(0, -120)); // its upper edge is under the bar
            _status.alignment = TextAlignmentOptions.Top;
            _status.color = new Color(0.8f, 0.8f, 0.8f);
            ((RectTransform)_status.transform).sizeDelta = new Vector2(600, 260);
        }

        private static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Vector2 pos)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(500, 60);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.text = text; t.fontSize = size; t.raycastTarget = false;
            return t;
        }

        private static GameObject Child(string name, Transform parent, params Type[] comps)
        {
            var go = new GameObject(name, comps);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }
    }
}
