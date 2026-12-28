using System;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>What the town-map and world-map windows share (they are one window with several modes in
    /// the engine's <c>wmap_ui.c</c>): the rollover texts of the buttons.</summary>
    public static class MapWindowHints
    {
        private const int ActionLine = 499; // mes/WorldMap.mes "Action" — the rollover's first line

        /// <summary>Shows <c>"Action\n&lt;line&gt;"</c> in the HUD message window while the pointer is over
        /// <paramref name="target"/> and wipes it afterwards (wmap_ui.c:2231, 2239-2266).</summary>
        public static void Bind(Component target, int line, Func<HudMessages> messages, Func<World.TownMapBook> maps)
        {
            if (!target) return;
            UiHover hover = target.GetComponent<UiHover>();
            if (!hover) hover = target.gameObject.AddComponent<UiHover>();
            hover.Changed += inside =>
            {
                if (!inside)
                {
                    messages()?.Clear();
                    return;
                }
                Formats.Text.MesFile lines = maps()?.Text;
                string text = lines?.Get(line);
                if (string.IsNullOrEmpty(text)) return;
                string action = lines.Get(ActionLine);
                messages()?.Hint(string.IsNullOrEmpty(action) ? text : action + "\n" + text);
            };
        }
    }
}
