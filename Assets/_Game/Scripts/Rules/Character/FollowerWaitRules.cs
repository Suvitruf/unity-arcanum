using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>Native ai_npc_wait / NPC_WAIT_HERE event rules (ai.c:1456–1557).</summary>
    public static class FollowerWaitRules
    {
        private static readonly long[] DelaysMs = { 0, 900000, 7200000, 86400000, 604800000, 2592000000 };

        public static bool Begin(WorldObject npc, Critter leader, long nowMs)
        {
            if (!npc || npc.Type != ObjectType.Npc || (npc.NpcFlags & WorldObject.OnfAiWaitHere) != 0) return false;
            npc.LeaderOid = leader?.Body ? leader.Body.Oid : null;
            npc.NpcFlags |= WorldObject.OnfAiWaitHere;
            npc.WaitUntilMs = -1;
            if ((npc.SpellFlags & 0x08000000u) != 0 || (leader != null && leader.Stats.Effective(Stat.Charisma) >= 20)) return true;
            int patience = npc.NpcWait;
            if (leader != null && leader.Skills.BasicTraining(BasicSkill.Persuasion) != SkillTraining.None) patience++;
            if (patience >= 0 && patience < DelaysMs.Length) npc.WaitUntilMs = nowMs + DelaysMs[patience];
            return true;
        }

        public static bool Expire(WorldObject npc, Critter leader, long nowMs)
        {
            if (!npc || npc.WaitUntilMs < 0 || nowMs < npc.WaitUntilMs) return false;
            if (!string.IsNullOrEmpty(npc.LeaderOid) && leader == null) return false; // destination not loaded yet
            npc.WaitUntilMs = -1;
            if (leader == null) return false; // native event has no consequence after leader is cleared
            npc.NpcFlags = (npc.NpcFlags & ~WorldObject.OnfAiWaitHere) | WorldObject.OnfJilted;
            if (npc.EnsureCritter() is NpcCharacter character && leader is PlayerCharacter)
            {
                int change = 2 * (leader.Stats.Effective(Stat.Charisma) - RaceCaps.MaxStat(leader.Race, Stat.Charisma));
                // reaction_adj ignores a negative adjustment for the extraordinary-charisma leader.
                if (change >= 0 || leader.Stats.Effective(Stat.Charisma) < 20)
                    character.Reaction += leader.Effects.Adjust(change < 0 ? "badreactionadj" : "goodreactionadj", change);
            }
            npc.LeaderOid = null;
            return true;
        }
    }
}
