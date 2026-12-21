using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    public enum CombatMode { RealTime, TurnBased }

    /// <summary>Tracks the fighting actors independently of the turn queue around the armed local PC.</summary>
    public sealed class CombatManager
    {
        public const int CastApCost = 4; // combat_check_cast_spell
        private const string ModePrefKey = "combat.turnbased";
        private static readonly int[] OverexertionDamage = { 0, 0, 0, 0, 2 };
        private readonly List<Critter> _fighters = new List<Critter>();
        private readonly List<Critter> _order = new List<Critter>();
        private readonly List<Critter> _nearby = new List<Critter>();
        private readonly List<Critter> _party = new List<Critter>();
        private Critter _armedPlayer;
        private int _index;
        private bool _endingTurn;
        private CombatMode _mode;
        private bool _modeLoaded;

        internal Func<Critter> LocalPlayer;
        internal Action<List<Critter>> CollectNearby;
        internal Func<WorldObject, bool> HasPlayerLeader;
        internal Action RoundElapsed;
        public event Action<Critter> TurnStarted;
        public event Action<Critter, int> PointsSpent;

        public CombatMode Mode
        {
            get
            {
                // The manager is a MonoBehaviour field initializer. Read PlayerPrefs after construction.
                if (!_modeLoaded)
                {
                    _modeLoaded = true;
                    _mode = PlayerPrefs.GetInt(ModePrefKey, 0) == 1 ? CombatMode.TurnBased : CombatMode.RealTime;
                }
                return _mode;
            }
        }

        public int ActionPoints { get; private set; }

        /// <summary>What the action last asked about would cost (<c>combat_required_action_points</c>,
        /// set by <c>combat_check_action_points</c> 0x4B7790): the bar shows this many of the points in
        /// orange, and in red what the pool is short of. It keeps its value until the next question —
        /// spending does not change it — and a subturn begins by asking about nothing.</summary>
        public int RequiredActionPoints { get; private set; }
        public long TurnSequence { get; private set; }
        public bool TurnBasedActive { get; private set; }
        public bool CombatActive => _fighters.Count > 1;
        public Critter Current => TurnBasedActive && _index >= 0 && _index < _order.Count ? _order[_index] : null;
        public IReadOnlyList<Critter> Combatants => TurnBasedActive ? _order : _fighters;
        public IReadOnlyList<Critter> Fighters => _fighters;

        public void Join(Critter actor)
        {
            if (actor == null || _fighters.Contains(actor)) return;
            _fighters.Add(actor);
            if (actor.Body && !IsLocalPlayer(actor)) actor.Body.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
            if (!TurnBasedActive || _order.Contains(actor)) return;
            Critter current = Current;
            _order.Add(actor);
            SortPartyLast();
            _index = current != null ? _order.IndexOf(current) : _order.Count;
        }

        public void Leave(Critter actor)
        {
            if (actor == null) return;
            int index = _order.IndexOf(actor);
            bool wasCurrent = index >= 0 && index == _index;
            long sequence = TurnSequence;
            if (index >= 0)
            {
                _order.RemoveAt(index);
                if (index < _index) _index--;
            }
            if (_fighters.Remove(actor))
            {
                ReleaseCombatState(actor);
                if (_fighters.Count == 1) EndCombat();
            }
            if (actor == _armedPlayer) { LeavePlayerMode(); return; }
            if (wasCurrent && TurnBasedActive && sequence == TurnSequence) SelectNext();
        }

        /// <summary>The hostility ends. The PC may keep the weapon drawn and continue taking turns.</summary>
        public void EndCombat()
        {
            if (_fighters.Count == 0) return;
            var leaving = new List<Critter>(_fighters);
            _fighters.Clear();
            foreach (Critter actor in leaving)
                if (!_fighters.Contains(actor)) ReleaseCombatState(actor);
        }

        private static void ReleaseCombatState(Critter actor)
        {
            if (!actor.Body) return;
            if (!IsLocalPlayer(actor)) CombatScriptCallbacks.LeaveNpcCombatMode(actor.Body);
            if (!actor.Body.IsDead && !CombatStats.IsDead(actor)) CombatScriptCallbacks.SetFighting(actor.Body, null, false);
        }

        private static bool IsLocalPlayer(Critter actor) => actor != null &&
            (CombatScriptCallbacks.IsLocalPlayer?.Invoke(actor.Body) ?? (actor is PlayerCharacter || (actor.Body && actor.Body.Type == ObjectType.Pc)));

        public void EnterPlayerMode(Critter player, Critter openingActor = null)
        {
            if (player == null || _armedPlayer == player) return;
            _armedPlayer = player;
            if (Mode == CombatMode.TurnBased) StartTurns(openingActor ?? player);
        }

        public void RestorePlayerMode(Critter player, Critter current, int actionPoints, long sequence)
        {
            if (player == null || current == null || Mode != CombatMode.TurnBased) return;
            _armedPlayer = player;
            _lastGoalTurn = -1;
            _order.Clear();
            RefreshRoster(initial: true);
            TurnBasedActive = true;
            RestoreTurn(current, actionPoints, sequence);
        }

        public void LeavePlayerMode()
        {
            _armedPlayer = null;
            StopTurns();
        }

        public void ToggleMode()
        {
            CombatMode next = Mode == CombatMode.RealTime ? CombatMode.TurnBased : CombatMode.RealTime;
            Critter player = _armedPlayer ?? LocalPlayer?.Invoke();
            if (next == CombatMode.TurnBased && player != null && !CombatStats.IsActive(player)) return;
            _mode = next;
            PlayerPrefs.SetInt(ModePrefKey, next == CombatMode.TurnBased ? 1 : 0);
            if (next == CombatMode.RealTime) StopTurns();
            else if (_armedPlayer != null) StartTurns(null);
        }

        private void StartTurns(Critter openingActor)
        {
            _lastGoalTurn = -1;
            _order.Clear();
            RefreshRoster(initial: true);
            // combat_turn_based_whos_turn_set can insert an attacker outside the initial roster.
            if (openingActor != null && !_order.Contains(openingActor))
            {
                _order.Add(openingActor);
                SortPartyLast();
            }
            TurnBasedActive = true;
            _index = openingActor != null ? _order.IndexOf(openingActor) : 0;
            if (!SelectEligible()) StopTurns();
        }

        private void StopTurns()
        {
            TurnBasedActive = false;
            _order.Clear();
            _index = 0;
            ActionPoints = 0;
            RequiredActionPoints = 0;
        }

        // The first object_list_rect becomes the queue. At later round boundaries object_list_copy
        // prepends newly discovered critters and retains the previously known ones (object.c:3761).
        private void RefreshRoster(bool initial)
        {
            _nearby.Clear();
            if (CollectNearby != null) CollectNearby(_nearby);
            else _nearby.AddRange(_fighters);
            if (!_nearby.Contains(_armedPlayer)) _nearby.Add(_armedPlayer);
            foreach (Critter actor in _nearby)
            {
                if (actor == null || _order.Contains(actor)) continue;
                if (initial) _order.Add(actor);
                else _order.Insert(0, actor);
            }
            SortPartyLast();
        }

        // Retail 0x4B7F03 tests the type of the NPC's ultimate leader. sort_combat_list appends PCs
        // and their followers as one stable group; Dexterity contributes to AP, never to this order.
        private void SortPartyLast()
        {
            _party.Clear();
            int write = 0;
            for (int i = 0; i < _order.Count; i++)
            {
                Critter actor = _order[i];
                WorldObject body = actor.Body;
                if (!ReferenceEquals(body, null) && !body) continue;
                if (actor == _armedPlayer || (body && (body.Type == ObjectType.Pc || body.IsFollower || (HasPlayerLeader?.Invoke(body) ?? false))))
                    _party.Add(actor);
                else _order[write++] = actor;
            }
            _order.RemoveRange(write, _order.Count - write);
            _order.AddRange(_party);
        }

        private long _lastGoalTurn = -1;
        private int _lastGoalPoints;

        // combat_tb_timeevent_process closes a subturn after consecutive completed NPC goals
        // leave its pool unchanged. Sampling completed goals allows a long animation to finish.
        public bool CompleteNpcGoal(Critter actor)
        {
            if (!TurnBasedActive || actor != Current || actor is PlayerCharacter) return false;
            if (_lastGoalTurn == TurnSequence && _lastGoalPoints == ActionPoints)
            {
                if (ActionPoints > 0) TrySpend(actor, ActionPoints);
                EndTurn();
                return true;
            }
            _lastGoalTurn = TurnSequence;
            _lastGoalPoints = ActionPoints;
            return false;
        }

        public bool IsTurn(Critter actor) => !TurnBasedActive || actor == Current;
        public int Ap(Critter actor) => !TurnBasedActive ? int.MaxValue : actor == Current ? ActionPoints : 0;

        /// <summary>Whether the actor can pay for an action now — and, on its turn, the question the
        /// bar answers from then on (<c>combat_check_action_points</c>).</summary>
        public bool CanSpend(Critter actor, int points)
        {
            if (points >= 0 && TurnBasedActive && actor != null && Current == actor) RequiredActionPoints = points;
            return CanAfford(actor, points);
        }

        /// <summary>Whether the pool covers a cost, without asking: the bar keeps its question. For the
        /// tests the engine makes with no <c>combat_check_action_points</c> before the spend itself.</summary>
        public bool CanAfford(Critter actor, int points) => points >= 0 && (!TurnBasedActive ||
            (actor != null && Current == actor && (points <= ActionPoints || (ActionPoints > 0 && IsLocalPlayer(actor) && actor.Stats.Fatigue > 1))));

        public bool TrySpend(Critter actor, int points)
        {
            if (!CanAfford(actor, points))
            {
                if (TurnBasedActive && actor != null && actor == Current && points > ActionPoints) EndTurn();
                return false;
            }
            if (!TurnBasedActive) return true;
            bool overexerted = points > ActionPoints;
            ActionPoints = overexerted ? 0 : ActionPoints - points;
            if (overexerted) CombatStats.ApplyDamage(actor, OverexertionDamage);
            PointsSpent?.Invoke(actor, points);
            return true;
        }

        /// <summary>Restore the saved cursor and pool without opening another subturn or spending stun cycles.</summary>
        public void RestoreTurn(Critter current, int actionPoints, long turnSequence = 0)
        {
            if (!TurnBasedActive || current == null) return;
            int index = _order.IndexOf(current);
            if (index < 0)
            {
                _order.Add(current);
                SortPartyLast();
                index = _order.IndexOf(current);
            }
            if (index < 0) return;
            _index = index;
            ActionPoints = Mathf.Max(0, actionPoints);
            RequiredActionPoints = 0; // combat_load 0x4B2CE0 clears it (combat.c:336)
            _lastGoalTurn = -1;
            TurnSequence = turnSequence;
            TurnStarted?.Invoke(current);
        }

        public void EndTurn()
        {
            if (!TurnBasedActive || Current == null || _endingTurn) return;
            _endingTurn = true;
            try
            {
                Critter ending = Current;
                long sequence = TurnSequence;
                ActionPoints = 0;
                CombatScriptCallbacks.EndSubturn(ending.Body);
                if (!TurnBasedActive || Current != ending || sequence != TurnSequence) return;
                _index++;
                SelectNext();
            }
            finally { _endingTurn = false; }
        }

        private void SelectNext()
        {
            if (SelectEligible()) return;
            RoundElapsed?.Invoke();
            if (!TurnBasedActive) return;
            RefreshRoster(initial: false);
            _index = 0;
            if (!SelectEligible()) StopTurns();
        }

        // sub_4B7580 skips inactive/hidden actors without running HEARTBEAT or END_COMBAT for them.
        private bool SelectEligible()
        {
            for (; _index >= 0 && _index < _order.Count; _index++)
            {
                Critter actor = _order[_index];
                WorldObject body = actor.Body;
                if (!ReferenceEquals(body, null) && !body) continue;
                if (actor.Status.ConsumeStunTurn())
                {
                    if (!actor.Status.IsStunned && body) body.CritterFlags &= ~0x20;
                    continue;
                }
                if (body && (body.ObjectFlags & 0x100) != 0 && (body.CritterFlags & 0x1000) == 0) continue;
                if (!CombatStats.IsActive(actor)) continue;
                ActionPoints = TurnAp(actor);
                RequiredActionPoints = 0; // combat_turn_based_subturn_start asks about 0 (0x4B75D0)
                TurnSequence++;
                TurnStarted?.Invoke(actor);
                return true;
            }
            return false;
        }

        public static int TurnAp(Critter actor) => Mathf.Max(5, CombatStats.Speed(actor));
    }
}
