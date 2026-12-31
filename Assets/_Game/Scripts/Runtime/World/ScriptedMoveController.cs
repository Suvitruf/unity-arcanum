using System.Collections.Generic;
using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A one-shot scripted movement goal on a world critter — the engine's <c>anim_goal_walk/run_near_tile</c>
    /// (<c>SAT_ACTION_WALK_TO</c> / <c>SAT_ACTION_RUN_TO</c>). Paths to a target tile and steps the critter there
    /// each frame (reusing the same grid-move + critter-animation as <see cref="FollowerController"/>, minus the
    /// follow/combat brain), then stands. Used for scripted exits like the crash-site Molochean agent fleeing
    /// once Virgil talks him down. Repeating an active order preserves the current step.
    ///
    /// A flee goal often points past the loaded sector ring, where an exact path-find would fail; the mover uses a
    /// best-effort path (<see cref="Pathfinding.FindPathToward"/>) that routes AROUND obstacles as far toward the
    /// goal as the walkable grid allows. After arrival the next AI tick may issue the goal again, for
    /// example when the missing sector has loaded or a blocked passage has opened.
    /// </summary>
    public sealed class ScriptedMoveController : MonoBehaviour, IMovementGoal
    {
        private const int AnimStand = 0;
        private const int MaxExpansions = 4000; // cap so an unreachable goal can't blow up the search

        private IActorWorld _world;
        private WorldObject _self;
        private Character.Critter _critter;
        private float _ppu;
        private float _speed;

        private SpriteFrameAnimator _anim;
        private Vector2 _pos;
        private Vector2Int _prevTile;
        private bool _stepStarted;
        private Vector2Int _target = new Vector2Int(int.MinValue, int.MinValue);
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private int _clipAnim = -1, _clipFacing = -1;

        // Fallback for art without movement offsets. Authored strides supply the normal walking and running speeds.

        internal const float WanderDelay = 0.3f;
        private bool _canRun;
        private bool _wandering;
        private float _delay;

        /// <summary>A walk is under way.</summary>
        public bool IsMoving => enabled && _path.Count > 0;

        public void RefreshArt()
        {
            int animation = _clipAnim < 0 || _clipAnim == Concealment.Anim ? AnimStand : _clipAnim;
            _clipAnim = -1;
            if (HasWorld && _self && _anim) SetClip(animation);
        }

        /// <summary>Interrupts the old movement goal and synchronizes interpolation after forced movement.</summary>
        public void WarpTo(Vector2Int tile)
        {
            _pos = tile;
            _prevTile = tile;
            _path.Clear();
            _target = new Vector2Int(int.MinValue, int.MinValue);
            enabled = false;
            if (!_self) return;
            _self.Tile = tile;
            Reposition();
            if (HasWorld && _anim) SetClip(AnimStand);
        }

        void IMovementGoal.InterruptMovement() => WarpTo(CurrentTile());

        public void Go(IActorWorld world, WorldObject self, float ppu, Vector2Int target, bool run,
            List<Vector2Int> wanderPath = null)
        {
            // A completed partial route is no longer an active goal (anim_goal_move_near_tile).
            if (IsMoving && HasWorld && target == _target && !_wandering) return;
            _wandering = wanderPath != null;
            _delay = _wandering ? WanderDelay : 0f;
            _world = world; _self = self; _ppu = ppu; _speed = run ? CritterMovement.RunSpeed : CritterMovement.WalkSpeed; _target = target;
            _critter = self.EnsureCritter();
            world.BeginNpcAction(self);
            _canRun = run && CritterMovement.CanRun(self, _critter);
            if (!_anim && !TryGetComponent(out _anim)) _anim = gameObject.AddComponent<SpriteFrameAnimator>();
            _pos = self.Tile; _prevTile = self.Tile;
            _path.Clear();
            // Route around obstacles toward the goal (best-effort: as far as the walkable grid reaches if the goal
            // itself is off the loaded ring) — never a straight line through walls.
            _stepStarted = false;
            _path.AddRange(wanderPath ?? Pathfinding.FindPathToward(_prevTile, target, world.MovementFor(self), MaxExpansions));
            enabled = true;
        }

        // Null before Init, and gone a moment before its creatures when the game ends.
        private bool HasWorld => _world != null && _world.IsThere;

        private void Update()
        {
            if (!HasWorld || !_self || _self.IsDead) { enabled = false; return; }
            // A modal window (not a dialog) holds the whole world still. A conversation does NOT: only the
            // player and the one spoken to have their own goal dropped explicitly (OpenConversation), so a
            // critter that is neither keeps wandering/walking under it, matching the engine's own goals.
            if (_world.IsUiOpenApartFromDialog) return;
            if (_world.IsNpcPickupPending(_self) || !_world.Combat.IsTurn(_critter)) return;
            if (_critter != null && !Combat.CombatStats.CanMove(_critter)) { SetClip(AnimStand); return; }

            if (_delay > 0f)
            {
                _delay -= Time.deltaTime;
                if (_delay > 0f) return;
            }

            // Arrived — reached the goal or the closest reachable tile the path could take us to.
            if (_path.Count == 0) { Arrive(); return; }

            Vector2Int t = _path[0];
            if (!_stepStarted)
            {
                int gait = CritterMovement.Gait(_self, _critter, _canRun);
                int ap = gait == CritterMovement.Run ? 1 : 2;
                if (!_world.Combat.CanSpend(_critter, ap))
                {
                    if (_world.Combat.IsTurn(_critter)) _world.Combat.EndTurn();
                    return;
                }
                ActorTraversal movement = _world.MovementFor(_self);
                MovementStep state = movement.PrepareStep(_prevTile, t, this);
                if (state == MovementStep.Waiting || state == MovementStep.Interrupted) return;
                if (state == MovementStep.Blocked)
                {
                    if (_wandering) { WarpTo(_prevTile); return; }
                    _path.Clear();
                    _path.AddRange(Pathfinding.FindPathToward(_prevTile, _target, movement, MaxExpansions));
                    if (_path.Count == 0 || _path[0] == t) WarpTo(_prevTile);
                    return;
                }
                if (!_world.Combat.TrySpend(_critter, ap)) return;
                _stepStarted = true;
            }
            _self.Facing = IsoProjection.DirFromDelta(t.x - _prevTile.x, t.y - _prevTile.y);
            SetClip(CritterMovement.Gait(_self, _critter, _canRun));

            Vector2 delta = new Vector2(t.x - _pos.x, t.y - _pos.y);
            float dist = delta.magnitude, move = _speed * _anim.RateMultiplier * Time.deltaTime;
            if (dist <= move || dist < 1e-4f)
            {
                _pos = t; _prevTile = t; _path.RemoveAt(0);
                _stepStarted = false;
                _self.Tile = t;
                Reposition();
                _world.MovementFor(_self).FinishStep(t, this);
                return;
            }
            _pos += delta / dist * move;
            _self.Tile = CurrentTile();
            Reposition();
        }

        // Reached the goal: stand. Nothing else — the engine's walk-to and run-to script actions
        // (anim_goal_move_near_tile / anim_goal_run_near_tile, script.c:2135, :2176) only move the critter.
        // (An NPC used to be switched off here when it arrived out of the player's sight; that was written
        // for the crash-site agent, who in the original simply stands where he ran to.)
        private void Arrive()
        {
            Stand();
            enabled = false;
        }

        private void Stand() { _path.Clear(); SetClip(AnimStand); }

        private Vector2Int CurrentTile() => new Vector2Int(Mathf.RoundToInt(_pos.x), Mathf.RoundToInt(_pos.y));

        private void SetClip(int anim)
        {
            if (anim == AnimStand) anim = Concealment.StandAnimOf(_self);
            if (anim == _clipAnim && _self.Facing == _clipFacing) return;
            uint artId = CritterArtResolver.WithAnimRotation(_self.ArtId, anim, _self.Facing);
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)) return;
            _speed = CritterMovement.Speed(motion, fps, _self.Facing, anim == CritterMovement.Run ? CritterMovement.RunSpeed : CritterMovement.WalkSpeed);
            _anim.SetClip(frames, fps, artId: artId);
            _clipAnim = anim; _clipFacing = _self.Facing;
        }

        private void Reposition() => DrawOrder.Put(_self, _pos, _ppu, _world.World);
    }
}
