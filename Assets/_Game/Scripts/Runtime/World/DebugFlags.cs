namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Global, runtime-toggleable debug switches (no recompile). Flip from code, a debug UI,
    /// or the bound hotkey. Kept as plain statics so anything can read them cheaply per-frame.
    /// </summary>
    public static class DebugFlags
    {
        /// <summary>Draw the pathfinding walkability mesh (green = walkable, red = blocked). Toggle with F1.</summary>
        public static bool ShowWalkabilityOverlay = false;
    }
}
