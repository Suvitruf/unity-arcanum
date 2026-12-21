using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private static void CaptureFollowerMembership(WorldObject body, out string leaderOid, out List<string> followerOids)
        {
            leaderOid = body ? body.LeaderOid ?? "" : null;
            followerOids = body && body.FollowerOids != null ? new List<string>(body.FollowerOids) : null;
        }

        private static void RestoreFollowerMembership(WorldObject body, string leaderOid, List<string> followerOids)
        {
            if (!body) return;
            if (leaderOid != null) body.LeaderOid = leaderOid.Length == 0 ? null : leaderOid;
            if (followerOids != null) body.FollowerOids = new List<string>(followerOids);
        }

        /// <summary>object_list_followers (object.c:3618): direct members in authored/recruitment order.
        /// The leader's array, not a surviving NPC_LEADER pointer, determines membership.</summary>
        private IEnumerable<WorldObject> DirectFollowersOf(WorldObject leader)
        {
            if (!leader || (leader.Type != ObjectType.Pc && leader.Type != ObjectType.Npc)) yield break;
            if (leader.FollowerOids != null)
            {
                foreach (string oid in leader.FollowerOids)
                {
                    WorldObject follower = FindSpellObject(oid);
                    if (follower) yield return follower;
                }
                yield break;
            }

            // Legacy saves predate the ordered list. Reconstruct only their currently active direct
            // relationships; never treat a waiting NPC's retained leader pointer as party membership.
            foreach (WorldObject follower in FollowerWorldObjects())
                if (follower.Type == ObjectType.Npc && (follower.NpcFlags & WorldObject.OnfAiWaitHere) == 0
                    && FindNpcLeader(follower) == leader) yield return follower;
        }

        // critter_follower_prev/next walk a single leader's ordered list, wrapping at either end.
        internal Critter AdjacentFollower(Critter subject, bool next)
        {
            if (subject == null || !subject.Body || !_playerObject || FindNpcLeader(subject.Body) != _playerObject)
                return null;
            WorldObject first = null, previous = null;
            bool found = false;
            foreach (WorldObject follower in DirectFollowersOf(_playerObject))
            {
                if (!follower || FindNpcLeader(follower) != _playerObject) continue;
                if (!first) first = follower;
                if (found && next) return follower.EnsureCritter();
                if (follower == subject.Body)
                {
                    if (!next && previous) return previous.EnsureCritter();
                    found = true;
                }
                previous = follower;
            }
            WorldObject other = next ? first : previous;
            return found && other && other != subject.Body ? other.EnsureCritter() : null;
        }

        private IEnumerable<WorldObject> AllFollowersOf(WorldObject leader)
            => FollowerRules.AllFollowers(leader, DirectFollowersOf);

        /// <summary>ai_should_flee (ai.c:1853) and the extraordinary-charisma veto on entering flight.</summary>
        public bool ShouldFlee(WorldObject actor, WorldObject target)
        {
            if (!actor || !target || actor.Type != ObjectType.Npc
                || ((uint)actor.CritterFlags & AiKos.OcfNoFlee) != 0
                || (actor.SpellFlags & FollowerRules.MindControlled) != 0) return false;
            AiParams parameters = AiParamsFor(actor);
            if (parameters == AiParamsTable.DefaultRow) return false;
            Critter actorCritter = actor.EnsureCritter();
            Critter targetCritter = target.EnsureCritter();
            if (targetCritter == null || targetCritter.Stats.MaxHp <= 0 || actorCritter.Stats.MaxHp <= 0) return false;
            if (100 * targetCritter.Stats.Hp / targetCritter.Stats.MaxHp < parameters.NeverFleeBelowTargetHpPercent) return false;

            WorldObject leader = FindNpcLeader(actor);
            if (leader && leader.EnsureCritter() is Critter leaderCritter && leaderCritter.Stats.Effective(Stat.Charisma) >= 20) return false;
            if (100 * actorCritter.Stats.Hp / actorCritter.Stats.MaxHp <= parameters.FleeHpPercent) return true;

            (int actorCount, int actorLevel) = CombatPartySizeAndLevel(actor, leader);
            (int targetCount, int targetLevel) = CombatPartySizeAndLevel(target, FindNpcLeader(target));
            return targetCount - actorCount >= parameters.FleePartySizeDifference
                || targetLevel - actorLevel >= parameters.FleePartyLevelDifference;
        }

        private (int count, int level) CombatPartySizeAndLevel(WorldObject body, WorldObject leader)
        {
            if (body.Type != ObjectType.Pc && (!leader || leader.EnsureCritter() == null)) return (1, body.Critter.Level);
            WorldObject head = leader ? leader : body;
            // The local party already tracks the PC and every active descendant, including summons.
            int count = 0, level = 0;
            if (head == _playerObject && _party != null)
            {
                foreach (Critter member in _party.Members)
                {
                    count++;
                    level += member.Level;
                }
            }
            else
            {
                count = 1;
                level = head.EnsureCritter().Level;
                foreach (WorldObject follower in AllFollowersOf(head))
                {
                    count++;
                    level += follower.EnsureCritter().Level;
                }
            }
            return (count, level);
        }

        private IEnumerable<WorldObject> FollowerWorldObjects()
        {
            var seen = new HashSet<WorldObject>();
            foreach (WorldObject obj in SpellWorldObjects()) if (obj && seen.Add(obj)) yield return obj;
            foreach (WorldObject obj in _permanentSpellObjects) if (obj && seen.Add(obj)) yield return obj;
            foreach (WorldObject obj in _pinnedSpellObjects) if (obj && seen.Add(obj)) yield return obj;
            if (Casting.Maintenance != null)
                foreach (MaintainedSpell run in Casting.Maintenance.Active)
                    foreach (WorldObject obj in run.SummonedObjects) if (obj && seen.Add(obj)) yield return obj;
        }

        /// <summary>SCT_OBJ_HAS_BAD_ASSOCIATES, critter.c:1950.</summary>
        public bool HasBadAssociates(object obj)
            => FollowerRules.HasBadAssociates(obj as WorldObject, FindNpcLeader, DirectFollowersOf);

        /// <summary>SCT_OBJ_HAS_MAX_FOLLOWERS, script.c:971; only direct non-forced followers count.</summary>
        public bool HasMaximumFollowers(object obj)
            => FollowerRules.HasMaximumFollowers(obj as WorldObject, DirectFollowersOf(obj as WorldObject));

        // critter_notify_killed removes direct membership but retains the old leader for resurrection.
        private void DetachDeadFollower(WorldObject body)
        {
            WorldObject leader = FindNpcLeader(body);
            if (!leader) return;
            DisbandCritter(body, force: true);
            body.LeaderOid = leader.Oid;
        }

        // combat_heal attempts an ordinary rejoin, including today's capacity and admission checks.
        private void RestoreRevivedFollower(WorldObject body)
        {
            WorldObject leader = FindNpcLeader(body);
            if (leader && body.EnsureCritter() is NpcCharacter npc && !FollowCritter(npc, leader, force: false))
                body.LeaderOid = null;
        }
    }
}
