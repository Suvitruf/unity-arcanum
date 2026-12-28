using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The player's own notes on the world map — the engine's unreachable "Message Quill"
    /// (<c>WMAP_UI_STATE_EDITING</c>, wmap_ui.c), restored behind <c>GameplaySettings.PlayerMapNotes</c>.
    /// With the quill on, a click on the map starts a new note there (or reopens the note under the
    /// cursor) in the <see cref="MapNoteEditor"/> panel; an accepted text becomes a marker with its label,
    /// an empty one deletes the note. A right click or the travel button puts the quill away.
    /// </summary>
    public sealed partial class WorldMapWindow
    {
        private const int QuillHintLine = 500;  // mes/WorldMap.mes "Message Quill"
        private const int QuillButtonArt = 146; // mmb_note: frame 0 up, frame 1 down
        private const int LabelOffsetX = 12;    // the label's box starts 10 px left of the note, the text
        private const int LabelOffsetY = -10;   // 22 px into it (widest icon 19 + 3) — wmap_ui.c:749, 4477
        private const int LabelWidth = 200, LabelHeight = 50; // wmap_ui_note_bounds

        [Tooltip("The Message Quill toggle; shown only when the profile plays with map notes.")]
        [SerializeField] private Button QuillButton;
        [Tooltip("The note-writing panel over the HUD's message window.")]
        [SerializeField] private MapNoteEditor NoteEditor;

        private const int LabelFontArt = 840;   // NewTimes16Font
        private static readonly Color32 ShadowInk = new Color32(10, 10, 10, 255); // tig_font_shadow_color

        private readonly List<GameObject> _noteMarkers = new List<GameObject>();
        private readonly List<TigTextCanvas> _noteLabels = new List<TigTextCanvas>();
        private RectTransform _notesLayer;
        private bool _quill;
        private MapNote _editing;
        private bool _editingIsNew;
        private MapNoteType _noteKind = MapNoteType.Note; // engine dword_66D89C

        /// <summary>The note-writing panel (tests and probes).</summary>
        public MapNoteEditor NoteEditorPanel => NoteEditor;

        public bool IsQuillOn => _quill;

        private bool NotesEnabled => _demo && _demo.Gameplay.PlayerMapNotes;

        private void InitNotes()
        {
            if (QuillButton) QuillButton.onClick.AddListener(() => SetQuill(!_quill));
            MapWindowHints.Bind(QuillButton, QuillHintLine, () => _messages, () => _townMaps);
            if (!NoteEditor) return;
            NoteEditor.Changed += OnNoteTextChanged;
            NoteEditor.Submitted += OnNoteSubmitted;
            NoteEditor.Abandoned += EndEdit;
            NoteEditor.KindPicked += OnNoteKindPicked;
        }

        private void BuildNotesLayer()
        {
            var go = new GameObject("Notes", typeof(RectTransform));
            _notesLayer = (RectTransform)go.transform;
            _notesLayer.SetParent(Content, false);
            _notesLayer.anchorMin = _notesLayer.anchorMax = _notesLayer.pivot = new Vector2(0f, 1f);
            _notesLayer.sizeDelta = Vector2.zero;
            _notesLayer.anchoredPosition = Vector2.zero;
        }

        private void ShowNotes()
        {
            if (NoteEditor)
            {
                NoteEditor.Init(_sprites);
                NoteEditor.Close();
            }
            _editing = null;
            _quill = false;
            RefreshQuillButton(); // ApplyMode shows or hides the button
            RebuildNotes();
        }

        private void HideNotes()
        {
            SetQuill(false);
            if (NoteEditor) NoteEditor.Close();
        }

        /// <summary>Takes the quill up or puts it away (engine <c>wmap_ui_state_set</c> to and from
        /// EDITING). Putting it away drops a note that was being written.</summary>
        public void SetQuill(bool on)
        {
            on &= NotesEnabled && !_moving && _teleportPick == null && _mode == MapMode.World;
            if (_quill == on) return;
            _quill = on;
            if (!on) EndEdit();
            if (on)
            {
                _selected = -1; // entering the editing state lets the waypoint go (retail 0x561626)
                LayoutRoute();
            }
            RefreshQuillButton();
        }

        private void RefreshQuillButton()
        {
            if (!QuillButton || _sprites == null) return;
            Sprite sprite = _sprites.GetInterfaceSprite(QuillButtonArt, _quill ? 1 : 0);
            if (sprite && QuillButton.targetGraphic is Image image) image.sprite = sprite;
        }

        // wmap_ui.c:1857-1865 (left button down in EDITING); the right button, which puts the quill
        // away (:1979-1983), is handled with the waypoint removal.
        private void HandleQuillClicks()
        {
            Vector2 mouse = _input.PointerPosition;
            if (_input.Down(PointerButton.Primary) && !OverNavigate(mouse) && TryMapPixel(mouse, out Vector2Int pixel))
                QuillClick(pixel);
        }

        /// <summary>A quill click at a world-map pixel (from the top-left corner).</summary>
        public void QuillClickAtMapPixel(int x, int y)
        {
            if (_model == null || !_quill) return;
            QuillClick(new Vector2Int(x, y));
        }

        private void QuillClick(Vector2Int pixel)
        {
            if (pixel.x < 0 || pixel.y < 0 || pixel.x >= _model.PixelWidth || pixel.y >= _model.PixelHeight) return;
            TownMapNotes notes = _townMaps.WorldMapNotes;

            // sub_564360: a note under the cursor is reopened — unless the game made it. The area markers
            // are such notes in the engine's array, so a click on one does nothing.
            int half = WmapZoom.HitHalfSize(TownMapNotes.HitHalfSize, _zoom); // the box as drawn on screen
            MapNote hit = notes.Find(pixel.x, pixel.y, half);
            if (hit != null)
            {
                if ((hit.Flags & MapNote.SystemFlag) == 0) BeginEdit(hit, false);
                return;
            }
            if (IsOnKnownArea(pixel, half)) return;

            // sub_563F90 + sub_563F00: a note started within 320 tiles of the player lands on the player.
            Vector2Int tile = TileOf(pixel);
            if (Mathf.Max(Mathf.Abs(tile.x - _playerTile.x), Mathf.Abs(tile.y - _playerTile.y)) < AreaSnapTiles)
                pixel = PlayerMapPixel;
            BeginEdit(new MapNote { Id = -1, X = pixel.x, Y = pixel.y, Type = _noteKind }, true);
        }

        private bool IsOnKnownArea(Vector2Int pixel, int half)
        {
            foreach (Area a in _model.Areas.Areas)
            {
                if (a.Id == 0 || string.IsNullOrEmpty(a.Name) || !_demo.IsAreaKnown(a.Id)) continue;
                Vector2Int at = MapPixelOf(a.TileX, a.TileY);
                if (Mathf.Abs(pixel.x - at.x) <= half && Mathf.Abs(pixel.y - at.y) <= half) return true;
            }
            return false;
        }

        private void BeginEdit(MapNote note, bool isNew)
        {
            if (!NoteEditor) return;
            _editing = note;
            _editingIsNew = isNew;
            if (isNew) note.Type = _noteKind;
            NoteEditor.Open(note.Text, note.Type);
        }

        // sub_564070: the panel goes away; the HUD shows its message window again.
        private void EndEdit()
        {
            _editing = null;
            if (NoteEditor) NoteEditor.Close();
        }

        // The engine edits an existing note's text in place, so its label follows the typing.
        private void OnNoteTextChanged(string text)
        {
            if (_editing == null || _editingIsNew) return;
            _editing.Text = text;
            RebuildNotes();
        }

        // The engine reads the chosen kind only when the NEXT note is started; here it also applies
        // to the note being written, so the first note is not always a plain one.
        private void OnNoteKindPicked(MapNoteType kind)
        {
            _noteKind = kind;
            if (_editing == null) return;
            _editing.Type = kind;
            if (!_editingIsNew) RebuildNotes();
        }

        // wmap_ui_textedit_on_enter (0x5640C0): a text with anything but spaces is kept — a new note is
        // added, an old one already holds it; anything else removes the note.
        private void OnNoteSubmitted(string text)
        {
            if (_editing == null) return;
            TownMapNotes notes = _townMaps.WorldMapNotes;
            if (TownMapNotes.HasText(text))
            {
                if (_editingIsNew) notes.Add(_editing.X, _editing.Y, _editing.Type, text, 0);
                else _editing.Text = text;
            }
            else if (!_editingIsNew)
            {
                notes.Remove(_editing.Id);
            }
            EndEdit();
            RebuildNotes();
        }

        // One marker per note: the icon centred on the note (sub_566D10) and its label to the right
        // (sub_565D00), in the colour of the kind (wmap_ui.c:721-723). Both hang from a root at the
        // note's map pixel, which is what the optional zoom keeps at its size on screen.
        private void RebuildNotes()
        {
            ClearNoteMarkers();
            if (!_notesLayer || _model == null || !NotesEnabled) return;
            foreach (MapNote note in _townMaps.WorldMapNotes.Notes)
            {
                if (!TryNoteLook(note.Type, out int art, out Color color)) continue;
                var root = NewChild($"Note{note.Id}", _notesLayer, typeof(RectTransform));
                _noteMarkers.Add(root);
                var rootRt = (RectTransform)root.transform;
                rootRt.anchorMin = rootRt.anchorMax = rootRt.pivot = new Vector2(0f, 1f);
                rootRt.sizeDelta = Vector2.zero;
                rootRt.anchoredPosition = ToContent(new Vector2(note.X, note.Y));
                rootRt.localScale = MarkScale;

                var icon = NewChild("Icon", rootRt, typeof(Image));
                var rt = (RectTransform)icon.transform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
                var image = icon.GetComponent<Image>();
                image.raycastTarget = false;
                Sprite sprite = _sprites?.GetInterfaceSprite(art);
                int width = 13, height = 17;
                if (sprite)
                {
                    image.sprite = sprite;
                    width = Mathf.RoundToInt(sprite.rect.width);
                    height = Mathf.RoundToInt(sprite.rect.height);
                }
                else
                {
                    image.color = color;
                }
                rt.sizeDelta = new Vector2(width, height);
                rt.anchoredPosition = ToContent(new Vector2(-(width / 2), -(height / 2)));

                TigTextCanvas canvas = DrawNoteLabel(note.Text, color);
                if (canvas == null) continue;
                _noteLabels.Add(canvas);
                var labelGo = NewChild("Label", rootRt, typeof(RawImage));
                var labelRt = (RectTransform)labelGo.transform;
                labelRt.anchorMin = labelRt.anchorMax = labelRt.pivot = new Vector2(0f, 1f);
                labelRt.sizeDelta = new Vector2(LabelWidth + 1, LabelHeight + 1);
                labelRt.anchoredPosition = ToContent(new Vector2(LabelOffsetX, LabelOffsetY));
                var label = labelGo.GetComponent<RawImage>();
                label.texture = canvas.Texture;
                label.raycastTarget = false;
            }
        }

        // wmap_note_vbid_lock (0x565E40): the text in the map's label font (art 840, made with
        // TIG_FONT_NO_ALPHA_BLEND | TIG_FONT_SHADOW), wrapped into 200×50 — the shadow pass first, one
        // pixel right and down in the engine's shadow colour, then the text in the colour of its kind.
        private TigTextCanvas DrawNoteLabel(string text, Color32 ink)
        {
            Formats.Art.TigFont font = _sprites?.GetInterfaceFont(LabelFontArt);
            if (font == null) return null;
            var canvas = new TigTextCanvas(LabelWidth + 1, LabelHeight + 1);
            canvas.Clear();
            text ??= "";
            TigFontLayout.Write(font, text, 0, text.Length, 1, 1, LabelWidth, LabelHeight, false,
                (ch, x, y) => canvas.DrawGlyph(font, ch, x, y, ShadowInk, opaque: true));
            TigFontLayout.Write(font, text, 0, text.Length, 0, 0, LabelWidth, LabelHeight, false,
                (ch, x, y) => canvas.DrawGlyph(font, ch, x, y, ink, opaque: true));
            canvas.Apply();
            return canvas;
        }

        private void ClearNoteMarkers()
        {
            foreach (GameObject marker in _noteMarkers)
                if (marker) Destroy(marker);
            _noteMarkers.Clear();
            foreach (TigTextCanvas canvas in _noteLabels) canvas.Destroy();
            _noteLabels.Clear();
        }

        private static bool TryNoteLook(MapNoteType type, out int art, out Color color)
        {
            switch (type)
            {
                case MapNoteType.Note:
                    art = 142;
                    color = Color.white;
                    return true;
                case MapNoteType.Skull:
                    art = 144;
                    color = Color.red;
                    return true;
                case MapNoteType.Chest:
                    art = 141;
                    color = new Color(1f, 1f, 0f);
                    return true;
                default:
                    art = 0;
                    color = Color.white;
                    return false;
            }
        }
    }
}
