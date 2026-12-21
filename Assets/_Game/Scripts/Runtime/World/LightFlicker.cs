using UnityEngine;
using Light2D = UnityEngine.Rendering.Universal.Light2D;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Wobbles a flame light's intensity with Perlin noise so lamps/torches/braziers pulse instead of
    /// glowing flat. Skips work while the light is culled (disabled). Each light gets a different noise
    /// seed so a row of lamps doesn't flicker in lockstep.
    /// </summary>
    public sealed class LightFlicker : MonoBehaviour
    {
        public float Amplitude = 0.16f; // ± fraction of base intensity
        public float Speed = 7f;

        private Light2D _light;
        private float _base;
        private float _seed;

        public void Init(Light2D light, float seed)
        {
            _light = light;
            _base = light.intensity;
            _seed = seed;
        }

        private void Update()
        {
            if (_light == null || !_light.enabled) return;
            float n = Mathf.PerlinNoise(_seed, Time.time * Speed); // 0..1
            _light.intensity = _base * (1f - Amplitude + n * Amplitude * 2f);
        }
    }
}
