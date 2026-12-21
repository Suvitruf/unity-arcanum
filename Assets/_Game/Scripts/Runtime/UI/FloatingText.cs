using TMPro;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A short-lived world-space line of text that rises and fades over a point — the display side of the
    /// script VM's <c>FLOAT_LINE</c>/<c>PRINT_LINE</c> (there's no message log yet). Spawn via
    /// <see cref="Spawn"/>; it billboards to the camera, auto-scales so it stays ~constant on-screen as you
    /// zoom, and destroys itself when it fades out.
    /// <para>The look is tunable via the constants below — bump <see cref="ScreenScale"/> if text is too
    /// small/large for your camera.</para>
    /// </summary>
    public sealed class FloatingText : MonoBehaviour
    {
        private const float Life = 3.5f;        // seconds visible before it's destroyed
        private const float RiseSpeed = 0.5f;   // world units/sec it drifts upward
        private const float ScreenScale = 0.012f; // on-screen size as a fraction of the camera's ortho size

        private TextMeshPro _tmp;
        private Camera _cam;
        private float _age;
        private Color _color;

        // Persistent (dialog-bubble) mode: no rise/fade; tracks the speaker's head until the caller destroys it.
        private bool _persistent;
        private Transform _anchor;
        private float _anchorHeight;

        internal event System.Action<FloatingText> Destroyed;

        private void OnDestroy() => Destroyed?.Invoke(this);

        public static FloatingText Spawn(Vector3 worldPos, string text, Color color)
        {
            var go = new GameObject("FloatingText");
            go.transform.position = worldPos;

            var ft = go.AddComponent<FloatingText>();
            ft._color = color;
            ft._cam = Camera.main;
            ft.MakeText(text, color, new Vector2(40f, 12f), 8f);
            return ft;
        }

        /// <summary>A persistent speech bubble above a critter's head — the engine's dialog text bubble
        /// (<c>tb_add</c>, <c>TB_TYPE_WHITE</c>): NPC/PC conversation lines float over the speaker rather than
        /// filling a panel. It tracks <paramref name="anchor"/> and stays until the caller <see cref="Dismiss"/>es
        /// it (or the anchor dies). Returns the instance so the dialog UI can update its text / tear it down.</summary>
        public static FloatingText SpawnBubble(Transform anchor, float heightUnits, string text, Color color)
        {
            var go = new GameObject("DialogBubble");
            var ft = go.AddComponent<FloatingText>();
            ft._persistent = true; ft._anchor = anchor; ft._anchorHeight = heightUnits;
            ft._color = color; ft._cam = Camera.main;
            ft.MakeText(text, color, new Vector2(32f, 72f), 18f); // narrower + larger than a transient float
            if (anchor != null) go.transform.position = anchor.position + Vector3.up * heightUnits;
            return ft;
        }

        private void MakeText(string text, Color color, Vector2 size, float fontSize)
        {
            var tmp = gameObject.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal; // (replaces obsolete enableWordWrapping)
            tmp.rectTransform.sizeDelta = size;
            var mr = tmp.GetComponent<MeshRenderer>();
            if (mr != null) mr.sortingOrder = 6000; // above world sprites
            _tmp = tmp;
        }

        /// <summary>What the text says.</summary>
        public string Text => _tmp ? _tmp.text : null;

        /// <summary>Retarget/retext the bubble when the conversation advances or the speaker changes.</summary>
        public void SetLine(Transform anchor, string text)
        {
            _anchor = anchor;
            if (_tmp != null) _tmp.text = text;
        }

        /// <summary>Remove the bubble (dialog ended / this speaker stopped talking).</summary>
        public void Dismiss() { if (this) Destroy(gameObject); }

        private void Update()
        {
            if (_persistent)
            {
                if (_anchor) transform.position = _anchor.position + Vector3.up * _anchorHeight;
                Billboard();
                return;
            }

            _age += Time.deltaTime;
            transform.position += Vector3.up * (RiseSpeed * Time.deltaTime);
            Billboard();

            if (_tmp != null)
            {
                Color c = _color;
                c.a = Mathf.Clamp01(1f - _age / Life);
                _tmp.color = c;
            }

            if (_age >= Life) Destroy(gameObject);
        }

        private void Billboard()
        {
            if (_cam == null) return;
            transform.rotation = _cam.transform.rotation;
            float s = _cam.orthographic ? _cam.orthographicSize * ScreenScale : 0.1f;
            transform.localScale = new Vector3(s, s, s);
        }
    }
}
