using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the thing under the pointer would cost in a turn-based fight (documentation/combat-and-characters.md, "The action
    // point bar and the cost under the pointer").
    //
    // The engine asks `combat_check_action_points` (0x4B7790) for the action a left click would begin:
    // when the pointer comes to rest on an object, after its description (tb_ui.c sub_57CCF0 →
    // ui/intgame.c sub_557370 0x557370), and on bare ground for the walk there (sub_551910 0x551910 →
    // combat_check_move_to 0x4B7830). The question changes nothing but the number the bar shows in
    // orange — and in red when the pool is short. It is asked on the player's own turn only.
    public sealed partial class ArcanumSectorDemo
    {
        private const int UseActionPoints = 2;    // combat_check_use_obj 0x4B79A0
        private const int PickUpActionPoints = 1; // combat_check_pick_item 0x4B7A20
        private const int AimedActionPoints = 4;  // combat_check_cast_spell 0x4B7AA0, combat_check_use_skill 0x4B7AE0

        // INTGAME_MODE_MAIN: nothing is being aimed and no follower is being ordered.
        private bool IsMainPointerMode => !IsTargetingSpell && !IsTargetingThrow && !IsTargetingItem
            && !IsTargetingSkill && !IsAimingRepair && !IsOrderingFollower;

        private bool IsPreviewingActionPoints
        {
            get
            {
                Character.Critter me = LocalCritter;
                // sub_557370: an inactive, stoned, paralysed or stunned player asks nothing.
                return me != null && _playerCtrl && Combat.TurnBasedActive && Combat.Current == me && CombatStats.IsActive(me);
            }
        }

        internal void TrackPlayerAttack(WorldObject target)
        {
            if (_hoverCtrl) _hoverCtrl.TrackAttack(_playerCtrl, target);
        }

        // intgame_mode_set asks again on leaving a spell or skill, even over the interface.
        internal void PreviewAimCost()
        {
            if (IsPreviewingActionPoints) Combat.CanSpend(LocalCritter, AimedActionPoints);
        }

        /// <summary>The pointer rests on a thing: the bar shows what a click on it would cost
        /// (<c>sub_557370</c>). Alt changes what the click is, as it does for the click itself.</summary>
        public void PreviewActionPointsOn(WorldObject target)
        {
            if (!target || target == _playerObject || !IsPreviewingActionPoints) return;
            Character.Critter me = LocalCritter;
            if (IsTargetingSpell || IsTargetingSkill || IsAimingRepair)
            {
                Combat.CanSpend(me, AimedActionPoints);
                return;
            }
            if (!IsMainPointerMode) return;

            Controls.GameInput keys = Controls.GameInput.Instance;
            bool leftAlt = keys.KeyHeld(KeyCode.LeftAlt), alt = leftAlt || keys.KeyHeld(KeyCode.RightAlt);
            bool polymorphed = (_playerObject.SpellFlags & 0x20000) != 0; // OSF_POLYMORPHED
            switch (target.Type)
            {
                case ObjectType.Wall:
                case ObjectType.Portal:
                case ObjectType.Scenery:
                    if (alt) Combat.CanSpend(me, AttackPreview(me, target));
                    else if (!polymorphed) Combat.CanSpend(me, UsePreview(target));
                    break;
                case ObjectType.Container:
                    if (!polymorphed) Combat.CanSpend(me, alt ? AttackPreview(me, target) : UsePreview(target));
                    break;
                case ObjectType.Pc:
                case ObjectType.Npc:
                    if (target.IsDead)
                    {
                        if (alt) Combat.CanSpend(me, UsePreview(target));
                    }
                    else if (SpellPcLeader(target) != _playerObject || leftAlt) // critter_pc_leader_get: the chain up to a PC
                    {
                        Combat.CanSpend(me, AttackPreview(me, target));
                    }
                    break;
                case ObjectType.Trap:
                    Combat.CanSpend(me, MovePreview(target.Tile, nextTo: false));
                    break;
                case ObjectType.Projectile:
                    break;
                default: // the ten kinds of item
                    if (!polymorphed)
                    {
                        Combat.CanSpend(me, PickUpActionPoints
                            + (target.Tile != _playerCtrl.Tile ? MovePreview(target.Tile, nextTo: false) : 0));
                    }
                    break;
            }
        }

        /// <summary>The pointer rests on bare ground: the bar shows what the walk there would cost
        /// (<c>combat_check_move_to</c>).</summary>
        public void PreviewActionPointsTo(Vector2Int tile)
        {
            if (!IsPreviewingActionPoints || !IsMainPointerMode) return;
            Combat.CanSpend(LocalCritter, MovePreview(tile, nextTo: false));
        }

        // combat_check_attack 0x4B78D0: the blow, and the way to the target's side when the weapon in
        // hand does not reach and the target is not next to the player.
        private int AttackPreview(Character.Critter me, WorldObject target)
        {
            Weapon weapon = WeaponResolver.For(_playerObject, Weapon.Unarmed());
            int points = CombatAction.AttackCost(weapon, me);
            if (weapon.Range <= 1 && CombatGeometry.TileDistance(_playerCtrl.Tile, target.Tile) > 1)
                points += MovePreview(target.Tile, nextTo: true);
            return points;
        }

        // combat_check_use_obj: two points, and the way to the thing's side.
        private int UsePreview(WorldObject target)
            => UseActionPoints + (target.Tile != _playerCtrl.Tile ? MovePreview(target.Tile, nextTo: true) : 0);

        // combat_move_cost 0x4B7BA0: two points a step, one when get_always_run (0x4304C0) says the
        // player runs — the setting turned round by Ctrl, or Ctrl / NumLock without it. No way there
        // costs nothing (sub_4261E0 / sub_426250 return 0).
        private int MovePreview(Vector2Int tile, bool nextTo)
            => (_playerCtrl.WantsRun ? 1 : 2) * _playerCtrl.StepsTo(tile, nextTo);
    }
}
