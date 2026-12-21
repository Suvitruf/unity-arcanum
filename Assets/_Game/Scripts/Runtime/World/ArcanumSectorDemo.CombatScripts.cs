using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private Critter _ambientTurn;
        private ScriptedMoveController _ambientMove;
        private ScriptedSkillController _ambientSkill;
        private bool _ambientDecided;

        private void CollectTurnActors(List<Critter> actors)
        {
            if (!_playerObject || _worldState == null || LocalCritter == null) return;
            _worldState.TrackPlayerSector(_playerObject, PlayerTile);
            int radius = System.Math.Max(10, LocalCritter.Stats.Effective(Stat.Perception) / 2 + 5);
            _worldState.CollectTurnActors(PlayerTile, radius, actors);
        }

        private void CompletedCombatRound()
        {
            if (_timeOfDay) _timeOfDay.Calendar.Advance(1000); // combat_turn_based_end_turn, one game second
            if (_sim) _sim.StepCombatRound();
        }

        private static bool HasCombatController(WorldObject body)
            => (body.TryGetComponent(out NpcCombatant enemy) && enemy.isActiveAndEnabled)
                || (body.TryGetComponent(out FollowerController follower) && follower.isActiveAndEnabled);

        private void OnTurnStarted(Critter actor)
        {
            _ambientTurn = null;
            _ambientMove = null;
            _ambientSkill = null;
            _ambientDecided = false;
            if (!actor.Body || actor.Body == _playerObject || HasCombatController(actor.Body)) return;
            _ambientTurn = actor;
        }

        // Ordinary townspeople participate in the round too. Their HEARTBEAT can start an animation
        // goal, attach a combat controller or remove them; an empty decision ends their subturn.
        private void UpdateAmbientTurn()
        {
            Critter actor = _ambientTurn;
            if (actor == null || Combat.Current != actor) return;
            if (!_ambientDecided)
            {
                _ambientDecided = true;
                if (actor.Body && ProcessCombatAiDecision(actor.Body) && actor.Body && Combat.Current == actor)
                {
                    if ((actor.Body.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0)
                        UpdateIdleFlight(actor.Body);
                    else ConsiderKos(actor.Body, PlayerTile);
                    if (!actor.Body || Combat.Current != actor) return;
                    if (HasCombatController(actor.Body)) { _ambientTurn = null; return; }
                    actor.Body.TryGetComponent(out _ambientMove);
                    actor.Body.TryGetComponent(out _ambientSkill);
                }
            }
            if ((_ambientMove && _ambientMove.isActiveAndEnabled) || (_ambientSkill && _ambientSkill.Busy)) return;
            if (Combat.Current == actor) Combat.EndTurn();
        }

        public void WireCombatScriptCallbacks()
        {
            Combat.LocalPlayer = () => LocalCritter;
            Combat.CollectNearby = CollectTurnActors;
            Combat.HasPlayerLeader = body => !string.IsNullOrEmpty(body.LeaderOid) && FollowerRules.PcLeader(body, FindNpcLeader);
            Combat.RoundElapsed = CompletedCombatRound;
            Combat.TurnStarted -= OnTurnStarted;
            Combat.TurnStarted += OnTurnStarted;
            CombatScriptCallbacks.Execute = RunAttachedScript;
            CombatScriptCallbacks.ProcessAi = ProcessCombatAiCycle;
            CombatScriptCallbacks.IsLocalPlayer = IsLocalCombatPlayer;
            CombatScriptCallbacks.WeaponHitVisual = PlayWeaponHitVisual;
            CombatScriptCallbacks.ItemHit = NotifySpellHit;
            CombatScriptCallbacks.EquipmentEvent = NotifyWornItems;
            CombatScriptCallbacks.NearDeath = SayNearDeath;
            CombatScriptCallbacks.PcCritical = TauntPcCritical;
            CombatScriptCallbacks.StartedFleeing = CryOutFleeing;
        }

        public void ClearCombatScriptCallbacks()
        {
            Combat.TurnStarted -= OnTurnStarted;
            if (CombatScriptCallbacks.Execute == RunAttachedScript) CombatScriptCallbacks.Execute = null;
            if (CombatScriptCallbacks.ProcessAi == ProcessCombatAiCycle) CombatScriptCallbacks.ProcessAi = null;
            if (CombatScriptCallbacks.IsLocalPlayer == IsLocalCombatPlayer) CombatScriptCallbacks.IsLocalPlayer = null;
            if (CombatScriptCallbacks.WeaponHitVisual == PlayWeaponHitVisual) CombatScriptCallbacks.WeaponHitVisual = null;
            if (CombatScriptCallbacks.ItemHit == NotifySpellHit) CombatScriptCallbacks.ItemHit = null;
            if (CombatScriptCallbacks.EquipmentEvent == NotifyWornItems) CombatScriptCallbacks.EquipmentEvent = null;
            if (CombatScriptCallbacks.NearDeath == SayNearDeath) CombatScriptCallbacks.NearDeath = null;
            if (CombatScriptCallbacks.PcCritical == TauntPcCritical) CombatScriptCallbacks.PcCritical = null;
            if (CombatScriptCallbacks.StartedFleeing == CryOutFleeing) CombatScriptCallbacks.StartedFleeing = null;
        }

        private const int NearDeathRange = 5500;    // dialog_copy_npc_near_death_msg
        private const int CriticalHitRange = 2400;  // ai_npc_witness_pc_critical type 0
        private const int CriticalMissRange = 2500; // ai_npc_witness_pc_critical type 1
        private const int FleeingRange = 3000;      // dialog_copy_npc_fleeing_msg

        // combat.c:1774 — a critter with a PC leader (at any depth) whose health has just dropped under a
        // fifth says so. Only being able to speak matters: a killing blow leaves nobody to say it.
        private void SayNearDeath(WorldObject body)
        {
            if (body && body.Type == ObjectType.Npc && FollowerRules.PcLeader(body, FindNpcLeader))
                FloatFollowerLine(body, NearDeathRange, mustBeActive: false);
        }

        // combat_process_taunts (0x4B6B90) + ai_npc_witness_pc_critical (0x4AE9E0): with the Combat Taunts
        // option, a PC's critical hit or critical miss on anyone outside its own party is commented on —
        // half the time, by one direct follower picked at random (forced ones included), and only if
        // the one picked is in a state to act. There is no second pick.
        private void TauntPcCritical(WorldObject attacker, WorldObject target, bool isMiss)
        {
            if (!Gameplay.CombatTaunts || attacker != _playerObject || !target) return;
            if (FollowerRules.PcLeader(target, FindNpcLeader) == attacker) return;
            if (UnityEngine.Random.Range(1, 3) == 1) return;
            var followers = new List<WorldObject>(DirectFollowersOf(attacker));
            if (followers.Count == 0) return;
            FloatFollowerLine(followers[UnityEngine.Random.Range(0, followers.Count)], isMiss ? CriticalMissRange : CriticalHitRange);
        }

        // sub_4AABE0 (ai.c:1661): an NPC that starts to flee cries out, if it is in a state to act.
        private void CryOutFleeing(WorldObject npc, WorldObject danger)
            => FloatFollowerLine(npc, FleeingRange, listener: danger ? danger : _playerObject);

        private bool IsLocalCombatPlayer(WorldObject actor) => actor == _playerObject;

        /// <summary>The script portion of ai_process. Called by native heartbeat/decision boundaries,
        /// surviving damage, and misses; it is deliberately independent of the render-frame loop.</summary>
        public void ProcessCombatAiCycle(WorldObject actor) => ProcessCombatAiCycle(actor, false);

        private void ProcessCombatAiCycle(WorldObject actor, bool allowHealing)
        {
            if (!actor || actor.Type != ObjectType.Npc || (_playerObject && _playerObject.Off)) return;
            if ((actor.NpcFlags & WorldObject.OnfDemaintainSpells) != 0)
            {
                WorldObject leader = FindNpcLeader(actor);
                if (!leader || leader.IsDead || (leader.CritterFlags & CombatScriptCallbacks.CombatModeFlag) == 0)
                {
                    actor.NpcFlags &= ~WorldObject.OnfDemaintainSpells;
                    Character.Casting.Maintenance?.EndAll(actor.Critter);
                }
            }
            NpcCombatant hostile = actor.ActiveCombatant;
            FollowerController follower = hostile ? null : actor.FollowerMovement;
            WorldObject dangerSource = hostile ? hostile.CurrentTarget : follower ? follower.CurrentTarget : null;
            // The heartbeat handles idle requests. A combat goal refreshes its cached weapon itself.
            if (allowHealing && !hostile && !dangerSource && (actor.NpcFlags & (CheckWield | CheckWeapon)) != 0
                && !actor.Off && (actor.ObjectFlags & 0x100u) == 0 && !IsAsleep(actor) && !IsGenerator(actor)
                && CombatStats.CanAct(actor.EnsureCritter()))
            {
                CheckNpcWield(actor, null);
                if (!actor || actor.IsDead || actor.Off || (actor.ObjectFlags & 1u) != 0) return;
            }
            CombatScriptCallbacks.AiCycle(actor, dangerSource,
                Combat.TurnBasedActive);
            if (hostile && hostile.enabled && actor && !actor.IsDead) hostile.CheckMoraleAfterDamage();
            if (!allowHealing || dangerSource || !actor || actor.IsDead || actor.Off || IsAsleep(actor)
                || IsNpcPickupPending(actor) || !Combat.IsTurn(actor.Critter)) return;
            if (CanOfferHealing(actor) && CombatStats.CanAct(actor.EnsureCritter())
                && ChoosePatient(actor.Critter, false, out NpcMagicAction healing))
                PerformNpcMagic(actor.Critter, healing);
            else TryIdlePickup(actor, RandomBetween(1, 100));
        }

        /// <summary>combat.c:3024: each turn-based AI decision first runs HEARTBEAT; skipping its
        /// default cancels that decision. START_COMBAT itself never vetoes the native AI.</summary>
        public bool ProcessCombatAiDecision(WorldObject actor)
        {
            if (!actor || !RunAttachedScript(actor, actor, Sap.Heartbeat)) return false;
            ProcessCombatAiCycle(actor);
            return actor && !actor.IsDead;
        }

        private void EngageNpc(WorldObject npc, WorldObject attacker)
        {
            if (npc.IsFollower && npc.TryGetComponent(out FollowerController follower))
                follower.ConsiderCombatTarget(attacker, hitByLeader: attacker.Type == ObjectType.Pc && FindNpcLeader(npc) == attacker);
            else if (npc.TryGetComponent(out NpcCombatant brain) && brain.isActiveAndEnabled)
                brain.SetTarget(attacker);
            else
            {
                npc.transform.SetParent(transform, true);
                if (!brain) brain = npc.gameObject.AddComponent<NpcCombatant>();
                brain.enabled = true;
                brain.Init(this, PixelsPerUnit, attacker);
            }
            if (!npc || npc.IsDead) return;
            Critter defender = npc.EnsureCritter();
            Combat.Join(defender);
            _sim?.Register(defender);
        }

        private void RespondToAttack(WorldObject attacker, WorldObject victim, int soundRadius = 8, bool accidental = false)
        {
            // ai_attack (ai.c:921): a sleeping target is woken first — before the test below, which a
            // sleeper's "not drawn" flag would otherwise fail.
            if (attacker && victim && attacker != victim && IsAsleep(victim) && victim.Type == ObjectType.Npc) WakeUp(victim);
            if (!attacker || !victim || attacker == victim || victim.IsDead || victim.Off || victim.Invulnerable
                || (victim.ObjectFlags & 0x400103u) != 0 || (victim.CritterFlags2 & 0x200u) != 0 || victim.NameIndex == 6719) return;
            RevealAttacked(victim); // ai.c:957: the one attacked stops hiding, with its party
            if (victim.Type == ObjectType.Npc)
            {
                victim.NpcFlags &= ~(int)AiKos.OnfKosOverride;
                RememberAttack(attacker, victim, accidental);
                // ai.c:1027-1035: an NPC struck by a player that does not lead it thinks ten points less
                // of an accident; of a real attack, no more than the figure at which its kind attacks on
                // sight (ai_params value 10). The attacker is on its enemy list by now, which reads 0 —
                // so with the usual figure of 0 nothing is stored, and the grudge lasts as long as the list.
                if (attacker.Type == ObjectType.Pc && FindNpcLeader(victim) == attacker)
                    HitByLeader(victim, attacker, accidental);
                else if (attacker.Type == ObjectType.Pc)
                {
                    if (accidental) AdjustReaction(victim, attacker, -10);
                    else
                    {
                        int shown = ReactionForAi(victim, attacker);
                        int floor = AiParamsFor(victim).KosReactionBelow;
                        if (shown > floor) AdjustReaction(victim, attacker, floor - shown);
                    }
                }
                if (!accidental || !AiKos.FactionSame(attacker, victim, this)) EngageNpc(victim, attacker);
                if (!victim || victim.IsDead) return;
            }
            Critter source = attacker.EnsureCritter();
            if (source != null) { Combat.Join(source); _sim?.Register(source); }
            // ai_attack → sub_4A9AD0 (ai.c:1054): the player who is the target enters combat mode. A spell
            // on a follower does not switch the player.
            // Only a new activation hands the first turn to the source. A weapon swing has
            // already activated the player before release and must preserve the current turn.
            if (victim == _playerObject) { EnterCombatMode(source); _playerCtrl?.Retaliate(attacker); }
            if (victim == _playerObject || attacker == _playerObject)
            {
                if (!_dialogStartsFight && _hud && _hud.IsDialogOpen) _hud.HideDialog();
                if (_party != null) foreach (Critter member in _party.Members) Combat.Join(member);
            }
            if (!accidental) NotifyAttack(attacker, victim, soundRadius);
        }

        /// <summary>critter.c:715: a PC-attributed kill notifies their followers with the victim as
        /// triggerer and that PC as EXTRA_OBJECT, including kills credited through another follower.</summary>
        public void NotifyLeaderKilling(WorldObject victim, WorldObject leader)
        {
            if (!victim || !leader) return;
            // object_list_followers is direct only. A script may change this list while it runs.
            var followers = new List<WorldObject>(DirectFollowersOf(leader));
            foreach (WorldObject follower in followers)
                if (follower) RunAttachedScript(victim, follower, Sap.LeaderKilling, leader);
        }
    }
}
