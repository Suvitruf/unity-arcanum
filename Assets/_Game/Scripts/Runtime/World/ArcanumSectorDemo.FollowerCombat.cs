using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine.Pool;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private readonly List<FollowerController> _boundCombatFollowers = new List<FollowerController>();

        internal void RegisterCombatFollower(FollowerController follower, bool active)
        {
            if (!active) _boundCombatFollowers.Remove(follower);
            else if (!_boundCombatFollowers.Contains(follower)) _boundCombatFollowers.Add(follower);
        }

        // ai_attack forwards the opponent to the direct followers on each side before notifying witnesses.
        internal void NotifyFollowerCombatFocus(WorldObject attacker, WorldObject victim)
        {
            if (!attacker || !victim || attacker == victim || victim.IsDead || victim.Off || victim.Invulnerable
                || (victim.ObjectFlags & 0x100) != 0 || (victim.CritterFlags2 & 0x200) != 0 || victim.NameIndex == 6719) return;
            if (attacker.Type != ObjectType.Npc && attacker.Type != ObjectType.Pc) return;
            if (victim.Type != ObjectType.Npc && victim.Type != ObjectType.Pc)
            {
                if (ObjectBreakage.CanFocusObstacle(victim)) NotifyDirectCombatFollowers(attacker, victim, attacking: true);
                return;
            }
            NotifyDirectCombatFollowers(attacker, victim, attacking: true);
            if (attacker && victim) NotifyDirectCombatFollowers(victim, attacker, attacking: false);
        }

        private void NotifyDirectCombatFollowers(WorldObject leader, WorldObject opponent, bool attacking)
        {
            if (_boundCombatFollowers.Count == 0) return;
            using (ListPool<FollowerController>.Get(out List<FollowerController> followers))
            {
                if (leader.FollowerOids != null)
                {
                    foreach (string oid in leader.FollowerOids)
                    {
                        WorldObject follower = FindSpellObject(oid);
                        if (follower && follower.TryGetComponent(out FollowerController controller)
                            && controller.enabled && controller.Leader == leader) followers.Add(controller);
                    }
                }
                else
                {
                    // Legacy saves predate the ordered follower array. Only active follow goals can assist.
                    foreach (FollowerController follower in _boundCombatFollowers)
                        if (follower && follower.enabled && follower.Leader == leader) followers.Add(follower);
                }

                // ENTER_COMBAT can disband, destroy or recruit another follower during the notification.
                foreach (FollowerController follower in followers)
                {
                    if (!leader || !opponent || opponent.IsDead) break;
                    if (!follower || !follower.enabled || follower.Leader != leader) continue;
                    WorldObject actor = follower.Body;
                    if (!actor || actor == opponent || actor.IsDead) continue;
                    int objection = FollowerAttackObjection(actor, leader, opponent);
                    if (objection == 0) follower.ConsiderCombatTarget(opponent);
                    else if (attacking && (opponent.CritterFlags & CombatScriptCallbacks.CombatModeFlag) == 0)
                    {
                        FloatFollowerLine(actor, objection, listener: leader); // sub_4A9C00: said if it is active
                        if (leader.Type == ObjectType.Pc) AdjustReaction(actor, leader, -5);
                    }
                }
            }
        }

        // ai_check_upset_attacking in order, returning the corresponding dialog_copy_npc_upset_attacking_msg range.
        internal int FollowerAttackObjection(WorldObject actor, WorldObject leader, WorldObject opponent)
        {
            if (opponent.Type != ObjectType.Pc && opponent.Type != ObjectType.Npc) return 0;
            if ((actor.SpellFlags & FollowerRules.MindControlled) != 0)
            {
                WorldObject controller = MindControllerOf(actor);
                if (controller ? controller == leader : FollowerRules.PcLeader(actor, FindNpcLeader)) return 0;
            }
            if (FindNpcLeader(opponent) == leader) return 4800;
            if (leader && GetStat(actor, 19) > 0 && GetStat(opponent, 19) >= AiParamsFor(actor).Values[12]) return 4900;
            if (AiKos.OriginSame(actor, opponent)) return 5000;
            if (AiKos.FactionSame(actor, opponent, this)) return 5100;
            return 0;
        }
    }
}
