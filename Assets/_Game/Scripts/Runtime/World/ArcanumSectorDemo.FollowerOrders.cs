using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the followers do when an order is given, and what FollowerOrders asks of the world.
    public sealed partial class ArcanumSectorDemo : IFollowerOrderWorld
    {
        // follower_ui_message_filter calls sub_57CD60 on entry, without the world pointer's delay.
        internal bool ExaminePortraitFollower(WorldObject follower)
        {
            if (_hoverCtrl) _hoverCtrl.PortraitHighlight = follower;
            return follower && Player && RunExamineScript(follower, Player);
        }

        private const int OrderAcceptedRange = 2100;  // dialog_copy_npc_order_ok_msg, gd_npc 2100–2199
        private const uint OfUnattackable = 0x400102; // OF_OFF | OF_DONTDRAW | OF_INVULNERABLE (ai_attack, ai.c:895)
        private const uint Ocf2NighInvulnerable = 0x200;
        private const int NameNeverAttacked = 6719;

        private const uint OsfSummoned = 0x4000;

        bool IFollowerOrderWorld.IsTurnOf(Critter critter) => Combat.IsTurn(critter);

        IEnumerable<WorldObject> IFollowerOrderWorld.DirectFollowersOf(WorldObject leader) => DirectFollowersOf(leader);

        bool IFollowerOrderWorld.IsOfPlayersParty(WorldObject critter) => FollowerRules.PcLeader(critter, FindNpcLeader) == _playerObject;

        Vector2Int IFollowerOrderWorld.LiveTileOf(WorldObject obj) => LiveTileOf(obj);

        WorldObject IFollowerOrderWorld.ObjectUnder(Vector3 world, System.Func<WorldObject, bool> passesThrough, System.Func<WorldObject, bool> isTarget)
            => _map.State.ObjectUnder(world, passesThrough, isTarget, IsFinger);

        void IFollowerOrderWorld.SayOverHead(WorldObject speaker, string text, Color color) => SayOverHead(speaker, text, color);

        // One follower acting on an order it heard (the switch of broadcast_msg_client, broadcast.c:259).
        void IFollowerOrderWorld.CarryOutOrder(WorldObject follower, BroadcastCommand order, Vector2Int? tile, WorldObject hover)
        {
            switch (order)
            {
                case BroadcastCommand.Leave:
                    if ((follower.SpellFlags & FollowerRules.MindControlled) != 0) return;
                    FloatFollowerLine(follower, GetReaction(follower, _playerObject) > 40 ? 2000 : 1900, mustBeActive: false);
                    DisbandCritter(follower, force: true);
                    break;
                case BroadcastCommand.Wait:
                    if ((follower.SpellFlags & FollowerRules.MindControlled) != 0) return;
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    if (follower.EnsureCritter() is NpcCharacter waiting) WaitFollower(waiting);
                    break;
                case BroadcastCommand.Follow:
                    if (!(follower.EnsureCritter() is NpcCharacter npc)) return;
                    bool force = (follower.NpcFlags & FollowerRules.ForcedFollower) != 0;
                    bool accepted = CheckFollowerAdmission(npc, _playerObject, force) == FollowResult.Ok;
                    FloatFollowerLine(follower, accepted ? OrderAcceptedRange : 2200, mustBeActive: false);
                    if (accepted) UnwaitFollower(npc, force);
                    break;
                case BroadcastCommand.Move:
                    bool moved = _controllers.FollowerOf(follower) && _controllers.FollowerOf(follower).enabled && _controllers.FollowerOf(follower).StepAside();
                    FloatFollowerLine(follower, moved ? OrderAcceptedRange : 2200, mustBeActive: false);
                    break;
                case BroadcastCommand.Curse:
                    if ((follower.SpellFlags & FollowerRules.MindControlled) != 0 || !DisbandCritter(follower, force: false)) return;
                    if (AiCanSpeak(follower, false) == SpeakOk && LocalCritter is PlayerCharacter pc && follower.EnsureCritter() is NpcCharacter former)
                    {
                        var ctx = new DialogContextAdapter(pc, former, _gameState, this);
                        SpokenLine line = ctx.GeneratedNpcRaceLine(1000);
                        TurnToPlayer(follower);
                        SayOverHead(follower, line?.Text, Color.white);
                        Speak(line, _playerObject);
                    }
                    RespondToAttack(_playerObject, follower);
                    break;
                case BroadcastCommand.Walk:
                    if (tile == null) return; // bcast->loc == 0: nowhere to go, nothing said
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    if (follower.TryGetComponent(out FollowerController walker) && walker.enabled) walker.OrderRunTo(tile.Value);
                    break;
                case BroadcastCommand.Attack:
                    if (CanOrderAttackOn(hover)) OrderAttack(follower, hover);
                    break;
                case BroadcastCommand.StayClose:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    follower.NpcFlags &= ~WorldObject.OnfAiSpreadOut; // critter_stay_close
                    break;
                case BroadcastCommand.SpreadOut:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    SpreadOut(follower);
                    break;
                case BroadcastCommand.BackOff:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    StopAttacking(follower); // ai_stop_attacking: drop the target, ONF_NO_ATTACK, unlock
                    break;
            }
        }

        void Character.IDialogHost.SpreadOutNpc(Character.NpcCharacter npc)
        {
            if (npc?.Body) SpreadOut(npc.Body);
        }

        // critter_spread_out starts a move only on the transition to the wider formation.
        private void SpreadOut(WorldObject npc)
        {
            if ((npc.NpcFlags & WorldObject.OnfAiSpreadOut) != 0) return;
            npc.NpcFlags |= WorldObject.OnfAiSpreadOut;
            FollowerController follower = _controllers.FollowerOf(npc);
            if (follower && follower.enabled) follower.SpreadOut();
        }

        // ── one follower's orders: the portrait menu (follower_ui.c) ──────────────────────────────────

        /// <summary>The primary button on a follower's portrait (follower_ui.c:807): the click is a click
        /// on the follower — the target of what is being aimed, otherwise what a click on it in the world does.</summary>
        public void ClickOnFollowerPortrait(WorldObject follower)
        {
            if (_playerPointer) _playerPointer.ClickOn(follower);
        }

        /// <summary>Whether the menu offers the row or greys it out (<c>follower_ui_drop_down_menu_refresh</c>):
        /// the inventory of one who cannot trade, and Wait for one whose mind is controlled.</summary>
        public bool CanCommandFollower(WorldObject follower, FollowerCommand command)
        {
            if (!follower) return false;
            switch (command)
            {
                case FollowerCommand.Inventory: return CanOpenInventoryOf(follower);
                case FollowerCommand.Wait: return (follower.SpellFlags & FollowerRules.MindControlled) == 0;
                default: return true;
            }
        }

        /// <summary><c>inven_ui_can_open_inven</c> (inven_ui.c:2259): the follower must be able to speak,
        /// and be neither an animal, nor a machine, nor summoned.</summary>
        public bool CanOpenInventoryOf(WorldObject npc)
            => npc && AiCanSpeak(npc, false) == SpeakOk
               && (npc.CritterFlags & (WorldObject.OcfAnimal | WorldObject.OcfMechanical)) == 0
               && (npc.SpellFlags & OsfSummoned) == 0;

        /// <summary>The tile under the pointer, or nothing while the pointer is over the interface or there
        /// is none (engine <c>intgame_get_location_under_cursor</c>: 0 outside the world view).</summary>
        public Vector2Int? TileUnderPointer()
        {
            if (!_playerPointer || !_input.PointerPresent || Controls.PointerUi.IsOverUi(_input)) return null;
            return _playerPointer.TileAt(_input.PointerPosition);
        }

        // broadcast.c:340, retail 0x4C3792: there must be something under the cursor, and — unless the PC is
        // in combat mode — it must not be one of the PC's own party. (arcanum-ce compares with the
        // follower being ordered instead of the PC.)
        private bool CanOrderAttackOn(WorldObject target)
            => target && (CombatEngaged || FollowerRules.PcLeader(target, FindNpcLeader) != _playerObject);

        // sub_4AA580: a follower of a PC may take targets again.
        private void AllowAttacking(WorldObject follower)
        {
            if (follower && CombatPcLeader(follower)) follower.NpcFlags &= ~WorldObject.OnfNoAttack;
        }

        // The Attack order for one follower: sub_4AA580, then ai_attack(follower, target, LOUD, 0x4) →
        // sub_4A9C00 (ai.c:1088). The follower either objects, as it does when its leader attacks someone it
        // likes, or locks onto the target (ai_target_lock): no other target displaces a locked one until
        // the target is gone, the follower is told to back off, or it leaves combat mode. Nothing is said
        // on acceptance. An obstacle gets the same lock without a social objection.
        private void OrderAttack(WorldObject follower, WorldObject target)
        {
            AllowAttacking(follower);
            if (!target || target == follower || follower.IsDead) return;
            bool isCritter = target.Type == ObjectType.Npc || target.Type == ObjectType.Pc;
            if (isCritter ? target.IsDead || (target.CritterFlags2 & Ocf2NighInvulnerable) != 0
                : !ObjectBreakage.CanFocusObstacle(target)) return;
            if ((target.ObjectFlags & OfUnattackable) != 0 || target.NameIndex == NameNeverAttacked) return;
            WorldObject leader = FindNpcLeader(follower);
            if (target == leader) return;

            int objection = FollowerAttackObjection(follower, leader, target);
            if (objection != 0)
            {
                // A target already fighting gets no speech and costs no reaction: the follower just declines.
                if ((target.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0) return;
                FloatFollowerLine(follower, objection, listener: leader);
                if (leader && leader.Type == ObjectType.Pc) AdjustReaction(follower, leader, -5);
                return;
            }

            if (!follower.TryGetComponent(out FollowerController controller) || !controller.enabled) return;
            follower.CritterFlags2 &= ~TargetLock;
            controller.ConsiderCombatTarget(target);
            if (controller.CurrentTarget == target) follower.CritterFlags2 |= TargetLock;
        }
    }
}
