using System;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Why an NPC decided to attack on sight (engine <c>AI_KOS_*</c>, ai.c).</summary>
    public enum KosReason { No, Faction, Reaction, Alignment, Guard, Decoy }

    /// <summary>
    /// The kill-on-sight decision — ports ai.c <c>ai_check_kos</c> (0x4AB420). A non-follower NPC attacks
    /// a spotted target when: its <c>SAP_WILL_KOS</c> script doesn't veto; it's flagged <c>ONF_KOS</c> and
    /// the target isn't of its faction; the target is a PC whose reaction fell to the AI packet's
    /// threshold; or their alignments differ beyond the packet's tolerance. Guards/faction-mates joining an
    /// ongoing fight (<c>AI_KOS_GUARD</c>) can also select threats against a protected critter.
    /// </summary>
    public static class AiKos
    {
        public const int OnfKos = 0x100;         // ONF_KOS (obj_flags.h:370) — attacks anything outside its faction
        public const int OnfKosOverride = 0x800; // ONF_KOS_OVERRIDE (obj_flags.h:373) — suppresses the KOS flag
        public const int SocialClassGuard = 6;   // SOCIAL_CLASS_GUARD (critter.h)
        public const uint OcfNoFlee = 0x08000000u; // OCF_NO_FLEE (obj_flags.h:299) — never panics

        // OCF_UNDEAD | OCF_ANIMAL | OCF_MONSTER | OCF_MECHANICAL (obj_flags.h:274/275/287/301).
        private const uint OcfMonstrous = 0x4u | 0x8u | 0x8000u | 0x20000000u;
        private const int StatAlignment = 19;    // STAT_ALIGNMENT (stat.h) — index into OBJ_F_CRITTER_STAT_BASE

        public static KosReason Check(WorldObject npc, WorldObject target, IKosWorld world)
        {
            if (npc == null || target == null || npc == target || world == null) return KosReason.No;
            if (npc.IsDead || npc.Off || target.IsDead || target.Off) return KosReason.No;
            if (!world.ValidCombatFocus(npc, target)) return KosReason.No;

            // The NPC's SAP_WILL_KOS script gets first say — skip-default means "never KOS this target".
            if (!world.RunWillKosScript(npc, target) || !npc || !target || npc.IsDead || target.IsDead) return KosReason.No;
            if ((npc.CritterFlags & WorldObject.OcfSurrendered) != 0 && npc.FleeingFromOid == target.Oid) return KosReason.No;
            if (npc.IsFollower || world.CombatPcLeader(npc)) return world.GuardKos(npc, target);

            if ((npc.NpcFlags & OnfKos) != 0)
            {
                if ((target.SpellFlags & 0x20000000) != 0 && (npc.CritterFlags & WorldObject.OcfUndead) != 0) return KosReason.No;
                if ((target.CritterFlags & 0x40000000) != 0 && (npc.CritterFlags & WorldObject.OcfAnimal) != 0) return KosReason.No;
            }

            // ONF_KOS: hostile to everything outside its faction (KOS_OVERRIDE turns the flag off).
            if ((npc.NpcFlags & OnfKos) != 0 && (npc.NpcFlags & OnfKosOverride) == 0
                && !FactionSame(npc, target, world))
                return KosReason.Faction;

            AiParams p = world.AiParamsFor(npc);

            // Reaction: PCs only — the NPC attacks once its opinion of you drops to the packet threshold.
            // Effective reaction includes the reputation adjustment (a rival-gang tattoo is a death wish).
            if (target == world.Player && ReactionOf(npc, world) <= p.KosReactionBelow)
                return KosReason.Reaction;

            // A real packet can specify any threshold; the unloaded-table fallback carries no KOS rule.
            if (p != AiParamsTable.DefaultRow
                && Math.Abs(AlignmentOf(npc, world) - AlignmentOf(target, world)) >= p.KosAlignmentDiff)
                return KosReason.Alignment;

            if (world.IsCombatDecoy(npc, target)) return KosReason.Decoy;
            return world.GuardKos(npc, target);
        }

        /// <summary>False for a calm neighbour that <see cref="Check"/> would answer "no" to whether it is noticed or not. It
        /// spares the look at it, a line of sight for every pair in a crowd.</summary>
        internal static bool MayConcern(WorldObject npc, WorldObject target, IKosWorld world)
        {
            if (target.Type != Formats.Objects.ObjectType.Npc || IsInTrouble(target)) return true;
            if (target.IsDead) return false;
            if (npc.WillKosScriptNum > 0) return true; // the script runs for whoever is noticed
            if ((npc.NpcFlags & (OnfKos | OnfKosOverride)) == OnfKos && !FactionSame(npc, target, world)) return true;
            AiParams p = world.AiParamsFor(npc);
            return p != AiParamsTable.DefaultRow
                    && Math.Abs(AlignmentOf(npc, world) - AlignmentOf(target, world)) >= p.KosAlignmentDiff
                || world.IsCombatDecoy(npc, target);
        }

        /// <summary>Ports <c>critter_faction_same</c> (critter.c): a PC is same-faction with its own
        /// followers and with any faction a reputation grants membership of (reputation_check_faction);
        /// NPCs match when both follow the PC (one party) or share the same nonzero faction number.</summary>
        public static bool FactionSame(WorldObject a, WorldObject b, IKosWorld world)
        {
            if (a == null || b == null) return false;
            bool aIsPc = a.Type == Formats.Objects.ObjectType.Pc, bIsPc = b.Type == Formats.Objects.ObjectType.Pc;
            if (aIsPc && bIsPc) return false;             // PCs are never same-faction with each other
            // The PC's party counts as its faction, and a reputation can grant real membership
            // (reputation_check_faction — e.g. "Member of Clan Maug" turns off Maug faction KOS).
            if (aIsPc) return (a == world.Player && b.IsFollower) || world.CombatPcLeader(b) == a || ReputationRules.InFaction(StoryOf(world), b.Faction);
            if (bIsPc) return (b == world.Player && a.IsFollower) || world.CombatPcLeader(a) == b || ReputationRules.InFaction(StoryOf(world), a.Faction);
            if (a.IsFollower && b.IsFollower) return true; // both in the (single local) party
            WorldObject leaderA = world.FocusLeader(a), leaderB = world.FocusLeader(b);
            if (leaderA == b || leaderB == a || leaderA && leaderA == leaderB) return true;
            if (leaderA && leaderB && world.CombatPcLeader(a) is WorldObject head && head == world.CombatPcLeader(b)) return true;
            return a.Faction != 0 && a.Faction == b.Faction;
        }

        /// <summary>The engine's "monstrous" test (<c>critter_is_monstrous</c>): any of
        /// UNDEAD/ANIMAL/MONSTER/MECHANICAL in <c>OBJ_F_CRITTER_FLAGS</c>. Guards cut monsters down on
        /// sight of a fight even when the victim isn't theirs to protect.</summary>
        public static bool IsMonstrous(WorldObject critter)
            => critter != null && ((uint)critter.CritterFlags & OcfMonstrous) != 0;

        /// <summary>The NPC fights, flees or has given up, or somebody killed it: what others of its own look for around them
        /// (<c>ai_danger_source</c> and <c>sub_4AE450</c> in <c>ai_find_target</c>).</summary>
        public static bool IsInTrouble(WorldObject npc)
        {
            if (npc.Type != Formats.Objects.ObjectType.Npc) return false;
            if (npc.IsDead) return !string.IsNullOrEmpty(npc.CombatMemory?.Focus);
            return (npc.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0
                || (npc.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0;
        }

        /// <summary>The NPC fights or flees (<c>ai_danger_source</c>, 0x4AAB00, answers COMBAT_FOCUS or FLEE): it does not
        /// talk. One that has given up does.</summary>
        public static bool IsAtOdds(WorldObject npc)
            => (npc.CritterFlags & WorldObject.OcfFleeing) != 0
                || ((npc.CritterFlags & WorldObject.OcfSurrendered) == 0 && (npc.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0);

        /// <summary>The engine's three loudnesses as the distances its table gives them
        /// (<c>dword_5B50C0</c> = 2, 8, 15): silent, ordinary, loud.</summary>
        public const int LoudnessSilent = 2, LoudnessNormal = 8, LoudnessLoud = 15;

        /// <summary>What <see cref="SeeShortfall"/> and <see cref="HearShortfall"/> return for an
        /// observer that cannot see, or hear, at all.</summary>
        public const int Never = 1000;

        /// <summary>Whether the observer notices the target: it hears it at the given loudness, or sees it.</summary>
        public static bool Perceives(WorldObject npc, WorldObject target, IKosWorld world, int soundRadius = LoudnessNormal)
            => HearShortfall(npc, target, world, soundRadius) == 0 || SeeShortfall(npc, target, world) == 0;

        internal static bool CanSee(WorldObject npc, WorldObject target, IKosWorld world)
            => SeeShortfall(npc, target, world) == 0;

        /// <summary><c>ai_can_see</c> (ai.c:4008, retail 0x4AF260): 0 when the observer sees the target,
        /// else by how many tiles it falls short (<see cref="Never"/>: it cannot). Sight reaches
        /// <c>clamp(Perception, 1, 10)</c> tiles within the front five of the eight facings; a target
        /// that is concealed takes its Prowling's share off that Perception first; anything standing in
        /// the line adds one.</summary>
        public static int SeeShortfall(WorldObject observer, WorldObject target, IKosWorld world)
        {
            if (!observer || !target || world == null) return Never;
            int perception = PerceptionOf(observer);
            if (!CanSeeSpellTarget(observer, target, perception)) return Never;
            Vector2Int here = world.LiveTile(observer), there = world.LiveTile(target);
            if (here != there)
            {
                int dir = IsoProjection.DirNearest(there.x - here.x, there.y - here.y);
                int delta = (dir - world.FacingOf(observer) + 8) % 8;
                if (delta >= 3 && delta <= 5) return Never; // behind: critter_is_facing_to is the front 5 of 8
            }

            if ((target.CritterFlags & WorldObject.OcfConcealed) != 0)
                perception -= perception * world.ProwlingAdvantage(target, observer, seeing: true) / 100;
            int shortfall = Math.Max(0, CombatGeometry.TileDistance(here, there) - ClampPerception(perception));
            if (shortfall < 4 && world.SightBlocked(here, there, target)) shortfall++; // further off, one more changes nothing
            return shortfall;
        }

        /// <summary><c>ai_can_hear</c> (ai.c:4081, retail 0x4AF470): 0 when the observer hears the target,
        /// else by how many tiles it falls short. Hearing reaches
        /// <c>(loudness − 2 + clamp(Perception − 4, 1, 10)) / 2</c> tiles in every direction, less what
        /// walls, shut doors and soundproof floors between the two cost; a sleeper hears with half its
        /// Perception, and one who moves silently takes its Prowling's share off it.</summary>
        public static int HearShortfall(WorldObject observer, WorldObject target, IKosWorld world, int loudness = LoudnessNormal)
        {
            if (!observer || !target || world == null) return Never;
            if ((observer.CritterFlags & 0x20) != 0) return Never; // stunned
            if (observer.Critter != null && CombatStats.IsUnconscious(observer.Critter)) return Never;
            int perception = PerceptionOf(observer);
            if ((observer.CritterFlags & 0x1000) != 0) perception /= 2;
            if ((target.CritterFlags & WorldObject.OcfMovingSilently) != 0)
                perception -= perception * world.ProwlingAdvantage(target, observer, seeing: false) / 100;
            Vector2Int here = world.LiveTile(observer), there = world.LiveTile(target);
            int reach = (loudness - LoudnessSilent + ClampPerception(perception - 4)) / 2;
            int distance = CombatGeometry.TileDistance(here, there);
            // What is in the way only ever shortens the reach: it is looked for when the sound would
            // carry, and when the listener is near enough for the exact shortfall to matter (the hover
            // line counts up to four).
            if (distance <= reach + 4) reach -= world.SoundCostBetween(here, there);
            return distance > reach ? distance - reach : 0;
        }

        public static bool CanSeeSpellTarget(WorldObject observer, WorldObject target, int perception)
        {
            if (!observer || !target || (observer.CritterFlags & 0x10A0) != 0) return false;
            if (observer.Critter != null && CombatStats.IsUnconscious(observer.Critter)) return false;
            return !target.IsInvisible || perception >= 20 || (observer.SpellFlags & 0x200) != 0;
        }

        private static int ClampPerception(int v) => v < 1 ? 1 : (v > 10 ? 10 : v); // ai_perception_distance

        // Effective Perception when the critter model exists, else the authored base (a sparse/missing
        // stat block falls back to the engine-ish average of 5 rather than a blind 0).
        private static int PerceptionOf(WorldObject npc)
        {
            if (npc.Critter != null) return npc.Critter.Stats.Effective(Stat.Perception);
            int authored = npc.StatBase != null && npc.StatBase.Length > 5 ? npc.StatBase[5] : 0; // STAT_PERCEPTION
            return authored > 0 ? authored : 5;
        }

        /// <summary>Ports <c>critter_origin_same</c>: both critters hail from the same (nonzero) home
        /// town — the guard-protection rule.</summary>
        public static bool OriginSame(WorldObject a, WorldObject b)
            => a != null && b != null && a.Origin != 0 && a.Origin == b.Origin;

        private static int ReactionOf(WorldObject npc, IKosWorld world)
            => npc.EnsureCritter() is NpcCharacter c
                ? ReputationRules.EffectiveReaction(c, world.LocalCritter as PlayerCharacter, forAi: true) : 50;

        private static CharacterStory StoryOf(IKosWorld world)
            => world.LocalCritter is PlayerCharacter pc ? pc.Story : null;

        private static int AlignmentOf(WorldObject critter, IKosWorld world)
        {
            if (critter == world.Player && world.LocalCritter is PlayerCharacter pc) return pc.Story.Alignment;
            int[] stats = critter.StatBase;
            return stats != null && stats.Length > StatAlignment ? stats[StatAlignment] : 0;
        }
    }
}
