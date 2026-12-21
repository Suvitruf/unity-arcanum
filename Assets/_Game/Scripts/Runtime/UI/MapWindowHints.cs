using System;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>What the town-map and world-map windows share (they are one window with several modes in
    /// the engine's <c>wmap_ui.c</c>): the rollover texts of the buttons and the cursor coordinates.</summary>
    public static class MapWindowHints
    {
        private const int ActionLine = 499; // mes/WorldMap.mes "Action" — the rollover's first line

        /// <summary>The map coordinate last pointed at on the world map (engine <c>stru_64E7E8</c>):
        /// x = map width − sector x (the axis is mirrored), y = sector y. The town map shows it unchanged.</summary>
        public static Vector2Int CursorCoords;

        /// <summary>Shows <c>"Action\n&lt;line&gt;"</c> in the HUD message window while the pointer is over
        /// <paramref name="target"/> and wipes it afterwards (wmap_ui.c:2231, 2239-2266).</summary>
        public static void Bind(Component target, int line, Func<World.ArcanumSectorDemo> world)
        {
            if (!target) return;
            UiHover hover = target.GetComponent<UiHover>();
            if (!hover) hover = target.gameObject.AddComponent<UiHover>();
            hover.Changed += inside =>
            {
                World.ArcanumSectorDemo demo = world();
                if (!demo) return;
                if (!inside)
                {
                    demo.ClearHudMessage();
                    return;
                }
                string text = demo.WorldMapText?.Get(line);
                if (string.IsNullOrEmpty(text)) return;
                string action = demo.WorldMapText.Get(ActionLine);
                demo.ShowHudMessage(UiMessageKind.Feedback, string.IsNullOrEmpty(action) ? text : action + "\n" + text);
            };
        }
    }
}
