using System;
using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The note-writing panel of the map window — the engine's <c>ROTWIN_TYPE_MAP_NOTE</c> face of the
    /// HUD's rotating window (intgame.c: art 200 at 196,492; text frame {262,508,303,24}; Clear / Cancel /
    /// Done buttons, arts 201 / 202 / 203; three marker-kind radio buttons, arts 146 / 148 / 145). The
    /// text is drawn the way <c>intgame_text_edit_refresh</c> (0x552160) does: the string in the map's
    /// label font (art 840) on black, followed 3 pixels later by a <c>*</c>. Retail never shows this
    /// panel — see <c>GameplaySettings.PlayerMapNotes</c>.
    /// </summary>
    public sealed class MapNoteEditor : MonoBehaviour
    {
        [Inject] private GameInput _input;
        [Inject] private InputMap _keys;

        /// <summary>The marker kinds the radio buttons choose, top to bottom (wmap_ui.c sub_564000).</summary>
        public static readonly MapNoteType[] Kinds = { MapNoteType.Note, MapNoteType.Skull, MapNoteType.Chest };

        private const int FieldSize = 50;   // TextEdit.size: 49 characters (wmap_ui.c:325)
        private const int LabelFont = 840;  // NewTimes16Font, the font of every map label
        private const int CursorGap = 3;
        private static readonly int[] KindButtonArt = { 146, 148, 145 };
        private static readonly Color32 Ink = new Color32(255, 255, 255, 255); // WMAP_NOTE_TYPE_NOTE's colour

        [Tooltip("The 303×24 text frame; the typed text is drawn into its texture.")]
        [SerializeField] private RawImage TextFrame;
        [Tooltip("Art 201: empties the text.")]
        [SerializeField] private Button ClearButton;
        [Tooltip("Art 202: puts back the text the editing started from.")]
        [SerializeField] private Button RestoreButton;
        [Tooltip("Art 203: accepts the text (an empty one deletes the note).")]
        [SerializeField] private Button DoneButton;
        [Tooltip("Arts 146 / 148 / 145: note, skull, chest.")]
        [SerializeField] private Button[] KindButtons;

        private readonly TextEditBuffer _buffer = new TextEditBuffer(FieldSize);
        private UiSpriteProvider _sprites;
        private TigTextCanvas _canvas;
        private bool _wired;
        private bool _hasContext;
        private int _kind;

        /// <summary>The text changed (typing, Clear, Cancel).</summary>
        public event Action<string> Changed;

        /// <summary>Enter or the Done button: the text as it stands.</summary>
        public event Action<string> Submitted;

        /// <summary>Escape: the panel wants to go away without accepting.</summary>
        public event Action Abandoned;

        public event Action<MapNoteType> KindPicked;

        public bool IsOpen => gameObject.activeSelf;

        public string Text => _buffer.Text;

        public MapNoteType Kind => Kinds[_kind];

        public void Init(UiSpriteProvider sprites)
        {
            _sprites = sprites;
            if (_wired) return;
            _wired = true;
            if (ClearButton) ClearButton.onClick.AddListener(ClearText);
            if (RestoreButton) RestoreButton.onClick.AddListener(() => { _buffer.Restore(); Refresh(true); });
            if (DoneButton) DoneButton.onClick.AddListener(Submit);
            for (int i = 0; KindButtons != null && i < KindButtons.Length && i < Kinds.Length; i++)
            {
                int index = i;
                if (KindButtons[i]) KindButtons[i].onClick.AddListener(() => PickKind(index, true));
            }
        }

        public void Open(string text, MapNoteType kind)
        {
            if (!IsOpen)
            {
                gameObject.SetActive(true);
                _keys.PushContext(InputContext.TextEntry);
                _hasContext = true;
            }
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            _buffer.Focus(text);
            PickKind(Mathf.Max(0, Array.IndexOf(Kinds, kind)), false);
            Refresh(false);
        }

        public void Close()
        {
            if (!IsOpen) return;
            gameObject.SetActive(false);
            ReleaseKeys();
        }

        private void OnDisable() => ReleaseKeys(); // also when the window or the scene goes away around it

        private void ReleaseKeys()
        {
            if (_hasContext) _keys.PopContext(InputContext.TextEntry);
            _hasContext = false;
        }

        /// <summary>Types a string as the keyboard would (tests and probes).</summary>
        public void TypeText(string text)
        {
            if (!IsOpen) return;
            foreach (char ch in text ?? "") Type(ch);
            Refresh(true);
        }

        // The label of a note is drawn with a bitmap font: a letter it lacks would come out as another one.
        private bool Type(char ch) => _sprites?.GetInterfaceFont(LabelFont)?.Has(ch) != false && _buffer.Type(ch);

        public void Submit() => Submitted?.Invoke(_buffer.Text);

        public void ClearText()
        {
            _buffer.Clear();
            Refresh(true);
        }

        /// <summary>Presses a marker-kind button by index (tests and probes).</summary>
        public void PressKind(int index)
        {
            if (index >= 0 && index < Kinds.Length) PickKind(index, true);
        }

        private void PickKind(int index, bool notify)
        {
            _kind = index;
            for (int i = 0; KindButtons != null && i < KindButtons.Length && i < KindButtonArt.Length; i++)
            {
                if (!KindButtons[i] || _sprites == null) continue;
                Sprite sprite = _sprites.GetInterfaceSprite(KindButtonArt[i], i == index ? 1 : 0);
                if (sprite && KindButtons[i].targetGraphic is Image image) image.sprite = sprite;
            }
            if (notify) KindPicked?.Invoke(Kinds[index]);
        }

        private void Update()
        {
            bool changed = false;
            foreach (char ch in _input.Text)
                if (Type(ch)) changed = true;
            // Backspace repeats while held, as a typed character does.
            if (_input.KeyDownOrRepeat(KeyCode.Backspace))
            {
                _buffer.Press(TextEditKey.Backspace);
                changed = true;
            }
            if (_input.KeyDown(KeyCode.Return) || _input.KeyDown(KeyCode.KeypadEnter))
            {
                if (changed) Refresh(true);
                Submit();
                return;
            }
            changed |= Key(KeyCode.Home, TextEditKey.Home) | Key(KeyCode.LeftArrow, TextEditKey.Left)
                | Key(KeyCode.RightArrow, TextEditKey.Right) | Key(KeyCode.UpArrow, TextEditKey.PageLeft)
                | Key(KeyCode.DownArrow, TextEditKey.PageRight) | Key(KeyCode.Insert, TextEditKey.Insert)
                | Key(KeyCode.Delete, TextEditKey.Delete);
            if (changed) Refresh(true);
            if (_input.KeyDown(KeyCode.Escape)) Abandoned?.Invoke();
        }

        private bool Key(KeyCode code, TextEditKey key)
        {
            if (!_input.KeyDown(code)) return false;
            _buffer.Press(key);
            return true;
        }

        private void Refresh(bool notify)
        {
            Draw();
            if (notify) Changed?.Invoke(_buffer.Text);
        }

        // intgame_text_edit_refresh: an empty text is drawn as one space, and the "*" always stands
        // after the END of the text — the engine does not show where the cursor is.
        private void Draw()
        {
            if (!TextFrame || _sprites == null) return;
            TigFont font = _sprites.GetInterfaceFont(LabelFont);
            if (font == null) return;
            if (_canvas == null)
            {
                Rect rect = TextFrame.rectTransform.rect;
                _canvas = new TigTextCanvas(Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height));
                TextFrame.texture = _canvas.Texture;
            }
            _canvas.Clear();
            string text = _buffer.Text.Length > 0 ? _buffer.Text : " ";
            TigFontLayout.MeasureLine(font, text, out int width, out _);
            int pen = 0;
            foreach (char ch in text)
            {
                font.Glyph(ch, out _, out _, out int advance);
                _canvas.DrawGlyph(font, ch, pen, 0, Ink);
                pen += advance;
            }
            _canvas.DrawGlyph(font, '*', width + CursorGap, 0, Ink);
            _canvas.Apply();
        }

        private void OnDestroy() => _canvas?.Destroy();
    }
}
