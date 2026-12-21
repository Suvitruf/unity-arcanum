using System.Collections.Generic;
using UnityEngine;
using Light2D = UnityEngine.Rendering.Universal.Light2D;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Keeps only the lights near the camera enabled. URP processes every enabled <see cref="Light2D"/>
    /// each frame regardless of whether it's on screen, so a town's worth of torches/lamps tanks the
    /// frame rate. Disabling the far ones (they cost nothing when disabled) is the cheap fix. Re-evaluated
    /// a few times a second rather than every frame.
    /// </summary>
    public sealed class LightCuller : MonoBehaviour
    {
        public float CullRadius = 24f;
        public float UpdateInterval = 0.2f;

        private readonly List<Light2D> _lights = new List<Light2D>();
        private Transform _focus;
        private float _timer;

        public int Count => _lights.Count;

        public void Add(Light2D l) { if (l != null) _lights.Add(l); }

        /// <summary>Drops all tracked lights — used on a full map teardown (their GameObjects are destroyed).</summary>
        public void Clear() => _lights.Clear();

        /// <summary>Nearest currently-enabled point light to <paramref name="p"/> (world XY), for casting
        /// shadows away from lamps at night. Only considers enabled (near-camera) lights — cheap.</summary>
        public bool TryNearestLight(Vector2 p, out Vector2 lightPos, out float outerRadius)
        {
            lightPos = Vector2.zero; outerRadius = 0f;
            float best = float.MaxValue;
            for (int i = 0; i < _lights.Count; i++)
            {
                Light2D l = _lights[i];
                if (l == null || !l.enabled) continue;
                Vector2 lp = l.transform.position;
                float d = (lp - p).sqrMagnitude;
                if (d < best) { best = d; lightPos = lp; outerRadius = l.pointLightOuterRadius; }
            }
            return best < float.MaxValue;
        }

        private void LateUpdate()
        {
            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = UpdateInterval;

            if (_focus == null)
            {
                Camera cam = Camera.main;
                if (cam == null) return;
                _focus = cam.transform;
            }

            Vector2 p = _focus.position;
            float r2 = CullRadius * CullRadius;
            // Iterate back-to-front so destroyed lights (unloaded sectors) can be swap-removed in place,
            // keeping the list from growing unbounded as the player streams across the map.
            for (int i = _lights.Count - 1; i >= 0; i--)
            {
                Light2D l = _lights[i];
                if (l == null)
                {
                    _lights[i] = _lights[_lights.Count - 1];
                    _lights.RemoveAt(_lights.Count - 1);
                    continue;
                }
                bool near = ((Vector2)l.transform.position - p).sqrMagnitude <= r2;
                if (l.enabled != near) l.enabled = near;
            }
        }
    }
}
