using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>One of the two clipped main HUD vials (intgame_draw_bar_rect, 0x54AF10).</summary>
    [RequireComponent(typeof(RectMask2D))]
    public sealed class HudVial : MonoBehaviour
    {
        public const int Width = 28, Height = 88;
        public const int Surface = 8;
        public const int GlassHeight = 90;
        public const int HealthArt = 18, FatigueArt = 19, GlassArt = 20;
        private const int PoisonArt = 17;

        public Image Glass;
        public Image Liquid;

        private int _filled = -1;
        private bool _isPoisoned;

        internal static int FilledHeight(int current, int maximum)
        {
            // Retail truncates the percentage before converting to pixels.
            int percent = maximum > 0 ? (int)(100L * Mathf.Clamp(current, 0, maximum) / maximum) : 50;
            return Height * percent / 100;
        }

        internal void SetLevel(int current, int maximum)
        {
            int filled = FilledHeight(current, maximum);
            if (filled == _filled) return;
            _filled = filled;

            // Both sprites keep their native size. The liquid's top eight rows overlap
            // the clear glass and slide above the mask as the vial reaches capacity.
            int empty = Height - filled;
            Glass.enabled = empty > 0 && Glass.sprite;
            Glass.fillAmount = (float)empty / GlassHeight;
            Liquid.enabled = filled > 0 && Liquid.sprite;
            Liquid.rectTransform.anchoredPosition = new Vector2(0, Surface - empty);
        }

        internal void SetPoisoned(bool poisoned, UiSpriteProvider sprites)
        {
            if (poisoned == _isPoisoned || sprites == null) return;
            _isPoisoned = poisoned;
            Liquid.sprite = sprites.GetInterfaceSprite(poisoned ? PoisonArt : HealthArt);
            Liquid.enabled = _filled > 0 && Liquid.sprite;
        }
    }
}
