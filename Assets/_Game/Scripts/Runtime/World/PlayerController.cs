using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Click-to-move avatar: left-click a tile and the critter walks there along an 8-direction A*
    /// path (around walls/obstacles), playing the WALK clip faced in the movement direction and STAND
    /// when idle. Clicking a door/container walks adjacent first, then acts on arrival (walk-to-then-act).
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class PlayerController : MonoBehaviour, IMovementGoal
    {
        private const int AnimStand = 0; // TigArtAnim
        private const int ConcealAnim = 5; // TIG_ART_ANIM_CONCEAL_FIDGET: the crouch
        private const float ClickSlop = 5f; // pixels a button may travel between going down and up and still click

        [Tooltip("Walking speed in tiles per second.")]
        public float MoveSpeed = 4f;

        private ArcanumSectorDemo _world;
        private System.Func<int, int, bool> _isWalkable;
        private Camera _cam;
        private SpriteRenderer _sr;
        private WorldObject _body;
        private SpriteFrameAnimator _anim;
        private float _ppu;
        private uint _baseArtId;

        private Vector2 _pos;                  // current position in render-space tiles (fractional)
        private Vector2Int _prevTile;          // tile we last left (for facing of the current step)
        private bool _stepStarted;
        private ActorTraversal Movement => _world.MovementFor(_world.Player);
        private readonly Queue<Vector2Int> _route = new Queue<Vector2Int>(); // plotted map waypoints (walked leg by leg)
        private bool _onRoute;   // the walk under way is the town map's route
        private bool _routeRuns; // run or walk, settled when the route was set out on
        private long _lastTurnSequence = -1;      // detects the player's turn STARTING (turn-based clean slate)
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private WorldObject _pendingTarget;    // interactable to act on once we arrive adjacent
        private System.Action _pendingAct;     // what to do there instead of the plain use (an item used on it)
        private bool _pendingGround;           // … the errand is for a place on the ground, not for an object
        private Vector2Int _pendingTile;
        private WorldObject _pendingCastTarget; // spell target to walk into range of, then cast (walk-to-cast)
        private int _facing = 3;
        private int _clipAnim = -1, _clipFacing = -1;
        private bool _wasArmed; // last combat-stance state, to restance the idle clip when it flips

        // A click queues one attack. Real-time auto-attack retains the target after a swing.
        private WorldObject _combatTarget;
        private Combat.HitLocation _attackLocation;
        private bool _attackInPlace;     // Shift: attack from here or not at all (AG_ATTEMPT_ATTACK)
        private int _attackOrders;       // attacks the player asked for, for probes
        private Vector2 _secondaryPress; // where the secondary button went down
        private int _turnTo = -1;        // the facing to take once the player stands (a right click)
        private bool _numLock;
        private bool _repeatPrimary;
        private float _nextPrimaryRepeat;
        private int _stepGait;
        private float _movementSpeed;
        internal uint CombatArt => _baseArtId;

        internal Vector2Int PointerTile(Vector2 position) => _world.WorldToTileRender(_cam.ScreenToWorldPoint(position));
        private float _nextAttackPathTime;
        private Combat.Weapon _weapon = Combat.Weapon.Unarmed();

        public void Init(ArcanumSectorDemo world, Camera cam, float ppu, uint baseArtId, Vector2Int startTile)
        {
            _isWalkable = world.IsWalkable;
            _world = world; _cam = cam; _ppu = ppu; _baseArtId = baseArtId;
            _pos = startTile; _prevTile = startTile;
            _sr = GetComponent<SpriteRenderer>();
            _body = GetComponent<WorldObject>();
            _anim = gameObject.AddComponent<SpriteFrameAnimator>();
            SetClip(AnimStand);
            Reposition();
        }

        private void Update()
        {
            if (_cam == null || _world == null) return;

            // Turn-based: off-turn the player is FROZEN (engine combat.c) — no move/interact/attack
            // clicks and no walking. UI, Tab and Enter stay live. The partial-lerp creep is closed too:
            // the old per-tile AP gate only rejected at tile ARRIVAL, letting repeated clicks inch the
            // player almost a tile at a time during enemy turns.
            var cmGate = _world.Combat;
            // A stun or a knock-down wears off with time, whether or not the player has someone to attack
            // (it used to be counted down only while a target was set, and never ended without one).
            _world.LocalCritter?.Status.Tick(Time.deltaTime);
            bool offTurn = cmGate.TurnBasedActive
                && !cmGate.IsTurn(_world.LocalCritter);
            offTurn |= _world.LocalCritter != null && !Combat.CombatStats.CanAct(_world.LocalCritter);
            if (offTurn && (_path.Count > 0 || _route.Count > 0)) { _path.Clear(); _route.Clear(); SetClip(AnimStand); }
            if (_world.IsUiOpen) // the interface went elsewhere
            {
                if (_world.IsOrderingFollower) _world.CancelFollowerOrder();
                if (_world.IsTargetingSkill) _world.CancelSkillTargeting();
                if (_world.IsTargetingItem) _world.CancelItemTargeting();
            }

            // Draw/sheathe the avatar's weapon as combat stance changes (a real fight, or the Battle toggle):
            // force the idle clip to recompose (SetClip only reloads on an anim/facing change otherwise).
            bool armed = _world.CombatEngaged;
            if (armed != _wasArmed) { _wasArmed = armed; _clipAnim = -1; }

            Controls.GameInput pointer = Controls.GameInput.Instance;
            if (pointer.KeyDown(KeyCode.Numlock)) _numLock = !_numLock;
            bool pressed = pointer.Down(Controls.PointerButton.Primary);
            bool held = pointer.Held(Controls.PointerButton.Primary);
            if (!held || pointer.PointerDevice == Controls.InputDeviceKind.Touch) _repeatPrimary = false;
            if (!offTurn && held && !pressed && _repeatPrimary && !_combatTarget && !_anim.IsPlayingOnce
                && !_world.IsUiOpen && !PointerOverUi() && Time.unscaledTime >= _nextPrimaryRepeat)
            {
                _nextPrimaryRepeat = Time.unscaledTime + 0.25f;
                Vector3 point = _cam.ScreenToWorldPoint(pointer.PointerPosition);
                bool leftAlt = pointer.KeyHeld(KeyCode.LeftAlt), alt = leftAlt || pointer.KeyHeld(KeyCode.RightAlt);
                WorldObject victim = _world.MainPointerTarget(point, alt);
                if (IsAttackClick(victim, leftAlt, alt))
                    Attack(victim, pointer.KeyHeld(KeyCode.LeftShift) || pointer.KeyHeld(KeyCode.RightShift), pointer.CalledShot);
            }
            if (!offTurn && pressed && !_world.IsUiOpen && !PointerOverUi())
            {
                Vector3 w = _cam.ScreenToWorldPoint(pointer.PointerPosition);
                WorldObject hit = _world.SleeperFor(_world.World.ObjectUnder(w));
                // An order from a follower's portrait waits for its target: the click is the target's.
                if (_world.IsOrderingFollower)
                {
                    _world.CompleteFollowerOrder(w);
                    return;
                }

                // An item being aimed (intgame.c:3020): the click on an object is its target; the mode ends.
                if (_world.IsTargetingItem)
                {
                    if (hit) _world.ApplyItemAt(hit, pointer.KeyHeld(KeyCode.LeftControl));
                    // A charge takes the ground as well (item_ui.c:198): the tile under the pointer.
                    else if (_world.AimedItemTakesTiles) _world.ApplyItemAtTile(_world.WorldToTileRender(w));
                    return;
                }

                // A skill of the bar being aimed (intgame.c:2915): the click is its target, and nothing else.
                if (_world.IsTargetingSkill)
                {
                    bool control = pointer.KeyHeld(KeyCode.LeftControl) || pointer.KeyHeld(KeyCode.RightControl);
                    _world.ApplySkillAt(hit, _world.WorldToTileRender(w), control);
                    return;
                }
                if (AimAt(hit, w)) return;
                if (_world.LogPortals && hit != null && hit.Type == ObjectType.Portal) // diagnostic (toggle on the demo)
                    Debug.Log($"[Portal] '{hit.DisplayName}' tile={hit.Tile} " +
                              $"{(((hit.ArtId >> 10) & 1) == 1 ? "WINDOW" : "door")} num={(hit.ArtId >> 19) & 0x1FF} " +
                              $"rot={(hit.ArtId >> 11) & 7} frame={(hit.ArtId >> 14) & 0x1F} openable={hit.PortalOpenable} " +
                              $"useScript={hit.UseScriptNum} aid=0x{hit.ArtId:X8}");
                LeftClick(pointer, w);
                _repeatPrimary = _combatTarget && pointer.PointerDevice != Controls.InputDeviceKind.Touch;
                _nextPrimaryRepeat = Time.unscaledTime + 0.25f;
            }

            // The secondary button (ui/intgame.c:2749, on its release): it never acts on what is under the
            // pointer — it cancels a targeting, leaves combat mode, stops the player and turns it to the
            // pointer. The button also drags the view (ours), so only a press let go in place counts.
            if (pointer.Down(Controls.PointerButton.Secondary)) _secondaryPress = pointer.PointerPosition;
            bool rightClick = pointer.Up(Controls.PointerButton.Secondary)
                && (pointer.PointerPosition - _secondaryPress).sqrMagnitude < ClickSlop * ClickSlop;
            if (!offTurn && rightClick && !_world.IsUiOpen && !PointerOverUi())
            {
                if (_world.IsOrderingFollower) { _world.CancelFollowerOrder(); return; } // intgame.c:3064
                if (_world.IsTargetingSkill) { _world.CancelSkillTargeting(); return; }  // intgame.c:2922
                if (_world.IsTargetingItem) { _world.CancelItemTargeting(); return; }    // intgame.c:3030
                if (_world.IsTargetingThrow || _world.IsTargetingSpell) { _world.CancelSpellTargeting(); _pendingCastTarget = null; _path.Clear(); return; } // right-click cancels a cast
                Vector3 w = _cam.ScreenToWorldPoint(pointer.PointerPosition);
                // A finger's hold or tap of two is the player's way to attack (Controls.TouchSettings): on
                // a creature it does that; anywhere else it is the secondary button.
                WorldObject hit = pointer.PointerDevice == Controls.InputDeviceKind.Touch ? _world.World.ObjectUnder(w) : null;
                if (CanAttack(hit) && !hit.IsFollower) Attack(hit, false);
                else RightClick(w);
            }

            // R is the combat mode; Tab toggles real-time ↔ turn-based; Enter ends the player's turn
            // (turn-based). Gameplay layer + the IsUiOpen guard (the IMGUI dialog/loot panels don't push
            // contexts yet) — the chargen name field types Tabs/Enters, and hotkeys shouldn't fire under UI.
            if (!_world.IsUiOpen)
            {
                Controls.InputMap input = Controls.InputMap.Instance;
                if (!offTurn && input.Down(Controls.GameAction.CombatMode)) _world.ToggleCombatMode();
                if (input.Down(Controls.GameAction.ToggleCombatMode)) _world.Combat.ToggleMode();
                if (input.Down(Controls.GameAction.EndTurn)) _world.TryEndPlayerTurn();
            }

            // Turn-based: the turn advances by itself only when the player's points are FULLY spent
            // (engine combat.c); partial leftovers wait for the player — move, act, or Enter to pass.
            {
                var cmTb = _world.Combat;
                bool tbActive = cmTb.TurnBasedActive;
                if (tbActive && cmTb.IsTurn(_world.LocalCritter) && cmTb.ActionPoints <= 0 && !_anim.IsPlayingOnce && !_world.IsWeaponActionPending(_world.Player) && !_world.IsThrowPending(_world.Player) && !_world.IsCastingSpell(_world.LocalCritter))
                    cmTb.EndTurn();

                // A NEW turn starts from scratch (the engine's TB contract): nothing carries over from
                // the last one — no leftover walk path, no plotted route, no auto-resumed attack target.
                if (tbActive && cmTb.TurnSequence != _lastTurnSequence)
                {
                    _lastTurnSequence = cmTb.TurnSequence;
                    if (cmTb.Current == _world.LocalCritter)
                    {
                        _path.Clear();
                        _route.Clear();
                        _combatTarget = null;
                        SetClip(AnimStand);
                    }
                }
                else if (!tbActive) _lastTurnSequence = -1;
            }

            // Walk-to-cast: the moment we step into range of the pending spell target, stop and cast it.
            if (!offTurn && _pendingCastTarget && _world.SpellTargetInRange(_pendingCastTarget))
            {
                WorldObject castAt = _pendingCastTarget;
                _pendingCastTarget = null; _path.Clear();
                _world.ResolveSpellAt(castAt);
            }

            if (_world.IsCastingSpell(_world.LocalCritter)) return;

            // A plotted map route feeds the walk leg by leg: when the current leg's path runs dry,
            // pathfind to the next waypoint (engine town-map travel appends walk goals the same way).
            if (!cmGate.IsTurn(_world.LocalCritter)
                || (_world.LocalCritter != null && !Combat.CombatStats.CanMove(_world.LocalCritter)))
            {
                _path.Clear();
                _route.Clear();
            }
            if (_path.Count == 0 && _route.Count == 0) _onRoute = false;
            if (_path.Count == 0 && _route.Count > 0)
            {
                Vector2Int leg = _route.Dequeue();
                _prevTile = CurrentTile();
                _stepStarted = false;
                _path.AddRange(Pathfinding.FindPath(_prevTile, leg, Movement));
            }

            if (_path.Count > 0 && !_stepStarted)
            {
                // A route's gait is the one of the moment it was set out on (anim_goal_move_to_tile reads
                // the keys once, anim.c:13337).
                bool wantsRun = _onRoute ? _routeRuns : WantsRun;
                _stepGait = CritterMovement.Gait(_world.Player, _world.LocalCritter, wantsRun && CritterMovement.CanRun(_world.Player, _world.LocalCritter));
                if (!cmGate.CanSpend(_world.LocalCritter, _stepGait == CritterMovement.Run ? 1 : 2))
                {
                    _path.Clear();
                    SetClip(AnimStand);
                    return;
                }
                MovementStep state = Movement.PrepareStep(_prevTile, _path[0], this);
                if (state == MovementStep.Waiting || state == MovementStep.Interrupted) return;
                if (state == MovementStep.Blocked)
                {
                    _pos = _prevTile;
                    _path.Clear();
                    if (cmGate.TurnBasedActive) _combatTarget = null;
                    else _nextAttackPathTime = Time.time + Combat.NpcCombatant.ApproachRetrySeconds;
                    Reposition();
                }
                else _stepStarted = true;
            }
            if (_path.Count > 0)
            {
                Vector2Int target = _path[0];
                _facing = IsoProjection.DirFromDelta(target.x - _prevTile.x, target.y - _prevTile.y);
                SetClip(_stepGait);

                Vector2 delta = new Vector2(target.x - _pos.x, target.y - _pos.y);
                float dist = delta.magnitude;
                float step = _movementSpeed * _anim.RateMultiplier * Time.deltaTime;
                if (dist <= step || dist < 1e-4f)
                {
                    if (CompleteStep(target)) return;
                }
                else
                {
                    _pos += delta / dist * step;
                    Reposition();
                }
            }
            else
            {
                if (_turnTo >= 0) { _facing = _turnTo; _turnTo = -1; }
                SetClip(AnimStand);
                if (_pendingGround) // the walk to a place on the ground is over: the errand, if it got there
                {
                    _pendingGround = false;
                    System.Action errand = _pendingAct;
                    _pendingAct = null;
                    if (errand != null && IsAdjacent(CurrentTile(), _pendingTile)) errand();
                }
                if (_pendingTarget != null) // arrived (or path was empty): act if we made it adjacent
                {
                    System.Action errand = _pendingAct;
                    _pendingAct = null;
                    if (errand != null ? IsAdjacent(CurrentTile(), _pendingTile) : InUseRange(_pendingTarget, CurrentTile()))
                    {
                        if (errand != null) errand();
                        else Act(_pendingTarget);
                    }

                    _pendingTarget = null;
                }
                if (_pendingCastTarget != null) // path exhausted but still out of range → abandon the cast
                {
                    _pendingCastTarget = null;
                    _world.CancelSpellTargeting();
                }
            }

            if (!_world.ViewingCharacter) UpdateCombat();
        }

        // Whether a world-space click point lands on the player's own sprite (self-cast targeting) — the same
        // AABB narrow-phase WorldState.ObjectUnder uses for every other object.
        private bool OverSelf(Vector3 w)
        {
            if (!_sr || !_sr.sprite) return false;
            Bounds b = _sr.bounds;
            return w.x >= b.min.x && w.x <= b.max.x && w.y >= b.min.y && w.y <= b.max.y;
        }

        // The same order approaches and attacks in either combat mode.
        private void UpdateCombat()
        {
            if (!_combatTarget || _world.IsCastingSpell(_world.LocalCritter) || _world.IsThrowPending(_world.Player) || _world.IsWeaponActionPending(_world.Player)) return;
            if (_combatTarget.IsDead || _combatTarget.Off || (_combatTarget.ObjectFlags & 3) != 0 || ObjectBreakage.IsBusted(_combatTarget))
            {
                _combatTarget = null;
                return;
            }

            var cm = _world.Combat;
            var me = _world.LocalCritter;
            bool tb = cm.TurnBasedActive;
            if (!cm.IsTurn(me)) return;

            // Stunned / knocked down / unconscious → can't act (counted down in Update, every frame).
            if (me != null && !Combat.CombatStats.CanAttack(me))
            { SetClip(AnimStand); if (tb && cm.IsTurn(me)) cm.EndTurn(); return; }

            // In weapon range (melee = adjacent, ranged = within range + clear line of sight)?
            if (!Combat.CombatGeometry.InAttackRange(CurrentTile(), _combatTarget.Tile, _weapon.Range, _isWalkable))
            {
                // AG_ATTEMPT_ATTACK never moves: out of reach, the order is dropped. (In real time the
                // repeating attack takes it over and closes in, as with the engine's auto-attack.)
                if (_attackInPlace) { _combatTarget = null; return; }
                if (!Combat.CombatStats.CanMove(me))
                {
                    if (tb) _combatTarget = null;
                    return;
                }
                if (_path.Count == 0 && (tb || Time.time >= _nextAttackPathTime))
                {
                    _prevTile = CurrentTile();
                    _stepStarted = false;
                    _path.AddRange(Pathfinding.FindCombatPath(_prevTile, _combatTarget.Tile, Movement, adjacent: true));
                    if (_path.Count == 0)
                    {
                        if (tb) _combatTarget = null;
                        else _nextAttackPathTime = Time.time + Combat.NpcCombatant.ApproachRetrySeconds;
                    }
                }
                return;
            }

            if (_anim.IsPlayingOnce) return;                                  // a swing is mid-animation — let it finish
            // Out of ammo (checked against real ammo items in the pack) → fists, re-approach.
            if (_weapon.UsesAmmo && !Combat.Ammunition.Has(_world.Player, _weapon)) { _weapon = Combat.Weapon.Unarmed(); return; }

            _path.Clear(); // in range: stop and face the target
            _facing = IsoProjection.DirFromDelta(_combatTarget.Tile.x - CurrentTile().x, _combatTarget.Tile.y - CurrentTile().y);
            SetClip(AnimStand);

            StartAttack(_combatTarget, tb);
        }

        // Allocate the repeat callback only for a swing, including its original target.
        private void StartAttack(WorldObject target, bool tb)
        {
            bool AutoAttack() => _world.Gameplay.AutoAttack && (_world.Player.CritterFlags & 0x10000000) == 0;
            bool Repeat() => !_world.ViewingCharacter && _combatTarget == target && AutoAttack();
            if (!_world.TryWeaponAttack(_world.Player, target, _weapon, _anim, _facing, canRepeat: Repeat, location: _attackLocation)
                || tb || !AutoAttack() || _weapon.Boomerangs)
                _combatTarget = null;
        }

        internal bool WantsRun
        {
            get
            {
                Controls.GameInput keys = Controls.GameInput.Instance;
                bool control = keys.KeyHeld(KeyCode.LeftControl) || keys.KeyHeld(KeyCode.RightControl);
                return _world.Gameplay.AlwaysRun ? !control : (control || _numLock);
            }
        }

        internal void Retaliate(WorldObject attacker)
        {
            if (!_world.ViewingCharacter && _world.Gameplay.AutoAttack && !_world.Combat.TurnBasedActive && IsIdle && attacker && !attacker.IsDead)
                Attack(attacker, false);
        }

        /// <summary>Walk a plotted waypoint route (the map's travel button) — replaces any current
        /// movement; a manual click cancels the rest of the route.</summary>
        public void SetRoute(IEnumerable<Vector2Int> waypoints)
        {
            _route.Clear();
            _path.Clear();
            foreach (Vector2Int w in waypoints) _route.Enqueue(w);
            _onRoute = _route.Count > 0;
            _routeRuns = WantsRun;
        }

        private bool CompleteStep(Vector2Int target)
        {
            if (!_world.Combat.TrySpend(_world.LocalCritter, _stepGait == CritterMovement.Run ? 1 : 2))
            {
                _path.Clear();
                return false;
            }
            _pos = target;
            _prevTile = target;
            _stepStarted = false;
            _path.RemoveAt(0);
            Reposition();
            if (_onRoute) _world.KeepRouteWalkerInView();
            _world.NotifyFootstep(_world.Player, target);
            return Movement.FinishStep(target, this);
        }

        void IMovementGoal.InterruptMovement()
        {
            _route.Clear();
            _path.Clear();
            _stepStarted = false;
            _pendingTarget = null;
            _combatTarget = null;
            if (_pendingCastTarget) _world.CancelSpellTargeting();
            _pendingCastTarget = null;
            SetClip(AnimStand);
        }

        public void WarpTo(Vector2Int tile)
        {
            _path.Clear();
            _pendingTarget = null;
            _combatTarget = null;
            _pos = tile;
            _prevTile = tile;
            SetClip(AnimStand);
            Reposition();
        }

        /// <summary>The render-space tile the player currently occupies.</summary>
        public Vector2Int Tile => CurrentTile();

        // Look along the actual path, including detours. This only predicts data demand.
        internal Vector2Int StreamingTarget => _path.Count == 0 ? Tile : _path[Mathf.Min(31, _path.Count - 1)];

        private Vector2Int CurrentTile() => new Vector2Int(Mathf.RoundToInt(_pos.x), Mathf.RoundToInt(_pos.y));

        /// <summary>combat_move_cost asks for the exact tile or an adjacent one. The preview
        /// returns zero for an unreachable tile even if BuildPath can redirect the click.</summary>
        internal int StepsTo(Vector2Int tile, bool nextTo)
        {
            ActorTraversal movement = Movement;
            Vector2Int start = CurrentTile();
            return nextTo
                ? Pathfinding.FindPathAdjacent(start, tile, movement).Count
                : Pathfinding.FindPath(start, tile, movement).Count;
        }

        private static bool IsAdjacent(Vector2Int a, Vector2Int b)
            => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y)) <= 1; // same tile or one of the 8 neighbours

        // True when the cursor is over a UGUI element (the HUD bar, a button, an open window) — the click is
        // consumed by the UI, so it must NOT also drive world movement/interaction.
        private static bool PointerOverUi() => Controls.PointerUi.IsOverUi();

        /// <summary>What the player is after, for probes: the creature being attacked, the thing being
        /// walked to, how many times an attack was ordered, the way the player faces and whether
        /// anything is under way.</summary>
        public string DescribeIntent()
            => $"attacking={(_combatTarget ? _combatTarget.DisplayName : "none")} goingto={(_pendingTarget ? _pendingTarget.DisplayName : "none")}"
                + $" attackorders={_attackOrders} facing={_facing} idle={IsIdle}";

        // ── the two verbs of the pointer ───────────────────────────────────────────────────────────────

        // Every piece of scenery answers a click with the use goal, script or no script (intgame.c:3364):
        // the player goes up to it.
        private static bool HasPrimaryAction(WorldObject o)
            => Interaction.CanInteract(o) || Interaction.IsContainer(o) || Interaction.IsCorpse(o)
                || Interaction.CanTalk(o) || Interaction.HasUseScript(o) || Interaction.IsItem(o) || Interaction.IsBed(o)
                || IsScenery(o);

        private static bool IsScenery(WorldObject o) => o && o.Type == ObjectType.Scenery && !o.Off;

        // sub_428930 / sub_428A10 (anim.c:6504, retail 0x428A10): scenery is used from two tiles away
        // when nothing stands in the line; everything else from the next tile.
        // A creature is spoken to from under five tiles, with or without a wall between (sub_42AE10,
        // anim.c:7985, retail 0x42AE10).
        private bool InUseRange(WorldObject target, Vector2Int from)
        {
            if (Interaction.CanTalk(target))
                return Mathf.Max(Mathf.Abs(from.x - target.Tile.x), Mathf.Abs(from.y - target.Tile.y)) < ArcanumSectorDemo.TalkRange;
            if (IsAdjacent(from, target.Tile)) return true;
            if (!IsScenery(target)) return false;
            return Mathf.Max(Mathf.Abs(from.x - target.Tile.x), Mathf.Abs(from.y - target.Tile.y)) <= 2
                && !_world.SightBlocked(from, target.Tile, target);
        }

        private static bool CanAttack(WorldObject o) => Interaction.IsCritter(o) && o.EnsureCritter() != null;

        /// <summary>The player has an attack under way (the engine's AG_ATTACK / AG_ATTEMPT_ATTACK goal).</summary>
        public bool IsAttacking => _combatTarget || (_anim && _anim.IsPlayingAttack);

        /// <summary>Forgets whom the player was attacking.</summary>
        public void DropCombatTarget() => _combatTarget = null;

        // Nothing under way: no walk, no errand, no attack, no swing or cast being played.
        internal bool IsIdle => _path.Count == 0 && _route.Count == 0 && !_pendingTarget && !_combatTarget
            && !_pendingGround && !_pendingCastTarget && !_anim.IsPlayingOnce;

        // The primary button in the world (ui/intgame.c sub_54ED30, 0x54ED30): the thing's own action,
        // or a walk to the spot. In combat mode a living creature is attacked, whatever it thinks of the
        // player — a follower only with the left Alt held, which also lets the dead be looted; Shift
        // attacks from where the player stands.
        // A throw or a spell being aimed takes the click: at the thing clicked, or at the ground there.
        private bool AimAt(WorldObject hit, Vector3 w)
        {
            if (_world.IsTargetingThrow)
            {
                _world.ThrowSelectedItemAt(hit ? hit.Tile : _world.WorldToTileRender(w));
                return true;
            }

            if (!_world.IsTargetingSpell) return false;
            // Casting: a ground-targeted spell (location/area, e.g. Wall of Fire) lands on the clicked
            // tile — the clicked critter's tile if you clicked one, else the ground under the cursor. A
            // single-target spell needs a critter: in range casts now, a reachable out-of-range one walks
            // into range then casts (walk-to-cast), a click on nothing cancels.
            if (_world.IsTargetingGroundSpell)
            {
                Vector2Int tile = hit != null ? hit.Tile : _world.WorldToTileRender(w);
                Vector3 point = hit != null ? hit.transform.position : w;
                _pendingCastTarget = null;
                _world.ResolveSpellAtTile(tile, point);
            }
            // Clicking yourself casts on yourself. The player sprite isn't in the clickable-object
            // index (ObjectUnder never returns it), so hit-test our own sprite bounds — a tile
            // comparison doesn't work because the body/head sits tiles above the feet in iso.
            else if (ReferenceEquals(hit, _world.Player) || (hit == null && OverSelf(w)))
            {
                _pendingCastTarget = null;
                _world.ResolveSpellAt(_world.Player);
            }
            else if (hit)
            {
                Controls.GameInput input = Controls.GameInput.Instance;
                if (!_world.CanAimSpellAt(hit, input.KeyHeld(KeyCode.LeftAlt) || input.KeyHeld(KeyCode.RightAlt))) return true;
                if (_world.SpellTargetInRange(hit))
                {
                    _pendingCastTarget = null;
                    _world.ResolveSpellAt(hit);
                }
                else
                {
                    _pendingCastTarget = hit;
                    _pendingTarget = null;
                    BuildPathAdjacent(hit.Tile);
                }
            }
            else
            {
                _pendingCastTarget = null;
                _world.ResolveSpellAt(hit); // single-target on nothing → cancels
            }

            return true;
        }

        /// <summary>The primary button on an object that was not picked in the world — a follower's
        /// portrait (intgame.c <c>sub_54EA80</c>): what is being aimed is aimed at it, otherwise it is
        /// the click on the object itself. Nothing while it is another's turn.</summary>
        public void ClickOn(WorldObject hit)
        {
            if (!hit || !_world || _world.IsUiOpen || _world.IsOrderingFollower) return;
            Character.Critter me = _world.LocalCritter;
            if (me == null || (_world.Combat.TurnBasedActive && !_world.Combat.IsTurn(me)) || !Combat.CombatStats.CanAct(me)) return;
            Vector3 at = hit.transform.position;
            if (AimAt(hit, at)) return;
            ClickObject(Controls.GameInput.Instance, hit, at);
        }

        private void LeftClick(Controls.GameInput keys, Vector3 w)
        {
            bool alt = keys.KeyHeld(KeyCode.LeftAlt) || keys.KeyHeld(KeyCode.RightAlt);
            ClickObject(keys, _world.MainPointerTarget(w, alt), w);
        }

        /// <summary>Where the player faces, or is about to once it stands.</summary>
        public int Facing => _turnTo >= 0 ? _turnTo : _facing;

        /// <summary>Whatever the player was doing is dropped (<c>sub_424070</c> at the top priority): the
        /// walk past the step being taken, the errand, the attack.</summary>
        public void DropEverything()
        {
            if (_path.Count > 1) _path.RemoveRange(1, _path.Count - 1);
            _route.Clear();
            _pendingTarget = null;
            _pendingAct = null;
            _pendingCastTarget = null;
            _combatTarget = null;
            _repeatPrimary = false;
        }

        /// <summary>The standing pose has changed (the crouch of a concealed player): compose it anew.</summary>
        public void RefreshStance() => _clipAnim = -1;

        /// <summary>For the developer tools: the animation of the clip being shown.</summary>
        public string DescribeClip() => _clipAnim.ToString();

        /// <summary>Turns the player, where it stands, to a tile (the facing is taken once it stands).</summary>
        public void FaceTile(Vector2Int tile)
        {
            Vector2Int here = CurrentTile();
            if (tile != here) _turnTo = IsoProjection.LocationRot(tile.x - here.x, tile.y - here.y);
        }

        /// <summary>Plays one of the body's action clips through once, where the player stands (the
        /// pick-pocket fumble, anim 12).</summary>
        public void PlayAction(int anim)
        {
            if (_turnTo >= 0) { _facing = _turnTo; _turnTo = -1; }
            uint artId = CritterArtResolver.WithAnimRotation(_baseArtId, anim, _facing);
            if (!_world.CombatEngaged) artId &= ~0xFu;
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps)) return;
            _clipAnim = -1; // the standing clip is put back when this one is through
            _anim.PlayOnce(frames, fps, null, artId: artId);
        }

        /// <summary>Walks up to the object and then does the errand — at once when already beside it
        /// (the walk of a use-item goal). Any other click, or the secondary button, drops it.</summary>
        public void ApproachThen(WorldObject target, System.Action errand)
        {
            if (!target || errand == null) return;
            _combatTarget = null;
            _pendingCastTarget = null;
            _turnTo = -1;
            if (IsAdjacent(CurrentTile(), target.Tile))
            {
                _pendingTarget = null;
                _pendingAct = null;
                errand();
                return;
            }

            _pendingTarget = target;
            _pendingTile = target.Tile;
            _pendingAct = errand;
            BuildPathAdjacent(target.Tile);
        }

        /// <summary>Walks to within a tile of a place and then does the errand — at once when already
        /// there (<c>AG_USE_ITEM_ON_TILE</c>, anim.c:1321: range 1). Any other click drops it.</summary>
        public void ApproachTileThen(Vector2Int tile, System.Action errand)
        {
            if (errand == null) return;
            _combatTarget = null;
            _pendingCastTarget = null;
            _pendingTarget = null;
            _turnTo = -1;
            if (IsAdjacent(CurrentTile(), tile))
            {
                _pendingAct = null;
                _pendingGround = false;
                errand();
                return;
            }

            _pendingTile = tile;
            _pendingAct = errand;
            _pendingGround = true;
            BuildPathAdjacent(tile);
        }

        // The primary button on what was picked (nothing: the ground at w).
        private void ClickObject(Controls.GameInput keys, WorldObject hit, Vector3 w)
        {
            _turnTo = -1;
            _pendingAct = null; // a new click drops the errand of the last one
            _pendingGround = false;
            bool leftAlt = keys.KeyHeld(KeyCode.LeftAlt), alt = leftAlt || keys.KeyHeld(KeyCode.RightAlt);
            bool shift = keys.KeyHeld(KeyCode.LeftShift) || keys.KeyHeld(KeyCode.RightShift);
            bool combat = _world.CombatEngaged;

            // A creature that is attacking the party: the click switches combat mode on and attacks it
            // (intgame.c:3308).
            if (!combat && CanAttack(hit) && _world.IsAttackingParty(hit)) combat = _world.EnterCombatMode();

            // A finger has one button, and the player chose a menu for it (Controls.TouchSettings): a tap
            // on a creature offers to talk or to attack, in combat mode or out of it.
            bool finger = keys.PointerDevice == Controls.InputDeviceKind.Touch;
            if (finger && Controls.TouchSettings.Secondary == Controls.TouchSecondary.ActionMenu
                && CanAttack(hit) && !hit.IsFollower && OfferActions(hit))
            {
                return; // the menu acts when a button of it is pressed
            }

            if (combat && ((alt && ObjectBreakage.IsWeaponTarget(hit)) || CanAttack(hit)))
            {
                if (IsAttackClick(hit, leftAlt, alt)) Attack(hit, shift, keys.CalledShot);
            }
            else if (combat && Interaction.IsCorpse(hit) && !alt)
            {
                // The dead are not for a click in combat mode (retail 0x54ef7a).
            }
            else if (HasPrimaryAction(hit))
            {
                PrimaryAction(hit);
            }
            else
            {
                _pendingTarget = null; _combatTarget = null; // a plain move cancels queued action + combat
                BuildPath(_world.WorldToTileRender(w));      // click ground → walk there
            }
        }

        // The secondary button let go over the world, nothing being aimed (ui/intgame.c:2749-2800).
        private void RightClick(Vector3 w)
        {
            Character.Critter me = _world.LocalCritter;
            if (me == null || !Combat.CombatStats.CanAct(me)) return; // stoned, paralysed, stunned, down
            _pendingAct = null;

            // Out of combat mode — only from a standstill; a click that finds the player busy just stops it.
            // Out of that mode already, the same click from a standstill ends the player's hiding
            // (intgame.c:2766).
            if (_world.CombatEngaged) { if (IsIdle) _world.ToggleCombatMode(); }
            else _world.RevealOnSecondaryClick(IsIdle);

            // sub_424070(pc, 3): the walk, the errand and the attack are dropped, at whatever point they
            // are. A projectile already released keeps travelling after its attack clip is interrupted.
            if (_path.Count > 1) _path.RemoveRange(1, _path.Count - 1); // the step being taken is finished
            _route.Clear();
            _pendingTarget = null;
            _pendingCastTarget = null;
            _combatTarget = null;
            _repeatPrimary = false;
            _anim.InterruptAttack();
            if (_anim.IsPlayingOnce) return;

            // The player turns to the tile under the pointer (location_rot) — from where it comes to stand.
            Vector2Int tile = _world.WorldToTileRender(w), here = _path.Count > 0 ? _path[0] : CurrentTile();
            _turnTo = IsoProjection.LocationRot(tile.x - here.x, tile.y - here.y);
        }

        // The primary button on a thing — walk-to-then-act: act now if already within reach of it, else
        // path towards it and act on arrival. The walk to scenery ends as soon as it can be used.
        private void PrimaryAction(WorldObject hit)
        {
            // A polymorphed player opens no container and loots no body, in combat mode or out of it
            // (intgame.c:3337, :3437, :3482), and uses no scenery in combat mode (:3360) — out of it
            // scenery is used whatever the shape (:3444).
            if ((_world.Player.SpellFlags & 0x20000) != 0
                && (Interaction.IsContainer(hit) || Interaction.IsCorpse(hit) || (IsScenery(hit) && _world.CombatEngaged))) return;
            // The talk goal does not begin for one who cannot be spoken to (sub_42ACD0).
            if (Interaction.CanTalk(hit) && !_world.TalkGoalAllows(hit)) return;
            if (InUseRange(hit, CurrentTile()))
            {
                _pendingTarget = null;
                Act(hit);
                return;
            }

            _pendingTarget = hit;
            _pendingTile = hit.Tile;
            BuildPathAdjacent(hit.Tile);
            if (!IsScenery(hit)) return;
            while (_path.Count > 0 && InUseRange(hit, _path.Count >= 2 ? _path[_path.Count - 2] : CurrentTile()))
                _path.RemoveAt(_path.Count - 1);
        }

        private bool IsAttackClick(WorldObject target, bool leftAlt, bool alt)
        {
            if (alt && ObjectBreakage.IsWeaponTarget(target))
                return target.Type != ObjectType.Wall && !ObjectBreakage.IsBusted(target)
                    && (target.Type != ObjectType.Container || (_world.Player.SpellFlags & 0x20000) == 0);
            return CanAttack(target) && (leftAlt || _world.CombatPcLeader(target) != _world.Player);
        }

        // An attack on a creature or obstacle (AG_ATTACK or AG_ATTEMPT_ATTACK in place).
        // Whoever attacks is in combat mode.
        private void Attack(WorldObject hit, bool inPlace, Combat.HitLocation location = Combat.HitLocation.Torso)
        {
            if (!_world.EnterCombatMode()) return;
            if ((_world.Player.SpellFlags & 4) != 0)
            {
                _world.ShowHudMessage(UI.UiMessageKind.Feedback, _world.InterfaceLine(25));
                return;
            }
            _attackOrders++;
            // intgame.c:3551: what the player was doing is interrupted before the attack is queued.
            _path.Clear(); _route.Clear(); _pendingCastTarget = null;
            _combatTarget = hit; _pendingTarget = null;
            _attackInPlace = inPlace;
            _attackLocation = location;
            _nextAttackPathTime = 0f;
            _weapon = Combat.WeaponResolver.For(_world.Player, Combat.Weapon.Unarmed());
            // This order can start a turn-based encounter during the click. Preserve it when Update
            // observes the new turn, just as when the order was issued in an existing fight.
            if (_world.Combat.Mode == Combat.CombatMode.TurnBased && _world.Combat.Current == _world.LocalCritter)
                _lastTurnSequence = _world.Combat.TurnSequence;
            _world.TrackPlayerAttack(hit);
        }

        // To talk or to attack, as the menu a tap brings up over a creature's head
        // (Controls.TouchSecondary.ActionMenu). The creature may be gone by the time one is chosen.
        private bool OfferActions(WorldObject hit)
        {
            var actions = new List<UI.TouchAction>(2);
            if (HasPrimaryAction(hit)) actions.Add(new UI.TouchAction(PrimaryName(hit), () => { if (hit && HasPrimaryAction(hit)) PrimaryAction(hit); }));
            actions.Add(new UI.TouchAction("Attack", () => { if (CanAttack(hit)) Attack(hit, false); }));
            // The top of its picture, or where it stands when it has none.
            Vector3 head = hit.View ? new Vector3(hit.View.bounds.center.x, hit.View.bounds.max.y, 0f) : hit.transform.position;
            return _world.OfferActions(_cam.WorldToScreenPoint(head), hit.DisplayName, actions);
        }

        // What Act does first with a thing is what its button is called.
        private static string PrimaryName(WorldObject o)
        {
            if (Interaction.CanInteract(o)) return o.IsOpen ? "Close" : "Open";
            if (Interaction.CanTalk(o)) return "Talk";
            if (Interaction.IsContainer(o)) return "Open";
            if (Interaction.IsCorpse(o)) return "Loot";
            if (Interaction.IsItem(o)) return "Pick up";
            if (Interaction.IsBed(o)) return "Sleep";
            return "Use";
        }

        // Perform the queued interaction once the player is in range.
        private void Act(WorldObject o)
        {
            // For anything but a bed, a door and a container, a use script runs first (levers, signs). If
            // it handled the use, the default behaviour is skipped.
            // A bed is not used like other scenery (anim.c:6603, retail 0x428A10): two action points, then
            // the sleep interface — which asks the bed's use script itself, once.
            if (Interaction.IsBed(o))
            {
                if (_world.Combat.TrySpend(_world.LocalCritter, 2)) _world.UseBed(o);
                return;
            }

            // A door has its own order of things: the lock before the action points and the script.
            if (Interaction.CanInteract(o))
            {
                UseDoor(o);
                return;
            }

            // Speaking costs nothing and asks no use script (the talk goal, anim.c:808): the creature's
            // dialog script and the generic greeting have it from here.
            if (Interaction.CanTalk(o))
            {
                if (_world.TalkGoalAllows(o)) _world.StartDialog(o);
                return;
            }

            // Using scenery costs two action points like opening a container (sub_428A10, anim.c:6558).
            bool pickup = Interaction.IsItem(o);
            if ((pickup || Interaction.IsContainer(o) || Interaction.IsCorpse(o) || IsScenery(o))
                && !_world.Combat.TrySpend(_world.LocalCritter, pickup ? 1 : 2)) return;

            // A container asks its lock before its use script (sub_572370): the world does both.
            if (Interaction.IsContainer(o))
            {
                _world.OpenContainerAsPlayer(o);
                return;
            }

            if (Interaction.HasUseScript(o) && !_world.RunUseScript(o, _world.Player)) return;

            if (Interaction.IsCorpse(o)) _world.LootBodyAsPlayer(o);
            else if (Interaction.IsContainer(o)) _world.OpenLoot(o);
            else if (Interaction.IsItem(o)) _world.PickUpItem(o);
        }

        // The player uses a door (engine AG_OPEN_DOOR / AG_CLOSE_DOOR, documentation_unity/locks.md "Doors").
        // Closing asks nothing, costs nothing and runs no script; only a spell that holds the door stops
        // it (sub_428620). Opening asks the lock first (sub_428750, retail 0x428750): a refused door costs
        // nothing, skips SAP_USE, makes no sound and says nothing. An allowed one costs two action points
        // and runs its use script — a door that leads elsewhere takes the player there — and is then asked
        // once more (sub_428550): only a refusal at that point rattles the lock.
        private void UseDoor(WorldObject door)
        {
            if (door.PortalAnimating) return;
            if (door.IsOpen)
            {
                if ((door.PortalFlags & ObjectLocks.MagicallyHeld) != 0) return;
                Interaction.ToggleDoor(door, _world.World, _world.RefreshWalkabilityOverlay);
                _world.NotifyPortalToggled(door, false);
                return;
            }

            // AG_OPEN_DOOR and AG_ATTEMPT_OPEN_DOOR each run SAP_UNLOCK. Any of
            // those scripts can move the player or remove the door.
            bool Available() => door && !door.Off && (door.ObjectFlags & 1u) == 0 && !door.IsOpen && !door.PortalAnimating;
            bool Attempt()
            {
                if (!Available()) return false;
                Vector2Int delta = door.Tile - CurrentTile();
                return _world.CanOpenPortal(_world.Player, door, IsoProjection.LocationRot(delta.x, delta.y));
            }

            if (!DoorPreflight(Attempt) || !Available()) return;
            if (!_world.Combat.TrySpend(_world.LocalCritter, 2)) return;
            if (Interaction.HasUseScript(door) && !_world.RunUseScript(door, _world.Player)) return;
            if (!Attempt())
            {
                if (Available()) _world.RattleLock(door);
                return;
            }

            if (!Available()) return;
            Interaction.ToggleDoor(door, _world.World, _world.RefreshWalkabilityOverlay);
            _world.NotifyPortalToggled(door, true);
        }

        // sub_428750 repeats a refused attempt through sub_4287E0, ignoring its
        // result. The intermediate sub_428690 check ends the goal on its own.
        internal static bool DoorPreflight(System.Func<bool> attempt)
        {
            if (!attempt())
            {
                attempt();
                return false;
            }
            if (!attempt()) return false;
            if (attempt()) return true;
            attempt();
            return false;
        }

        // A* to the target over the sector's walkable tiles (steering around walls/obstacles).
        private void BuildPath(Vector2Int target)
        {
            var start = CurrentTile();
            ActorTraversal movement = Movement;
            target = _world.World.FindNearestWalkable(target, movement);
            _prevTile = start;
            _path.Clear();
            _route.Clear(); // a manual move abandons the plotted route
            _onRoute = false;
            _stepStarted = false;
            _path.AddRange(Pathfinding.FindPath(start, target, movement));
        }

        // A* to a reachable tile next to an interactable (door/container), approached from our side —
        // not the globally-nearest walkable tile, which can be on the unreachable far side of a wall.
        private void BuildPathAdjacent(Vector2Int objectTile)
        {
            var start = CurrentTile();
            _prevTile = start;
            _path.Clear();
            _route.Clear();
            _onRoute = false;
            _stepStarted = false;
            _path.AddRange(Pathfinding.FindPathAdjacent(start, objectTile, Movement));
        }

        private const int WeaponUnarmed = 1; // TIG_ART_WEAPON_TYPE_UNARMED (fists; 0 = NO_WEAPON / sheathed)

        /// <summary>
        /// Recompose the avatar's armour/weapon/shield bits from a holder's worn items (ports engine item.c
        /// sub_465020 / sub_465AE0): a worn torso armour → its armour code (else underwear), a worn weapon →
        /// its weapon code (else unarmed; the walk clip still sheathes it), a worn shield → the shield bit.
        /// Re-renders the avatar with the new gear. Call after equipping/unequipping.
        /// </summary>
        public void ApplyEquipment(WorldObject holder)
        {
            _weapon = Combat.WeaponResolver.For(holder, Combat.Weapon.Unarmed());
            int armor = 0, weapon = WeaponUnarmed, shield = 0; // defaults: underwear, unarmed, no shield
            if (holder?.Inventory != null)
                foreach (WorldObject it in holder.Inventory)
                {
                    if (it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Armor)) armor = ItemSubtype(it.ArtId);
                    else if (it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Weapon)) weapon = ItemSubtype(it.ArtId);
                    else if (it.InvLocation == EquipmentSlots.LocOf(EquipmentSlots.Shield) && it.Type == ObjectType.Armor) shield = 1;
                }

            uint art = _baseArtId;
            art = (art & ~0xF00000u) | ((uint)(armor & 0xF) << 20);  // CRITTER_ID_ARMOR_SHIFT 20
            art = (art & ~0xFu) | (uint)(weapon & 0xF);              // weapon = low nibble
            art = (art & ~0x80000u) | ((uint)(shield & 1) << 19);    // CRITTER_ID_SHIELD_SHIFT 19
            SetBaseArt(art);
            // The object's CURRENT art id carries what is worn, as in the engine: the greeting reads its
            // armour bits for "Where are your clothes?!" (dialog.c:3650, retail 0x419554) and the footsteps
            // go by them.
            if (holder) holder.ArtId = (holder.ArtId & ~EquipmentArtBits) | (art & EquipmentArtBits);
        }

        private const uint EquipmentArtBits = 0xF00000u | 0x80000u | 0xFu; // armour, shield, weapon

        // The item's subtype (weapon type / armour type) lives in item-art-id bits 6–9 (ITEM_ID_SUBTYPE_SHIFT).
        private static int ItemSubtype(uint itemArtId) => (int)((itemArtId >> 6) & 0xF);

        /// <summary>Swap the base critter art id and force the looping clip to reload, so new gear shows at once.</summary>
        public void SetBaseArt(uint artId)
        {
            _baseArtId = artId;
            _clipAnim = -1; _clipFacing = -1;
        }

        // Swap the looping clip only when the (anim, facing) pair actually changes.
        private void SetClip(int anim)
        {
            // A concealed player stands in its crouch (the goal cleanup sub_42B090, anim.c:8095).
            if (anim == AnimStand) anim = ArcanumSectorDemo.StandAnimOf(_world.Player);
            if (_anim.IsPlayingOnce || (anim == _clipAnim && _facing == _clipFacing)) return;
            uint artId = CritterArtResolver.WithAnimRotation(_baseArtId, anim, _facing);
            // Weapons are sheathed OUT of combat (the engine draws them only in a fight / armed combat mode), so
            // clear the weapon nibble unless we're in combat stance. The walk clip's sheathed set is picked by
            // the resolver's missing-art table (name.c fix_missing_art), not here.
            bool armed = _world.CombatEngaged; // combat.c:1300: the weapon bits follow the combat mode alone
            if (!armed) artId &= ~0xFu;
            if (!_world.TryLoadCombatAnim(artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)) return;
            if (anim != AnimStand && anim != ConcealAnim)
                _movementSpeed = CritterMovement.Speed(motion, fps, _facing, anim == CritterMovement.Run ? ScriptedMoveController.RunSpeed : MoveSpeed);
            _anim.SetClip(frames, fps, artId: artId);
            _clipAnim = anim; _clipFacing = _facing;
        }

        private void Reposition()
        {
            Vector3 p = IsoProjection.TileToWorld(_pos.x, _pos.y, _ppu);
            transform.localPosition = p;
            int gx = Mathf.RoundToInt(_pos.x), gy = Mathf.RoundToInt(_pos.y);
            int order = (gx + gy) * 2 + 2; // +2: sort in front of static objects on the same depth line
            if (_body) _body.SortAt(order);
            else _sr.sortingOrder = order;
        }
    }
}
