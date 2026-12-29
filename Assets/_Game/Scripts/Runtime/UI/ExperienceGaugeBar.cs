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

        private void Update()
        {
            Character.Critter pc = _localPlayer?.Character;
            int cnt = pc != null && _demo != null ? 11 * _demo.ExperienceProgressPermille(pc) / 10 : 0;
            if (cnt == _lastCnt) return;
            _lastCnt = cnt;
            int lit = cnt / 100;
            for (int i = 0; i < Segments.Length; i++)
                if (Segments[i]) Segments[i].SetActive(i < lit);
            if (Partial) Partial.fillAmount = (cnt % 100) / 100f;
        }
    }
}
