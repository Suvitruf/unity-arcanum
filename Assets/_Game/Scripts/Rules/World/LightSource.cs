using System.Collections.Generic;
using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>One light as the engine draws it (light.c): a frame of its mask laid on the screen, a tint
    /// and the <c>LF_*</c> flags. Positions are the original's pixels, y down, with the centre of tile
    /// (0, 0) at zero. A mask adds its colour to the ground, or takes it away (<see cref="Dark"/>).</summary>
    internal readonly struct LightSource
    {
        internal const uint SwitchedOff = 0x1, Dark = 0x2, Indoor = 0x8, Outdoor = 0x10, NoAnimation = 0x20;

        public readonly ArtFrame Frame;
        public readonly ArtColor[] Palette;
        public readonly int Left, Top;
        public readonly Color32 Tint;
        public readonly uint Flags;
        public readonly Vector2Int Tile;

        private LightSource(ArtFrame frame, ArtColor[] palette, int x, int y, Color32 tint, uint flags, Vector2Int tile)
        {
            Frame = frame;
            Palette = palette;
            Left = x - frame.HotX;
            Top = y - frame.HotY;
            Tint = tint;
            Flags = flags;
            Tile = tile;
        }

        /// <summary>Tells this light from another, and from itself at another place, frame or colour.</summary>
        public int Signature
        {
            get
            {
                unchecked
                {
                    int hash = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Frame);
                    hash = hash * 31 + Left;
                    hash = hash * 31 + Top;
                    hash = hash * 31 + (Tint.r << 16 | Tint.g << 8 | Tint.b);
                    return hash * 31 + (int)Flags;
                }
            }
        }

        /// <summary>The pixel the mask is hung on: where the lamp stands.</summary>
        public Vector2Int Anchor => new Vector2Int(Left + Frame.HotX, Top + Frame.HotY);

        public bool IsDark => (Flags & Dark) != 0;

        internal static bool TryCreate(ArtFile art, uint aid, int x, int y, Color32 tint, uint flags, int frameAdvance, Vector2Int tile,
            out LightSource source)
        {
            source = default;
            if ((flags & SwitchedOff) != 0 || art?.PrimaryPalette == null || art.Rotations.Count == 0) return false;
            int rotation = art.Rotations.Count == 1 ? 0 : (int)(aid >> 9) & 7;
            if (rotation >= art.Rotations.Count) return false;
            ArtFrame[] frames = art.Rotations[rotation].Frames;
            if (frames.Length == 0) return false;
            ArtFrame frame = frames[((int)((aid >> 12) & 127) + frameAdvance) % frames.Length];
            if (frame.Width == 0 || frame.Height == 0) return false;
            source = new LightSource(frame, art.PrimaryPalette.Colors, x, y, tint, flags, tile);
            return true;
        }

        /// <summary>The tint the mask is multiplied by: <c>LF_INDOOR</c> and <c>LF_OUTDOOR</c> take the
        /// ambient colour of the hour in place of the light's own (sub_4DE390).</summary>
        public Color32 TintNow(Color32 indoor, Color32 outdoor)
            => (Flags & Indoor) != 0 ? indoor : (Flags & Outdoor) != 0 ? outdoor : Tint;

        /// <summary>What the mask gives at a pixel, before the tint. False outside it and on its colour key.</summary>
        public bool TryPixel(int x, int y, out ArtColor pixel)
        {
            int px = x - Left, py = y - Top;
            pixel = default;
            if ((uint)px >= Frame.Width || (uint)py >= Frame.Height) return false;
            pixel = Palette[Frame.Indices[py * Frame.Width + px]];
            ArtColor key = Palette[0];
            return pixel.R != key.R || pixel.G != key.G || pixel.B != key.B;
        }

        /// <summary>The colour of a point after this light, each channel cut at 0 and 255 (sub_4D89E0).</summary>
        public Color32 Apply(Color32 current, Color32 indoor, Color32 outdoor, int x, int y)
        {
            if (!TryPixel(x, y, out ArtColor pixel)) return current;
            Color32 tint = TintNow(indoor, outdoor);
            var light = new Color32((byte)(pixel.R * tint.r / 255), (byte)(pixel.G * tint.g / 255), (byte)(pixel.B * tint.b / 255), 255);
            return IsDark ? Subtract(current, light) : Add(current, light);
        }

        internal static Color32 Add(Color32 a, Color32 b)
            => new Color32((byte)Mathf.Min(a.r + b.r, 255), (byte)Mathf.Min(a.g + b.g, 255), (byte)Mathf.Min(a.b + b.b, 255), 255);

        internal static Color32 Subtract(Color32 a, Color32 b)
            => new Color32((byte)Mathf.Max(a.r - b.r, 0), (byte)Mathf.Max(a.g - b.g, 0), (byte)Mathf.Max(a.b - b.b, 0), 255);
    }

    /// <summary>The lights of a moment in the order the engine goes through them. The order matters where a
    /// bright and a dark light meet near a full channel.</summary>
    internal sealed class LightSourceList
    {
        private readonly struct Entry
        {
            public readonly Vector2Int Sector;
            public readonly int Order;
            public readonly LightSource Source;

            public Entry(Vector2Int sector, int order, LightSource source)
            {
                Sector = sector;
                Order = order;
                Source = source;
            }
        }

        // sector_list_create and sector_light_list_node_attach both prepend.
        private static readonly System.Comparison<Entry> EngineOrder = (a, b) =>
        {
            int order = b.Sector.y.CompareTo(a.Sector.y);
            if (order == 0) order = b.Sector.x.CompareTo(a.Sector.x);
            return order != 0 ? order : b.Order.CompareTo(a.Order);
        };

        private readonly List<Entry> _entries = new List<Entry>();
        private int _signature, _gathered;

        public readonly List<LightSource> Sources = new List<LightSource>();

        /// <summary>Changes when a light appears, goes, moves, turns its frame or its colour.</summary>
        public int Version { get; private set; }

        public void Begin()
        {
            _entries.Clear();
            _gathered = 17;
        }

        public void Add(Vector2Int sector, in LightSource source)
        {
            _entries.Add(new Entry(sector, _entries.Count, source));
            unchecked { _gathered = _gathered * 31 + source.Signature; }
        }

        public void End()
        {
            if (_gathered == _signature && _entries.Count == Sources.Count) return;
            _signature = _gathered;
            _entries.Sort(EngineOrder);
            Sources.Clear();
            foreach (Entry entry in _entries) Sources.Add(entry.Source);
            Version++;
        }
    }
}
