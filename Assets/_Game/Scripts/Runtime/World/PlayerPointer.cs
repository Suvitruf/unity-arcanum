using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// What a click or a key in the world means for the player's character: to aim, to attack, to use a thing, to walk, to
    /// stop. It gives the order and knows nothing of the steps; <see cref="PlayerController"/> knows nothing of it.
    /// </summary>
    [DefaultExecutionOrder(-1)] // the order is carried out in the frame of the click
    public sealed class PlayerPointer : MonoBehaviour
    {
        private const float ClickSlop = 5f;       // pixels a button may travel between going down and up and still click
        private const float RepeatSeconds = 0.25f; // a held button orders the attack again

        [Inject] private ClientSettings _settings;
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;
        [Inject] private Targeting _targeting;
        [Inject] private GameTexts _texts;
        [Inject] private FollowerOrders _orders;
        [Inject] private PointerTargets _targets;

        private IPointerWorld _world;
        private PlayerController _player;
        private Camera _cam;
        private Vector2 _secondaryPress; // where the secondary button went down
        private bool _repeats;
        private float _nextRepeat;

        private bool LeftAlt => _input.KeyHeld(KeyCode.LeftAlt);
        private bool Alt => LeftAlt || _input.KeyHeld(KeyCode.RightAlt);
        private bool Shift => _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift);
        private bool Control => _input.KeyHeld(KeyCode.LeftControl) || _input.KeyHeld(KeyCode.RightControl);
        private bool IsFinger => _input.PointerDevice == Controls.InputDeviceKind.Touch;

        // The interface takes a click over it (the HUD bar, a button, an open window), and a window every click there is.
        private bool IsOverWorld => !_world.IsUiOpen && !Controls.PointerUi.IsOverUi(_input);

        private Vector3 Point => _cam.ScreenToWorldPoint(_input.PointerPosition);

        internal void Init(IPointerWorld world, PlayerController player, Camera cam)
        {
            _world = world;
            _player = player;
            _cam = cam;
            _player.Stopped += StopRepeating;
        }

        private void StopRepeating() => _repeats = false;

        /// <summary>The tile under a point of the screen.</summary>
        internal Vector2Int TileAt(Vector2 position) => _world.WorldToTileRender(_cam.ScreenToWorldPoint(position));

        private void Update()
        {
            // Whoever moves the body in the player's place switches the player off (a knock back, an errand, death).
            if (!_cam || !_player || !_player.isActiveAndEnabled) return;
            if (_world.IsUiOpen && !_targeting.IsAtPack) _targeting.Cancel(); // the interface went elsewhere
            if (_input.Down(Controls.PointerButton.Secondary)) _secondaryPress = _input.PointerPosition;
            if (!_input.Held(Controls.PointerButton.Primary) || IsFinger) _repeats = false;
            if (!_player.IsHeld)
            {
                if (FollowPrimary()) return;
                if (FollowSecondary()) return;
            }

            FollowKeys();
        }

        // R is the combat mode, Tab changes between real time and turns, Enter ends the player's turn. Not under a window:
        // the field for a name takes Tab and Enter as well.
        private void FollowKeys()
        {
            if (_world.IsUiOpen) return;
            if (!_player.IsHeld && _keys.Down(Controls.GameAction.CombatMode)) _world.ToggleCombatMode();
            if (_keys.Down(Controls.GameAction.ToggleCombatMode)) _world.Combat.ToggleMode();
            if (_keys.Down(Controls.GameAction.EndTurn) && !_keys.BroadcastPressed(_world.Combat.TurnBasedActive)) _world.TryEndPlayerTurn();
        }

        // True when the click went to what was being aimed.
        private bool FollowPrimary()
        {
            bool isPressed = _input.Down(Controls.PointerButton.Primary);
            if (_repeats && !isPressed && Time.unscaledTime >= _nextRepeat && _player.MayRepeatAttack && IsOverWorld)
            {
                _nextRepeat = Time.unscaledTime + RepeatSeconds;
                WorldObject victim = _targets.InMainMode(Point, Alt);
                if (IsAttackClick(victim)) _player.Attack(victim, Shift, _input.CalledShot);
            }

            if (!isPressed || !IsOverWorld) return false;
            Vector3 w = Point;
            if (_targeting.IsOn && AimAt(_targets.InAim(w, Alt), w)) return true;
            WorldObject hit = _targets.InMainMode(w, Alt);
            if (_world.LogPortals) LogPortal(hit);
            Click(hit, w);
            _repeats = _player.HasCombatTarget && !IsFinger;
            _nextRepeat = Time.unscaledTime + RepeatSeconds;
            return false;
        }

        // The secondary button (ui/intgame.c:2749, on its release): it never acts on what is under the pointer — it cancels
        // a targeting, leaves combat mode, stops the player and turns it to the pointer. The button also drags the view
        // (ours), so only a press let go in place counts. True when it ended a targeting.
        private bool FollowSecondary()
        {
            bool isClick = _input.Up(Controls.PointerButton.Secondary)
                && (_input.PointerPosition - _secondaryPress).sqrMagnitude < ClickSlop * ClickSlop;
            if (!isClick || !IsOverWorld) return false;
            if (_targeting.IsOn) // intgame.c:2855, :2925, :3030, :3064
            {
                _targeting.Cancel();
                return true;
            }

            // A finger's hold or tap of two is the player's way to attack (ClientSettings): on a creature it does that;
            // anywhere else it is the secondary button.
            Vector3 w = Point;
            WorldObject hit = IsFinger ? _world.World.ObjectUnder(w, isFinger: true) : null;
            if (CanAttack(hit) && !hit.IsFollower && hit != _world.Player) _player.Attack(hit, false);
            else SecondaryClick(_world.WorldToTileRender(w));
            return false;
        }

        // The secondary button let go over the world, nothing being aimed (ui/intgame.c:2749-2800).
        private void SecondaryClick(Vector2Int tile)
        {
            Character.Critter me = _world.LocalCritter;
            if (me == null || !CombatStats.CanAct(me)) return; // stoned, paralysed, stunned, down

            // Out of combat mode — only from a standstill; a click that finds the player busy just stops it. Out of that
            // mode already, the same click from a standstill ends the player's hiding (intgame.c:2766).
            if (!_world.CombatEngaged) _world.RevealOnSecondaryClick(_player.IsIdle);
            else if (_player.IsIdle) _world.ToggleCombatMode();
            _player.StopAndTurnTo(tile);
        }

        /// <summary>The primary button on an object that was not picked in the world — a follower's portrait (intgame.c
        /// <c>sub_54EA80</c>): what is being aimed is aimed at it, otherwise it is the click on the object itself. Nothing
        /// while it is another's turn.</summary>
        public void ClickOn(WorldObject hit)
        {
            if (!hit || !_player || _world.IsUiOpen || _targeting.Mode == AimMode.Order) return;
            if (_world.LocalCritter == null || _player.IsHeld) return;
            Vector3 at = hit.transform.position;
            if (!AimAt(hit, at)) Click(hit, at);
        }

        // What is being aimed takes the click: at the thing clicked, or at the ground there.
        private bool AimAt(WorldObject hit, Vector3 w)
        {
            switch (_targeting.Mode)
            {
                case AimMode.Order:
                    _orders.AimAt(w);
                    return true;
                case AimMode.Item: // intgame.c:3020
                    if (hit) _world.ApplyItemAt(hit, _input.KeyHeld(KeyCode.LeftControl));
                    // A charge takes the ground as well (item_ui.c:198): the tile under the pointer.
                    else if (_world.AimedItemTakesTiles) _world.ApplyItemAtTile(_world.WorldToTileRender(w));
                    else _targets.Refuse(w);
                    return true;
                case AimMode.Skill: // intgame.c:2915
                    _world.ApplySkillAt(hit, _world.WorldToTileRender(w), Control);
                    return true;
                case AimMode.Throw:
                    _world.ThrowSelectedItemAt(hit ? hit.Tile : _world.WorldToTileRender(w));
                    return true;
                case AimMode.Spell:
                    AimSpellAt(hit, w);
                    return true;
                default:
                    return false;
            }
        }

        // A spell for the ground (location or area, e.g. Wall of Fire) lands on the tile clicked, that of the thing if
        // one was. Any other needs a creature, and a click on nothing does nothing. Whatever comes of the click, the
        // spell stays aimed until the secondary button (intgame.c:2841).
        private void AimSpellAt(WorldObject hit, Vector3 w)
        {
            if (_targeting.TakesGround)
            {
                _world.ResolveSpellAtTile(hit ? _world.LiveTileOf(hit) : _world.WorldToTileRender(w));
                return;
            }

            if (!hit) _targets.Refuse(w);
            else if (_world.CanAimSpellAt(hit, Alt)) _world.ResolveSpellAt(hit);
            else _world.RefuseAimAt(hit);
        }

        // The primary button in the world (ui/intgame.c sub_54ED30, 0x54ED30), on what was picked or on the ground at w:
        // the thing's own action, or a walk to the spot. In combat mode a living creature is attacked, whatever it thinks
        // of the player — a follower only with the left Alt held, which also lets the dead be looted; Shift attacks from
        // where the player stands. On the player's own picture nothing comes of it (intgame.c:3274).
        private void Click(WorldObject hit, Vector3 w)
        {
            if (hit && hit == _world.Player) return;
            _player.BeginOrder();
            bool isCombat = _world.CombatEngaged;

            // A creature that is attacking the party: the click switches combat mode on and attacks it (intgame.c:3308).
            if (!isCombat && CanAttack(hit) && _world.IsAttackingParty(hit)) isCombat = _world.EnterCombatMode();

            // A finger has one button, and the player chose a menu for it (ClientSettings): a tap on a creature offers to
            // talk or to attack, in combat mode or out of it. The menu acts when a button of it is pressed.
            if (IsFinger && _settings.TouchSecondary == Controls.TouchSecondary.ActionMenu
                && CanAttack(hit) && !hit.IsFollower && OfferActions(hit)) return;

            if (isCombat && ((Alt && ObjectBreakage.IsWeaponTarget(hit)) || CanAttack(hit)))
            {
                if (IsAttackClick(hit)) _player.Attack(hit, Shift, _input.CalledShot);
            }
            else if (isCombat && Interaction.IsCorpse(hit) && !Alt)
            {
                // The dead are not for a click in combat mode (retail 0x54ef7a).
            }
            else if (PlayerUse.Answers(hit))
            {
                _player.Use(hit);
            }
            else
            {
                _player.WalkTo(_world.WorldToTileRender(w));
            }
        }

        private static bool CanAttack(WorldObject o) => Interaction.IsCritter(o) && o.EnsureCritter() != null;

        private bool IsAttackClick(WorldObject target)
        {
            if (Alt && ObjectBreakage.IsWeaponTarget(target))
                return target.Type != ObjectType.Wall && !ObjectBreakage.IsBusted(target)
                    && (target.Type != ObjectType.Container || (_world.Player.SpellFlags & PlayerUse.PolymorphedFlag) == 0);
            return CanAttack(target) && target != _world.Player && (LeftAlt || _world.CombatPcLeader(target) != _world.Player);
        }

        // To talk or to attack, as the menu a tap brings up over a creature's head (Controls.TouchSecondary.ActionMenu).
        // The creature may be gone by the time one is chosen.
        private bool OfferActions(WorldObject hit)
        {
            var actions = new List<UI.TouchAction>(2);
            if (PlayerUse.Answers(hit))
                actions.Add(new UI.TouchAction(_texts.Own(PlayerUse.NameOf(hit)), () => { if (hit && PlayerUse.Answers(hit)) _player.Use(hit); }));
            actions.Add(new UI.TouchAction(_texts.Own("Attack"), () => { if (CanAttack(hit)) _player.Attack(hit, false); }));
            // The top of its picture, or where it stands when it has none.
            Vector3 head = hit.View ? new Vector3(hit.PictureBounds.center.x, hit.PictureBounds.max.y, 0f) : hit.transform.position;
            return _world.OfferActions(_cam.WorldToScreenPoint(head), hit.DisplayName, actions);
        }

        // Diagnostic, switched on in the Inspector of the world.
        private static void LogPortal(WorldObject hit)
        {
            if (!hit || hit.Type != ObjectType.Portal) return;
            Debug.Log($"[Portal] '{hit.DisplayName}' tile={hit.Tile} " +
                      $"{(Interaction.IsWindow(hit) ? "WINDOW" : "door")} num={(hit.ArtId >> 19) & 0x1FF} " +
                      $"rot={(hit.ArtId >> 11) & 7} frame={(hit.ArtId >> 14) & 0x1F} openable={hit.PortalOpenable} " +
                      $"useScript={hit.UseScriptNum} aid=0x{hit.ArtId:X8}");
        }
    }
}
