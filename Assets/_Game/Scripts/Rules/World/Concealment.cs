using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    /// <summary>Whether somebody hides, and how that looks.</summary>
    public static class Concealment
    {
        internal const int Anim = 5; // TIG_ART_ANIM_CONCEAL_FIDGET: the crouch

        /// <summary><c>critter_is_concealed</c> (critter.c:1670).</summary>
        public static bool IsOn(WorldObject critter)
            => critter && (critter.Type == ObjectType.Pc || critter.Type == ObjectType.Npc)
               && (critter.CritterFlags & WorldObject.OcfConcealed) != 0;

        /// <summary>A critter's standing animation: the crouch for a concealed one (the goal cleanup
        /// <c>sub_42B090</c>, anim.c:8095).</summary>
        public static int StandAnimOf(WorldObject critter) => IsOn(critter) ? Anim : 0;
    }
}
