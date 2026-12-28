using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Real-time combat brain: chase its current enemy, attack on the recoil timer, and flee when badly
    /// hurt (engine ai.c: find/approach/attack, ai_should_flee). The world assigns the source of hostility.
    /// Reuses the same grid movement + critter animation the player uses.
    /// </summary>
    public sealed class NpcCombatant : MonoBehaviour, IMovementGoal
    {
        private const int AnimStand = 0;
        private const int FleeRange = 9; // AG_FLEE range data, anim.c
        internal const float ApproachRetrySeconds = 1f; // AG_MOVE_TO_PAUSE
        public float MoveSpeed = 3.5f;

        public bool Panicked => _self && (_self.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0;

        private Vector2Int? _fleeGoal;
        private Vector2Int _fleeSourceTile;
        private float _nextApproachAttempt;
        private bool _canRunAway, _canRunApproach;
        private float _clipMoveSpeed;
        private System.Func<int, int, bool> _isWalkable;
        private int _lastDecisionHp;
        private IFighterWorld _world;
        private WorldObject _self;

        internal WorldObject Body => _self;
        private Critter _critter;
        private WorldObject _target;
        private Critter _targetCritter;
        private float _ppu;
        private SpriteFrameAnimator _anim;

        private Vector2 _pos;
        private Vector2Int _prevTile;
        private bool _stepStarted;
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private int _clipAnim = -1, _clipFacing = -1;
        private bool _weaponActionPending;
        private float _nextMagicDecision, _nextFocusCheck, _nextMovementDecision;
        internal const int BackingOff = 0x10000000;
        internal const int CheckGrenade = 0x40000000;
        private long _scriptTurnSequence = -1;
        private bool _scriptDecisionPending = true;
        private Weapon _weapon = Weapon.Unarmed();

        public WorldObject CurrentTarget => _target;
        private Vector2Int TargetTile => _target ? (_target == _world.Player ? _world.PlayerTile : _target.Tile) : CurrentTile();

        public void SetTarget(WorldObject target)
        {
            // sub_4A9C00 assigns a structural target directly, respecting the current target lock.
            if (ObjectBreakage.IsWeaponTarget(target))
            {
                SetDanger(target, false);
                return;
            }
            if (target && _target && _self)
            {
                if ((_self.CritterFlags & WorldObject.OcfFleeing) != 0)
                {
                    if (target == _target || ((_self.SpellFlags & FollowerRules.MindControlled) == 0
                        && CombatGeometry.TileDistance(CurrentTile(), TargetTile) <= _world.AiParamsFor(_self).Values[4])) return;
                }
                else if (target != _target && _world.ChooseCombatTarget(_self, _target, target) == _target)
                {
                    // sub_4AA620. A surrendered NPC that rejects this attacker still cries out and runs from it.
                    if (_self.HasSurrendered)
                    {
                        if (CombatStats.CanAct(_critter)) CombatScriptCallbacks.World.StartedFleeing(_self, target);
                        SetDanger(target, true);
                    }
                    return;
                }
            }
            SetDanger(target, target && HasWorld && _world.ShouldFlee(_self, target));
        }

        internal void CheckMoraleAfterDamage()
        {
            if (_critter == null || !_target) return;
            int hp = _critter.Stats.Hp;
            bool wounded = hp > 0 && hp < _lastDecisionHp;
            _lastDecisionHp = hp;
            if (wounded && !Panicked && _world.ShouldFlee(_self, _target)) SetDanger(_target, true);
        }

        /// <summary><c>ai_flee</c> (ai.c:3953): the danger source becomes <paramref name="danger"/>, to
        /// be run from.</summary>
        public void Flee(WorldObject danger) => SetDanger(danger, true);

        private void SetDanger(WorldObject target, bool flee)
        {
            if (!_self) return;
            if (target && (_self.Invulnerable || (_self.CritterFlags2 & 0x200u) != 0 || _self.NameIndex == 6719)) target = null;
            if (flee && (_self.CritterFlags & (int)AiKos.OcfNoFlee) != 0) flee = false;
            if (target && flee && _world.HasExtraordinaryLeader(_self)) flee = false;
            if (target && !flee && (_self.NpcFlags & 0x20000000) != 0) target = null;
            if (target && !flee && (_self.CritterFlags2 & WorldObject.Ocf2TargetLock) != 0 && _target) return;
            if (!target) flee = false;
            if (_target == target && target && flee == Panicked) return;
            if (target && _anim) _world.BeginNpcAction(_self, _anim);
            // ai.c:1661 — an NPC that turns to flee cries out, unless it was already fleeing or had surrendered.
            if (flee && (_self.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) == 0)
                CombatScriptCallbacks.World.StartedFleeing(_self, target);
            _world.RecordCombatAction(_self, target ? (flee ? "flee" : "focus") : "disengage", target, target ? target.Tile : _self.Tile);
            _target = target;
            _targetCritter = target ? target.EnsureCritter() : null;
            _path.Clear();
            _fleeGoal = null;
            _nextApproachAttempt = 0f;
            _scriptDecisionPending = true;
            _self.CritterFlags &= ~(WorldObject.OcfFleeing | WorldObject.OcfSurrendered);
            if (flee) _self.CritterFlags |= WorldObject.OcfFleeing;
            else if (target)
            {
                _self.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
            }
            _self.FleeingFromOid = flee ? _world.SpellObjectIdentity(target) : null;
            CombatScriptCallbacks.SetFighting(_self, target, target && !flee);
            if (_self && !_self.IsDead && target && !flee && _target == target) _world.RememberCombatFocus(_self, target);
        }

        /// <summary>Ends a real AI combat focus; temporarily disabling this controller for another
        /// animation goal does not count as leaving combat.</summary>
        public void StopFighting()
        {
            SetTarget(null);
            if (_self && !_target) CombatScriptCallbacks.LeaveNpcCombatMode(_self);
        }

        public void RefreshArt()
        {
            int animation = _clipAnim < 0 || _clipAnim == Concealment.Anim ? AnimStand : _clipAnim;
            _clipAnim = -1;
            if (HasWorld && _self && _anim) SetClip(animation);
        }

        public void RefreshEquipment()
        {
            if (!_self) return;
            _weapon = WeaponResolver.For(_self, Weapon.Unarmed());
            if (HasWorld) _self.ArtId = CombatAnim.WieldArt(_self, _world,
                (_self.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0);
            RefreshArt();
        }

        public void WarpTo(Vector2Int tile)
        {
            _pos = tile;
            _prevTile = tile;
            _path.Clear();
            if (!_self) return;
            _self.Tile = tile;
            Reposition();
        }

        public void Init(IFighterWorld world, float ppu, WorldObject target = null, bool panic = false, bool considerFlight = true)
        {
            _world = world; _ppu = ppu;
            _isWalkable = world.IsWalkable;
            _self = GetComponent<WorldObject>();
            if (isActiveAndEnabled) OnEnable();
            _critter = _self.EnsureCritter();
            _lastDecisionHp = _critter.Stats.Hp;
            world.BeginNpcAction(_self);
            _self.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
            WorldObject danger = target ? target : world.Player;
            bool flee = danger && (panic || (_self.CritterFlags & WorldObject.OcfFleeing) != 0 || (considerFlight && world.ShouldFlee(_self, danger)));
            SetDanger(danger, flee);
            if (!_self || _self.IsDead) return; // ENTER_COMBAT can kill or destroy its attachee
            _weapon = WeaponResolver.For(_self, _weapon); // its real wielded weapon if it has one
            _pos = _self.Tile; _prevTile = _self.Tile;
            _anim = GetComponent<SpriteFrameAnimator>() ?? gameObject.AddComponent<SpriteFrameAnimator>();
            // Entering combat draws the wielded weapon + shield into the paper-doll art (engine combat.c
            // enter-combat art swap), so armed NPCs hold — and swing — what they actually carry.
            _self.ArtId = CombatAnim.WieldArt(_self, _world, combatMode: true);
            _clipAnim = -1; // force the clip to reload with the new art
            ReseedSpells();
        }

        /// <summary>Rebuilds the AI's spell lists after the critter's college levels changed (a follower
        /// bought a spell through its auto-level scheme).</summary>
        public void ReseedSpells() => _world.LearnNpcSpells(_self);

        // Null before Init, and gone a moment before its creatures when the game ends.
        private bool HasWorld => _world != null && _world.IsThere;

        private void OnEnable()
        {
            if (HasWorld && _self) _world.TrackCombatant(this, true);
        }

        // Leaving combat — including dying, DropDead disables the brain first — sheathes the weapon
        // (engine combat.c: deactivating combat mode sets NO_WEAPON/no-shield before any death anim).
        private void OnDisable()
        {
            if (_self && HasWorld)
            {
                _world.TrackCombatant(this, false);
                _self.ArtId = CombatAnim.WieldArt(_self, _world, combatMode: false);
                _clipAnim = -1;
            }
        }

        private void Update()
        {
            if (!HasWorld || !_self || _self.IsDead) { enabled = false; return; }

            if (_world.IsChangingMap) return;
            CombatManager cm = _world.Combat;
            bool tb = cm.TurnBasedActive;
            if (_weaponActionPending || _world.IsThrowPending(_self) || _world.IsNpcPickupPending(_self) || _world.IsCastingSpell(_critter)) return;
            bool subturnDecision = tb && cm.Current == _critter && !_anim.IsPlayingOnce
                && (_scriptTurnSequence != cm.TurnSequence || _scriptDecisionPending);
            if (subturnDecision)
            {
                bool completedGoal = _scriptDecisionPending && _scriptTurnSequence == cm.TurnSequence;
                _scriptDecisionPending = false;
                if (completedGoal && cm.CompleteNpcGoal(_critter)) return;
                _scriptTurnSequence = cm.TurnSequence;
                if (!_world.ProcessCombatAiDecision(_self))
                { if (cm.Current == _critter) cm.EndTurn(); return; }
                if (!_self || !enabled || cm.Current != _critter) return;
            }

            // Stunned / knocked down / unconscious → can't act (ArcanumSectorDemo.Falls counts it down).
            if (!CombatStats.CanAct(_critter))
            { Stand(); if (tb && cm.Current == _critter) cm.EndTurn(); return; }

            if (_anim.IsPlayingOnce) return; // a swing is mid-animation — hold position

            if (tb && cm.Current != _critter) { SetClip(AnimStand); return; }
            if (!tb && Time.time < _nextMovementDecision) return;
            if (!Panicked && (subturnDecision || !tb && Time.time >= _nextFocusCheck || !_target || _target.IsDead
                || (_targetCritter == null && !ObjectBreakage.CanFocusObstacle(_target))))
            {
                _nextFocusCheck = Time.time + _world.NpcDecisionDelay(_self);
                WorldObject focus = _world.SelectCombatFocus(_self);
                if (!_self || _self.IsDead || !enabled || !cm.IsTurn(_critter)) return;
                if (focus != _target) SetDanger(focus, focus && _world.ShouldFlee(_self, focus));
                if (!_self || _self.IsDead || !enabled) return;
            }
            Critter target = _targetCritter;
            WorldObject playerObj = _target;
            if (!playerObj || playerObj.IsDead || (Panicked && (target == null || CombatStats.IsUnconscious(target))))
            {
                StopFighting();
                if (_self && !_self.IsDead) FinishGoal();
                return;
            }

            Vector2Int playerTile = TargetTile;
            bool decide = _path.Count == 0 && (tb || Time.time >= _nextMagicDecision);
            if (decide && _world.CheckNpcWield(_self, playerObj))
            {
                if (!_self || _self.IsDead || !enabled || !_target || _target != playerObj || !cm.IsTurn(_critter)) return;
                _weapon = WeaponResolver.For(_self, Weapon.Unarmed());
            }
            if ((_self.NpcFlags & BackingOff) != 0)
            {
                MoveBack(playerTile);
                return;
            }
            if (Panicked)
            {
                if (decide && _world.TryStartNpcPickup(_self)) { _scriptDecisionPending = true; return; }
                if ((_self.CritterFlags & WorldObject.OcfFleeing) != 0 && TryFleeMagic()) return;
                if (!_self || _self.IsDead || !enabled || !Panicked || (tb && cm.Current != _critter)) return;
                Retreat(playerTile);
                if (tb && !_world.IsCastingSpell(_critter) && cm.Current == _critter && cm.Ap(_critter) <= 0) cm.EndTurn();
                return;
            }

            if (decide)
            {
                if (!tb && Time.time < _nextApproachAttempt) return;
                if (_world.ChooseCombatMagic(_critter, playerObj, out NpcMagicAction magic) && PerformMagic(magic)) return;
                if (!_self || _self.IsDead || !enabled || !_target || _target != playerObj || !cm.IsTurn(_critter)) return;
                int minimum = _world.AiParamsFor(_self).MinCombatDistance;
                if (minimum > 1 && CombatGeometry.TileDistance(CurrentTile(), playerTile) < minimum && Random.Range(1, 21) == 1)
                {
                    _self.NpcFlags |= BackingOff | CheckGrenade;
                    _world.RecordCombatAction(_self, "backoff", playerObj, playerTile);
                    _scriptDecisionPending = true;
                    return;
                }
                if (_world.TryAiGrenade(_self, playerObj)) { _scriptDecisionPending = true; return; }
            }
            if (!tb && Time.time < _nextMagicDecision) return;

            // In weapon range (melee = adjacent, ranged = within range + clear line of sight)?
            bool inRange = CombatGeometry.InAttackRange(CurrentTile(), playerTile, _weapon.Range, _isWalkable);
            if (inRange)
            {
                Attack(playerObj);   // in range → trade blows
            }
            else
            {
                if (!CombatStats.CanMove(_critter)) { WaitForNextTurn(); return; }
                if (_path.Count == 0)
                {
                    if (!tb && Time.time < _nextApproachAttempt) return;
                    BuildPath(playerTile, adjacent: true);
                    if (_path.Count == 0)
                    {
                        _nextApproachAttempt = Time.time + ApproachRetrySeconds;
                        WaitForNextTurn();
                        return;
                    }
                }
                MoveStep();
            }

            // An unaffordable attack can advance the turn during this decision.
            if (tb && !_weaponActionPending && !_world.IsThrowPending(_self) && !_world.IsCastingSpell(_critter) && cm.Current == _critter && cm.Ap(_critter) <= 0) cm.EndTurn();
        }

        private void MoveBack(Vector2Int danger)
        {
            if (_path.Count == 0)
            {
                int minimum = _world.AiParamsFor(_self).MinCombatDistance;
                if (minimum <= 1) minimum = 5;
                if (CombatGeometry.TileDistance(CurrentTile(), danger) < minimum && CombatStats.CanMove(_critter))
                {
                    _prevTile = CurrentTile();
                    _stepStarted = false;
                    _canRunApproach = CritterMovement.CanRun(_self, _critter);
                    _path.AddRange(Pathfinding.FindBackoffPath(_prevTile, danger, minimum, _world.MovementFor(_self)));
                }
                if (_path.Count == 0)
                {
                    _self.NpcFlags &= ~BackingOff;
                    _scriptDecisionPending = true;
                    return;
                }
            }
            MoveStep();
        }

        private bool TryFleeMagic()
        {
            const int SpellFlee = 0x10000;
            if ((_self.CritterFlags & SpellFlee) != 0)
            {
                _self.CritterFlags &= ~SpellFlee;
                return false;
            }
            if (!_world.ChooseFleeMagic(_critter, out Spell spell, out WorldObject item)) return false;
            _self.CritterFlags |= SpellFlee;
            return PerformMagic(new NpcMagicAction(spell, item, _self));
        }

        private bool PerformMagic(NpcMagicAction action)
        {
            _scriptDecisionPending = true;
            if (action.Spell != null)
            {
                _path.Clear();
                _stepStarted = false;
                Vector2Int tile = action.Target == _target ? TargetTile : action.Target.Tile;
                if (action.Target != _self) _self.Facing = IsoProjection.DirFromDelta(tile.x - CurrentTile().x, tile.y - CurrentTile().y);
                SetClip(AnimStand);
                _nextMagicDecision = Time.time + _world.NpcDecisionDelay(_self);
            }
            return _world.PerformNpcMagic(_critter, action);
        }

        private void Attack(WorldObject playerObj)
        {
            if (!CombatStats.CanAttack(_critter))
            {
                Stand();
                if (_world.Combat.TurnBasedActive && _world.Combat.Current == _critter) _world.Combat.EndTurn();
                return;
            }
            _path.Clear();
            _self.Facing = IsoProjection.DirFromDelta(TargetTile.x - CurrentTile().x, TargetTile.y - CurrentTile().y);
            SetClip(AnimStand);

            CombatManager cm = _world.Combat;
            Weapon weapon = _weapon;
            bool throwsItem = weapon.SourceItem && ((weapon.SourceItem.WeaponData?.Flags ?? 0) & 0x200) != 0
                && (weapon.SourceItem.ItemFlags & 0x20) == 0;
            if (!throwsItem && !cm.CanSpend(_critter, CombatAction.AttackCost(weapon, _critter))) { WaitForNextTurn(); return; }
            _weaponActionPending = true;
            if (_world.TryWeaponAttack(_self, playerObj, weapon, _anim, _self.Facing,
                onDone: () => _weaponActionPending = false, canRepeat: () => CurrentTarget == playerObj && !Panicked && _world.ValidCombatFocus(_self, playerObj)))
                _scriptDecisionPending = true;
            else
            {
                _weaponActionPending = false;
                _nextApproachAttempt = Time.time + _world.NpcDecisionDelay(_self);
                WaitForNextTurn();
            }
        }

        void IMovementGoal.InterruptMovement()
        {
            _stepStarted = false;
            _scriptDecisionPending = true;
            _nextMovementDecision = Time.time + _world.NpcDecisionDelay(_self);
            Stand();
        }

        private void MoveStep()
        {
            Vector2Int t = _path[0];
            int gait = CritterMovement.Gait(_self, _critter, Panicked ? _canRunAway : _canRunApproach);
            int ap = gait == CritterMovement.Run ? 1 : 2;
            CombatManager cm = _world.Combat;
            if (!cm.CanSpend(_critter, ap)) { WaitForNextTurn(); return; }
            ActorTraversal movement = _world.MovementFor(_self);
            MovementStep state = _stepStarted ? MovementStep.Ready : movement.PrepareStep(_prevTile, t, this);
            if (state == MovementStep.Waiting || state == MovementStep.Interrupted) return;
            if (state == MovementStep.Blocked)
            {
                _pos = _prevTile;
                _self.Tile = _prevTile;
                Reposition();
                if (Panicked && _fleeGoal.HasValue)
                {
                    BuildPath(_fleeGoal.Value, adjacent: false);
                    if (_path.Count == 0 || _path[0] == t)
                    {
                        _self.CritterFlags |= (int)AiKos.OcfNoFlee;
                        FinishGoal();
                    }
                }
                else
                {
                    _nextApproachAttempt = Time.time + ApproachRetrySeconds;
                    WaitForNextTurn();
                }
                return;
            }
            _stepStarted = true;
            _self.Facing = IsoProjection.DirFromDelta(t.x - _prevTile.x, t.y - _prevTile.y);
            SetClip(gait);

            Vector2 delta = new Vector2(t.x - _pos.x, t.y - _pos.y);
            float dist = delta.magnitude, step = (_clipMoveSpeed > 0f ? _clipMoveSpeed : MoveSpeed) * _anim.RateMultiplier * Time.deltaTime;
            if (dist <= step || dist < 1e-4f)
            {
                // Turn-based: pay an action point to enter the tile; stop if we can't afford it.
                if (!cm.TrySpend(_critter, ap))
                { _path.Clear(); return; }
                _stepStarted = false;
                _pos = t; _prevTile = t; _path.RemoveAt(0);
                if (_path.Count == 0) _scriptDecisionPending = true;
                _self.Tile = t;
                Reposition();
                movement.FinishStep(t, this);
                return;
            }
            _pos += delta / dist * step;
            _self.Tile = CurrentTile();
            Reposition();
        }

        private void BuildPath(Vector2Int goal, bool adjacent)
        {
            _prevTile = CurrentTile();
            _path.Clear();
            _stepStarted = false;
            _canRunApproach = CritterMovement.CanRun(_self, _critter);
            _path.AddRange(Pathfinding.FindCombatPath(_prevTile, goal, _world.MovementFor(_self), adjacent, _world.NpcPathBudget));
        }

        // ai_action_perform_fleeing marks surrender before queuing AG_MOVE_AWAY_FROM_OBJ.
        // Its destination is nine tiles from the danger source in location_rot's octant.
        private void Retreat(Vector2Int danger)
        {
            Vector2Int here = CurrentTile();
            if (!_fleeGoal.HasValue)
            {
                _path.Clear();
                _self.CritterFlags &= ~WorldObject.OcfFleeing;
                CombatScriptCallbacks.LeaveNpcCombatMode(_self);
                _self.CritterFlags |= WorldObject.OcfSurrendered;
                _canRunAway = CritterMovement.CanRun(_self, _critter);
                _self.FleeingFromOid = _world.SpellObjectIdentity(_target);
                _world.RecordCombatAction(_self, "surrender", _target, here);
                CombatScriptCallbacks.SetFighting(_self, _target, false);
                if (!_self || _self.IsDead || !enabled || !Panicked) return;
                _self.ArtId = CombatAnim.WieldArt(_self, _world, combatMode: false);
                _clipAnim = -1;
            }

            // Refresh the destination between movement segments if the aggressor followed.
            if (!_fleeGoal.HasValue || (_path.Count == 0 && _fleeSourceTile != danger))
            {
                _fleeSourceTile = danger;
                Vector2Int away = here - danger;
                _self.Facing = IsoProjection.LocationRot(away.x, away.y);
                _fleeGoal = danger + IsoProjection.DirDelta[_self.Facing] * FleeRange;
                if (CombatGeometry.TileDistance(here, danger) > FleeRange)
                {
                    FinishGoal();
                    return;
                }
            }

            if (_path.Count == 0)
            {
                if (here == _fleeGoal.Value) { FinishGoal(); return; }
                if (CombatStats.CanMove(_critter)) BuildPath(_fleeGoal.Value, adjacent: false);
                if (_path.Count == 0)
                {
                    _self.CritterFlags |= (int)AiKos.OcfNoFlee; // failed AG_MOVE_AWAY_FROM_OBJ
                    FinishGoal();
                    return;
                }
            }
            if (!CombatStats.CanMove(_critter)) { WaitForNextTurn(); return; }
            MoveStep();
        }

        private void WaitForNextTurn()
        {
            Stand();
            CombatManager cm = _world.Combat;
            if (cm.TurnBasedActive && cm.Current == _critter) cm.EndTurn();
        }

        private void FinishGoal()
        {
            Stand();
            CombatManager cm = _world.Combat;
            if (cm.TurnBasedActive && cm.Current == _critter) cm.EndTurn();
            if (!_self || _self.IsDead || !enabled || (_target && !Panicked)) return;
            _world.ReleaseCombatant(_self);
            Retire();
        }

        // Destroyed at the end of the frame. Until then Unity still finds it, and one who is hit in this very frame
        // would get back a brain that is gone in the next.
        private bool _isRetired;

        internal void Retire()
        {
            _isRetired = true;
            enabled = false;
            Destroy(this);
        }

        /// <summary>The combat brain of <paramref name="body"/>, enabled or not, without one that is being destroyed.</summary>
        internal static bool TryGet(Component body, out NpcCombatant brain)
        {
            if (!body.TryGetComponent(out brain)) return false;
            if (!brain._isRetired) return true;
            brain = null;
            foreach (NpcCombatant other in body.GetComponents<NpcCombatant>())
                if (!other._isRetired) brain = other;
            return brain;
        }

        private void Stand() { _path.Clear(); SetClip(AnimStand); }

        private Vector2Int CurrentTile() => new Vector2Int(Mathf.RoundToInt(_pos.x), Mathf.RoundToInt(_pos.y));

        private void SetClip(int anim)
        {
            if (anim == AnimStand) anim = Concealment.StandAnimOf(_self);
            if (anim == _clipAnim && _self.Facing == _clipFacing) return;
            uint artId = CritterArtResolver.WithAnimRotation(_self.ArtId, anim, _self.Facing);
            // Walk art ships only for the sheathed pose; the resolvers' missing-art table (name.c
            // fix_missing_art) substitutes it, so the art id keeps its weapon.
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)) return;
            _clipMoveSpeed = CritterMovement.Speed(motion, fps, _self.Facing, MoveSpeed);
            _anim.SetClip(frames, fps, artId: artId);
            _clipAnim = anim; _clipFacing = _self.Facing;
        }

        private void Reposition() => DrawOrder.Put(_self, _pos, _ppu, _world.World);
    }
}
