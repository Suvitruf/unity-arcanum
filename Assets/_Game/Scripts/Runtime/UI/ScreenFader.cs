using System;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Full-screen black fade overlay (ports the engine's <c>gfade_run</c>, gfade.c): scripts fade the
    /// screen out/in around teleports and cutscenes (<c>SAT_FADE</c>, <c>SAT_FADE_AND_TELEPORT</c>).
    /// Builds its own top-most canvas on demand and lerps the overlay alpha over the requested duration;
    /// while fully faded the overlay also swallows clicks so the player can't act into a black screen.
    /// </summary>
    public sealed class ScreenFader : MonoBehaviour
    {
        private static ScreenFader _instance;

        private CanvasGroup _group;
        private float _from, _to, _elapsed, _duration;
        private Action _onDone;
        private bool _animating;

        /// <summary>The scene-wide fader, created on first use.</summary>
        public static ScreenFader Instance
        {
            get
            {
                if (!_instance)
                {
                    var go = new GameObject("ScreenFader");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<ScreenFader>();
                    _instance.BuildUi();
                }
                return _instance;
            }
        }

        /// <summary>Whether the screen is currently fully faded to black.</summary>
        public bool IsFaded => _group && _group.alpha >= 1f && !_animating;

        /// <summary>Fade the screen to black over <paramref name="seconds"/>, then invoke <paramref name="onDone"/>.</summary>
        public void FadeOut(float seconds, Action onDone = null) => StartFade(1f, seconds, onDone);

        /// <summary>Fade the screen back in over <paramref name="seconds"/>, then invoke <paramref name="onDone"/>.</summary>
        public void FadeIn(float seconds, Action onDone = null) => StartFade(0f, seconds, onDone);

        /// <summary>Snap to fully black (no animation) — used when a slideshow/menu takes over mid-fade.</summary>
        public void SetBlack()
        {
            _animating = false;
            _onDone = null;
            Apply(1f);
        }

        /// <summary>Snap back to clear (no animation).</summary>
        public void SetClear()
        {
            _animating = false;
            _onDone = null;
            Apply(0f);
        }

        private void StartFade(float target, float seconds, Action onDone)
        {
            // A pending completion is superseded, not stacked — matches the engine's single fade slot.
            _onDone?.Invoke();
            _onDone = onDone;
            _from = _group.alpha;
            _to = target;
            _duration = Mathf.Max(0.001f, seconds);
            _elapsed = 0f;
            _animating = true;
        }

        private void Update()
        {
            if (!_animating) return;
            _elapsed += Time.unscaledDeltaTime; // fades run even while game time is frozen
            float t = Mathf.Clamp01(_elapsed / _duration);
            Apply(Mathf.Lerp(_from, _to, t));
            if (t >= 1f)
            {
                _animating = false;
                Action done = _onDone;
                _onDone = null;
                done?.Invoke();
            }
        }

        private void Apply(float alpha)
        {
            _group.alpha = alpha;
            _group.blocksRaycasts = alpha > 0.99f;
        }

        private void BuildUi()
        {
            var go = new GameObject("FadeCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6000; // above the loading screen (5000) — a fade covers everything

            _group = go.GetComponent<CanvasGroup>();

            var img = new GameObject("Black", typeof(RectTransform), typeof(Image));
            img.transform.SetParent(go.transform, false);
            var rt = (RectTransform)img.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            img.GetComponent<Image>().color = Color.black;

            Apply(0f);
        }
    }
}
