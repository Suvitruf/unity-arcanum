using ApanasikDI;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>The bottom bar's ten-segment XP gauge plus the thin fill strip underneath
    /// (<c>intgame_refresh_experience_gauges</c>, retail 0x556C20): segment <c>i</c> lights once progress
    /// toward the next level passes <c>(i+1)/10</c>, and the strip fills across <c>cnt % 100</c> percent of
    /// its width — the engine crops its source rect by that same fraction, not an on/off glow — so it tracks
    /// every XP gain within the current tenth, not just whole-segment crossings.</summary>
    public sealed class ExperienceGaugeBar : MonoBehaviour
    {
        private const int SegmentCount = 10;

        [SerializeField] private GameObject[] Segments = new GameObject[SegmentCount];
        [SerializeField] private Image Partial;

        [Inject] private Character.LocalPlayer _localPlayer;
        [Inject] private World.ArcanumSectorDemo _demo;

        private int _lastCnt = -1;

        /// <summary>The engine's own split of 0-1000 permille progress into the eleven draws of
        /// <c>intgame_refresh_experience_gauges</c>: how many of the ten segments are fully lit, and the
        /// strip's fractional fill (0-1) for whatever progress remains toward the next one.</summary>
        public static (int Lit, float PartialFill) Split(int progressPermille)
        {
            int cnt = 11 * progressPermille / 10;
            return (cnt / 100, (cnt % 100) / 100f);
        }

        private void Update()
        {
            Character.Critter pc = _localPlayer?.Character;
            int permille = pc != null && _demo != null ? _demo.ExperienceProgressPermille(pc) : 0;
            int cnt = 11 * permille / 10;
            if (cnt == _lastCnt) return;
            _lastCnt = cnt;
            (int lit, float partialFill) = Split(permille);
            for (int i = 0; i < Segments.Length; i++)
                if (Segments[i]) Segments[i].SetActive(i < lit);
            if (Partial) Partial.fillAmount = partialFill;
        }
    }
}
