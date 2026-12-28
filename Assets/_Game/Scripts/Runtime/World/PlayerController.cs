using System;
using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The player's character on its feet: it walks along an 8-direction A* path around whatever is in the way, does at
    /// the end what the walk was for, closes in on whom it attacks, and strikes. What to do it is told
    /// (<see cref="PlayerPointer"/>, the scripts, the maps). How it looks is <see cref="PlayerBody"/>, how a thing is used
    /// <see cref="PlayerUse"/>.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class PlayerController : MonoBehaviour, IMovementGoal
    {
        private const int RunCost = 1, WalkCost = 2; // action points for a tile
        private const uint BodyOfAirFlag = 0x4;        // OSF_BODY_OF_AIR
        private const uint NonLethalFlag = 0x10000000; // OCF_NON_LETHAL_COMBAT

        [Inject] private Controls.GameInput _input;

        private IPlayerWorld _world;
        private PlayerUse _use;
        private float _ppu;
        private long _lastTurnSequence = -1; // detects the player's turn STARTING (turn-based clean slate)

        // The walk.
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private readonly Queue<Vector2Int> _route = new Queue<Vector2Int>(); // plotted map waypoints (walked leg by leg)
        private Vector2 _pos;        // current position in render-space tiles (fractional)
        private Vector2Int _prevTile; // tile we last left (for facing of the current step)
        private bool _stepStarted;
        private int _stepGait;
        private bool _onRoute;       // the walk under way is the town map's route
        private bool _routeRuns;     // run or walk, settled when the route was set out on
        private bool _numLock;

        // What the walk is for.
        private WorldObject _pendingTarget; // the thing to use
        private Action _pendingAct;         // what to do there instead of the plain use (an item used on it)
        private bool _pendingGround;        // … the errand is for a place on the ground, not for an object
        private Vector2Int _pendingTile;

        // A click queues one attack. Real-time auto-attack retains the target after a swing.
        private WorldObject _combatTarget;
        private HitLocation _attackLocation;
        private bool _attackInPlace;     // Shift: attack from here or not at all (AG_ATTEMPT_ATTACK)
        private int _attackOrders;       // attacks the player asked for, for probes
        private float _nextAttackPathTime;

        /// <summary>Everything was dropped, whatever it was.</summary>
        internal event Action Stopped;

        public PlayerBody Body { get; private set; }

        private ActorTraversal Movement => _world.MovementFor(_world.Player);

        /// <summary>The render-space tile the player currently occupies.</summary>
        public Vector2Int Tile => new Vector2Int(Mathf.RoundToInt(_pos.x), Mathf.RoundToInt(_pos.y));

        // Look along the actual path, including detours. This only predicts data demand.
        internal Vector2Int StreamingTarget => _path.Count == 0 ? Tile : _path[Mathf.Min(31, _path.Count - 1)];

        /// <summary>Another's turn, or the body cannot act: no order is taken, no step is made (engine combat.c).</summary>
        internal bool IsHeld
        {
            get
            {
                Character.Critter me = _world.LocalCritter;
                return (_world.Combat.TurnBasedActive && !_world.Combat.IsTurn(me)) || (me != null && !CombatStats.CanAct(me));
            }
        }

        /// <summary>Nothing under way: no walk, no errand, no attack, no swing or cast being played.</summary>
        internal bool IsIdle => _path.Count == 0 && _route.Count == 0 && !_pendingTarget && !_combatTarget
            && !_pendingGround && !Body.IsActing;

        internal bool HasCombatTarget => _combatTarget;

        /// <summary>The last attack is over, and a button still held may order the next.</summary>
        internal bool MayRepeatAttack => !_combatTarget && !Body.IsActing;

        /// <summary>The player has an attack under way (the engine's AG_ATTACK / AG_ATTEMPT_ATTACK goal).</summary>
        public bool IsAttacking => _combatTarget || (Body != null && Body.Animator && Body.Animator.IsPlayingAttack);

        internal bool WantsRun
        {
            get
            {
                bool control = _input.KeyHeld(KeyCode.LeftControl) || _input.KeyHeld(KeyCode.RightControl);
                return _world.Gameplay.AlwaysRun ? !control : (control || _numLock);
            }
        }

        internal void Init(IPlayerWorld world, float ppu, uint baseArtId, Vector2Int startTile)
        {
            _world = world;
            _use = new PlayerUse(world);
            _ppu = ppu;
            _pos = startTile;
            _prevTile = startTile;
            Body = new PlayerBody(world, gameObject.AddComponent<SpriteFrameAnimator>(), baseArtId);
            Body.Stand();
            Reposition();
        }

        private void Update()
        {
            if (_world == null) return;
            if (_input.KeyDown(KeyCode.Numlock)) _numLock = !_numLock;

            // Off-turn the player is FROZEN. The partial-lerp creep is closed too: the points are asked for only when a tile
            // is reached, and repeated clicks would inch the player almost a tile at a time during enemy turns.
            if (IsHeld && (_path.Count > 0 || _route.Count > 0))
            {
                StopWalking();
                Body.Stand();
            }

            FollowTurns();
            if (_world.IsCastingSpell(_world.LocalCritter)) return;
            if (Walk() && !_world.ViewingCharacter) FollowCombat();
        }

        // ── turns ──────────────────────────────────────────────────────────────────────────────────────

        // The turn advances by itself only when the player's points are FULLY spent (engine combat.c); partial leftovers
        // wait for the player — move, act, or Enter to pass.
        private void FollowTurns()
        {
            CombatManager combat = _world.Combat;
            Character.Critter me = _world.LocalCritter;
            bool isTurnBased = combat.TurnBasedActive;
            if (isTurnBased && combat.IsTurn(me) && combat.ActionPoints <= 0 && !Body.IsActing && !IsBusyFighting(me)) combat.EndTurn();

            // A NEW turn starts from scratch (the engine's TB contract): nothing carries over from the last one — no
            // leftover walk path, no plotted route, no auto-resumed attack target.
            if (!isTurnBased)
            {
                _lastTurnSequence = -1;
            }
            else if (combat.TurnSequence != _lastTurnSequence)
            {
                _lastTurnSequence = combat.TurnSequence;
                if (combat.Current != me) return;
                StopWalking();
                _combatTarget = null;
                Body.Stand();
            }
        }

        // A blow, a throw or a spell is still on its way.
        private bool IsBusyFighting(Character.Critter me)
            => _world.IsWeaponActionPending(_world.Player) || _world.IsThrowPending(_world.Player) || _world.IsCastingSpell(me);

        // ── walking ────────────────────────────────────────────────────────────────────────────────────

        // One frame of the walk, or of standing at the end of it. False when the player is between two steps and waits, or
        // was led elsewhere by the one it made.
        private bool Walk()
        {
            Character.Critter me = _world.LocalCritter;
            if (!_world.Combat.IsTurn(me) || (me != null && !CombatStats.CanMove(me))) StopWalking();
            if (_path.Count == 0) NextLeg();
            if (_path.Count > 0 && !_stepStarted && !BeginStep(me)) return false;
            if (_path.Count > 0) return Step();

            Body.Turn();
            Body.Stand();
            if (_pendingGround || _pendingTarget) FinishErrand();
            return true;
        }

        // A plotted map route feeds the walk leg by leg: when the current leg's path runs dry, pathfind to the next waypoint
        // (engine town-map travel appends walk goals the same way).
        private void NextLeg()
        {
            if (_route.Count == 0)
            {
                _onRoute = false;
                return;
            }

            Vector2Int leg = _route.Dequeue();
            SetOut(Pathfinding.FindPath(Tile, leg, Movement));
        }

        private bool BeginStep(Character.Critter me)
        {
            // A route's gait is the one of the moment it was set out on (anim_goal_move_to_tile reads the keys once,
            // anim.c:13337).
            bool wantsRun = _onRoute ? _routeRuns : WantsRun;
            _stepGait = CritterMovement.Gait(_world.Player, me, wantsRun && CritterMovement.CanRun(_world.Player, me));
            if (!_world.Combat.CanSpend(me, StepCost))
            {
                _path.Clear();
                Body.Stand();
                return false;
            }

            switch (Movement.PrepareStep(_prevTile, _path[0], this))
            {
                case MovementStep.Waiting:
                case MovementStep.Interrupted:
                    return false;
                case MovementStep.Blocked:
                    _pos = _prevTile;
                    _path.Clear();
                    if (_world.Combat.TurnBasedActive) _combatTarget = null;
                    else _nextAttackPathTime = Time.time + NpcCombatant.ApproachRetrySeconds;
                    Reposition();
                    return true;
                default:
                    _stepStarted = true;
                    return true;
            }
        }

        private int StepCost => _stepGait == CritterMovement.Run ? RunCost : WalkCost;

        private bool Step()
        {
            Vector2Int target = _path[0];
            Body.Face(IsoProjection.DirFromDelta(target.x - _prevTile.x, target.y - _prevTile.y));
            Body.Walk(_stepGait);

            Vector2 delta = target - _pos;
            float distance = delta.magnitude, step = Body.Speed * Time.deltaTime;
            if (distance <= step || distance < 1e-4f) return !CompleteStep(target);
            _pos += delta / distance * step;
            Reposition();
            return true;
        }

        // True when what is on the tile took hold of the player: a trap, a script.
        private bool CompleteStep(Vector2Int target)
        {
            if (!_world.TrySpend(_world.Player, StepCost))
            {
                _path.Clear();
                return false;
            }

            _pos = target;
            _prevTile = target;
            _stepStarted = false;
            _path.RemoveAt(0);
            Reposition();
            if (_onRoute || _world.IsViewAtEdgeScroll) _world.KeepWalkerInView();
            return Movement.FinishStep(target, this);
        }

        private void Reposition() => DrawOrder.Put(_world.Player, _pos, _ppu, _world.World);

        // Takes the path in place of the one under way.
        private void SetOut(List<Vector2Int> path)
        {
            _prevTile = Tile;
            _stepStarted = false;
            _path.Clear();
            _path.AddRange(path);
        }

        // … which leaves the plotted route as well.
        private void LeaveRouteFor(List<Vector2Int> path)
        {
            SetOut(path);
            _route.Clear();
            _onRoute = false;
        }

        // To a reachable tile next to a thing (door, chest), approached from our side — not the globally-nearest walkable
        // tile, which can be on the unreachable far side of a wall.
        private void WalkBeside(Vector2Int tile) => LeaveRouteFor(Pathfinding.FindPathAdjacent(Tile, tile, Movement));

        /// <summary>combat_move_cost asks for the exact tile or an adjacent one. The preview returns zero for an unreachable
        /// tile even if <see cref="WalkTo"/> can redirect the click.</summary>
        internal int StepsTo(Vector2Int tile, bool nextTo)
            => (nextTo ? Pathfinding.FindPathAdjacent(Tile, tile, Movement) : Pathfinding.FindPath(Tile, tile, Movement)).Count;

        // ── orders ─────────────────────────────────────────────────────────────────────────────────────

        /// <summary>A new click drops the errand of the last one. The thing itself stays until the click finds
        /// another.</summary>
        internal void BeginOrder()
        {
            Body.ForgetTurn();
            _pendingAct = null;
            _pendingGround = false;
        }

        /// <summary>Walks to a tile, or to the nearest one that can be stood on. Gives up the errand and the attack.</summary>
        internal void WalkTo(Vector2Int tile)
        {
            _pendingTarget = null;
            _combatTarget = null;
            LeaveRouteFor(Pathfinding.FindPath(Tile, _world.World.FindNearestWalkable(tile, Movement), Movement));
        }

        /// <summary>Walk a plotted waypoint route (the map's travel button) — replaces any current movement; a manual click
        /// cancels the rest of the route.</summary>
        public void SetRoute(IEnumerable<Vector2Int> waypoints)
        {
            StopWalking();
            foreach (Vector2Int waypoint in waypoints) _route.Enqueue(waypoint);
            _onRoute = _route.Count > 0;
            _routeRuns = WantsRun;
        }

        /// <summary>Uses a thing: at once when it is within reach, else at the end of the walk to it. The walk to scenery
        /// ends as soon as it can be used.</summary>
        internal void Use(WorldObject thing)
        {
            if (!_use.Begins(thing)) return;
            if (_use.Reaches(thing, Tile))
            {
                _pendingTarget = null;
                _use.Use(thing);
                return;
            }

            _pendingTarget = thing;
            _pendingTile = thing.Tile;
            if (Interaction.CanTalk(thing) || Interaction.IsItem(thing)) WalkBeside(thing.Tile);
            else LeaveRouteFor(Pathfinding.FindPathToUse(Tile, thing, Movement));
            if (!PlayerUse.IsScenery(thing)) return;
            while (_path.Count > 0 && _use.Reaches(thing, _path.Count >= 2 ? _path[_path.Count - 2] : Tile))
                _path.RemoveAt(_path.Count - 1);
        }

        /// <summary>Walks up to the object and then does the errand — at once when already beside it (the walk of a use-item
        /// goal). Any other click, or the secondary button, drops it.</summary>
        public void ApproachThen(WorldObject target, Action errand)
        {
            if (!target || errand == null) return;
            BeginErrand();
            if (IsBeside(target, target.Tile))
            {
                errand();
                return;
            }

            _pendingTarget = target;
            _pendingTile = target.Tile;
            _pendingAct = errand;
            LeaveRouteFor(Pathfinding.FindPathToUse(Tile, target, Movement));
        }

        /// <summary>Walks to within a tile of a place and then does the errand — at once when already there
        /// (<c>AG_USE_ITEM_ON_TILE</c>, anim.c:1321: range 1). Any other click drops it.</summary>
        public void ApproachTileThen(Vector2Int tile, Action errand)
        {
            if (errand == null) return;
            BeginErrand();
            if (PlayerUse.Distance(Tile, tile) <= 1)
            {
                errand();
                return;
            }

            _pendingTile = tile;
            _pendingAct = errand;
            _pendingGround = true;
            WalkBeside(tile);
        }

        private void BeginErrand()
        {
            _combatTarget = null;
            Body.ForgetTurn();
            DropErrand();
        }

        // The walk is over, or there was none: do what it was for, if it got there. Forgotten before it is done, since it may
        // send the player on (a creature that has stepped aside is walked up to once more).
        private void FinishErrand()
        {
            WorldObject target = _pendingTarget;
            Action errand = _pendingAct;
            bool isForGround = _pendingGround;
            DropErrand();
            if (errand != null)
            {
                if (isForGround ? PlayerUse.Distance(Tile, _pendingTile) <= 1 : IsBeside(target, _pendingTile)) errand();
            }
            else if (!isForGround && _use.Reaches(target, Tile)) _use.Use(target);
        }

        // sub_425130 (anim.c:4503): next to the thing an item or a skill is used on, no wall between.
        private bool IsBeside(WorldObject target, Vector2Int tile)
            => PlayerUse.Distance(Tile, tile) <= 1 && !Movement.WallCutsOff(Tile, target);

        // What the walk was for: a thing to use, or something to do beside it or at a place.
        private void DropErrand()
        {
            _pendingTarget = null;
            _pendingAct = null;
            _pendingGround = false;
        }

        // ── stopping ───────────────────────────────────────────────────────────────────────────────────

        /// <summary>The walk ends here and now, the route with it.</summary>
        private void StopWalking()
        {
            _path.Clear();
            _route.Clear();
        }

        /// <summary>Whatever the player was doing is dropped (<c>sub_424070</c> at the top priority): the walk past the step
        /// being taken, the errand, the attack.</summary>
        public void DropEverything()
        {
            if (_path.Count > 1) _path.RemoveRange(1, _path.Count - 1);
            _route.Clear();
            DropErrand();
            _combatTarget = null;
            Stopped?.Invoke();
        }

        /// <summary>
        /// The secondary button (sub_424070(pc, 3)): the walk, the errand and the attack are dropped, at whatever point they
        /// are, and the player turns to the tile (location_rot) from where it comes to stand. A projectile already released
        /// keeps travelling after its attack clip is interrupted.
        /// </summary>
        internal void StopAndTurnTo(Vector2Int tile)
        {
            DropEverything();
            Body.Animator.InterruptAttack();
            if (Body.IsActing) return;
            Vector2Int here = _path.Count > 0 ? _path[0] : Tile;
            Body.TurnTo(IsoProjection.LocationRot(tile.x - here.x, tile.y - here.y));
        }

        void IMovementGoal.InterruptMovement()
        {
            StopWalking();
            _stepStarted = false;
            DropErrand();
            _combatTarget = null;
            Body.Stand();
        }

        public void WarpTo(Vector2Int tile)
        {
            _path.Clear();
            DropErrand();
            _combatTarget = null;
            _pos = tile;
            _prevTile = tile;
            Body.Stand();
            Reposition();
        }

        /// <summary>Turns the player, where it stands, to a tile (the facing is taken once it stands).</summary>
        public void FaceTile(Vector2Int tile)
        {
            Vector2Int here = Tile;
            if (tile != here) Body.TurnTo(IsoProjection.LocationRot(tile.x - here.x, tile.y - here.y));
        }

        // ── attacking ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>An attack on a creature or obstacle (AG_ATTACK, or AG_ATTEMPT_ATTACK in place). Whoever attacks is in
        /// combat mode.</summary>
        internal void Attack(WorldObject target, bool inPlace, HitLocation location = HitLocation.Torso)
        {
            if (!_world.EnterCombatMode()) return;
            if ((_world.Player.SpellFlags & BodyOfAirFlag) != 0)
            {
                _world.RefuseToAttack();
                return;
            }

            _attackOrders++;
            // intgame.c:3551: what the player was doing is interrupted before the attack is queued.
            StopWalking();
            DropErrand();
            _combatTarget = target;
            _attackInPlace = inPlace;
            _attackLocation = location;
            _nextAttackPathTime = 0f;
            Body.TakeWeaponOf(_world.Player);
            // This order can start a turn-based encounter during the click. Preserve it when Update observes the new turn,
            // just as when the order was issued in an existing fight.
            if (_world.Combat.Mode == CombatMode.TurnBased && _world.Combat.Current == _world.LocalCritter)
                _lastTurnSequence = _world.Combat.TurnSequence;
            _world.TrackPlayerAttack(target);
        }

        internal void Retaliate(WorldObject attacker)
        {
            if (!_world.ViewingCharacter && _world.Gameplay.AutoAttack && !_world.Combat.TurnBasedActive && IsIdle && attacker && !attacker.IsDead)
                Attack(attacker, false);
        }

        /// <summary>Forgets whom the player was attacking.</summary>
        public void DropCombatTarget() => _combatTarget = null;

        // The same order approaches and attacks in either combat mode.
        private void FollowCombat()
        {
            Character.Critter me = _world.LocalCritter;
            if (!_combatTarget || IsBusyFighting(me)) return;
            if (_combatTarget.IsDead || _combatTarget.Off || (_combatTarget.ObjectFlags & 3) != 0 || ObjectBreakage.IsBusted(_combatTarget))
            {
                _combatTarget = null;
                return;
            }

            CombatManager combat = _world.Combat;
            bool isTurnBased = combat.TurnBasedActive;
            if (!combat.IsTurn(me)) return;

            // Stunned / knocked down / unconscious → can't act (counted down in Update, every frame).
            if (me != null && !CombatStats.CanAttack(me))
            {
                Body.Stand();
                if (isTurnBased && combat.IsTurn(me)) combat.EndTurn();
                return;
            }

            // In weapon range (melee = adjacent, ranged = within range + clear line of sight)?
            if (!CombatGeometry.InAttackRange(Tile, _combatTarget.Tile, Body.Weapon.Range, _world.IsWalkable))
            {
                CloseIn(me, isTurnBased);
                return;
            }

            if (Body.IsActing) return; // a swing is mid-animation — let it finish
            _path.Clear();             // in range: stop and face the target
            Body.ForgetTurn();
            Body.Face(IsoProjection.DirFromDelta(_combatTarget.Tile.x - Tile.x, _combatTarget.Tile.y - Tile.y));
            Body.Stand();
            Strike(_combatTarget, isTurnBased);
        }

        private void CloseIn(Character.Critter me, bool isTurnBased)
        {
            // AG_ATTEMPT_ATTACK never moves: out of reach, the order is dropped. (In real time the repeating attack takes it
            // over and closes in, as with the engine's auto-attack.)
            if (_attackInPlace || (isTurnBased && !CombatStats.CanMove(me)))
            {
                _combatTarget = null;
                return;
            }

            if (!CombatStats.CanMove(me) || _path.Count > 0 || (!isTurnBased && Time.time < _nextAttackPathTime)) return;
            SetOut(Pathfinding.FindCombatPath(Tile, _combatTarget.Tile, Movement, adjacent: true));
            if (_path.Count > 0) return;
            if (isTurnBased) _combatTarget = null;
            else _nextAttackPathTime = Time.time + NpcCombatant.ApproachRetrySeconds;
        }

        // Allocate the repeat callback only for a swing, including its original target.
        private void Strike(WorldObject target, bool isTurnBased)
        {
            bool AutoAttack() => _world.Gameplay.AutoAttack && (_world.Player.CritterFlags & NonLethalFlag) == 0;
            bool Repeat() => !_world.ViewingCharacter && _combatTarget == target && AutoAttack();
            if (!_world.TryWeaponAttack(_world.Player, target, Body.Weapon, Body.Animator, Body.Facing, canRepeat: Repeat, location: _attackLocation)
                || isTurnBased || !AutoAttack() || Body.Weapon.Boomerangs)
                _combatTarget = null;
        }

        /// <summary>What the player is after, for probes: the creature being attacked, the thing being walked to, how many
        /// times an attack was ordered, the way the player faces and whether anything is under way.</summary>
        public string DescribeIntent()
            => $"attacking={(_combatTarget ? _combatTarget.DisplayName : "none")} goingto={(_pendingTarget ? _pendingTarget.DisplayName : "none")}"
                + $" attackorders={_attackOrders} facing={Body.Facing} idle={IsIdle}";
    }
}
