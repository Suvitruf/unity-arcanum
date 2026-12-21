using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The engine's six group orders (intgame.c:2810 — F1…F6 send <c>mes/broadcast.mes</c>
    /// 500–505), in the order of their keys and message numbers.</summary>
    public enum FollowerOrder
    {
        Walk,
        Attack,
        StayClose,
        SpreadOut,
        BackOff,
        Follow,
    }

    /// <summary>The commands of a follower's portrait menu (follower_ui.c <c>FollowerUiCommand</c>), in
    /// the order of the menu and of <c>mes/follower_ui.mes</c> 0–7. The first five are the group orders
    /// given to one follower by name.</summary>
    public enum FollowerCommand
    {
        Walk,
        Attack,
        StayClose,
        SpreadOut,
        BackOff,
        Wait,
        Inventory,
        CharacterSheet,
    }

    public sealed partial class ArcanumSectorDemo
    {
        // follower_ui_message_filter calls sub_57CD60 on entry, without the world pointer's delay.
        internal bool ExaminePortraitFollower(WorldObject follower)
        {
            if (_hoverCtrl) _hoverCtrl.PortraitHighlight = follower;
            return follower && Player && RunExamineScript(follower, Player);
        }

        public const int FollowerCommandCount = 8;    // FOLLOWER_UI_COMMAND_COUNT

        private const int GroupOrderLineBase = 500;   // broadcast.mes 500–505: "#Walk" … "Follow"
        private const int OrderEarshot = 10;          // broadcast.c:233 — tiles from the speaker (0x4C339C: > 10 is out)
        private const int OrderAcceptedRange = 2100;  // dialog_copy_npc_order_ok_msg, gd_npc 2100–2199
        private const uint OfUnattackable = 0x400102; // OF_OFF | OF_DONTDRAW | OF_INVULNERABLE (ai_attack, ai.c:895)
        private const uint Ocf2NighInvulnerable = 0x200;
        private const int NameNeverAttacked = 6719;

        private static readonly Color OrderColor = new Color(0f, 1f, 0f); // the speaker's bubble is green
        private static readonly string[] OrderFallbackText = { "#Walk", "#Attack", "#Stay Close", "#Spread Out", "#Back Off", "Follow" };

        private const uint OsfSummoned = 0x4000;

        private static readonly string[] CommandFallbackText =
        {
            "Walk", "Attack", "Stay Close", "Spread Out", "Back Off", "Wait", "Inventory", "Character Sheet",
        };

        private MesFile _broadcastMes, _followerUiMes;
        private SleepTalkFilter _sleepTalk;
        private WorldObject _orderSubordinate; // follower_ui_subordinate_obj while an order waits for its target
        private FollowerCommand _orderCommand;
        private bool _orderTakesAnyObject;     // Alt was down when Attack was chosen

        /// <summary>A group order, as the engine's F1–F6 give it (<c>broadcast_msg</c>, broadcast.c:184):
        /// the PC says the order aloud, and every direct follower within earshot acts on it. A follower told
        /// to wait is not in the list and hears nothing.
        /// <para><paramref name="tile"/> is the tile under the cursor (Walk goes nowhere without one) and
        /// <paramref name="hover"/> the object under it (Attack does nothing without one).</para>
        /// <para>"Follow" has no <c>#</c> in the shipped text, so no follower takes it for an order, and
        /// the engine's own fallback — the speaker following the hovered object — is refused for a PC
        /// (retail 0x4346D3). The key only makes the PC say the word.</para></summary>
        public void IssueGroupOrder(FollowerOrder order, Vector2Int? tile, WorldObject hover)
        {
            Critter pc = LocalCritter;
            if (pc == null || !_playerObject || !_player) return;
            if (!Combat.IsTurn(pc)) return; // intgame.c:2682 — the keys are dead while it is somebody else's turn

            string text = MesLine(ref _broadcastMes, "mes/broadcast.mes", GroupOrderLineBase + (int)order);
            if (string.IsNullOrEmpty(text)) text = OrderFallbackText[(int)order];
            if (!SayOrder(pc, text, out _) || order == FollowerOrder.Follow) return;

            Vector2Int from = PlayerTile;
            foreach (WorldObject follower in new List<WorldObject>(DirectFollowersOf(_playerObject)))
            {
                if (!follower || TileDistance(from, LiveTileOf(follower)) > OrderEarshot) continue;
                CarryOutOrder(follower, order, tile, hover);
            }
        }

        // broadcast_msg_client, the speaker's part: the words float over the PC in green. An unconscious
        // or sleeping speaker mumbles them (text_filter_process), and what is mumbled matches no order.
        private bool SayOrder(Critter pc, string text, out string said)
        {
            bool mumbling = (CombatStats.IsUnconscious(pc) && (_playerObject.CritterFlags & WorldObject.OcfUndead) == 0)
                            || (_playerObject.CritterFlags & OcfSleeping) != 0;
            if (mumbling)
            {
                _sleepTalk ??= new SleepTalkFilter(LoadMesIfExists("mes/text_filter_sleep.mes"));
                text = _sleepTalk.Apply(text);
            }

            said = text;
            UI.FloatingText.Spawn(_player.transform.position + Vector3.up * FloatTextHeight, text, OrderColor);
            return !mumbling;
        }

        // One follower acting on an order it heard (the switch of broadcast_msg_client, broadcast.c:259).
        private void CarryOutOrder(WorldObject follower, FollowerOrder order, Vector2Int? tile, WorldObject hover)
        {
            switch (order)
            {
                case FollowerOrder.Walk:
                    if (tile == null) return; // bcast->loc == 0: nowhere to go, nothing said
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    if (follower.TryGetComponent(out FollowerController walker) && walker.enabled) walker.OrderRunTo(tile.Value);
                    break;
                case FollowerOrder.Attack:
                    if (CanOrderAttackOn(hover)) OrderAttack(follower, hover);
                    break;
                case FollowerOrder.StayClose:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    follower.NpcFlags &= ~WorldObject.OnfAiSpreadOut; // critter_stay_close
                    break;
                case FollowerOrder.SpreadOut:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    if ((follower.NpcFlags & WorldObject.OnfAiSpreadOut) != 0) break;
                    follower.NpcFlags |= WorldObject.OnfAiSpreadOut;
                    if (follower.FollowerMovement && follower.FollowerMovement.enabled) follower.FollowerMovement.SpreadOut();
                    break;
                case FollowerOrder.BackOff:
                    FloatFollowerLine(follower, OrderAcceptedRange, mustBeActive: false);
                    StopAttacking(follower); // ai_stop_attacking: drop the target, ONF_NO_ATTACK, unlock
                    break;
            }
        }

        // ── one follower's orders: the portrait menu (follower_ui.c) ──────────────────────────────────

        /// <summary>The primary button on a follower's portrait (follower_ui.c:807): the click is a click
        /// on the follower — the target of the spell or the throw being aimed, otherwise what a click on
        /// it in the world does.</summary>
        public void ClickOnFollowerPortrait(WorldObject follower)
        {
            if (_playerCtrl) _playerCtrl.ClickOn(follower);
        }


        /// <summary>The text of a row of the portrait menu (<c>mes/follower_ui.mes</c> 0–7).</summary>
        public string FollowerCommandLabel(FollowerCommand command)
        {
            string text = MesLine(ref _followerUiMes, "mes/follower_ui.mes", (int)command);
            return string.IsNullOrEmpty(text) ? CommandFallbackText[(int)command] : text;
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

        /// <summary>Walk or Attack was chosen from a portrait's menu and waits for a click in the world
        /// (<c>follower_ui_begin_order_mode</c>, the interface's follower mode).</summary>
        public bool IsOrderingFollower
        {
            get
            {
                // The interface has one mode: a spell or a throw aimed since has taken this one's place.
                if (_orderSubordinate && (IsTargetingSpell || IsTargetingThrow)) _orderSubordinate = null;
                return _orderSubordinate;
            }
        }

        /// <summary>Starts the wait for the order's target. Walk takes a tile. Attack takes an object that
        /// is neither the PC nor a wall — and, unless Alt was held when the row was chosen
        /// (<paramref name="anyObject"/>), neither a dead creature nor one of the PC's own party.</summary>
        public void BeginFollowerOrder(WorldObject subordinate, FollowerCommand command, bool anyObject)
        {
            if (!subordinate || (command != FollowerCommand.Walk && command != FollowerCommand.Attack)) return;
            CancelSpellTargeting(); // the interface has one mode at a time
            CancelSkillTargeting();
            CancelItemTargeting();
            _orderSubordinate = subordinate;
            _orderCommand = command;
            _orderTakesAnyObject = anyObject;
        }

        /// <summary>The secondary button, or anything that takes the interface elsewhere, ends the wait
        /// (<c>follower_ui_end_order_mode</c>).</summary>
        public void CancelFollowerOrder() => _orderSubordinate = null;

        /// <summary>The primary button in the world while an order waits (intgame.c:3055): if there is a
        /// target of the wanted kind under the pointer the order is given
        /// (<c>follower_ui_execute_order</c>), otherwise the click does nothing and the wait goes on.</summary>
        public void CompleteFollowerOrder(Vector3 worldPoint)
        {
            WorldObject subordinate = _orderSubordinate;
            if (!subordinate)
            {
                _orderSubordinate = null;
                return;
            }

            Vector2Int? tile = null;
            WorldObject target = null;
            if (_orderCommand == FollowerCommand.Walk)
            {
                tile = WorldToTileRender(worldPoint);
            }
            else
            {
                target = _worldState.ObjectUnder(worldPoint, o => !IsOrderAttackTarget(o));
                if (!target) return;
                tile = LiveTileOf(target);
            }

            FollowerCommand command = _orderCommand;
            _orderSubordinate = null;
            Critter pc = LocalCritter;
            if (pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;
            IssueFollowerOrder(subordinate, command, tile, target);
        }

        // The target flags of the Attack order (follower_ui.c:917): TGT_OBJECT, not the PC, not a wall;
        // without Alt also no dead creature and nobody of the PC's party (target.c:757).
        private bool IsOrderAttackTarget(WorldObject o)
        {
            if (!o || o == _playerObject || o.Type == ObjectType.Wall) return false;
            if (_orderTakesAnyObject) return true;
            bool isCritter = o.Type == ObjectType.Npc || o.Type == ObjectType.Pc;
            if (!isCritter) return true;
            return !o.IsDead && FollowerRules.PcLeader(o, FindNpcLeader) != _playerObject;
        }

        /// <summary>An order to one follower (follower_ui.c:702 and 0x56B180): the PC says the follower's
        /// name and the row's text — "Virgil Stay Close" — through the same <c>broadcast_msg</c> as the
        /// group orders, and the engine then looks for whom it was meant: the first direct follower within
        /// earshot whose name the words begin with. So of two followers with one name the earlier one
        /// acts, whichever portrait was used; a follower out of earshot, or a follower's own follower,
        /// hears nothing.
        /// <para>The engine finds the order by matching the rest of the words against
        /// <c>mes/broadcast.mes</c> 100–117; each shipped row text is one of those words, so the row is
        /// taken as the order here.</para></summary>
        public void IssueFollowerOrder(WorldObject subordinate, FollowerCommand command, Vector2Int? tile, WorldObject target)
        {
            Critter pc = LocalCritter;
            if (pc == null || !_playerObject || !_player || !subordinate || command > FollowerCommand.Wait) return;
            if (!SayOrder(pc, $"{subordinate.EffectiveName} {FollowerCommandLabel(command)}", out string said)) return;

            Vector2Int from = PlayerTile;
            WorldObject listener = null;
            foreach (WorldObject follower in DirectFollowersOf(_playerObject))
            {
                if (!follower || TileDistance(from, LiveTileOf(follower)) > OrderEarshot) continue;
                if (!said.StartsWith(follower.EffectiveName ?? "", System.StringComparison.OrdinalIgnoreCase)) continue;
                listener = follower;
                break;
            }

            if (!listener) return;
            if (command != FollowerCommand.Wait)
            {
                CarryOutOrder(listener, (FollowerOrder)command, tile, target);
                return;
            }

            // BROADCAST_CMD_TYPE_WAIT (broadcast.c:273): agreed aloud, then ai_npc_wait.
            if ((listener.SpellFlags & FollowerRules.MindControlled) != 0) return;
            FloatFollowerLine(listener, OrderAcceptedRange, mustBeActive: false);
            if (listener.EnsureCritter() is NpcCharacter npc) WaitFollower(npc);
        }

        /// <summary>The tile under the pointer, or nothing while the pointer is over the interface or there
        /// is none (engine <c>intgame_get_location_under_cursor</c>: 0 outside the world view).</summary>
        public Vector2Int? TileUnderPointer()
        {
            Controls.GameInput input = Controls.GameInput.Instance;
            if (!_playerCtrl || !input.PointerPresent || Controls.PointerUi.IsOverUi()) return null;
            return _playerCtrl.PointerTile(input.PointerPosition);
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
                FloatFollowerLine(follower, objection);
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
