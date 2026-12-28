using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The original's Brightness option (brightness.c, retail 0x4BE0F0; options_ui.mes 200): ten marks from 0, each
    /// adding a tenth to every colour on the screen, up to white (<c>tig_video_set_gamma</c>, 0x51FFE0, multiplies the
    /// monitor's gamma ramp by 1 + mark / 10). Here the finished picture is multiplied by layers over everything
    /// else; the system's pointer lies above them and keeps its colours.
    /// <para>A client setting, kept in PlayerPrefs and not in the save.</para>
    /// </summary>
    public sealed class ScreenBrightness : MonoBehaviour
    {
        public const int MaxLevel = 9;

        private const string PrefKey = "video.brightness";
        private const int CanvasOrder = 32000;  // over the fader and the loading screen
        private const float DisplayGamma = 2.2f; // the ramp works on the screen's values, the blending here on linear light
        private const int LayerCount = 3;        // one layer gives at most twice the light, the last mark needs 1.9^2.2

        private readonly List<Image> _layers = new List<Image>();

        /// <summary>The mark, 0 (the picture as it is) to <see cref="MaxLevel"/>.</summary>
        public int Level
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, 0), 0, MaxLevel);
            set
            {
                PlayerPrefs.SetInt(PrefKey, Mathf.Clamp(value, 0, MaxLevel));
                Show();
            }
        }

        /// <summary>What layer <paramref name="index"/> adds, 0..1 of what lies under it, for a mark.</summary>
        public static float Gain(int level, int index)
        {
            float left = Mathf.Pow(1f + level * 0.1f, DisplayGamma);
            for (int i = 0; i < index; i++) left = Mathf.Max(1f, left * 0.5f);
            return Mathf.Min(left, 2f) - 1f;
        }

        private void Awake() => Show();

        private void Show()
        {
            int level = Level;
            if (_layers.Count == 0 && (level == 0 || !Build())) return; // most play without
            for (int i = 0; i < _layers.Count; i++)
            {
                float gain = Gain(level, i);
                _layers[i].enabled = gain > 0f;
                _layers[i].material.SetFloat(GainId, gain);
            }
        }

        private static readonly int GainId = Shader.PropertyToID("_Gain");

        private bool Build()
        {
            Shader shader = Shader.Find("Arcanum/ScreenGain");
            if (!shader)
            {
                Debug.LogError("The shader Arcanum/ScreenGain is missing: Brightness has no effect.", this);
                return false;
            }

            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasOrder;
            for (int i = 0; i < LayerCount; i++)
            {
                var layer = new GameObject($"Layer{i}", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                layer.transform.SetParent(transform, false);
                RectTransform rect = layer.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                layer.raycastTarget = false;
                layer.material = new Material(shader);
                _layers.Add(layer);
            }
            return true;
        }

        private void OnDestroy()
        {
            foreach (Image layer in _layers)
                if (layer) Destroy(layer.material);
        }
    }
}
