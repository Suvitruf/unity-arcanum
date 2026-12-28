using Arcanum.Formats.Art;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>One piece of a roof in the world, over a block of 4x4 tiles.</summary>
    internal sealed class Roof
    {
        /// <summary>A piece hangs this many pixels above its block.</summary>
        public const float Height = 120f;

        private readonly ArtFrame _picture;
        private readonly bool _isMirrored;

        public Roof(Vector2Int block, uint artId, SpriteRenderer view, ArtFrame picture)
        {
            Block = block;
            Piece = RoofPieces.Of(artId);
            IsOpen = RoofPieces.IsFilled(artId);
            View = view;
            Fade = new CornerFade(view);
            _picture = picture;
            _isMirrored = RoofPieces.IsMirrored(artId);
        }

        public Vector2Int Block { get; }

        public RoofPiece Piece { get; }

        public SpriteRenderer View { get; }

        public CornerFade Fade { get; }

        /// <summary>Taken away with the rest of the house: the fill bit of the engine's art id.</summary>
        public bool IsOpen { get; set; }

        /// <summary>Over a wall that is seen through: the fade bit.</summary>
        public bool IsSeeThrough { get; set; }

        /// <summary>What stands indoors under it is not drawn.</summary>
        public bool IsCovering { get; set; }

        public static Vector2Int BlockOf(Vector2Int tile) => new Vector2Int(tile.x >> 2, tile.y >> 2);

        /// <summary>Where the picture of a piece is hung. <c>roof_xy</c> (0x439640) counts 120 and 200 pixels from the corner of
        /// a tile. Things stand in the middle of theirs, 40 and 20 pixels from that corner (<c>object_draw</c>).</summary>
        public static Vector3 PlaceOf(Vector2Int block, float pixelsPerUnit)
        {
            Vector2Int tile = block * RoofPieces.BlockSize + new Vector2Int(2, 2);
            return IsoProjection.TileToWorld(tile.x, tile.y, pixelsPerUnit) + IsoProjection.ScreenOffset(-120f - 40f, -200f - 20f, pixelsPerUnit);
        }

        /// <summary>Whether its picture is drawn at a point of the world (<c>sub_502FD0</c>).</summary>
        public bool IsAt(Vector3 point, float pixelsPerUnit)
        {
            Bounds bounds = View.bounds;
            int x = Mathf.FloorToInt((point.x - bounds.min.x) * pixelsPerUnit), y = Mathf.FloorToInt((bounds.max.y - point.y) * pixelsPerUnit);
            if (x < 0 || y < 0 || x >= _picture.Width || y >= _picture.Height) return false;
            if (_isMirrored) x = _picture.Width - 1 - x;
            return _picture.Indices[y * _picture.Width + x] > 1; // 0 is bare ground, 1 a shadow on it
        }
    }
}
