using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Approach-and-use goal for script skill actions. Acquires movement ownership once,
    /// reaches the live target, then executes once; a true from the execution is followed, when asked
    /// for, by the pick-pocket animation — the engine plays it for a thief whose roll failed.</summary>
    public sealed class ScriptedSkillController : MonoBehaviour, IMovementGoal
    {
        private const int FailedStartPoints = 2;

        private IErrandWorld _world;
        private WorldObject _actor, _target;
        private Critter _critter;
        private SpriteFrameAnimator _animator;
        private PlayerController _player;
        private FollowerController _follower;
        private NpcCombatant _combatant;
        private ScriptedMoveController _scriptedMove;
        private bool _playerEnabled, _followerEnabled, _combatantEnabled;
        private bool _active, _waitingAnimation, _animateAfter;
        private Func<bool> _execute;
        private Vector2 _position;
        private Vector2Int _targetTile;
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private int _facing, _clip = -1, _clipFacing = -1;
        private float _pixelsPerUnit;
        private bool _stepPaid;
        private int _gait;
        private bool _pickup;
        private WorldObject _pickupItem;

        private bool _underDialog;

        public bool Busy => _active;

        /// <summary>What is under way is carried out here and now, without the rest of the walk — so that
        /// a second order to the same creature does not erase the first.</summary>
        public void FinishNow()
        {
            if (!_active) return;
            // A conversation can interrupt a pickup but cannot take the item from a distance.
            if (_pickup) { Cancel(); return; }
            Func<bool> execute = _execute;
            _execute = null;
            execute?.Invoke();
            Cancel();
        }

        /// <param name="underDialog">The goal was ordered from a conversation and runs while it is open,
        /// as the engine's does (<c>dialog_use_skill</c> issues <c>anim_goal_use_skill_on</c> at once,
        /// retail 0x419CFA); any other open interface still holds it.</param>
        public void Begin(IErrandWorld world, WorldObject actor, WorldObject target, float pixelsPerUnit,
            Func<bool> execute, bool animateAfter, WorldObject pickupItem = null, bool underDialog = false)
        {
            Cancel();
            _underDialog = underDialog;
            _pickup = pickupItem;
            _pickupItem = pickupItem;
            _stepPaid = false;
            _clip = -1;
            _world = world; _actor = actor; _target = target; _pixelsPerUnit = pixelsPerUnit;
            _critter = actor.EnsureCritter(); _execute = execute; _animateAfter = animateAfter;
            _position = world.WorldToTileRender(actor.transform.position);
            _targetTile = new Vector2Int(int.MinValue, int.MinValue);
            _facing = world.FacingOf(actor);
            _animator = GetComponent<SpriteFrameAnimator>() ?? gameObject.AddComponent<SpriteFrameAnimator>();
            _player = GetComponent<PlayerController>();
            _follower = GetComponent<FollowerController>();
            NpcCombatant.TryGet(this, out _combatant);
            _scriptedMove = GetComponent<ScriptedMoveController>();
            _playerEnabled = _player && _player.enabled;
            _followerEnabled = _follower && _follower.enabled;
            _combatantEnabled = _combatant && _combatant.enabled;
            if (_player) _player.enabled = false;
            if (!_pickup && _follower) _follower.enabled = false;
            if (!_pickup && _combatant) _combatant.enabled = false;
            if (_scriptedMove) _scriptedMove.enabled = false;
            _active = true;
            enabled = true;
        }

        // Null before Init, and gone a moment before its creatures when the game ends.
        private bool HasWorld => _world != null && _world.IsThere;

        private void Update()
        {
            if (!_active) return;
            if (_pickup)
            {
                if (!_actor || _actor.Off) { Cancel(); return; }
                _target = _world.PickupDestination(_pickupItem);
            }
            if (!_actor || !_target || _actor.IsDead || _target.Off || !CombatStats.CanAct(_critter)) { Cancel(); return; }
            bool held = _underDialog ? _world.IsUiOpenApartFromDialog : _world.IsUiOpen;
            if (_waitingAnimation || held || !_world.Combat.IsTurn(_critter)) return;
            Vector2Int here = new Vector2Int(Mathf.RoundToInt(_position.x), Mathf.RoundToInt(_position.y));
            Vector2Int target = _pickup ? _target.Tile : _world.WorldToTileRender(_target.transform.position);
            if (!_stepPaid && CombatGeometry.TileDistance(target, here) <= (_pickup ? 0 : 1))
            {
                SetClip(0);
                Func<bool> execute = _execute;
                _execute = null; // scripts called by execution may install another goal
                bool animate = execute?.Invoke() ?? false;
                if (!_active || _execute != null) return;
                if (!animate || !_animateAfter) { Cancel(); return; }
                if (CombatAnim.IsHeldStill(_actor))
                {
                    // The clip cannot start (sub_42CB10, 0x42CB10): node 9 of the goal takes two more
                    // points from anyone but the player (sub_433270, 0x433270).
                    if (!_player) _world.Combat.TrySpend(_critter, FailedStartPoints);
                    Cancel();
                    return;
                }

                _waitingAnimation = true;
                uint art = CritterArtResolver.WithAnimRotation(_actor.ArtId, 12, _facing);
                if (_world.TryLoadCombatAnim(art, out Sprite[] frames, out float fps))
                    _animator.PlayOnce(frames, fps, null, Cancel, artId: art);
                else Cancel();
                return;
            }
            if (!CombatStats.CanMove(_critter)) { Cancel(); return; }
            if (target != _targetTile || _path.Count == 0)
            {
                _targetTile = target;
                _path.Clear();
                ActorTraversal movement = _world.MovementFor(_actor);
                _path.AddRange(_pickup ? Pathfinding.FindCombatPath(here, target, movement, budget: _world.NpcPathBudget)
                    : Pathfinding.FindPathAdjacent(here, target, movement));
                _stepPaid = false;
                if (_path.Count == 0) { Cancel(); return; }
            }
            Vector2Int next = _path[0];
            if (!_stepPaid)
            {
                bool run = !_pickup && (_player ? _player.WantsRun : _critter.Stats.Fatigue > 8);
                _gait = CritterMovement.Gait(_actor, _critter, run && CritterMovement.CanRun(_actor, _critter));
                int ap = _gait == CritterMovement.Run ? 1 : 2;
                if (!_world.Combat.CanSpend(_critter, ap))
                {
                    if (!(_critter is PlayerCharacter) && _world.Combat.IsTurn(_critter)) _world.Combat.EndTurn();
                    return;
                }
                MovementStep state = _world.MovementFor(_actor).PrepareStep(here, next, this);
                if (state == MovementStep.Waiting || state == MovementStep.Interrupted) return;
                if (state == MovementStep.Blocked) { Cancel(); return; }
                if (!_world.Combat.TrySpend(_critter, ap)) return;
                _stepPaid = true;
                _facing = IsoProjection.DirFromDelta(next.x - here.x, next.y - here.y);
                if (!_player) _actor.Facing = _facing;
            }
            SetClip(_gait);
            float speed = _gait == CritterMovement.Run
                ? CritterMovement.RunSpeed : CritterMovement.WalkSpeed;
            _position = Vector2.MoveTowards(_position, next, speed * _animator.RateMultiplier * Time.deltaTime);
            _actor.Tile = Vector2Int.RoundToInt(_position);
            DrawOrder.Put(_actor, _position, _pixelsPerUnit, _world.World);
            if ((_position - (Vector2)next).sqrMagnitude < 0.000001f)
            {
                _path.RemoveAt(0);
                _stepPaid = false;
                _world.MovementFor(_actor).FinishStep(next, this);
            }
        }

        private void SetClip(int animation)
        {
            if (animation == _clip && _facing == _clipFacing) return;
            uint art = CritterArtResolver.WithAnimRotation(_actor.ArtId, animation, _facing);
            if (animation == 1) art &= ~0xFu;
            if (_world.TryLoadCombatAnim(art, out Sprite[] frames, out float fps))
                _animator.SetClip(frames, fps, artId: art);
            _clip = animation; _clipFacing = _facing;
        }

        void IMovementGoal.InterruptMovement() => Cancel();

        public void Cancel()
        {
            if (!_active) return;
            _active = false;
            _waitingAnimation = false;
            _execute = null;
            _path.Clear();
            if (_actor && HasWorld)
            {
                Vector2Int tile = _world.WorldToTileRender(_actor.transform.position);
                if (_player) { _player.WarpTo(tile); _player.enabled = _playerEnabled; }
                if (_follower)
                {
                    _follower.WarpTo(tile);
                    if (!_pickup) _follower.enabled = _followerEnabled;
                }
                if (_combatant)
                {
                    _combatant.WarpTo(tile);
                    if (!_pickup) _combatant.enabled = _combatantEnabled;
                }
                if (_scriptedMove) _scriptedMove.WarpTo(tile); // the new action supersedes the previous move goal
            }
            if (_pickup && HasWorld) _world.EndNpcPickup(_actor);
            _pickupItem = null;
            _pickup = false;
            enabled = false;
        }

        private void OnDisable() => Cancel();
        private void OnDestroy() => Cancel();
    }
}
