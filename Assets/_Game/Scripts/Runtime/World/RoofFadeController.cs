using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Fades a building's roof out while the Player stands under it, so you can see your character
    /// indoors (and back in on exit). Roof cells are grouped into Buildings (connected 4×4 blocks);
    /// the Player's block is matched against each building's footprint. A lightweight stand-in for the
    /// engine's per-corner roof gradient (roof.c) — uniform alpha per building, smoothly lerped.
    /// </summary>
    public sealed class RoofFadeController : MonoBehaviour
    {
        public sealed class Building
        {
            public List<SpriteRenderer> Roofs;   // this building's roof sprites
            public HashSet<Vector2Int> Cells;     // its footprint, in 4×4-block (roof-cell) coordinates
            public float Alpha = 1f;
        }

        public PlayerController Player;
        public float Ppu;
        [Range(0f, 1f)] public float FadedAlpha = 0.25f;
        public float FadeSpeed = 9f;
        public List<Building> Buildings;

        private void Update()
        {
            if (Player == null || Buildings == null) return;

            Vector2Int t = Player.Tile;
            var pc = new Vector2Int(Mathf.FloorToInt(t.x / 4f), Mathf.FloorToInt(t.y / 4f));
            float k = 1f - Mathf.Exp(-FadeSpeed * Time.deltaTime); // frame-rate-independent lerp

            for (int b = 0; b < Buildings.Count; b++)
            {
                Building bld = Buildings[b];
                float target = bld.Cells.Contains(pc) ? FadedAlpha : 1f;
                if (Mathf.Abs(bld.Alpha - target) < 0.002f)
                {
                    if (bld.Alpha == target) continue; // settled — skip the per-sprite write
                    bld.Alpha = target;
                }
                else bld.Alpha = Mathf.Lerp(bld.Alpha, target, k);

                for (int i = 0; i < bld.Roofs.Count; i++)
                {
                    SpriteRenderer sr = bld.Roofs[i];
                    if (sr == null) continue;
                    Color c = sr.color; c.a = bld.Alpha; sr.color = c;
                }
            }
        }
    }
}
