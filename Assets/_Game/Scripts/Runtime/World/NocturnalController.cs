using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Toggles <c>OSCF_NOCTURNAL</c> scenery with the day/night clock — the engine's <c>sub_4DDD90</c>
    /// behaviour: these objects (street lamps, lit lanterns, candle glows) are <b>off during the day
    /// (06:00–18:00) and on at night</b>. Driven by <see cref="TimeOfDay"/>, evaluated only when the
    /// day↔night state flips.
    /// </summary>
    public sealed class NocturnalController : MonoBehaviour
    {
        private TimeOfDay _time;
        private readonly List<GameObject> _objects = new List<GameObject>();
        private bool _lastDay = true;
        private bool _primed;

        public void Init(TimeOfDay time) => _time = time;

        /// <summary>Drops all tracked objects — used on a full map teardown (their GameObjects are destroyed).</summary>
        public void Clear() => _objects.Clear();

        // Called after pinned objects have moved out of the departing hierarchy.
        internal void ReleaseSector(Transform root)
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                GameObject lamp = _objects[i];
                if (!lamp || lamp.transform.IsChildOf(root)) _objects.RemoveAt(i);
            }
        }

        /// <summary>Registers a nocturnal object and sets its initial visibility for the current time.</summary>
        public void Add(GameObject go)
        {
            if (!go) return;
            _objects.Add(go);
            if (_time) go.SetActive(!_time.IsDay);
        }

        private void Update() => RefreshVisibility();

        internal void RefreshVisibility()
        {
            if (!_time) return;
            bool day = _time.IsDay;
            if (_primed && day == _lastDay) return;
            _primed = true;
            _lastDay = day;

            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                if (!_objects[i])
                {
                    _objects.RemoveAt(i);
                    continue;
                }
                _objects[i].SetActive(!day);
            }
        }
    }
}
