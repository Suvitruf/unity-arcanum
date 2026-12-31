using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Follows the immediate leader. An attack notification gives the follower the same combat
    /// goal as any other NPC; the follow goal resumes at its final tile when combat finishes.</summary>
    public sealed class FollowerController : MonoBehaviour, IMovementGoal
    {
        private const int AnimStand = 0;
        private const int CloseStopDistance = 2, SpreadFollowDistance = 7, SpreadStopDistance = 5;
        private const int FollowerMaxExpansions = 4000;

        public float MoveSpeed = 4f;
        public int FollowDistance = 4;

        private IFollowerWorld _world;
        private WorldObject _self, _leader;
        private Critter _critter;
        private SpriteFrameAnimator _anim;
        private NpcCombatant _combatBrain;
        private bool _ownsCombatGoal;
        private float _ppu, _clipMoveSpeed;
        private Vector2 _pos;
        private Vector2Int _prevTile;
        private bool _stepStarted, _canRun;
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private int _clipAnim = -1, _clipFacing = -1;
        private Vector2Int? _lastRepathLeaderTile;
        private float _nextFollowAttempt;
        private float _nextLoyaltyCheck;
        private long _scriptTurnSequence = -1;
        private bool _scriptDecisionPending = true;

        public WorldObject Leader => !ReferenceEquals(_leader, null) ? _leader : (HasWorld ? _world.Player : null);
        public WorldObject CurrentTarget => OwnsCombatGoal ? _combatBrain.CurrentTarget : null;
        internal WorldObject Body => _self;
        internal bool OwnsCombatGoal => _ownsCombatGoal && _combatBrain && _combatBrain.enabled;

        public void RefreshArt()
        {
            if (OwnsCombatGoal) return;
            int animation = _clipAnim < 0 || _clipAnim == Concealment.Anim ? AnimStand : _clipAnim;
            _clipAnim = -1;
            if (HasWorld && _self && _anim) SetClip(animation);
        }

        public void RefreshEquipment()
        {
            if (!HasWorld || !_self || OwnsCombatGoal) return;
            _self.ArtId = CombatAnim.WieldArt(_self, _world, combatMode: false);
            RefreshArt();
        }

        public void Warp(Vector2Int tile) => WarpTo(tile);

        public void WarpTo(Vector2Int tile)
        {
            _nextFollowAttempt = 0f;
            _pos = tile;
            _prevTile = tile;
            _path.Clear();
            _stepStarted = false;
            _lastRepathLeaderTile = null;
            if (!_self) return;
            _self.Tile = tile;
            if (OwnsCombatGoal) _combatBrain.WarpTo(tile);
            Reposition();
        }

        /// <summary>The follower has steps to take.</summary>
        public bool IsMoving => _path.Count > 0;

        /// <summary>The Walk order (broadcast.c:349 → <c>anim_goal_run_to_tile</c>): run to the tile. The
        /// follow goal does not interrupt a run in progress; once it is over the next tick brings the
        /// follower back if it ended up beyond its follow range. Refused for a follower that cannot act
        /// or is busy with a fight, and in turn-based combat (the goal starts only on its own turn).</summary>
        public bool OrderRunTo(Vector2Int tile)
        {
            if (!HasWorld || !_self || OwnsCombatGoal || !CombatStats.CanAct(_critter) || _world.Combat.TurnBasedActive) return false;
            _prevTile = CurrentTile();
            _path.Clear();
            _stepStarted = false;
            _path.AddRange(Pathfinding.FindPath(_prevTile, tile, _world.MovementFor(_self), FollowerMaxExpansions));
            _canRun = CritterMovement.CanRun(_self, _critter);
            _lastRepathLeaderTile = null; // nothing of the order lasts: the follow decision starts afresh
            return _path.Count > 0;
        }

        // AG_PLEASE_MOVE (anim.c 0x424E00). Try neighbours clockwise from a random direction.
        internal bool StepAside()
        {
            if (!HasWorld || !_self || IsMoving || OwnsCombatGoal || !CombatStats.CanMove(_critter) || _world.Combat.TurnBasedActive) return false;
            Vector2Int from = CurrentTile();
            int first = Random.Range(0, 9);
            ActorTraversal movement = _world.MovementFor(_self);
            for (int i = 0; i < 8; i++)
            {
                Vector2Int to = from + IsoProjection.DirDelta[(first + i) % 8];
                if (!movement.CanStand(to.x, to.y) || !movement.TryStep(from, to, out _)) continue;
                if (!OrderRunTo(to)) continue;
                _canRun = false;
                return true;
            }
            return false;
        }

        // anim.c 0x42BFD0, 0x426A80. Project the leader-to-follower direction to the spread radius.
        internal void SpreadOut()
        {
            if (!Leader || !HasWorld || OwnsCombatGoal || !CombatStats.CanMove(_critter) || _world.Combat.TurnBasedActive) return;
            Vector2Int leader = Leader == _world.Player ? _world.PlayerTile : Leader.Tile;
            Vector2Int from = CurrentTile();
            if (CombatGeometry.TileDistance(from, leader) >= 3) return;
            int direction = Formats.World.LocationMath.Rotation(leader.x, leader.y, from.x, from.y);
            Vector2Int goal = leader + SpreadStopDistance * IsoProjection.DirDelta[direction];
            OrderRunTo(goal);
            _canRun = false;
        }

        public void SetLeader(WorldObject leader)
        {
            if (!_self) _self = GetComponent<WorldObject>();
            _leader = leader;
            if (HasWorld && _self) WarpTo(_self.Tile);
        }

        public void Init(IFollowerWorld world, WorldObject self, float ppu, WorldObject leader = null)
        {
            _world = world;
            _self = self;
            _ppu = ppu;
            SetLeader(leader);
            _anim = GetComponent<SpriteFrameAnimator>() ?? gameObject.AddComponent<SpriteFrameAnimator>();
            _critter = self.EnsureCritter();
            _world.LearnNpcSpells(self);
            OnEnable();
        }

        // Null before Init, and gone a moment before its creatures when the game ends.
        private bool HasWorld => _world != null && _world.IsThere;

        private void OnEnable()
        {
            if (HasWorld) _world.RegisterCombatFollower(this, true);
        }

        private void OnDisable()
        {
            if (HasWorld) _world.RegisterCombatFollower(this, false);
        }

        /// <summary>sub_4AA620 resolves competing danger sources only when an attack is reported. An enemy that is merely
        /// noticed (<paramref name="isNoticed"/>, ai_find_target) is gone for without a thought of flight.</summary>
        public void ConsiderCombatTarget(WorldObject target, bool hitByLeader = false, bool isNoticed = false)
        {
            if (!_self || _self.IsDead || !enabled || !target || target == _self || (target == Leader && !hitByLeader) || target.IsDead) return;
            if (_self.Invulnerable || (_self.CritterFlags2 & 0x200) != 0 || _self.NameIndex == 6719) return;
            if (OwnsCombatGoal)
            {
                _combatBrain.SetTarget(target);
                return;
            }

            // A completed goal may still have its component queued for destruction until the end of the frame.
            _combatBrain = null;
            if (_ownsCombatGoal || !NpcCombatant.TryGet(this, out _combatBrain)) _combatBrain = gameObject.AddComponent<NpcCombatant>();
            _path.Clear();
            _stepStarted = false;
            _ownsCombatGoal = true;
            _combatBrain.enabled = true;
            _combatBrain.Init(_world, _ppu, target, considerFlight: !isNoticed && !ObjectBreakage.IsWeaponTarget(target));
            if (_self && !_self.IsDead && enabled) _world.Combat.Join(_critter);
        }

        private void Update()
        {
            if (!HasWorld || _world.IsChangingMap || !_self || _self.IsDead || !Leader) return;
            CombatManager manager = _world.Combat;
            // The first actor to receive an order can be the sole fighter until it
            // reaches its opponent. The combat brain owns target loss on AI decisions.
            if (OwnsCombatGoal || _world.IsNpcPickupPending(_self)) return;
            if (_ownsCombatGoal)
            {
                _ownsCombatGoal = false;
                _combatBrain = null;
                _clipAnim = -1;
                WarpTo(_self.Tile);
                _scriptDecisionPending = true;
            }

            // A modal window (not a dialog) holds the whole world still. A conversation does NOT: only the
            // player and the one spoken to have their own goal dropped explicitly (OpenConversation), so a
            // follower that is neither keeps walking under it, matching the engine's own goals.
            if (_world.IsUiOpenApartFromDialog) return;
            if (_anim.IsPlayingOnce || !manager.IsTurn(_critter)) return;
            bool turnBased = manager.TurnBasedActive;
            if (turnBased && (_scriptTurnSequence != manager.TurnSequence || _scriptDecisionPending))
            {
                _scriptTurnSequence = manager.TurnSequence;
                _scriptDecisionPending = false;
                if (!_world.ProcessCombatAiDecision(_self))
                {
                    if (manager.Current == _critter) manager.EndTurn();
                    return;
                }
                if (!_self || _self.IsDead || !enabled || OwnsCombatGoal || !manager.IsTurn(_critter)) return;
            }
            if (!CombatStats.CanMove(_critter) || (_self.NpcFlags & WorldObject.OnfAiWaitHere) != 0)
            {
                SetClip(AnimStand);
                if (turnBased) manager.EndTurn();
                return;
            }

            // ai_action_perform_non_combat (ai.c:2413). The combat goal owns the weapon stance.
            if ((_self.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0)
            {
                CombatScriptCallbacks.LeaveNpcCombatMode(_self);
                RefreshEquipment();
            }

            Vector2Int leaderTile = Leader == _world.Player ? _world.PlayerTile : Leader.Tile;
            bool spreadOut = (_self.NpcFlags & WorldObject.OnfAiSpreadOut) != 0;
            int trigger = spreadOut ? SpreadFollowDistance : FollowDistance;
            int distance = CombatGeometry.TileDistance(CurrentTile(), leaderTile);
            int stop = spreadOut ? SpreadStopDistance : CloseStopDistance;
            // An explicit Walk or Spread Out order has no follow target and keeps its own endpoint.
            if (!_stepStarted && _lastRepathLeaderTile.HasValue && _path.Count > 0)
            {
                if (distance <= stop || leaderTile != _lastRepathLeaderTile)
                {
                    _path.Clear();
                    _lastRepathLeaderTile = null;
                }
                else if (!_canRun && distance > trigger) _canRun = CritterMovement.CanRun(_self, _critter);
            }
            if (_path.Count == 0 && distance > trigger && (turnBased || Time.time >= _nextFollowAttempt))
            {
                _lastRepathLeaderTile = leaderTile;
                _canRun = CritterMovement.CanRun(_self, _critter);
                BuildPath(leaderTile, stop);
                if (_path.Count == 0) _nextFollowAttempt = Time.time + _world.AiTickSeconds(distance);
            }

            if (_path.Count > 0)
            {
                MoveStep();
                return;
            }

            SetClip(AnimStand);
            // Standing in range with nothing to do: the loyalty half of the idle tick (ai.c:2415). The
            // engine reaches it on the NPC's AI time event, so it keeps that event's interval.
            if (Time.time >= _nextLoyaltyCheck && (_self.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) == 0)
            {
                _nextLoyaltyCheck = Time.time + _world.AiTickSeconds(distance);
                _world.CheckFollowerLoyalty(_self);
                if (!_self || !enabled) return; // it left
            }

            if (turnBased) manager.EndTurn();
        }

        void IMovementGoal.InterruptMovement()
        {
            _path.Clear();
            _stepStarted = false;
            _lastRepathLeaderTile = null;
            _nextFollowAttempt = Time.time + _world.NpcDecisionDelay(_self);
            _scriptDecisionPending = true;
            SetClip(AnimStand);
        }

        private void MoveStep()
        {
            Vector2Int next = _path[0];
            if (!_stepStarted && _clipAnim == Concealment.Anim) _world.BeginNpcAction(_self, _anim);
            int gait = CritterMovement.Gait(_self, _critter, _canRun);
            int ap = gait == CritterMovement.Run ? 1 : 2;
            CombatManager manager = _world.Combat;
            if (!manager.CanSpend(_critter, ap))
            {
                SetClip(AnimStand);
                if (manager.Current == _critter) manager.EndTurn();
                return;
            }
            ActorTraversal movement = _world.MovementFor(_self);
            MovementStep state = _stepStarted ? MovementStep.Ready : movement.PrepareStep(_prevTile, next, this);
            if (state == MovementStep.Waiting || state == MovementStep.Interrupted) return;
            if (state == MovementStep.Blocked)
            {
                _pos = _prevTile;
                _self.Tile = _prevTile;
                if (_lastRepathLeaderTile.HasValue) _nextFollowAttempt = Time.time + _world.NpcDecisionDelay(_self);
                _path.Clear();
                _stepStarted = false;
                Reposition();
                SetClip(AnimStand);
                if (manager.Current == _critter) manager.EndTurn();
                return;
            }
            _stepStarted = true;
            _self.Facing = IsoProjection.DirFromDelta(next.x - _prevTile.x, next.y - _prevTile.y);
            SetClip(gait);

            Vector2 delta = new Vector2(next.x - _pos.x, next.y - _pos.y);
            float dist = delta.magnitude;
            float step = (_clipMoveSpeed > 0f ? _clipMoveSpeed : MoveSpeed) * _anim.RateMultiplier * Time.deltaTime;
            if (dist <= step || dist < 1e-4f)
            {
                if (!manager.TrySpend(_critter, ap)) return;
                _stepStarted = false;
                _pos = next;
                _prevTile = next;
                _path.RemoveAt(0);
                if (_path.Count == 0) _scriptDecisionPending = true;
                _self.Tile = next;
                Reposition();
                movement.FinishStep(next, this);
                return;
            }
            _pos += delta / dist * step;
            _self.Tile = CurrentTile();
            Reposition();
        }

        private static readonly ProfilerMarker FollowPathMarker = new ProfilerMarker("Arcanum.Sector.FollowPath");

        private void BuildPath(Vector2Int leaderTile, int stop)
        {
            using var sample = FollowPathMarker.Auto();
            _prevTile = CurrentTile();
            _path.Clear();
            _stepStarted = false;
            _path.AddRange(Pathfinding.FindPathAdjacent(_prevTile, leaderTile, _world.MovementFor(_self), FollowerMaxExpansions));
            for (int i = 0; i < _path.Count; i++)
            {
                if (CombatGeometry.TileDistance(_path[i], leaderTile) > stop) continue;
                _path.RemoveRange(i + 1, _path.Count - i - 1);
                break;
            }
        }

        private Vector2Int CurrentTile() => new Vector2Int(Mathf.RoundToInt(_pos.x), Mathf.RoundToInt(_pos.y));

        private void SetClip(int animation)
        {
            // A concealed follower stands in its crouch, like its leader.
            if (animation == AnimStand) animation = Concealment.StandAnimOf(_self);
            if (animation == _clipAnim && _self.Facing == _clipFacing) return;
            uint artId = CritterArtResolver.WithAnimRotation(_self.ArtId, animation, _self.Facing);
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)) return;
            _clipMoveSpeed = CritterMovement.Speed(motion, fps, _self.Facing, MoveSpeed);
            _anim.SetClip(frames, fps, artId: artId);
            _clipAnim = animation;
            _clipFacing = _self.Facing;
        }

        private void Reposition() => DrawOrder.Put(_self, _pos, _ppu, _world.World);
    }
}
