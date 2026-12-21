using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Reputation rules — ports reputation.c: reputations make NPCs of matching origin/faction react
    /// differently to the PC (<c>reputation_reaction_adj</c> 0x4C1AC0) and can make whole factions treat
    /// the PC as one of their own (<c>reputation_check_faction</c> 0x4C1D30 — fed into
    /// <c>critter_faction_same</c>, so it also turns off faction KOS). The table is
    /// <c>rules/gamerep.mes</c>; display names live in <c>mes/gamereplog.mes</c> (the logbook page).
    /// The world loads both at boot.
    /// </summary>
    public static class ReputationRules
    {
        /// <summary>The parsed <c>rules/gamerep.mes</c> (null until the world loads it — everything
        /// degrades to "no reputations" then).</summary>
        public static ReputationTable Table;

        /// <summary>Display names (<c>mes/gamereplog.mes</c>, keyed by reputation number).</summary>
        public static MesFile Names;

        /// <summary>The total reaction adjustment the PC's reputations give this NPC — each effect applies
        /// when its origin AND faction filters match (0 = any). E.g. "Member of Clan Maug" is +10 with
        /// faction 12 and −100 with rival faction 13.</summary>
        public static int ReactionAdj(CharacterStory story, WorldObject npc)
        {
            if (Table == null || story == null || npc == null) return 0;
            int adj = 0;
            foreach (int num in story.Reputations)
            {
                ReputationInfo info = Table.Get(num);
                if (info == null) continue;
                foreach (ReputationEffect e in info.Effects)
                    if ((e.Origin == 0 || e.Origin == npc.Origin) && (e.Faction == 0 || e.Faction == npc.Faction))
                        adj += e.ReactionAdj;
            }
            return adj;
        }

        /// <summary>Whether a reputation makes the PC count as a member of <paramref name="faction"/>
        /// (faction 0 = "none" never matches).</summary>
        public static bool InFaction(CharacterStory story, int faction)
        {
            if (faction == 0 || Table == null || story == null) return false;
            foreach (int num in story.Reputations)
            {
                ReputationInfo info = Table.Get(num);
                if (info == null) continue;
                foreach (int f in info.Factions)
                    if (f == faction) return true;
            }
            return false;
        }

        /// <summary>What an NPC of one race thinks of a PC of another, before anything else is known
        /// (engine <c>dword_5B684C</c>, reaction.c:30 — compiled in, no rules file). Rows: the NPC's race
        /// (human, dwarf, elf, half-elf, gnome, halfling, half-orc, half-ogre, dark elf, ogre, orc);
        /// columns: the PC's (the same first eight).</summary>
        private static readonly int[,] RaceReaction =
        {
            { 0, 0, 5, 5, 0, 10, -5, -5 },
            { -5, 10, -10, -5, 0, 5, -10, -15 },
            { -10, -20, 0, 0, -10, 10, -15, -10 },
            { 0, 0, 0, 0, 0, 5, -5, -5 },
            { 0, 0, 0, 0, 5, 5, -10, 5 },
            { 0, 0, 20, 15, 0, 10, -10, -10 },
            { 0, -20, -15, -10, -10, 0, 10, 0 },
            { 0, -20, -15, -5, 20, 10, 0, 5 },
            { -30, -30, 5, -20, -30, -5, -30, -30 },
            { -10, -30, -20, -15, -20, -20, 0, -10 },
            { -20, -30, -40, -30, -20, -20, 10, 0 },
        };

        private const int OnfAloof = 0x20000;   // ONF_ALOOF: takes no notice of race or looks
        private const int StatRace = 27;        // STAT_RACE in the object's stat array
        private const int AiFloor = -49;        // sub_4C1500 with flag 1: the floor of race + looks for the AI

        /// <summary>The NPC is under this PC's mind control — set by the world, which knows who cast
        /// what; asked only of an NPC that carries the mind-control flag.</summary>
        public static System.Func<WorldObject, WorldObject, bool> IsMindControlledBy;

        // ai_shitlist_has: the PC stands on the NPC's enemy list. While it does, the reaction reads 0.
        private static bool IsOnEnemyList(WorldObject npc, WorldObject pc)
            => npc.CombatMemory?.Enemies != null && !string.IsNullOrEmpty(pc.Oid) && npc.CombatMemory.Enemies.Contains(pc.Oid);

        /// <summary>What race and looks add to every reading of the reaction (engine <c>sub_4C1500</c>,
        /// retail 0x4C1500): the race-against-race figure plus the PC's reaction modifier — Beauty —
        /// unless the NPC is aloof or monstrous.</summary>
        public static int RaceAndLooks(NpcCharacter npc, PlayerCharacter pc)
        {
            WorldObject body = npc?.Body;
            if (pc == null || body == null || (body.NpcFlags & OnfAloof) != 0 || Combat.AiKos.IsMonstrous(body)) return 0;
            int npcRace = body.StatBase != null && body.StatBase.Length > StatRace ? body.StatBase[StatRace] : 0;
            int pcRace = (int)pc.Race;
            int race = npcRace >= 0 && npcRace < RaceReaction.GetLength(0) && pcRace >= 0 && pcRace < RaceReaction.GetLength(1)
                ? RaceReaction[npcRace, pcRace] : 0;
            return race + DerivedStats.ReactionModifier(pc);
        }

        /// <summary>The NPC's reaction toward the PC as everything reads it — engine <c>reaction_get</c>
        /// (<c>sub_4C0D00</c>, retail 0x4C0D00), in its order: 0 for a PC on the NPC's enemy list; else
        /// the stored figure, plus race and looks (<see cref="RaceAndLooks"/>), plus the PC's reputations
        /// with this NPC's origin and faction; then the PC's own <c>reaction</c> effects (smart clothes
        /// +20, a lunatic's −25 — retail passes the PC here, 0x4C0D89; arcanum-ce the NPC); and an NPC
        /// this PC mind-controls reads at least 50. Nothing of it is stored: it is worked out at every
        /// reading. It has no bounds (no clamp in 0x4C0D00, nor where the value is stored): over 100 is
        /// the "love" band of <c>reaction_translate</c>, below 0 the NPC is hostile enough for KOS and
        /// 200% prices. Who needs a figure of at most 100 — the price multiplier — caps it for itself.
        /// </summary>
        /// <param name="forAi">The AI's reading (<c>sub_4C0CE0</c>): race and looks together count for
        /// no less than −49, so that an ugly stranger of the wrong race is not attacked on sight by an
        /// NPC that starts at 50.</param>
        /// <param name="pcBody">The PC's object when the caller has it and <paramref name="pc"/> may be
        /// missing; else the character's own.</param>
        public static int EffectiveReaction(NpcCharacter npc, PlayerCharacter pc, bool forAi = false, WorldObject pcBody = null)
        {
            if (npc == null) return 50;
            WorldObject body = npc.Body;
            if (!pcBody) pcBody = pc?.Body;
            if (body && pcBody && IsOnEnemyList(body, pcBody)) return 0;
            int looks = RaceAndLooks(npc, pc);
            if (forAi && looks < AiFloor) looks = AiFloor;
            int reaction = StoredWithReputations(npc, pc?.Story) + looks;
            if (pc != null) reaction = pc.Effects.Adjust("reaction", reaction);
            if (reaction < 50 && body && pcBody && (body.SpellFlags & FollowerRules.MindControlled) != 0
                && IsMindControlledBy != null && IsMindControlledBy(body, pcBody))
                reaction = 50;
            return reaction;
        }

        /// <summary>The stored figure plus the reputation adjustment (<c>reputation_reaction_adj</c>) —
        /// the part of <see cref="EffectiveReaction"/> that needs no PC body.</summary>
        public static int StoredWithReputations(NpcCharacter npc, CharacterStory story)
        {
            if (npc == null) return 50;
            int reaction = npc.Reaction;
            if (npc.Body != null) reaction += ReactionAdj(story, npc.Body);
            return reaction;
        }

        /// <summary>
        /// The reputation an NPC brings up when greeting the PC — engine <c>reputation_pick</c>
        /// (0x4C1F80). A reputation is eligible when one of its effects matches the NPC's origin and
        /// faction (0 = any) and agrees with the NPC's current mood: a negative effect while the NPC is
        /// suspicious or worse, a positive one while it is courteous or better. One of the eligible
        /// reputations is picked at random; 0 = none (a neutral NPC never has one).
        /// <para>Follows retail, which returns the reputation number; arcanum-ce returns the position in
        /// the PC's list instead.</para>
        /// </summary>
        /// <param name="reaction">The NPC's effective reaction (<c>reaction_get</c>).</param>
        public static int PickGreeting(ReputationTable table, IEnumerable<int> reputations, int origin,
            int faction, int reaction, System.Random random)
        {
            if (table == null || reputations == null || random == null) return 0;
            // reaction_translate: love > 100 … neutral 41–60 … hatred ≤ 0.
            bool likes = reaction > 60;     // LOVE / AMIABLE / COURTEOUS
            bool dislikes = reaction <= 40; // SUSPICIOUS / DISLIKE / HATRED
            if (!likes && !dislikes) return 0;

            List<int> eligible = null;
            foreach (int num in reputations)
            {
                ReputationInfo info = table.Get(num);
                if (info == null) continue;
                foreach (ReputationEffect e in info.Effects)
                {
                    if ((e.Origin != 0 && e.Origin != origin) || (e.Faction != 0 && e.Faction != faction)) continue;
                    if ((e.ReactionAdj < 0 && dislikes) || (e.ReactionAdj > 0 && likes))
                    {
                        (eligible ??= new List<int>()).Add(num);
                        break; // one entry per reputation
                    }
                }
            }

            return eligible == null ? 0 : eligible[random.Next(eligible.Count)];
        }

        /// <summary>The greeting table for a speaker pair — <c>mes/game_rp_npc_&lt;npc&gt;2&lt;pc&gt;.mes</c>
        /// (reputation.c <c>off_5B69C0</c>); the key is the reputation number.</summary>
        public static string GreetingTable(bool npcMale, bool pcMale)
            => "mes/game_rp_npc_" + (npcMale ? "m" : "f") + "2" + (pcMale ? "m" : "f") + ".mes";

        /// <summary>A reputation's logbook name, or null.</summary>
        public static string Name(int reputation) => Names?.Get(reputation);
    }
}
