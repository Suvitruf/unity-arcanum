using TMPro;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>Rising world feedback and screen-space speech attached to a moving speaker.</summary>
    public sealed class FloatingText : MonoBehaviour
    {
        private const float Life = 3.5f;        // seconds visible before it's destroyed
        private const float RiseSpeed = 0.5f;   // world units/sec it drifts upward
        private const float ScreenScale = 0.012f; // on-screen size as a fraction of the camera's ortho size

        // Heights on the 600 of the interface: its two bars, and the box of the replies over the lower one.
        private const float TopBar = 41f, BottomBar = 159f, Replies = 100f;

        private TMP_Text _tmp;
        private Camera _cam;
        private float _age;
        private Color _color;

        private ClientSettings _settings;
        private Transform _anchor;
        private RectTransform _viewport;
        private Vector2 _viewportSize;
        private Vector2 _offset;
        private double _started;

        internal bool Permanent { get; private set; }
        internal long Sequence { get; set; }

        // tb_calc_rect. Each row orders the eight positions clockwise from the top for one screen cell.
        private static readonly byte[,] Positions =
        {
            { 0, 7, 6, 5, 4, 1, 2, 3 },
            { 0, 1, 7, 2, 6, 3, 5, 4 },
            { 0, 1, 2, 3, 4, 7, 6, 5 },
            { 7, 6, 5, 0, 4, 1, 3, 2 },
            { 0, 1, 2, 3, 4, 5, 6, 7 },
            { 1, 2, 3, 0, 4, 7, 5, 6 },
            { 7, 6, 5, 4, 3, 2, 1, 0 },
            { 4, 3, 5, 2, 6, 1, 7, 0 },
            { 1, 2, 3, 4, 5, 6, 7, 0 }
        };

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
            ft.Billboard(); // drawn before its first Update, it would fill the screen for a frame
            return ft;
        }

        /// <summary>The outlined letters of speech. One material serves every line and belongs to the caller: an outline
        /// set on the text itself makes a copy with each line, and nobody destroys those.</summary>
        internal static Material CreateBubbleMaterial()
        {
            TMP_FontAsset font = TMP_Settings.defaultFontAsset;
            if (!font) return null;
            var letters = new Material(font.material) { name = "Speech" };
            letters.SetFloat("_OutlineWidth", 0.2f);
            return letters;
        }

        /// <param name="letters">Of <see cref="CreateBubbleMaterial"/>; not used with <paramref name="font"/>.</param>
        /// <param name="font">The original's font with its shadow; null for the project's own.</param>
        internal static FloatingText SpawnBubble(Transform anchor, RectTransform viewport, string text, Color color, bool permanent,
            Material letters, UiFont font, ClientSettings settings)
        {
            var go = new GameObject("DialogBubble", typeof(RectTransform));
            go.transform.SetParent(viewport, false);
            go.transform.SetAsFirstSibling();
            var ft = go.AddComponent<FloatingText>();
            ft._settings = settings;
            ft._anchor = anchor;
            ft._viewport = viewport;
            ft._started = Time.realtimeSinceStartupAsDouble;
            ft.Permanent = permanent;
            ft._cam = Camera.main;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            ft._tmp = tmp;
            tmp.raycastTarget = false;
            tmp.richText = false;
            tmp.fontSize = 12f;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Truncate;
            tmp.text = text;
            if (font != null) font.Apply(tmp, isShadowed: true);
            else if (letters) tmp.fontSharedMaterial = letters;
            RectTransform rect = tmp.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            Vector2 size = tmp.GetPreferredValues(text, 200f, Mathf.Infinity);
            // The shadow is a part of the bubble's rectangle, not of the letters' (tig_font_write, 0x535570).
            float shadow = font != null ? 1f : 0f;
            tmp.margin = new Vector4(0f, 0f, shadow, shadow);
            rect.sizeDelta = new Vector2(Mathf.Min(200f, Mathf.Ceil(size.x)) + shadow, Mathf.Min(200f, Mathf.Ceil(size.y)) + shadow);
            return ft;
        }

        /// <summary>Where a bubble stands from its speaker, y down: the first of the eight places it fits in.</summary>
        /// <param name="isConversation">The line of a conversation, with the replies under it.</param>
        internal static Vector2 ChooseOffset(Vector2 anchor, Vector2 screen, Vector2 size, bool isConversation)
        {
            float x = anchor.x - screen.x / 2f;
            float y = anchor.y - (screen.y / 2f - 60f);
            int cell = (x < -20 ? 0 : x < 20 ? 1 : 2) + (y < -50 ? 0 : y < 50 ? 3 : 6);
            float w = size.x;
            float h = size.y;
            // The engine asks only for the view above the bottom bar (tb_calc_rect) and lets a line lie on the
            // replies. A line of a conversation keeps off them as well.
            float bottom = screen.y - (isConversation ? BottomBar + Replies : BottomBar);
            var top = new Vector2(-w / 2, -h - 100);
            for (int i = 0; i < 8; i++)
            {
                Vector2 offset = Positions[cell, i] switch
                {
                    1 => new Vector2(40, -h / 2 - 55),
                    2 => new Vector2(80, -h / 2),
                    3 => new Vector2(40, h / 2 + 20),
                    4 => new Vector2(-w / 2, 10),
                    5 => new Vector2(-w - 40, h / 2 + 20),
                    6 => new Vector2(-w - 80, -h / 2),
                    7 => new Vector2(-w - 40, -h / 2 - 55),
                    _ => top
                };
                Vector2 p = anchor + offset;
                if (p.x >= 0 && p.y >= TopBar && p.x + w <= screen.x && p.y + h <= bottom) return offset;
            }
            if (!isConversation) return top;
            // Nowhere. A long line of a conversation has room beside its speaker, moved between the top bar and the replies.
            return new Vector2(anchor.x + 80 + w <= screen.x ? 80 : -w - 80, Mathf.Clamp(anchor.y - h / 2, TopBar, bottom - h) - anchor.y);
        }

        private void LateUpdate()
        {
            if (!_viewport) return;
            if (!_anchor || !_anchor.gameObject.activeInHierarchy || !_cam ||
                (!Permanent && Time.realtimeSinceStartupAsDouble - _started > _settings.SpeechSeconds))
            {
                Dismiss();
                return;
            }

            Vector2 size = _viewport.rect.size;
            Vector3 point = _cam.WorldToViewportPoint(_anchor.position);
            Vector2 anchor = new Vector2(point.x * size.x, (1 - point.y) * size.y);
            if (_viewportSize != size)
            {
                _viewportSize = size;
                _offset = ChooseOffset(anchor, size, _tmp.rectTransform.sizeDelta, Permanent);
            }
            Vector2 at = anchor + _offset;
            _tmp.rectTransform.anchoredPosition = new Vector2(at.x, -at.y);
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
            if (mr) mr.sortingOrder = 6000; // above world sprites
            _tmp = tmp;
        }

        /// <summary>What the text says.</summary>
        public string Text => _tmp ? _tmp.text : null;

        public void Dismiss()
        {
            if (!this || !gameObject.activeSelf) return;
            gameObject.SetActive(false);
            Destroyed?.Invoke(this);
            Destroyed = null;
            Destroy(gameObject);
        }

        private void Update()
        {
            if (_viewport) return;
            _age += Time.deltaTime;
            transform.position += Vector3.up * (RiseSpeed * Time.deltaTime);
            Billboard();

            if (_tmp)
            {
                Color c = _color;
                c.a = Mathf.Clamp01(1f - _age / Life);
                _tmp.color = c;
            }

            if (_age >= Life) Destroy(gameObject);
        }

        private void Billboard()
        {
            if (!_cam) return;
            transform.rotation = _cam.transform.rotation;
            float s = _cam.orthographic ? _cam.orthographicSize * ScreenScale : 0.1f;
            transform.localScale = new Vector3(s, s, s);
        }
    }
}
