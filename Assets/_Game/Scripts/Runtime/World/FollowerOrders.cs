using System;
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

    /// <summary>What a follower understands. The indices of <c>Rules/BroadCastRules.mes</c>, the same in every
    /// language.</summary>
    public enum BroadcastCommand
    {
        None, Leave, Wait, Follow, Move, StayClose, SpreadOut, Curse, Join, Disband, Attack, Walk, BackOff, FollowOther
    }

    /// <summary>What <see cref="FollowerOrders"/> needs of the world.</summary>
    public interface IFollowerOrderWorld
    {
        WorldObject Player { get; }
        Critter LocalCritter { get; }
        Vector2Int PlayerTile { get; }
        bool IsTurnOf(Critter critter);

        IEnumerable<WorldObject> DirectFollowersOf(WorldObject leader);
        bool IsOfPlayersParty(WorldObject critter);
        Vector2Int LiveTileOf(WorldObject obj);
        Vector2Int WorldToTileRender(Vector3 world);
        WorldObject ObjectUnder(Vector3 world, Func<WorldObject, bool> passesThrough, Func<WorldObject, bool> isTarget);
        void SayOverHead(WorldObject speaker, string text, Color color);

        /// <summary>One follower acts on an order it heard.</summary>
        void CarryOutOrder(WorldObject follower, BroadcastCommand order, Vector2Int? tile, WorldObject target);
    }

    /// <summary>The orders to the followers: the words they are given in, who hears them, and what the order that waits for
    /// its target takes. What a follower does then is the world's. Lives as long as a session.</summary>
    public sealed class FollowerOrders
    {
        public const int CommandCount = 8;            // FOLLOWER_UI_COMMAND_COUNT

        private const int GroupOrderLineBase = 500;   // broadcast.mes 500–505: "#Walk" … "Follow"
        private const int Earshot = 10;               // broadcast.c:233 — tiles from the speaker (0x4C339C: > 10 is out)

        private static readonly Color OrderColor = new Color(0f, 1f, 0f); // the speaker's bubble is green
        private static readonly string[] OrderFallbackText = { "#Walk", "#Attack", "#Stay Close", "#Spread Out", "#Back Off", "Follow" };
        private static readonly string[] CommandFallbackText =
        {
            "Walk", "Attack", "Stay Close", "Spread Out", "Back Off", "Wait", "Inventory", "Character Sheet",
        };

        private readonly IFollowerOrderWorld _world;
        private readonly GameTexts _texts;
        private readonly Targeting _targeting;
        private SleepTalkFilter _sleepTalk;
        private Dictionary<string, BroadcastCommand> _words;

        public FollowerOrders(IFollowerOrderWorld world, GameTexts texts, Targeting targeting)
        {
            _world = world;
            _texts = texts;
            _targeting = targeting;
        }

        private MesFile BroadcastMes => _texts.File("mes/broadcast.mes");

        // ── what is said ──────────────────────────────────────────────────────────────────────────────

        /// <summary>A group order, as the engine's F1–F6 give it (<c>broadcast_msg</c>, broadcast.c:184):
        /// the PC says the order aloud, and every direct follower within earshot acts on it. A follower told
        /// to wait is not in the list and hears nothing.
        /// <para><paramref name="tile"/> is the tile under the cursor (Walk goes nowhere without one) and
        /// <paramref name="hover"/> the object under it (Attack does nothing without one).</para>
        /// <para>"Follow" has no <c>#</c> in the shipped text, so no follower takes it for an order, and
        /// the engine's own fallback — the speaker following the hovered object — is refused for a PC
        /// (retail 0x4346D3). The key only makes the PC say the word.</para></summary>
        public void GiveToAll(FollowerOrder order, Vector2Int? tile, WorldObject hover)
        {
            Critter pc = _world.LocalCritter;
            if (pc == null || !_world.Player) return;
            if (!_world.IsTurnOf(pc)) return; // intgame.c:2682 — the keys are dead while it is somebody else's turn

            string text = Line(BroadcastMes, GroupOrderLineBase + (int)order);
            Broadcast(string.IsNullOrEmpty(text) ? OrderFallbackText[(int)order] : text, tile, hover);
        }

        /// <summary>An order to one follower (follower_ui.c:702 and 0x56B180): the PC says the follower's
        /// name and the row's text — "Virgil Stay Close" — through the same <c>broadcast_msg</c> as the
        /// group orders, and the engine then looks for whom it was meant: the first direct follower within
        /// earshot whose name the words begin with. So of two followers with one name the earlier one
        /// acts, whichever portrait was used; a follower out of earshot, or a follower's own follower,
        /// hears nothing.</summary>
        public void GiveToOne(WorldObject subordinate, FollowerCommand command, Vector2Int? tile, WorldObject target)
        {
            if (!subordinate || command > FollowerCommand.Wait) return;
            Broadcast($"{subordinate.EffectiveName} {Label(command)}", tile, target);
        }

        /// <summary>Say free text or address direct followers by name or #. All three input paths use the same word table.</summary>
        public void Broadcast(string text, Vector2Int? tile, WorldObject hover)
        {
            Critter pc = _world.LocalCritter;
            if (string.IsNullOrEmpty(text) || pc == null || !_world.Player || !Say(pc, text)) return;
            Vector2Int from = _world.PlayerTile;
            bool group = text[0] == '#';
            foreach (WorldObject follower in new List<WorldObject>(_world.DirectFollowersOf(_world.Player)))
            {
                if (!follower || ArcanumSectorDemo.TileDistance(from, _world.LiveTileOf(follower)) > Earshot) continue;
                string name = follower.EffectiveName;
                if (!group && (string.IsNullOrEmpty(name) || !text.StartsWith(name, StringComparison.OrdinalIgnoreCase))) continue;
                _world.CarryOutOrder(follower, Match(text.Substring(group ? 1 : name.Length)), tile, hover);
                if (!group) break;
            }
        }

        // broadcast_msg_client, the speaker's part: the words float over the PC in green. An unconscious
        // or sleeping speaker mumbles them (text_filter_process), and what is mumbled matches no order.
        private bool Say(Critter pc, string text)
        {
            int flags = _world.Player.CritterFlags;
            bool mumbling = (CombatStats.IsUnconscious(pc) && (flags & WorldObject.OcfUndead) == 0) || (flags & ArcanumSectorDemo.OcfSleeping) != 0;
            if (mumbling)
            {
                _sleepTalk ??= new SleepTalkFilter(_texts.Read("mes/text_filter_sleep.mes"));
                text = _sleepTalk.Apply(text);
            }

            _world.SayOverHead(_world.Player, text, OrderColor);
            return !mumbling;
        }

        private BroadcastCommand Match(string words)
        {
            if (_words == null)
            {
                _words = new Dictionary<string, BroadcastCommand>(StringComparer.OrdinalIgnoreCase);
                MesFile rules = _texts.Read("rules/broadcastrules.mes");
                if (BroadcastMes == null || rules == null) return BroadcastCommand.None;
                for (int id = 100; BroadcastMes.TryGet(id, out string word); id++)
                {
                    if (string.IsNullOrEmpty(word) || !rules.TryGet(id, out string command)) continue;
                    for (int index = 0; index <= (int)BroadcastCommand.FollowOther; index++)
                    {
                        if (!string.Equals(rules.Get(index), command, StringComparison.OrdinalIgnoreCase)) continue;
                        _words.TryAdd(word, (BroadcastCommand)index); // the first "follow" wins
                        break;
                    }
                }
            }

            return _words.TryGetValue(words.TrimStart(' '), out BroadcastCommand result) ? result : BroadcastCommand.None;
        }

        // ── the order that waits for its target (follower_ui.c) ───────────────────────────────────────

        /// <summary>The text of a row of the portrait menu (<c>mes/follower_ui.mes</c> 0–7).</summary>
        public string Label(FollowerCommand command)
        {
            string text = _texts.Line("mes/follower_ui.mes", (int)command);
            return string.IsNullOrEmpty(text) ? CommandFallbackText[(int)command] : text;
        }

        /// <summary>Walk or Attack was chosen from a portrait's menu and waits for a click in the world
        /// (<c>follower_ui_begin_order_mode</c>). Walk takes a tile. Attack takes an object that
        /// is neither the PC nor a wall — and, unless Alt was held when the row was chosen
        /// (<paramref name="anyObject"/>), neither a dead creature nor one of the PC's own party.</summary>
        public void Aim(WorldObject subordinate, FollowerCommand command, bool anyObject)
        {
            if (!subordinate || (command != FollowerCommand.Walk && command != FollowerCommand.Attack)) return;
            _targeting.AimOrder(subordinate, command, anyObject);
        }

        /// <summary>The primary button in the world while an order waits (intgame.c:3055): if there is a
        /// target of the wanted kind under the pointer the order is given
        /// (<c>follower_ui_execute_order</c>), otherwise the click does nothing and the wait goes on.</summary>
        public void AimAt(Vector3 worldPoint)
        {
            if (_targeting.Mode != AimMode.Order) return;
            WorldObject subordinate = _targeting.Follower;
            FollowerCommand command = _targeting.Command;
            Vector2Int? tile;
            WorldObject target = null;
            if (command == FollowerCommand.Walk) tile = _world.WorldToTileRender(worldPoint);
            else
            {
                target = _world.ObjectUnder(worldPoint, o => o == _world.Player || (o.Type == ObjectType.Npc && !IsAttackTarget(o)), IsAttackTarget);
                if (!target) return;
                tile = _world.LiveTileOf(target);
            }

            _targeting.Cancel();
            Critter pc = _world.LocalCritter;
            if (pc == null || CombatStats.IsDead(pc) || CombatStats.IsUnconscious(pc)) return;
            GiveToOne(subordinate, command, tile, target);
        }

        // The target flags of the Attack order (follower_ui.c:917): TGT_OBJECT, not the PC, not a wall;
        // without Alt also no dead creature and nobody of the PC's party (target.c:757).
        private bool IsAttackTarget(WorldObject o)
        {
            if (!o || o == _world.Player || o.Type == ObjectType.Wall) return false;
            if (_targeting.TakesAnyObject || (o.Type != ObjectType.Npc && o.Type != ObjectType.Pc)) return true;
            return !o.IsDead && !_world.IsOfPlayersParty(o);
        }

        private static string Line(MesFile file, int line) => file != null && file.TryGet(line, out string text) ? text : "";
    }
}
