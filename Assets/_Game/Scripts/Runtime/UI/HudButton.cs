using ApanasikDI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>Which HUD Action a <see cref="HudButton"/> triggers.</summary>
    public enum HudAction { Character, Logbook, Map, Inventory, Fate, Rest, Steal, Stealth, ToggleCombat, Spells, Schematics, Skills, ItemSpells }

    /// <summary>
    /// A HUD icon button. Binds its state sprites license-clean from the install (art frames: 0 = normal,
    /// 1 = pressed, 2 = hover) onto a UGUI <see cref="Button"/> via SpriteSwap, sizes itself to the art,
    /// and dispatches the click to the <see cref="InterfaceHud"/>. Shows the normal frame in the editor.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Button), typeof(Image))]
    public sealed class HudButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [Tooltip("Button art path, e.g. art/interface/char_but (frame 0 normal, 1 pressed, 2 hover).")]
        public string ArtPath;

        public HudAction Action;

        [Tooltip("Art the button wears while it has news (engine intgame \"…_on\" art, e.g. art/interface/log_on); empty = none.")]
        public string HighlightArtPath;

        [Tooltip("An optional news marker for buttons drawn entirely by the skin.")]
        public Image News;

        [Inject] private UiSpriteProvider _sprites;

        private Image _image;
        private Button _button;
        private InterfaceHud _hud;
        private bool _isHighlighted;
        private int _faceArt = -1, _faceHighlightArt = -1; // a face set at run time, by interface art number

        /// <summary>The button has an art for "something new here" (engine
        /// <c>intgame_ui_primary_button_highlighted_icons</c>).</summary>
        public bool CanHighlight => News || !string.IsNullOrEmpty(HighlightArtPath);

        /// <summary>The button is wearing its highlighted art.</summary>
        public bool IsHighlighted => _isHighlighted;

        /// <summary>Engine <c>intgame_toggle_primary_button</c>: swaps the whole button art (all three
        /// frames) between the normal and the highlighted one.</summary>
        public void SetHighlighted(bool on)
        {
            if (_isHighlighted == on || !CanHighlight) return;
            _isHighlighted = on;
            if (News) News.enabled = on;
            if (_button) BindArt();
        }

        /// <summary>Gives the button another face — a normal and a highlighted interface art number —
        /// for a slot that two of the engine's buttons share (the map button: town map / world map).</summary>
        public void SetFace(int artNum, int highlightArtNum)
        {
            if (_faceArt == artNum && _faceHighlightArt == highlightArtNum) return;
            _faceArt = artNum;
            _faceHighlightArt = highlightArtNum;
            if (_button) BindArt();
        }

        private void Start()
        {
            if (!Application.isPlaying) return;

            _image = GetComponent<Image>();
            _button = GetComponent<Button>();
            _button.targetGraphic = _image;
            _hud = GetComponentInParent<InterfaceHud>();
            BindArt();
            _button.onClick.AddListener(OnClick);
        }

        private void BindArt()
        {
            // A skin-supplied face keeps its own size and states, including on town changes.
            if (_sprites == null || string.IsNullOrEmpty(ArtPath)) return;
            int face = _isHighlighted ? _faceHighlightArt : _faceArt;
            string path = face >= 0 ? _sprites.InterfacePath(face) : _isHighlighted ? HighlightArtPath : ArtPath;
            if (string.IsNullOrEmpty(path)) return;
            // A frame the art lacks is frame 0 (tig button.c:263-272): the two-frame arts — the fate and
            // rest buttons, the lit logbook — look at rest under the pointer, not pressed.
            Sprite normal = _sprites.GetButtonSprite(path, 0);
            Sprite pressed = _sprites.GetButtonSprite(path, 1);
            Sprite hover = _sprites.GetButtonSprite(path, 2);

            if (normal != null)
            {
                _image.sprite = normal;
                _image.SetNativeSize();
            }

            _button.transition = Selectable.Transition.SpriteSwap;
            SpriteState ss = _button.spriteState;
            ss.pressedSprite = pressed != null ? pressed : normal;
            ss.highlightedSprite = hover != null ? hover : normal;
            ss.selectedSprite = normal;
            ss.disabledSprite = normal;
            _button.spriteState = ss;
        }

        private void OnClick()
        {
            if (_hud) _hud.OnButton(Action);
            else Debug.Log($"HUD button (no InterfaceHud parent): {Action}");
        }

        // The engine's buttons also sound 3000 going down and 3001 coming up (intgame_button_create,
        // intgame.c:1439-1440). Not here yet: a window that opens and a tray that turns play stand-in
        // sounds of their own, and the two would sound together — documentation_unity/crafting-and-messages.md, open points.

        // The button's name in the message window while the pointer is on it, wiped as it leaves
        // (intgame.c:2262-2265, :2617-2630).
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_hud) _hud.ShowButtonRollover(Action);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_hud) _hud.ClearButtonRollover();
        }

#if UNITY_EDITOR
        private void OnEnable() { if (!Application.isPlaying) Preview(); }
        private void OnValidate() { if (!Application.isPlaying) UnityEditor.EditorApplication.delayCall += Preview; }

        private void Preview()
        {
            if (this == null || Application.isPlaying) return;
            if (UiSpriteRef.EditorPreviewLoader == null || string.IsNullOrEmpty(ArtPath)) return;
            Sprite s = UiSpriteRef.EditorPreviewLoader(ArtPath, 0, default);
            var img = GetComponent<Image>();
            if (s != null && img != null) { img.sprite = s; img.SetNativeSize(); }
        }
#endif
    }
}
