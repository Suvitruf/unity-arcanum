using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Whoever opens a door does not have to shut it: it swings shut on its own (AG_PEND_CLOSING_DOOR, anim.c:2158, retail
    /// 0x5AE5D0). A second and a half after it stands open the doorway is looked at, and again after as long while somebody
    /// stands in it or a turn-based fight goes on. Once it was found clear, the leaf comes back the same time later. A door
    /// that a script sets open stays open, and so does a sticky one.
    /// </summary>
    public sealed class DoorCloser : MonoBehaviour
    {
        private const float Pause = 1.5f;

        private IDoorWorld _world;
        private WorldObject _door;
        private float _timer;
        private bool _wasClear;

        /// <summary>Has the open door shut itself in a while; again for a door a save has written down as one of these.</summary>
        public static void Await(WorldObject door, IDoorWorld world)
        {
            if (!door || !door.View || !door.IsOpen || (door.PortalFlags & ObjectLocks.Sticky) != 0) return;
            if (!door.View.TryGetComponent(out DoorCloser closer)) closer = door.View.gameObject.AddComponent<DoorCloser>();
            door.ClosesItself = true;
            closer._door = door;
            closer._world = world;
            closer._timer = 0f;
            closer._wasClear = false;
            closer.enabled = true;
        }

        private void Update() => Advance(Time.deltaTime);

        internal void Advance(float seconds)
        {
            if (!_door || !_door.IsOpen)
            {
                enabled = false;
                return;
            }
            if (_door.PortalAnimating) return;
            _timer += seconds;
            if (_timer < Pause) return;
            _timer = 0f;
            if (!_wasClear)
            {
                _wasClear = _world.IsDoorwayClear(_door);
                return;
            }
            enabled = false;
            _world.SwingDoor(_door, opens: false);
        }
    }
}
