namespace Arcanum.Runtime.Combat
{
    /// <summary>How the turn-based bar splits its lights (ui/combat_ui.c <c>sub_56F430</c> 0x56F430):
    /// from the left, green for the points that would be left after the action asked about, orange for
    /// the points it would take, red for the points the pool is short of.</summary>
    public static class ActionPointLights
    {
        public const int Slots = 20;

        /// <param name="available">The points the player has. With none the bar is dark, whatever was asked.</param>
        /// <param name="required">The cost last asked about (<c>combat_required_action_points</c>).</param>
        public static void Split(int available, int required, out int green, out int orange, out int red)
        {
            green = orange = red = 0;
            if (available == 0) return;

            orange = required;
            green = available - required;
            if (green >= Slots)
            {
                // A pool that fills the bar with points to spare shows no cost at all.
                green = Slots;
                orange = 0;
            }
            else if (required > available)
            {
                orange = available;
                red = required - available;
                green = 0;
            }

            if (orange + green > Slots) orange = Slots - green;
            if (red + orange + green > Slots) red = Slots - orange - green;
        }

        /// <summary>The three lights that run along the bar while somebody else has the turn
        /// (<c>combat_ui_refresh</c> 0x56F660): the step's own slot and the ones seven before and seven
        /// after it, around the ends.</summary>
        public static void Sweep(int step, out int a, out int b, out int c)
        {
            a = step;
            b = step - 7 < 0 ? step + Slots - 7 : step - 7;
            c = step + 7 >= Slots ? step - Slots + 7 : step + 7;
        }
    }
}
