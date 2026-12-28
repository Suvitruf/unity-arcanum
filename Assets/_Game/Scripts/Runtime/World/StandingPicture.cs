using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>How the picture of a thing stands on the ground, for the shadow it throws. The data of the original
    /// has pictures and no shapes: the point a picture hangs on is taken for its foot, and a pixel is as high above
    /// the ground as it lies above the foot. All in the pixels of the original, y down.</summary>
    internal readonly struct StandingPicture
    {
        private const float LeastAbove = 40f; // the shadow of a lower thing is hidden by the thing itself
        private const float LeastBody = 30f;
        private const float HangsFrom = 8f;

        private readonly float _left, _right, _above, _below; // from the foot to the edges of the picture

        /// <param name="size">Of the picture.</param>
        /// <param name="pivot">The point it hangs on, from its lower left corner.</param>
        public StandingPicture(Vector2 size, Vector2 pivot)
        {
            _left = pivot.x;
            _right = size.x - pivot.x;
            _above = size.y - pivot.y;
            _below = pivot.y;
        }

        /// <summary>It rises from the ground and throws a shadow. A picture that goes nearly as far below its foot as
        /// above it lies on the ground: a cart, a patch of grass, a pool.</summary>
        public bool IsTall => _above >= LeastAbove && _above - _below >= LeastBody && !IsHanging;

        /// <summary>All of it is above the foot: a sign, a lamp on a wall, a flame.</summary>
        public bool IsHanging => _below < -HangsFrom;

        /// <summary>The line a wall stands on (sub_4DC210): the ground under the picture at x is
        /// <paramref name="atZero"/> + <paramref name="slope"/> * x. <paramref name="rotation"/> is even; a door has
        /// the odd one after that of its wall.</summary>
        public static void WallFoot(Vector2Int tile, int rotation, out float atZero, out float slope)
        {
            int startX = rotation < 3 ? 0 : -40, startY = rotation switch { 0 => -20, 2 => 20, _ => 0 };
            slope = rotation is 0 or 4 ? 0.5f : -0.5f;
            atZero = 20 * (tile.y + tile.x) + startY - slope * (40 * (tile.y - tile.x) + startX);
        }

        /// <summary>The picture hung on <paramref name="hook"/>, over a line on the ground.
        /// <paramref name="shape"/>: where its shape lies (<see cref="ShadowShapes"/>).</summary>
        public void Stand(Vector2 hook, bool isMirrored, float atZero, float slope, Rect shape, List<Corner> corners)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector2 at = At(i, hook, isMirrored);
                float ground = atZero + slope * at.x;
                corners.Add(new Corner(at.x, ground, ground - at.y, Uv(i, shape)));
            }
        }

        /// <summary>The picture lying flat at a height above the ground.</summary>
        public void Lie(Vector2 hook, float height, Rect shape, List<Corner> corners)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector2 at = At(i, hook, false);
                corners.Add(new Corner(at.x, at.y + height, height, Uv(i, shape)));
            }
        }

        // Around the picture: left and right above, right and left below.
        private static bool IsRight(int corner) => corner is 1 or 2;

        private static bool IsLow(int corner) => corner > 1;

        private Vector2 At(int corner, Vector2 hook, bool isMirrored)
        {
            float x = IsRight(corner) ? _right : -_left;
            return new Vector2(hook.x + (isMirrored ? -x : x), hook.y + (IsLow(corner) ? _below : -_above));
        }

        private static Vector2 Uv(int corner, Rect shape) => new Vector2(IsRight(corner) ? shape.xMax : shape.xMin, IsLow(corner) ? shape.yMin : shape.yMax);

        /// <summary>A corner as the mask takes it (<c>Shaders/WorldSunMask.shader</c>): the point of the ground under
        /// it, and its height. The hour is not in it, so one mesh serves the whole day.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal readonly struct Corner
        {
            public readonly Vector3 Ground;
            public readonly Vector2 Uv;

            public Corner(float x, float y, float height, Vector2 uv)
            {
                Ground = new Vector3(x, y, height);
                Uv = uv;
            }
        }
    }
}
