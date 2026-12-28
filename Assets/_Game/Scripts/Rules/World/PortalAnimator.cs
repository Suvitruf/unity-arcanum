using System;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Plays the pictures of a door that swings or a window that slides (<c>portal_open</c> 0x4F0950 / <c>portal_close</c>
    /// 0x4F0A90, portal.c); which ones is chosen by <see cref="Interaction.ToggleDoor"/>. The way is free from the first
    /// picture of the opening on until the last one of the closing: that is where the engine sets and takes
    /// OF_NO_BLOCK, OF_SEE_THROUGH and OF_SHOOT_THROUGH.
    /// </summary>
    public sealed class PortalAnimator : MonoBehaviour
    {
        private const uint FrameMask = 0x1Fu << 14; // ART_ID_FRAME (bits 14–18)
        private const float FrameSeconds = 1f / 8f; // every picture of a portal in the game plays at 8 a second

        private WorldObject _door;
        private WorldState _world;
        private int[] _frames;
        private bool _opensTo;
        private float _timer;
        private int _next;
        private Action _onSettled;

        /// <summary>Plays <paramref name="frames"/> (the frame numbers in the art id), after which the door stands open or
        /// shut. <paramref name="onSettled"/> is called at the last of them. Takes the place of a movement that is under way.
        /// </summary>
        public static void Play(WorldObject door, WorldState world, int[] frames, bool opensTo, Action onSettled = null)
        {
            if (!door || !door.View || frames == null || frames.Length == 0) return;
            if (!door.View.TryGetComponent(out PortalAnimator a)) a = door.View.gameObject.AddComponent<PortalAnimator>();
            a.enabled = true;
            a._door = door;
            a._world = world;
            a._frames = frames;
            a._opensTo = opensTo;
            a._onSettled = onSettled;
            a._timer = 0f;
            a._next = 0;
            door.PortalAnimating = true;
            if (opensTo) a.Clear(true);
            else door.ClosesItself = true; // should its sector go meanwhile, the door still gets shut
            a.ShowNext();
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < FrameSeconds) return;
            _timer = 0f;
            ShowNext();
        }

        private void ShowNext()
        {
            _door.SetArt((_door.ArtId & ~FrameMask) | ((uint)_frames[_next] << 14));
            if (++_next < _frames.Length) return;
            // The component stays for the next movement. A destroyed one would still be found in this frame, by whoever
            // sets the door off again in it, and the movement would end with it half way.
            enabled = false;
            _door.PortalAnimating = false;
            if (!_opensTo)
            {
                Clear(false);
                _door.ClosesItself = false;
            }
            _onSettled?.Invoke();
        }

        // Only a door leaves its tile free: nobody walks through a window.
        private void Clear(bool isOpen)
        {
            _door.IsOpen = isOpen;
            if (Interaction.IsWindow(_door)) return;
            if (isOpen) _world.Unblock(_door.Tile);
            else _world.Block(_door.Tile);
        }

        private void OnDisable()
        {
            if (_door) _door.PortalAnimating = false;
        }
    }
}
