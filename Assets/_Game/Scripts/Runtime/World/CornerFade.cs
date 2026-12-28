using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>How much is left of one picture of the world at each of its corners, from the top left one clockwise.
    /// The shader blends between them (<c>WorldSprite.shader</c>).</summary>
    internal sealed class CornerFade
    {
        private const float Near = 1e-5f; // squared: a quarter of the smallest step of a colour

        private static readonly int CornersId = Shader.PropertyToID("_Corners"), FrameId = Shader.PropertyToID("_Frame");

        private readonly SpriteRenderer _view;
        private Vector4 _shown = Vector4.one;

        public CornerFade(SpriteRenderer view) => _view = view;

        public Vector4 Goal { get; set; } = Vector4.one;

        public bool IsDone => _shown == Goal;

        public bool IsGone => _shown == Vector4.zero;

        public bool IsWhole => IsDone && Goal == Vector4.one;

        /// <summary>Goes a share of what is left of the way, 1 for all of it.</summary>
        public void Step(float share, MaterialPropertyBlock block)
        {
            _shown = share < 1f && (Goal - _shown).sqrMagnitude > Near ? Vector4.Lerp(_shown, Goal, share) : Goal;
            if (!_view) return; // a wall that was destroyed meanwhile
            _view.forceRenderingOff = IsGone;
            if (IsWhole)
            {
                _view.SetPropertyBlock(null); // drawn together with the others again
                return;
            }

            Bounds bounds = _view.bounds;
            Vector3 corner = bounds.min - _view.transform.position;
            block.SetVector(CornersId, _shown);
            block.SetVector(FrameId, new Vector4(corner.x, corner.y, 1f / bounds.size.x, 1f / bounds.size.y));
            _view.SetPropertyBlock(block);
        }
    }
}
