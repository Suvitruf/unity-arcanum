using System.Collections.Generic;
using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.Art
{
    /// <summary>Which points of a picture are drawn, for the pointer (<c>sub_502FD0</c>, art.c). The pictures themselves are
    /// on the graphics card, where nobody can ask them.</summary>
    public sealed class SpriteShapes
    {
        private const int FirstDrawn = 2; // 0 is bare ground, 1 a shadow on it

        private readonly struct Shape
        {
            private readonly byte[] _points;
            private readonly int _width, _height;
            private readonly bool _isPacked, _isMirrored;

            public Shape(ArtFrame frame, bool isMirrored, bool isPacked)
            {
                _width = frame.Width;
                _height = frame.Height;
                _isMirrored = isMirrored;
                _isPacked = isPacked;
                _points = isPacked ? Pack(frame.Indices) : frame.Indices;
            }

            public bool Has(int x, int y)
            {
                if (x < 0 || y < 0 || x >= _width || y >= _height) return false;
                int at = y * _width + (_isMirrored ? _width - 1 - x : x);
                return _isPacked ? (_points[at >> 3] & (1 << (at & 7))) != 0 : _points[at] >= FirstDrawn;
            }

            private static byte[] Pack(byte[] indices)
            {
                var bits = new byte[(indices.Length + 7) / 8];
                for (int i = 0; i < indices.Length; i++)
                    if (indices[i] >= FirstDrawn) bits[i >> 3] |= (byte)(1 << (i & 7));
                return bits;
            }
        }

        private readonly Dictionary<Sprite, Shape> _shapes = new Dictionary<Sprite, Shape>();

        /// <param name="isKept">The frame stays in memory with its file. Of any other a bit for every point is kept.</param>
        internal void Note(Sprite sprite, ArtFrame frame, bool isMirrored, bool isKept)
        {
            if (sprite) _shapes[sprite] = new Shape(frame, isMirrored, !isKept);
        }

        /// <summary>A picture that is not of the game's art is drawn with its whole rectangle.</summary>
        /// <param name="x">From the left, in pixels.</param>
        /// <param name="y">From the top.</param>
        public bool IsDrawn(Sprite sprite, int x, int y)
            => _shapes.TryGetValue(sprite, out Shape shape)
                ? shape.Has(x, y)
                : x >= 0 && y >= 0 && x < sprite.rect.width && y < sprite.rect.height;

        internal void Clear() => _shapes.Clear();
    }
}
