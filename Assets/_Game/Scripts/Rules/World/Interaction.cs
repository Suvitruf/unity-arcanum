using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Object interactions that mutate <see cref="WorldObject"/> state (and the <see cref="WorldState"/>
    /// walkability). Ports the engine's <c>portal.c</c> open/close rules.
    /// </summary>
    public static class Interaction
    {
        private const uint PortalKind = 0x400;                   // TIG_ART_PORTAL_TYPE_DOOR
        internal const uint PortalState = (0x1Fu << 14) | 0x200; // the parts of a portal's art id that change in play: frame, damage

        // A portal you can open/close by clicking. The only gate is multi-frame art: a single-frame portal
        // is the true "Non Opening Window" (engine portal_open bails on num_frames == 1). Door-vs-window art
        // type just decides HOW it animates (door swings 1–3/4–6, window slides 0↔1), not whether — some
        // room "doors" (e.g. bates "Light Wood Door") use 2-frame window-type art but are real doors.
        public static bool CanInteract(WorldObject o)
            => o != null && o.Type == ObjectType.Portal && o.PortalOpenable;

        /// <summary>True if this object carries a <c>SAP_USE</c> script (e.g. a door that teleports to another map).</summary>
        public static bool HasUseScript(WorldObject o) => o != null && o.UseScriptNum > 0;

        public static bool IsContainer(WorldObject o) => o != null && o.Type == ObjectType.Container;

        /// <summary>A bed: scenery whose art is of the BEDS kind (tig_art_scenery_id_type_get == 22,
        /// anim.c:6603). Using one opens the sleep menu instead of running its use script.</summary>
        public static bool IsBed(WorldObject o)
            => o != null && o.Type == ObjectType.Scenery && Formats.Art.ArtId.Type(o.ArtId) == Formats.Art.ArtId.TypeScenery
               && Formats.Art.SceneryArtResolver.SubType(o.ArtId) == SceneryTypeBeds;

        private const int SceneryTypeBeds = 22; // TIG_ART_SCENERY_TYPE_BEDS

        /// <summary>A creature the talk goal is made for (ui/intgame.c:3475, retail 0x54EFxx): any NPC
        /// that lives, dialog or no dialog, and a dead one that has been spoken with
        /// (<c>OSF_SPOKEN_WITH_DEAD</c>). What comes of it — a conversation, a line over its head or
        /// nothing — is for its dialog script and the generic greeting to say.</summary>
        public static bool CanTalk(WorldObject o)
            => o && o.Type == ObjectType.Npc && (!o.IsDead || (o.SpellFlags & SpokenWithDead) != 0);

        private const uint SpokenWithDead = 0x02000000; // OSF_SPOKEN_WITH_DEAD

        /// <summary>A creature, dead or alive: the player or an NPC.</summary>
        public static bool IsCreature(WorldObject o) => o && (o.Type == ObjectType.Npc || o.Type == ObjectType.Pc);

        /// <summary>The creature sleeps (<c>OCF_SLEEPING</c>).</summary>
        public static bool IsAsleep(WorldObject o) => o && (o.CritterFlags & Sleeping) != 0;

        private const int Sleeping = 0x1000;

        /// <summary>True if this object is a living critter (NPC) that can be attacked.</summary>
        public static bool IsCritter(WorldObject o) => o != null && !o.IsDead && o.Type == ObjectType.Npc;

        /// <summary>True if this is a dead critter — a lootable corpse (its inventory becomes lootable).</summary>
        public static bool IsCorpse(WorldObject o) => o != null && o.IsDead && o.Type == ObjectType.Npc;

        /// <summary>True if this is a loose item lying on the ground (an item-class type, not held in any
        /// inventory) — clickable to pick up. Weapon(5)…Generic(14) are the item ObjectTypes.</summary>
        public static bool IsItem(WorldObject o) =>
            o != null && !o.IsDead && o.ParentOid == null && IsItemType(o.Type);

        internal static bool IsItemType(ObjectType type) => type >= ObjectType.Weapon && type <= ObjectType.Generic;

        /// <summary>A portal is a window and not a door: the kind lies in the number of its picture
        /// (<c>tig_art_portal_id_type_get</c>, retail 0x504260: bit 10, 0 for a window and 1 for a door).</summary>
        public static bool IsWindow(WorldObject portal) => IsWindow(portal.ArtId);

        internal static bool IsWindow(uint portalArt) => (portalArt & PortalKind) == 0;

        /// <summary>Open or close a portal, animating the frames (engine <c>portal.c</c>). Closed is always
        /// frame 0. A <b>door</b> swings through frames 1→2→3 (E/S, rot 2/4) or 4→5→6 (N/W, rot 0/6); a
        /// <b>window</b> just toggles 0↔1. The way is free while any but frame 0 shows; <paramref
        /// name="onSettled"/> fires then (e.g. to refresh the walkability overlay).</summary>
        public static void ToggleDoor(WorldObject door, WorldState world, System.Action onSettled = null)
        {
            if (door == null || door.Type != ObjectType.Portal) return;

            int frame = (int)((door.ArtId >> 14) & 0x1F);
            bool isWindow = IsWindow(door);
            bool opening = frame == 0; // frame 0 is closed for both doors and windows, all facings

            int[] seq;
            if (isWindow)
            {
                seq = opening ? new[] { 1 } : new[] { 0 }; // windows have no swing — two frames
            }
            else
            {
                int rot = (int)((door.ArtId >> 11) & 7);
                if ((rot & 1) != 0) rot--;                 // normalize diagonal → cardinal
                int[] open = (rot == 0 || rot == 6) ? new[] { 4, 5, 6 } : new[] { 1, 2, 3 };
                seq = opening ? open : new[] { open[1], open[0], 0 }; // close = swing back to 0
            }

            PortalAnimator.Play(door, world, seq, opensTo: opening, onSettled: onSettled);
        }
    }
}
