using System;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Plays a portal's open/close frame sequence over time so a door visibly <i>swings</i> (and a window
    /// slides) instead of snapping. Ports the frame steps from arcanum-ce <c>portal.c</c>
    /// (<c>portal_open</c>/<c>portal_close</c>); the sequence is chosen by <see cref="Interaction.ToggleDoor"/>.
    /// Blocking/walkability flips at the end of the animation.
    /// </summary>
    public sealed class PortalAnimator : MonoBehaviour
    {
        private const uint FrameMask = 0x1Fu << 14; // ART_ID_FRAME (bits 14–18)

        private WorldObject _door;
        private WorldState _world;
        private int[] _frames;
        private bool _opensTo;
        private float _interval, _timer;
        private int _i;
        private Action _onSettled;

        /// <summary>Animate <paramref name="door"/> through <paramref name="frames"/> (art-id frame indices),
        /// ending in open/closed per <paramref name="opensTo"/>. <paramref name="onSettled"/> fires once the
        /// blocking has flipped (e.g. to refresh the walkability overlay). Replaces any in-progress animation.</summary>
        public static void Play(WorldObject door, WorldState world, int[] frames, bool opensTo, Action onSettled = null, float fps = 12f)
        {
            if (door == null || door.View == null || frames == null || frames.Length == 0) return;
            var a = door.View.GetComponent<PortalAnimator>() ?? door.View.gameObject.AddComponent<PortalAnimator>();
            a._door = door;
            door.PortalAnimating = true;
            a._world = world;
            a._frames = frames;
            a._opensTo = opensTo;
            a._onSettled = onSettled;
            a._interval = 1f / Mathf.Max(1f, fps);
            a._timer = 0f;
            a._i = 0;
            a.ApplyFrame();
        }

        private void ApplyFrame() => _door.SetArt((_door.ArtId & ~FrameMask) | ((uint)_frames[_i] << 14));

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < _interval) return;
            _timer = 0f;

            if (++_i >= _frames.Length)
            {
                _door.IsOpen = _opensTo;
                _door.PortalAnimating = false;
                // The frame wall blocks this tile; a DOOR opening clears its leaf, closing restores it.
                // Windows (type bit 10) stay blocked — you don't walk through a window.
                if (((_door.ArtId >> 10) & 1) == 0)
                { if (_opensTo) _world.Unblock(_door.Tile); else _world.Block(_door.Tile); }
                _onSettled?.Invoke();
                Destroy(this);
                return;
            }
            ApplyFrame();
        }

        private void OnDisable()
        {
            if (_door) _door.PortalAnimating = false;
        }
    }
}
