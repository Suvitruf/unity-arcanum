using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The engine's mouse pointer (tig mouse.c, ui/intgame.c <c>intgame_refresh_cursor</c>;
    /// documentation_unity/controls.md): an interface art chosen by the mode the interface is in — the arrow, the
    /// combat pointer, the spell, skill and item-use pointers, the scroll arrows of the message window —
    /// with the art's own hot spot, the spell pointer's seven frames run at the art's rate, and a carried
    /// item drawn under it.
    /// <para>It is given to the system as a hardware pointer, so it does not trail the mouse; the art is
    /// enlarged by whole pixels to the interface's scale (<see cref="CursorArt.Enlargement"/>).
    /// A finger and a controller have no pointer and are left alone.</para>
    /// </summary>
    public sealed class GameCursor : MonoBehaviour
    {
        [Inject] private ArcanumSectorDemo _demo;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private InterfaceHud _hud;
        [Inject] private Controls.GameInput _input;
        [Inject] private Cutscenes _cutscenes;
        [Inject] private HotkeyDrag _drag;
        [Inject] private WorldTravel _travel;
        [Inject] private Targeting _targeting;

        private const float MeasurePause = 0.5f; // seconds

        private sealed class Frames
        {
            public ArtFile Art;
            public ArtFrame[] List;
            public int IntervalMs; // 1000 / fps, whole milliseconds (mouse.c:513)
        }

        private readonly struct Key : System.IEquatable<Key>
        {
            public readonly int Art, Frame, Scale;
            public readonly Sprite Under; // the carried item's picture, under the pointer art
            public readonly bool IsIconAlone;
            public readonly int Edge; // the direction a blocked scrolling pointer is held by, else -1

            public Key(int art, int frame, int scale, Sprite under, bool isIconAlone, int edge = -1)
            {
                Art = art; Frame = frame; Scale = scale; Under = under; IsIconAlone = isIconAlone; Edge = edge;
            }

            public bool Equals(Key other) => Art == other.Art && Frame == other.Frame && Scale == other.Scale
                && Under == other.Under && IsIconAlone == other.IsIconAlone && Edge == other.Edge;

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode() => System.HashCode.Combine(Art, Frame, Scale, Under ? Under.GetInstanceID() : 0, IsIconAlone, Edge);
        }

        private readonly Dictionary<int, Frames> _arts = new Dictionary<int, Frames>();
        private readonly Dictionary<Key, (Texture2D Texture, Vector2 Hot)> _built = new Dictionary<Key, (Texture2D, Vector2)>();
        private Key _shown;
        private Vector2 _shownHot;
        private Vector2Int _shownSize;
        private bool _isSet;
        private bool _isHidden;
        private int _frame;
        private int _animatedArt = -1;
        private float _frameAt;
        private float _pixelsPerUnit = 1f; // of the size the system takes a pointer in
        private float _nextMeasure, _nextConfine;
        private int _measuredWidth;

        /// <summary>The interface art shown as the pointer, or -1 while the system's pointer is.</summary>
        public int ShownArt => _isSet ? _shown.Art : -1;

        /// <summary>The picture given to the system as the pointer, or null — for tooling.</summary>
        public Texture2D ShownTexture => _isSet && _built.TryGetValue(_shown, out (Texture2D Texture, Vector2 Hot) built) ? built.Texture : null;

        /// <summary>The point of that picture that is on the mouse, from its top-left corner.</summary>
        public Vector2 ShownHotSpot => _shownHot;

        /// <summary>What is shown, for tooling: the art, its frame, the enlargement, what is carried.</summary>
        public string Describe()
            => !_isSet ? $"system hidden={_isHidden}"
                : $"art={_shown.Art} frame={_shown.Frame} scale={_shown.Scale} unit={_pixelsPerUnit:0.##} hot={_shownHot.x:0},{_shownHot.y:0} size={_shownSize.x}x{_shownSize.y} hidden={_isHidden}"
                + $" carried={(_shown.Under ? _shown.Under.name : "none")} alone={_shown.IsIconAlone}";

        private void LateUpdate()
        {
            if (!_demo || _demo.Vfs == null) return;
            Controls.InputDeviceKind device = _input.PointerDevice;
            if (device == Controls.InputDeviceKind.Touch || device == Controls.InputDeviceKind.Gamepad)
            {
                Release();
                Confine(false);
                return;
            }
            // As in the original, whose screen is the whole of it: with a second display beside this one, the
            // pointer would otherwise go past the edge that scrolls the view. On a Mac it also keeps to the
            // game's own art, for the strip macOS has above a full-screen window belongs to the system's arrow.
            // Only full screen: a window the pointer may not leave is no way to treat a desktop.
            Confine(Screen.fullScreen);

            // The slide show plays with no pointer (slide_ui.c:129-144), and a film draws over it.
            bool hide = _cutscenes.IsScreenTaken;
            if (hide != _isHidden)
            {
                _isHidden = hide;
                Cursor.visible = !hide;
            }

            Key key = Wanted();
            if (_isSet && key.Equals(_shown) && !IsReplaced()) return;
            if (!_built.TryGetValue(key, out (Texture2D Texture, Vector2 Hot) built))
            {
                built = Build(key);
                _built[key] = built;
            }
            if (!built.Texture)
            {
                Release(); // the art is not there: the system's pointer stands in
                _shown = key;
                return;
            }
            Cursor.SetCursor(built.Texture, built.Hot, CursorMode.Auto);
            _shown = key;
            _shownHot = built.Hot;
            _shownSize = new Vector2Int(built.Texture.width, built.Texture.height);
            _isSet = true;
        }

        // On a Mac the system's arrow takes the place of ours without a word (MacWindow). Outside the window it is right.
        private bool IsReplaced()
        {
            if (_isHidden || !Application.isFocused || !MacWindow.IsSystemArrowShown) return false;
            Vector2 at = _input.PointerPosition;
            return at.x >= 0f && at.y >= 0f && at.x < Screen.width && at.y < Screen.height;
        }

        private Key Wanted()
        {
            Measure();
            int scale = CursorArt.Enlargement(Screen.width, Screen.height, _pixelsPerUnit);

            // The view scrolls at the edge of the screen: its arrow stands over whatever was shown (scroll.c:289).
            int edge = _demo.EdgeScrollDirection;
            if (edge >= 0)
                return _demo.IsEdgeScrollBlocked ? new Key(CursorArt.ScrollBlocked, 0, scale, null, false, edge)
                    : new Key(CursorArt.ScrollFirst + edge, 0, scale, null, false);

            // Carried to the hotkey bar (hotkey_ui.c intgame_hotkey_mouse_load 0x57E500): a skill or a
            // spell is its icon alone, held by the middle of its left edge; nothing changes it meanwhile.
            HotkeyCargo carried = _drag.Carried(_input.Held(Controls.PointerButton.Secondary));
            if (carried.Kind != HotkeyKind.None)
            {
                int icon = carried.Kind == HotkeyKind.Skill ? HotkeyBar.SkillIcon(carried.Data) : MaintainedSpellBar.SpellIcon(carried.Data);
                if (icon >= 0) return new Key(icon, 0, scale, null, true);
            }

            AimMode aimed = _targeting.Mode;
            var state = new CursorArt.State
            {
                IsWindowMode = _demo.IsUiOpen || _travel.IsActive,
                IsAimingSpell = aimed == AimMode.Spell,
                IsAimingSkill = aimed == AimMode.Skill || aimed == AimMode.Repair,
                IsAimingItem = aimed == AimMode.Item,
                IsAimedItemTech = aimed == AimMode.Item && _targeting.Item.ItemComplexity < 0, // item_ui.c:117
                IsCombatMode = _demo.CombatEngaged,
                CalledShot = _demo.CombatEngaged ? _input.CalledShot : default,
                MessageHalf = _hud ? _hud.MessageHalfUnderPointer : 0,
            };

            // An item on the pointer (inven_ui.c sub_5736E0): its inventory picture, with the mode's
            // pointer over it, both two pixels in. The pictures do not animate (art.c:929).
            WorldObject item = aimed == AimMode.Throw ? _targeting.Item : null;
            if (item && item.Icon)
            {
                state.IsCarryingItem = true;
                return new Key(CursorArt.Shown(state), 0, scale, item.Icon, false);
            }

            int art = CursorArt.Shown(state);
            return new Key(art, Animate(art), scale, null, false);
        }

        // Again and again: the window can go to a display of another kind, and into full screen it takes a while.
        private void Measure()
        {
            if (Time.unscaledTime < _nextMeasure && Screen.width == _measuredWidth) return;
            _nextMeasure = Time.unscaledTime + MeasurePause;
            _measuredWidth = Screen.width;
            float measured = MacWindow.PixelsPerPoint();
            if (measured > 0f) _pixelsPerUnit = measured;
        }

        // tig_mouse_ping (mouse.c:211-216): an art of several frames steps on real time. Changing the
        // art does not restart the clock, so a first frame may be a short one.
        private int Animate(int art)
        {
            // The mode's art is always asked for at frame 0 (intgame.c:6186); only the clock goes on.
            if (art != _animatedArt)
            {
                _animatedArt = art;
                _frame = 0;
            }
            Frames frames = Load(art);
            if (frames == null || frames.List.Length < 2) return 0;
            if (Time.unscaledTime >= _frameAt)
            {
                _frameAt = Time.unscaledTime + frames.IntervalMs / 1000f;
                _frame++;
            }
            if (_frame >= frames.List.Length) _frame = 0;
            return _frame;
        }

        private Frames Load(int art)
        {
            if (_arts.TryGetValue(art, out Frames frames)) return frames;
            try
            {
                string path = _sprites.InterfacePath(art);
                if (path != null && !path.EndsWith(".art", System.StringComparison.OrdinalIgnoreCase)) path += ".art";
                if (path != null && _demo.Vfs.Exists(path))
                {
                    ArtFile file = ArtReader.Read(_demo.Vfs.ReadAllBytes(path));
                    frames = new Frames { Art = file, List = file.Rotations[0].Frames, IntervalMs = file.Fps > 0 ? 1000 / file.Fps : 1000 };
                }
            }
            catch (System.Exception ex) { Debug.LogWarning($"Cursor art {art} failed to load: {ex.Message}"); }
            _arts[art] = frames;
            return frames;
        }

        private (Texture2D, Vector2) Build(Key key)
        {
            Frames frames = Load(key.Art);
            if (frames == null || frames.Art.PrimaryPalette == null) return default;
            ArtFrame frame = frames.List[Mathf.Clamp(key.Frame, 0, frames.List.Length - 1)];
            int width = frame.Width, height = frame.Height;
            if (width <= 0 || height <= 0) return default;
            var pointer = new Color32[width * height]; // top-down
            ArtColor[] colors = frames.Art.PrimaryPalette.Colors;
            for (int i = 0; i < pointer.Length; i++)
            {
                byte index = frame.Indices[i];
                pointer[i] = index == 0 ? default : new Color32(colors[index].R, colors[index].G, colors[index].B, 255);
            }

            // The buffer's top-left is drawn at the pointer less the offset (mouse.c:270): the offset
            // is the frame's hot spot, an icon carried alone is held by (0, height / 2).
            int hotX = key.IsIconAlone ? 0 : frame.HotX, hotY = key.IsIconAlone ? height / 2 : frame.HotY;
            if (key.Edge >= 0) (hotX, hotY) = CursorArt.BlockedHotSpot(key.Edge, width, height);
            Color32[] pixels = pointer;
            if (key.Under)
            {
                // tig_mouse_cursor_overlay(pointer, 2, 2) over the item, then the offset (2, 2): the
                // pointer art's corner is on the mouse and the item's two pixels up and left of it.
                const int Inset = 2;
                Color32[] item = TopDown(key.Under, out int itemWidth, out int itemHeight);
                if (item != null)
                {
                    int w = Mathf.Max(itemWidth, Inset + width), h = Mathf.Max(itemHeight, Inset + height);
                    pixels = new Color32[w * h];
                    for (int y = 0; y < itemHeight; y++)
                        System.Array.Copy(item, y * itemWidth, pixels, y * w, itemWidth);
                    for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                            if (pointer[y * width + x].a != 0) pixels[(y + Inset) * w + x + Inset] = pointer[y * width + x];
                    width = w; height = h;
                    hotX = hotY = Inset;
                }
            }

            // The system takes no hot spot outside the picture: a negative one (TechCur's -1) is made
            // room for with empty columns or rows.
            int padX = Mathf.Max(0, -hotX), padY = Mathf.Max(0, -hotY);
            int outWidth = (width + padX) * key.Scale, outHeight = (height + padY) * key.Scale;
            var texture = new Texture2D(outWidth, outHeight, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = $"Cursor{key.Art}",
            };
            var scaled = new Color32[outWidth * outHeight]; // bottom-up
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    Color32 c = pixels[y * width + x];
                    if (c.a == 0) continue;
                    for (int sy = 0; sy < key.Scale; sy++)
                    {
                        int row = outHeight - 1 - ((y + padY) * key.Scale + sy);
                        for (int sx = 0; sx < key.Scale; sx++) scaled[row * outWidth + (x + padX) * key.Scale + sx] = c;
                    }
                }
            texture.SetPixels32(scaled);
            texture.Apply(false);
            return (texture, new Vector2((hotX + padX) * key.Scale, (hotY + padY) * key.Scale));
        }

        // A sprite's pixels, top row first; null when its texture cannot be read.
        private static Color32[] TopDown(Sprite sprite, out int width, out int height)
        {
            Rect rect = sprite.textureRect;
            width = Mathf.RoundToInt(rect.width);
            height = Mathf.RoundToInt(rect.height);
            if (!sprite.texture || !sprite.texture.isReadable || width <= 0 || height <= 0) return null;
            Color[] source = sprite.texture.GetPixels(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), width, height);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = source[(height - 1 - y) * width + x];
            return pixels;
        }

        private void Release()
        {
            if (_isHidden)
            {
                _isHidden = false;
                Cursor.visible = true;
            }
            if (!_isSet) return;
            _isSet = false;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }

        // Windows and Linux keep the pointer in the window when asked for this lock, macOS when MacWindow asks: again
        // and again, for that goes by the size of the window, which is still growing when the full screen begins.
        // Cursor.lockState is the whole application's, so it is let go whenever our own art is not the one drawn.
        private void Confine(bool confine)
        {
            CursorLockMode wanted = confine ? CursorLockMode.Confined : CursorLockMode.None;
            bool isNew = Cursor.lockState != wanted;
            if (isNew) Cursor.lockState = wanted;
            if (isNew || Time.unscaledTime >= _nextConfine)
            {
                _nextConfine = Time.unscaledTime + MeasurePause;
                MacWindow.KeepPointer(confine);
            }
            if (confine) Controls.PointerConfine.ToWindow(_input);
        }

        private void OnDisable()
        {
            Release();
            Confine(false);
        }

        private void OnDestroy()
        {
            Release();
            Confine(false);
            foreach ((Texture2D texture, Vector2 _) in _built.Values)
                if (texture) Destroy(texture);
            _built.Clear();
        }
    }
}
