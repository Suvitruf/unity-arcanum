using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    /// <summary>What a slot of the hotkey bar holds (engine <c>HOTKEY_*</c>, ui/types.h:76).</summary>
    public enum HotkeyKind { None, Item, Skill, Spell, ItemSpell }

    /// <summary>What the hotkeys need of the world.</summary>
    public interface IHotkeyWorld
    {
        WorldObject Player { get; }
        Critter LocalCritter { get; }
        Spell FindSpell(int id);
        Spell ItemSpellById(WorldObject item, int id);

        /// <summary>Puts a thing of the player's at another place of the pack or the body.</summary>
        bool MoveOwnItem(WorldObject item, int location);

        /// <summary>A worn thing goes into its slot if the slot's own test lets it (<c>sub_464D20</c>). The player is told
        /// why not.</summary>
        void WieldFromHotkey(WorldObject item, int slot);

        /// <summary>A second item of a kind that is on the bar already (hotkey_ui.c:861).</summary>
        void TellHotkeyTaken();

        /// <summary><c>intgame_mode_set(MAIN)</c>: the windows close and whatever was being aimed is given up.</summary>
        void ReturnToMainMode();

        void PressSkillButton(int button);
        void CastSpell(Spell spell, bool onSelf);
        void ActivateItemSpell(WorldObject item, int id, bool onSelf);
        void UseOwnItem(WorldObject item, bool onSelf);
        void BeginThrowTargeting(WorldObject item);
    }

    /// <summary>
    /// The hotkey bar (engine <c>hotkey_ui.c</c>, <c>intgame_hotkey_activate</c> 0x54FCF0): ten slots that
    /// hold an item of the player's, a skill of the skill bar or a spell.
    /// <para>An item slot is not a reference: the item itself sits at inventory location 2000 + slot —
    /// still the player's, still weighed, but in no cell of the pack. Whatever takes it from there (it is
    /// sold, dropped, worn, used up, moved) empties the slot; nothing re-binds to another item.</para>
    /// <para>The view is <see cref="UI.HotkeyBar"/>.</para>
    /// </summary>
    public sealed class Hotkeys
    {
        public const int SlotCount = 10;
        public const int FirstLocation = 2000;                  // IS_HOTKEY_INV_LOC: 2000…2009 (item.h:21)
        private const int GenericItemPrototype = 15065 + ArcanumSectorDemo.BasicPrototypeOffset; // never counted as a duplicate
        private const int OifUseIsThrow = 0x10000;              // OIF_USE_IS_THROW

        private readonly IHotkeyWorld _world;
        private readonly HotkeyKind[] _kinds = new HotkeyKind[SlotCount];
        private readonly int[] _data = new int[SlotCount];
        private readonly WorldObject[] _items = new WorldObject[SlotCount];
        private readonly string[] _pendingOids = new string[SlotCount]; // of a loaded game, until its things are there
        private readonly HotkeyKind[] _recentKinds = { HotkeyKind.Skill, HotkeyKind.Skill };
        private readonly int[] _recentData = { 1, 0 };

        public Hotkeys(IHotkeyWorld world) => _world = world;

        private WorldObject Player => _world.Player;

        public HotkeyKind RecentKind(int index) => _recentKinds[index];
        public int RecentData(int index) => _recentData[index];

        public void Remember(HotkeyKind kind, int data)
        {
            if (kind != HotkeyKind.Skill && kind != HotkeyKind.Spell) return;
            if (_recentKinds[0] == kind && _recentData[0] == data) return;
            _recentKinds[1] = _recentKinds[0];
            _recentData[1] = _recentData[0];
            _recentKinds[0] = kind;
            _recentData[0] = data;
            Version++;
        }

        public bool Knows(Spell spell) => spell != null && spell.Id >= 0 && spell.Id < 80
            && _world.LocalCritter is PlayerCharacter pc && Advancement.SpellCollegeLevel(pc, spell.College) >= spell.Level
            && (pc.Spells.Knows(spell) || (Player && Player.KnowsSpell(spell.Id)));

        public void PressRecent(int index, bool onSelf)
        {
            if (index < 0 || index >= 2 || !CanPress()) return;
            ActivateAction(_recentKinds[index], _recentData[index], onSelf);
        }

        private bool CanPress()
        {
            Critter pc = _world.LocalCritter;
            return pc != null && Player && !CombatStats.IsDead(pc)
                && !CombatStats.IsUnconscious(pc) && (Player.CritterFlags & 0x60) == 0;
        }

        private void ActivateAction(HotkeyKind kind, int data, bool onSelf)
        {
            if (kind == HotkeyKind.Skill) _world.PressSkillButton(data);
            else if (kind == HotkeyKind.Spell)
            {
                Spell spell = _world.FindSpell(data);
                if (Knows(spell)) _world.CastSpell(spell, onSelf);
            }
        }

        /// <summary>Grows whenever a slot changes: the view redraws on it.</summary>
        public int Version { get; private set; }

        private void Wield(WorldObject item, int slot)
        {
            _world.WieldFromHotkey(item, slot);
            Sync(); // worn: the item has left the bar
        }

        public static bool IsLocation(int location)
            => location >= FirstLocation && location < FirstLocation + SlotCount;

        public HotkeyKind KindAt(int slot) => IsSlot(slot) ? _kinds[slot] : HotkeyKind.None;

        /// <summary>A skill slot's button of the skill bar (0…3), a spell slot's spell id.</summary>
        public int DataAt(int slot) => IsSlot(slot) ? _data[slot] : 0;

        public WorldObject ItemAt(int slot) => IsSlot(slot) && _kinds[slot] == HotkeyKind.Item ? _items[slot] : null;

        private static bool IsSlot(int slot) => slot >= 0 && slot < SlotCount;

        /// <summary>Things that stand in for one another on the bar and in the hand. The engine asks only for the
        /// prototype, and drinks the Lycanthrope Restorative, which has a name of its own, for a healing potion.</summary>
        internal static bool IsSameItem(WorldObject one, WorldObject other)
            => one.PrototypeNumber == other.PrototypeNumber && one.NameIndex == other.NameIndex;

        /// <summary>The number shown on an item slot (<c>item_count_items_matching_prototype</c>,
        /// item.c:1367): the item and every other like it the player holds, worn ones too.</summary>
        public int CountAt(int slot)
        {
            WorldObject item = ItemAt(slot);
            if (!item || !Player || Player.Inventory == null) return 0;
            if (item.PrototypeNumber == GenericItemPrototype) return 1;
            int count = 0;
            foreach (WorldObject held in Player.Inventory)
                if (held && IsSameItem(held, item)) count++;
            return count;
        }

        /// <summary>An item dropped on a slot (<c>sub_57E8D0</c>, retail 0x57E8D0). Refused, silently, for
        /// an item that is not the player's own, for ammunition and for gold; refused with a line for a
        /// second item of a kind that is on the bar already. Whatever the slot held is put out:
        /// an item goes back to the pack, a skill or a spell is lost. There is no swap.</summary>
        public bool PutItem(WorldObject item, int slot)
        {
            if (!IsSlot(slot) || !item || !Player || item.ParentOid != Player.Oid) return false;
            if (item.Type == ObjectType.Ammo || item.Type == ObjectType.Gold) return false;
            if (_kinds[slot] == HotkeyKind.Item && _items[slot] == item) return true; // put back where it was
            if (item.PrototypeNumber != GenericItemPrototype)
                for (int i = 0; i < SlotCount; i++)
                {
                    WorldObject other = ItemAt(i);
                    if (!other || other == item || !IsSameItem(other, item)) continue;
                    _world.TellHotkeyTaken();
                    return false;
                }

            int from = SlotOf(item);
            if (from >= 0) Set(from, HotkeyKind.None, 0, null);
            Evict(slot);
            item.ItemFlags &= ~ItemRules.Hidden;
            if (!_world.MoveOwnItem(item, FirstLocation + slot)) return false;
            Set(slot, HotkeyKind.Item, 0, item);
            return true;
        }

        /// <summary>A skill of the skill bar dragged to a slot (<c>sub_557B60</c>).</summary>
        public void PutSkill(int skillButton, int slot)
        {
            if (!IsSlot(slot) || skillButton < 0 || skillButton >= ArcanumSectorDemo.SkillButtonCount) return;
            Evict(slot);
            Set(slot, HotkeyKind.Skill, skillButton, null);
        }

        /// <summary>A spell of the spell tab dragged to a slot (<c>sub_557CF0</c>): only one the player knows.</summary>
        public void PutSpell(int spellId, int slot)
        {
            Spell spell = _world.FindSpell(spellId);
            if (!IsSlot(slot) || spell == null) return;
            if (!Knows(spell)) return;
            Evict(slot);
            Set(slot, HotkeyKind.Spell, spellId, null);
        }

        /// <summary>A spell of an item dragged to a slot (<c>sub_557C00</c>): not if the item has left the player meanwhile
        /// (<c>sub_57E8D0</c>).</summary>
        public void PutItemSpell(WorldObject item, int id, int slot)
        {
            if (!IsSlot(slot) || _world.ItemSpellById(item, id) == null) return;
            if (!Player || item.ParentOid != Player.Oid) return;
            Evict(slot);
            Set(slot, HotkeyKind.ItemSpell, id, item);
        }

        public void RemoveSpellsOf(WorldObject item)
        {
            if (!item) return;
            for (int i = 0; i < SlotCount; i++)
                if (_kinds[i] == HotkeyKind.ItemSpell && _items[i] == item)
                    Set(i, HotkeyKind.None, 0, null);
        }

        /// <summary>A slot dragged onto another: the second is replaced, the first emptied.</summary>
        public void Move(int from, int to)
        {
            if (!IsSlot(from) || !IsSlot(to) || from == to || _kinds[from] == HotkeyKind.None) return;
            if (_kinds[from] == HotkeyKind.Item)
            {
                PutItem(_items[from], to);
                return;
            }

            HotkeyKind kind = _kinds[from];
            int data = _data[from];
            WorldObject source = _items[from];
            Set(from, HotkeyKind.None, 0, null);
            Evict(to);
            Set(to, kind, data, source);
        }

        /// <summary>A slot dragged off the bar. An item goes back to the pack. A skill or a spell is
        /// removed — retail only hides it until the game is loaded again; see
        /// documentation_unity/gameplay-options.md.</summary>
        public void Clear(int slot)
        {
            if (IsSlot(slot)) Evict(slot);
        }

        private int SlotOf(WorldObject item)
        {
            for (int i = 0; i < SlotCount; i++)
                if (_kinds[i] == HotkeyKind.Item && _items[i] == item) return i;
            return -1;
        }

        public void RemoveSpell(int id)
        {
            for (int i = 0; i < 2; i++)
                if (_recentKinds[i] == HotkeyKind.Spell && _recentData[i] == id)
                {
                    _recentKinds[i] = HotkeyKind.Skill;
                    _recentData[i] = 1 - i;
                    Version++;
                }
            for (int i = 0; i < SlotCount; i++)
                if (_kinds[i] == HotkeyKind.Spell && _data[i] == id) Set(i, HotkeyKind.None, 0, null);
        }

        private void Set(int slot, HotkeyKind kind, int data, WorldObject item)
        {
            _kinds[slot] = kind;
            _data[slot] = data;
            _items[slot] = item;
            _pendingOids[slot] = null;
            Version++;
        }

        // What the slot held leaves it: an item goes back to the pack (item_drop + item_transfer in the
        // engine: its place is found when the pack is next laid out).
        private void Evict(int slot)
        {
            WorldObject old = ItemAt(slot);
            Set(slot, HotkeyKind.None, 0, null);
            if (old && Player && old.ParentOid == Player.Oid && old.InvLocation == FirstLocation + slot)
                _world.MoveOwnItem(old, -1);
        }

        // intgame_notify_item_inserted_or_removed (0x5570D0): an item that is no longer the player's, or no
        // longer where the slot keeps it, empties its slot — and an item found at a hotkey location with
        // no slot to it (a loaded game) is given its slot back.
        public void Sync()
        {
            if (!Player) return;
            for (int i = 0; i < SlotCount; i++)
            {
                if (_kinds[i] == HotkeyKind.ItemSpell)
                {
                    if (Player.Inventory == null) continue;
                    string oid = _pendingOids[i];
                    if (!string.IsNullOrEmpty(oid))
                    {
                        _items[i] = Player.Inventory.Find(o => o && o.Oid == oid);
                        _pendingOids[i] = null;
                    }
                    if (_world.ItemSpellById(_items[i], _data[i]) == null)
                        Set(i, HotkeyKind.None, 0, null);
                    continue;
                }
                if (_kinds[i] != HotkeyKind.Item) continue;
                WorldObject item = _items[i];
                if (item && (item.ObjectFlags & 1u) == 0 && item.ParentOid == Player.Oid
                    && item.InvLocation == FirstLocation + i) continue;
                Set(i, HotkeyKind.None, 0, null);
            }

            if (Player.Inventory == null) return;
            foreach (WorldObject item in Player.Inventory)
            {
                if (!item || !IsLocation(item.InvLocation)) continue;
                int slot = item.InvLocation - FirstLocation;
                if (_kinds[slot] == HotkeyKind.Item && _items[slot] == item) continue;
                if (_kinds[slot] != HotkeyKind.None)
                {
                    item.InvLocation = -1; // the slot is taken: back to the pack
                    continue;
                }

                Set(slot, HotkeyKind.Item, 0, item);
            }
        }

        /// <summary>A slot is pressed — its key, or a click (<c>intgame_hotkey_activate</c>, retail
        /// 0x54FCF0). Nothing for a player that is dead, unconscious, stunned or paralysed. A skill is
        /// the skill bar's button, a spell the spell tab's. An item: every window closes; another item of
        /// the same prototype is spent before the slot's own; a usable one is used — on the player with
        /// <paramref name="onSelf"/> (Shift), else with no target, as from the use box; a weapon or a
        /// piece of armour is put on, and leaves the bar; anything else is taken in hand to be thrown.</summary>
        public void Press(int slot, bool onSelf)
        {
            if (!IsSlot(slot) || !CanPress() || _kinds[slot] == HotkeyKind.None) return;
            if (_kinds[slot] == HotkeyKind.Skill || _kinds[slot] == HotkeyKind.Spell)
            {
                ActivateAction(_kinds[slot], _data[slot], onSelf);
                return;
            }

            Sync();
            if (_kinds[slot] == HotkeyKind.ItemSpell)
            {
                WorldObject source = _items[slot];
                if (!source) return;
                if (EquipmentSlots.WornItem(Player, EquipmentSlots.Weapon) != source)
                {
                    Wield(source, EquipmentSlots.Weapon);
                    if (EquipmentSlots.WornItem(Player, EquipmentSlots.Weapon) != source || !_items[slot]) return;
                }
                _world.ActivateItemSpell(source, _data[slot], onSelf);
                return;
            }

            WorldObject own = ItemAt(slot);
            if (!own) return;
            _world.ReturnToMainMode();

            bool thrown = (own.ItemFlags & OifUseIsThrow) != 0;
            WorldObject used = own;
            if (own.Type != ObjectType.Written || (!ItemRules.IsUsable(own) && !thrown))
            {
                WorldObject twin = own.PrototypeNumber == GenericItemPrototype ? null
                    : Player.Inventory?.Find(other => other && other != own && IsSameItem(other, own));
                if (twin) used = twin;
            }

            if (ItemRules.IsUsable(used) && !thrown)
            {
                _world.UseOwnItem(used, onSelf);
                return;
            }

            switch (used.Type)
            {
                case ObjectType.Weapon:
                    Wield(own, EquipmentSlots.Weapon);
                    break;
                case ObjectType.Armor:
                {
                    int natural = EquipmentSlots.NaturalSlot(own);
                    if (natural >= 0) Wield(own, natural);
                    else Sync();
                    break;
                }
                case ObjectType.Ammo:
                case ObjectType.Gold:
                    break;
                default:
                    _world.BeginThrowTargeting(used);
                    break;
            }
        }

        // ── saved with the world (the engine's hotkey_ui_save, 0x57DB40: skills and spells by their
        // number; an item slot is the item's own location) ──

        internal List<Saves.HotkeyRecord> Save()
        {
            var records = new List<Saves.HotkeyRecord>();
            for (int i = 0; i < 2; i++)
                if (_recentKinds[i] != HotkeyKind.Skill || _recentData[i] != 1 - i)
                    records.Add(new Saves.HotkeyRecord { Slot = -1 - i, Kind = (int)_recentKinds[i], Data = _recentData[i] });
            for (int i = 0; i < SlotCount; i++)
            {
                HotkeyKind kind = _kinds[i];
                if (kind != HotkeyKind.Skill && kind != HotkeyKind.Spell && kind != HotkeyKind.ItemSpell) continue;
                records.Add(new Saves.HotkeyRecord
                {
                    Slot = i,
                    Kind = (int)kind,
                    Data = _data[i],
                    ItemOid = kind == HotkeyKind.ItemSpell ? (_items[i] ? _items[i].Oid : _pendingOids[i]) : null,
                });
            }

            return records.Count > 0 ? records : null;
        }

        internal void Restore(Saves.WorldSaveData session)
        {
            for (int i = 0; i < SlotCount; i++) Set(i, HotkeyKind.None, 0, null);
            for (int i = 0; i < 2; i++)
            {
                _recentKinds[i] = HotkeyKind.Skill;
                _recentData[i] = 1 - i;
            }
            if (session?.Hotkeys == null) return;
            foreach (Saves.HotkeyRecord record in session.Hotkeys)
            {
                if (record == null) continue;
                HotkeyKind kind = (HotkeyKind)record.Kind;
                if (kind == HotkeyKind.ItemSpell && IsSlot(record.Slot))
                {
                    Set(record.Slot, kind, record.Data, null);
                    _pendingOids[record.Slot] = record.ItemOid;
                }
                else if (kind == HotkeyKind.Skill || kind == HotkeyKind.Spell)
                {
                    if (IsSlot(record.Slot)) Set(record.Slot, kind, record.Data, null);
                    else if (record.Slot == -1 || record.Slot == -2)
                    {
                        _recentKinds[-1 - record.Slot] = kind;
                        _recentData[-1 - record.Slot] = record.Data;
                    }
                }
            }
        }

        /// <summary>The bar, for the developer tools: each slot's kind, what it holds and its count.</summary>
        public string Describe()
        {
            Sync();
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < SlotCount; i++)
            {
                if (_kinds[i] == HotkeyKind.None) continue;
                WorldObject item = ItemAt(i);
                text.Append($"{i}:{_kinds[i]}:{(item ? item.PrototypeNumber : _data[i])}:x{CountAt(i)} ");
            }

            return text.Length > 0 ? text.ToString().TrimEnd() : "empty";
        }
    }
}
