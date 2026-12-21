using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const uint TargetLock = WorldObject.Ocf2TargetLock;
        private const int CombatDecoyName = 6719;
        private const int FocusRadius = 20;
        private const int MaxFocusCandidates = 50;
        private readonly List<Critter> _focusCandidates = new List<Critter>(MaxFocusCandidates);
        private readonly int[] _focusScores = new int[MaxFocusCandidates];
        private bool _findingTarget;

        // Leader pointers and membership are assigned when a critter is loaded or recruited.
        internal WorldObject FocusLeader(WorldObject obj)
            => !obj || obj.Type != ObjectType.Npc ? null
                : !string.IsNullOrEmpty(obj.LeaderOid) ? FindSpellObject(obj.LeaderOid) : obj.IsFollower ? _playerObject : null;

        internal WorldObject CombatPcLeader(WorldObject obj)
        {
            WorldObject direct = FocusLeader(obj);
            if (!direct || direct.Type == ObjectType.Pc) return direct;
            return FollowerRules.PcLeader(direct, FocusLeader);
        }

        internal bool IsCombatDecoy(WorldObject actor, WorldObject target)
            => target && !target.IsDead && target.NameIndex == CombatDecoyName && actor.EnsureCritter().Stats.Effective(Stat.Intelligence) < 5;

        internal void RememberCombatFocus(WorldObject actor, WorldObject target)
        {
            // sub_4AABE0 (ai.c:1700-1708, retail 0x4AAE69): an NPC that takes a PLAYER for its combat focus
            // thinks no more of it from then on than the figure at which its kind attacks on sight
            // (ai_params value 10) — struck or not. It is what keeps it hostile once the fight has lapsed,
            // until it stands down (EndNpcHostility lifts the figure back to 50).
            if (actor && target && actor.Type == ObjectType.Npc && target.Type == ObjectType.Pc)
            {
                int shown = ReactionForAi(actor, target);
                int floor = AiParamsFor(actor).KosReactionBelow;
                if (shown > floor) AdjustReaction(actor, target, floor - shown);
            }

            (actor.CombatMemory ??= new NpcCombatMemory()).Focus = SpellObjectIdentity(target);
        }

        // ai_attack records the victim's last attacker and each NPC's opposing team. Witnesses
        // joining an encounter get a combat focus, but were never themselves hit.
        internal void RememberAttack(WorldObject attacker, WorldObject victim, bool accidental)
        {
            if (victim.Type != ObjectType.Npc || (attacker.Type != ObjectType.Pc && attacker.Type != ObjectType.Npc)) return;
            if (!accidental || !AiKos.FactionSame(attacker, victim, this))
                (victim.CombatMemory ??= new NpcCombatMemory()).LastAttacker = SpellObjectIdentity(attacker);
            RememberOpponents(victim, attacker);
            if (attacker.Type == ObjectType.Npc) RememberOpponents(attacker, victim);
        }

        private void RememberOpponents(WorldObject actor, WorldObject opponent)
        {
            WorldObject leader = opponent.Type == ObjectType.Pc ? opponent : CombatPcLeader(opponent);
            if (leader && leader == CombatPcLeader(actor)) return;
            NpcCombatMemory memory = actor.CombatMemory ??= new NpcCombatMemory();
            memory.Remember(SpellObjectIdentity(leader ? leader : opponent));
            if (leader)
                foreach (WorldObject member in AllFollowersOf(leader)) memory.Remember(SpellObjectIdentity(member));
        }

        // ai.c:795: retain focus, search nearby, recheck last attacker, then rotate through the stored list.
        internal WorldObject SelectCombatFocus(WorldObject actor)
        {
            NpcCombatMemory memory = actor.CombatMemory;
            WorldObject focus = FindSpellObject(memory?.Focus);
            if (ValidCombatFocus(actor, focus)) return focus;
            if (!actor || actor.IsDead) return null;
            actor.CritterFlags2 &= ~TargetLock;
            WorldObject seen = FindNearbyEnemy(actor);
            if (seen || !actor || actor.IsDead) return seen;
            WorldObject last = FindSpellObject(actor.CombatMemory?.LastAttacker);
            if (ValidCombatFocus(actor, last)) return last;
            memory = actor.CombatMemory;
            List<string> enemies = memory?.Enemies;
            if (enemies == null) return null;
            RemoveRememberedEnemy(memory, null);
            if (enemies.Count == 0) return null;
            int start = Random.Range(0, enemies.Count);
            for (int i = 0; i < enemies.Count; i++)
            {
                WorldObject enemy = FindSpellObject(enemies[(start + i) % enemies.Count]);
                if (ValidCombatFocus(actor, enemy)) return enemy;
            }
            return null;
        }

        internal bool ValidCombatFocus(WorldObject actor, WorldObject target)
        {
            if (!actor || !target || target == actor || target.Off || target.Invulnerable || (target.ObjectFlags & 0x400103u) != 0) return false;
            WorldObject leader = FocusLeader(actor);
            Vector2Int tile = LiveTileOf(target);
            if (CombatGeometry.TileDistance(LiveTileOf(actor), tile) > FocusRadius
                || (leader && CombatGeometry.TileDistance(LiveTileOf(leader), tile) > FocusRadius)) return false;
            if (target.Type != ObjectType.Pc && target.Type != ObjectType.Npc)
                return target.Type != ObjectType.Wall && !ObjectBreakage.IsBusted(target);
            if (target.IsDead || target == leader || (target.SpellFlags & 0x10000) != 0) return false;
            WorldObject targetLeader = FocusLeader(target);
            if (targetLeader && (targetLeader == actor || targetLeader == leader)) return false;
            if ((target.SpellFlags & 1) != 0 && (actor.SpellFlags & 0x200) == 0
                && ((target.ObjectFlags & 0x200u) != 0 || target.Type == ObjectType.Pc && !RevealedByCombat(target))) return false;
            if (target.NameIndex == CombatDecoyName && !IsCombatDecoy(actor, target)) return false;
            Critter critter = target.EnsureCritter();
            if (CombatStats.IsUnconscious(critter))
            {
                if ((actor.CritterFlags & 0x10000000) != 0) return false;
                WorldObject other = FindNearbyEnemy(actor);
                if (other && other != target) return false;
            }
            return (target.CritterFlags & 1) == 0 || critter.Skills.BasicTraining(BasicSkill.Prowling) < SkillTraining.Master
                || AiKos.CanSee(actor, target, this);
        }

        private bool RevealedByCombat(WorldObject pc)
        {
            if ((pc.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0 || IsWeaponActionPending(pc)) return true;
            if (Casting.Maintenance != null)
                foreach (MaintainedSpell run in Casting.Maintenance.Active)
                    if (run.PendingBegin && run.Caster?.Body == pc) return true;
            return false;
        }

        private bool Notices(WorldObject actor, WorldObject target)
            => AiKos.Perceives(actor, target, this, (target.CritterFlags & 1) != 0 ? 2 : 8);

        private bool ProtectsCombatant(WorldObject actor, WorldObject target)
            => target == actor || FocusLeader(actor) == target || (actor.SpellFlags & FollowerRules.MindControlled) == 0
                && (AiKos.FactionSame(actor, target, this) || actor.SocialClass == AiKos.SocialClassGuard && AiKos.OriginSame(actor, target));

        private bool DefendsAgainst(WorldObject actor, WorldObject friend, WorldObject threat)
            => (ProtectsCombatant(actor, friend) || actor.SocialClass == AiKos.SocialClassGuard && AiKos.IsMonstrous(threat) && !FocusLeader(threat))
                && FollowerAttackObjection(actor, FocusLeader(actor), threat) == 0;

        internal KosReason GuardKos(WorldObject actor, WorldObject target)
        {
            if (target.Type != ObjectType.Npc || (target.NpcFlags & CombatScriptCallbacks.FightingFlag) == 0
                || (target.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0) return KosReason.No;
            WorldObject victim = FindSpellObject(target.CombatMemory?.Focus);
            return victim && DefendsAgainst(actor, victim, target) ? KosReason.Guard : KosReason.No;
        }

        private WorldObject FindNearbyEnemy(WorldObject actor)
        {
            if (_findingTarget || _worldState == null || actor.Invulnerable || (actor.CritterFlags2 & 0x200u) != 0
                || actor.NameIndex == CombatDecoyName) return null;
            _findingTarget = true;
            try
            {
                Vector2Int here = LiveTileOf(actor);
                int range = Mathf.Clamp(actor.EnsureCritter().Stats.Effective(Stat.Perception), 1, 10);
                _worldState.CollectTurnActors(here, range, _focusCandidates, MaxFocusCandidates);
                // Retail's stable sort preserves object_list_rect order for equal distances.
                for (int i = 0; i < _focusCandidates.Count; i++)
                {
                    Critter critter = _focusCandidates[i];
                    int score = IsCombatDecoy(actor, critter.Body) ? 0 : CombatGeometry.TileDistance(here, LiveTileOf(critter.Body));
                    if (CombatStats.IsUnconscious(critter)) score += 1000;
                    int at = i;
                    for (; at > 0 && _focusScores[at - 1] > score; at--)
                    {
                        _focusScores[at] = _focusScores[at - 1];
                        _focusCandidates[at] = _focusCandidates[at - 1];
                    }
                    _focusScores[at] = score;
                    _focusCandidates[at] = critter;
                }

                WorldObject concealedPc = null;
                foreach (Critter critter in _focusCandidates)
                {
                    WorldObject witness = critter.Body;
                    if (!actor || actor.IsDead) return null;
                    if (!witness || witness.Off) continue;
                    if (Notices(actor, witness))
                    {
                        if (witness.Type == ObjectType.Pc && (witness.CritterFlags & 1) != 0) concealedPc = witness;
                        if (AiKos.Check(actor, witness, this) != KosReason.No) return witness;
                        if (!actor || actor.IsDead) return null;
                        if (!witness || witness.Off) continue;
                        if (witness.Type == ObjectType.Npc)
                        {
                            bool panicked = (witness.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0;
                            WorldObject threat = FindSpellObject(panicked ? witness.FleeingFromOid :
                                (witness.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0 ? witness.CombatMemory?.Focus : null);
                            if (ValidCombatFocus(actor, threat) && DefendsAgainst(actor, witness, threat) && Notices(actor, threat))
                                return threat;
                        }
                    }
                    if (witness.IsDead && witness.Type == ObjectType.Npc && ProtectsCombatant(actor, witness))
                    {
                        WorldObject killer = FindSpellObject(witness.CombatMemory?.Focus);
                        if (ValidCombatFocus(actor, killer) && Notices(actor, killer)) return killer;
                    }
                }
                if (concealedPc)
                {
                    Vector2Int delta = LiveTileOf(concealedPc) - here;
                    SetRotation(actor, IsoProjection.DirNearest(delta.x, delta.y));
                }
                return null;
            }
            finally { _focusCandidates.Clear(); _findingTarget = false; }
        }

        private void RemoveRememberedEnemy(NpcCombatMemory memory, string oid)
        {
            List<string> enemies = memory?.Enemies;
            if (enemies == null) return;
            for (int i = 0; i < enemies.Count;)
            {
                WorldObject enemy = FindSpellObject(enemies[i]);
                if (!enemy || (enemy.ObjectFlags & 1u) != 0 || enemies[i] == oid) memory.RemoveAt(i);
                else i++;
            }
        }

        private void QueueStoredCombatFocus(WorldObject actor)
        {
            if (_worldDeltas != null && actor.CombatMemory?.Focus != null && !actor.IsDead
                && (actor.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0 && !_worldDeltas.PendingHostile.Contains(actor))
                _worldDeltas.PendingHostile.Add(actor);
        }

        private void RestoreNpcCombatFocus(WorldObject actor)
        {
            // Older Unity saves stored only "hostile to player".
            WorldObject enemy = actor.CombatMemory == null ? _playerObject : SelectCombatFocus(actor);
            if (!actor || actor.IsDead) return;
            if (!enemy)
            {
                CombatScriptCallbacks.SetFighting(actor, null, false);
                if (actor) CombatScriptCallbacks.LeaveNpcCombatMode(actor);
                return;
            }
            EngageNpc(actor, enemy);
            if (enemy) Combat.Join(enemy.EnsureCritter());
            if (LocalCritter != null) Combat.Join(LocalCritter);
        }

        internal void EndNpcHostility(WorldObject actor, WorldObject opponent)
        {
            NpcCombatMemory memory = actor.CombatMemory;
            if (memory != null) { memory.Focus = null; memory.LastAttacker = null; }
            WorldObject leader = CombatPcLeader(opponent);
            WorldObject head = leader ? leader : opponent;
            RemoveRememberedEnemy(memory, head.Oid);
            if (head.Type == ObjectType.Pc)
            {
                int reaction = GetReaction(actor, head);
                if (reaction < 50) AdjustReaction(actor, head, 50 - reaction);
            }
            if (actor.TryGetComponent(out NpcCombatant brain) && brain.enabled)
            {
                brain.StopFighting();
                if (brain && !brain.CurrentTarget) { brain.enabled = false; Destroy(brain); }
            }
            else
            {
                CombatScriptCallbacks.SetFighting(actor, null, false);
                if (actor) CombatScriptCallbacks.LeaveNpcCombatMode(actor);
            }
            if (!actor) return;
            if ((actor.NpcFlags & CombatScriptCallbacks.FightingFlag) == 0) ReleaseCombatant(actor);
            foreach (WorldObject member in AllFollowersOf(head))
            {
                NpcCombatMemory other = member.CombatMemory;
                if (other != null)
                {
                    if (other.Focus == actor.Oid) other.Focus = null;
                    if (other.LastAttacker == actor.Oid) other.LastAttacker = null;
                    RemoveRememberedEnemy(other, actor.Oid);
                }
                RemoveRememberedEnemy(memory, member.Oid);
            }
        }

        private void SetCorpseFocus(WorldObject corpse, WorldObject killer)
        {
            if (corpse.Type != ObjectType.Npc) return;
            var memory = corpse.CombatMemory ??= new NpcCombatMemory();
            memory.Focus = SpellObjectIdentity(killer);
            memory.WipeAtMs = killer ? (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L) + 600000L : 0L;
        }

        internal void CheckCorpseFocus(WorldObject corpse, long now)
        {
            NpcCombatMemory memory = corpse.CombatMemory;
            if (memory == null || memory.WipeAtMs == 0 || now < memory.WipeAtMs) return;
            memory.WipeAtMs = 0;
            WorldObject killer = FindSpellObject(memory.Focus);
            if (!killer) return;
            if (CombatGeometry.TileDistance(LiveTileOf(corpse), LiveTileOf(killer)) >= 30) memory.Focus = null;
            else memory.WipeAtMs = now + 600000L;
        }
    }
}
