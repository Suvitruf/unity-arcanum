using Unity.Profiling;

namespace Arcanum.Runtime.World
{
    /// <summary>The parts of a frame that the profiler shows by name.</summary>
    internal static class SectorMarkers
    {
        public static readonly ProfilerMarker Blocking = new ProfilerMarker("Arcanum.Sector.Blocking");
        public static readonly ProfilerMarker DetachItem = new ProfilerMarker("Arcanum.Sector.DetachItem");
        public static readonly ProfilerMarker Discard = new ProfilerMarker("Arcanum.Sector.Discard");
        public static readonly ProfilerMarker Heartbeats = new ProfilerMarker("Arcanum.Sector.Heartbeats");
        public static readonly ProfilerMarker Houses = new ProfilerMarker("Arcanum.Sector.Houses");
        public static readonly ProfilerMarker ItemSweep = new ProfilerMarker("Arcanum.Sector.ItemSweep");
        public static readonly ProfilerMarker Mobiles = new ProfilerMarker("Arcanum.Sector.Mobiles");
        public static readonly ProfilerMarker Objects = new ProfilerMarker("Arcanum.Sector.Objects");
        public static readonly ProfilerMarker ParseObjects = new ProfilerMarker("Arcanum.Sector.ParseObjects");
        public static readonly ProfilerMarker Perception = new ProfilerMarker("Arcanum.Sector.Perception");
        public static readonly ProfilerMarker Publish = new ProfilerMarker("Arcanum.Sector.Publish");
        public static readonly ProfilerMarker Read = new ProfilerMarker("Arcanum.Sector.Read");
        public static readonly ProfilerMarker RestoreItems = new ProfilerMarker("Arcanum.Sector.RestoreItems");
        public static readonly ProfilerMarker Roofs = new ProfilerMarker("Arcanum.Sector.Roofs");
        public static readonly ProfilerMarker SaveFlush = new ProfilerMarker("Arcanum.Sector.SaveFlush");
        public static readonly ProfilerMarker SaveItems = new ProfilerMarker("Arcanum.Sector.SaveItems");
        public static readonly ProfilerMarker SavePlayer = new ProfilerMarker("Arcanum.Sector.SavePlayer");
        public static readonly ProfilerMarker Scripts = new ProfilerMarker("Arcanum.Sector.Scripts");
        public static readonly ProfilerMarker Standpoints = new ProfilerMarker("Arcanum.Sector.Standpoints");
        public static readonly ProfilerMarker Terrain = new ProfilerMarker("Arcanum.Sector.Terrain");
        public static readonly ProfilerMarker TerrainStep = new ProfilerMarker("Arcanum.Sector.TerrainStep");
        public static readonly ProfilerMarker Unload = new ProfilerMarker("Arcanum.Sector.Unload");
        public static readonly ProfilerMarker WarmTiles = new ProfilerMarker("Arcanum.Sector.WarmTiles");
    }
}
