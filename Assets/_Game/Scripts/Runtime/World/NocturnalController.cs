using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Switches the <c>OSCF_NOCTURNAL</c> scenery — burning street lamps, lit windows — with the clock
    /// (light.c:sub_4DDD90): over an outdoor tile it is off from 06:00 to 18:00, over an indoor one it is
    /// always on. The engine goes through the loaded sectors once a game hour, and so does this. A sector that
    /// comes in between two hours is looked at when it comes; the engine leaves it as saved until the next hour.
    /// </summary>
    public sealed class NocturnalController : MonoBehaviour
    {
        private TimeOfDay _time;
        private Func<Vector2Int, bool> _isOutdoors;
        private Action<WorldObject, bool> _switchOff;
        private readonly List<WorldObject> _objects = new List<WorldObject>();
        private int _hour = -1;

        public void Init(TimeOfDay time, Func<Vector2Int, bool> isOutdoors, Action<WorldObject, bool> switchOff)
        {
            _time = time;
            _isOutdoors = isOutdoors;
            _switchOff = switchOff;
        }

        /// <summary>Drops all tracked objects — used on a full map teardown (their GameObjects are destroyed).</summary>
        public void Clear() => _objects.Clear();

        // Called after pinned objects have moved out of the departing hierarchy.
        internal void ReleaseSector(Transform root)
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                WorldObject lamp = _objects[i];
                if (!lamp || lamp.transform.IsChildOf(root)) _objects.RemoveAt(i);
            }
        }

        /// <summary>Registers a nocturnal object and switches it for the current hour.</summary>
        public void Add(WorldObject lamp)
        {
            if (!lamp) return;
            _objects.Add(lamp);
            Switch(lamp);
        }

        private void Update() => RefreshVisibility();

        internal void RefreshVisibility()
        {
            if (!_time || _time.Calendar.Hour == _hour) return;
            _hour = _time.Calendar.Hour;
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (_objects[i]) Switch(_objects[i]);
                else _objects.RemoveAt(i);
            }
        }

        private void Switch(WorldObject lamp)
        {
            if (!_time) return;
            bool isOff = _time.IsDay && _isOutdoors(lamp.Tile);
            if (lamp.Off != isOff || lamp.gameObject.activeSelf == isOff) _switchOff(lamp, isOff);
        }
    }
}
