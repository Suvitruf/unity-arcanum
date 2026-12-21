using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    /// <summary>What a slot of the hotkey bar holds (engine <c>HOTKEY_*</c>, ui/types.h:76).</summary>
    public enum HotkeyKind { None, Item, Skill, Spell, ItemSpell }

    /// <summary>
    /// The hotkey bar (engine <c>hotkey_ui.c</c>, <c>intgame_hotkey_activate</c> 0x54FCF0): ten slots that
    /// hold an item of the player's, a skill of the skill bar or a spell.
    /// <para>An item slot is not a reference: the item itself sits at inventory location 2000 + slot —
    /// still the player's, still weighed, but in no cell of the pack. Whatever takes it from there (it is
    /// sold, dropped, worn, used up, moved) empties the slot; nothing re-binds to another item.</para>
    /// <para>The view is <see cref="UI.HotkeyBar"/>.</para>
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        public const int HotkeySlots = 10;
        public const int FirstHotkeyLocation = 2000;            // IS_HOTKEY_INV_LOC: 2000…2009 (item.h:21)
        private const int DuplicateHotkeyLine = 4000;           // intgame.mes
        private const int GenericItemPrototype = 15065 + BasicPrototypeOffset; // never counted as a duplicate
        private const int OifUseIsThrow = 0x10000;              // OIF_USE_IS_THROW

        private readonly HotkeyKind[] _hotkeyKinds = new HotkeyKind[HotkeySlots];
        private readonly int[] _hotkeyData = new int[HotkeySlots];
        private readonly WorldObject[] _hotkeyItems = new WorldObject[HotkeySlots];

        private readonly string[] _pendingHotkeyOids = new string[HotkeySlots];
        private readonly HotkeyKind[] _recentKinds = { HotkeyKind.Skill, HotkeyKind.Skill };
        private readonly int[] _recentData = { 1, 0 };

        public HotkeyKind RecentKind(int index) => _recentKinds[index];
        public int RecentData(int index) => _recentData[index];

        public void RememberAction(HotkeyKind kind, int data)
        {
            if (kind != HotkeyKind.Skill && kind != HotkeyKind.Spell) return;
            if (_recentKinds[0] == kind && _recentData[0] == data) return;
            _recentKinds[1] = _recentKinds[0];
            _recentData[1] = _recentData[0];
            _recentKinds[0] = kind;
            _recentData[0] = data;
            HotkeyVersion++;
        }

        public bool KnowsTraySpell(Spell spell) => spell != null && spell.Id >= 0 && spell.Id < 80
            && LocalCritter is PlayerCharacter pc && Advancement.SpellCollegeLevel(pc, spell.College) >= spell.Level
            && (pc.Spells.Knows(spell) || (_playerObject && _playerObject.KnowsSpell(spell.Id)));

        public void ActivateRecent(int index, bool onSelf)
        {
            if (index < 0 || index >= 2 || !CanPressHotkey()) return;
            ActivateAction(_recentKinds[index], _recentData[index], onSelf);
        }

        private bool CanPressHotkey()
        {
            Critter pc = LocalCritter;
            return pc != null && _playerObject && !CombatStats.IsDead(pc)
                && !CombatStats.IsUnconscious(pc) && (_playerObject.CritterFlags & 0x60) == 0;
        }

        private void ActivateAction(HotkeyKind kind, int data, bool onSelf)
        {
            if (kind == HotkeyKind.Skill) PressSkillButton(data);
            else if (kind == HotkeyKind.Spell)
            {
                Spell spell = FindSpell(data);
                if (KnowsTraySpell(spell)) CastSpell(spell, onSelf);
            }
        }

        /// <summary>Grows whenever a slot changes: the view redraws on it.</summary>
        public int HotkeyVersion { get; private set; }

        // A worn thing used from the bar goes into its slot — if the slot's own test lets it (sub_464D20);
        // the player is told why not.
        private void WieldFromHotkey(WorldObject item, int slot)
        {
            ItemRefusal refusal = WieldRefusal(_playerObject, item, slot);
            if (refusal != ItemRefusal.None) ItemError(_playerObject, refusal);
            else TrySetItemLocation(item, _playerObject, EquipmentSlots.LocOf(slot));
            SyncHotkeys(); // worn: the item has left the bar
        }

        public static bool IsHotkeyLocation(int location)
            => location >= FirstHotkeyLocation && location < FirstHotkeyLocation + HotkeySlots;

        public HotkeyKind HotkeyKindAt(int slot) => IsHotkeySlot(slot) ? _hotkeyKinds[slot] : HotkeyKind.None;

        /// <summary>A skill slot's button of the skill bar (0…3), a spell slot's spell id.</summary>
        public int HotkeyDataAt(int slot) => IsHotkeySlot(slot) ? _hotkeyData[slot] : 0;

        public WorldObject HotkeyItemAt(int slot) => IsHotkeySlot(slot) && _hotkeyKinds[slot] == HotkeyKind.Item ? _hotkeyItems[slot] : null;

        private static bool IsHotkeySlot(int slot) => slot >= 0 && slot < HotkeySlots;

        /// <summary>The number shown on an item slot (<c>item_count_items_matching_prototype</c>,
        /// item.c:1367): the item and every other of its prototype the player holds, worn ones too.</summary>
        public int HotkeyCountAt(int slot)
        {
            WorldObject item = HotkeyItemAt(slot);
            if (!item || !_playerObject || _playerObject.Inventory == null) return 0;
            if (item.PrototypeNumber == GenericItemPrototype) return 1;
            int count = 0;
            foreach (WorldObject held in _playerObject.Inventory)
                if (held && held.PrototypeNumber == item.PrototypeNumber) count++;
            return count;
        }

        /// <summary>An item dropped on a slot (<c>sub_57E8D0</c>, retail 0x57E8D0). Refused, silently, for
        /// an item that is not the player's own, for ammunition and for gold; refused with a line for a
        /// second item of a prototype that is on the bar already. Whatever the slot held is put out:
        /// an item goes back to the pack, a skill or a spell is lost. There is no swap.</summary>
        public bool PutItemOnHotkey(WorldObject item, int slot)
        {
            if (!IsHotkeySlot(slot) || !item || !_playerObject || item.ParentOid != _playerObject.Oid) return false;
            if (item.Type == ObjectType.Ammo || item.Type == ObjectType.Gold) return false;
            if (_hotkeyKinds[slot] == HotkeyKind.Item && _hotkeyItems[slot] == item) return true; // put back where it was
            if (item.PrototypeNumber != GenericItemPrototype)
                for (int i = 0; i < HotkeySlots; i++)
                {
                    WorldObject other = HotkeyItemAt(i);
                    if (!other || other == item || other.PrototypeNumber != item.PrototypeNumber) continue;
                    ShowHudMessage(UI.UiMessageKind.Feedback, InterfaceLine(DuplicateHotkeyLine)); // hotkey_ui.c:861
                    return false;
                }

            int from = HotkeySlotOf(item);
            if (from >= 0) SetHotkey(from, HotkeyKind.None, 0, null);
            EvictHotkey(slot);
            item.ItemFlags &= ~OifNoDisplay;
            if (!TrySetItemLocation(item, _playerObject, FirstHotkeyLocation + slot)) return false;
            SetHotkey(slot, HotkeyKind.Item, 0, item);
            return true;
        }

        /// <summary>A skill of the skill bar dragged to a slot (<c>sub_557B60</c>).</summary>
        public void PutSkillOnHotkey(int skillButton, int slot)
        {
            if (!IsHotkeySlot(slot) || skillButton < 0 || skillButton >= SkillButtonCount) return;
            EvictHotkey(slot);
            SetHotkey(slot, HotkeyKind.Skill, skillButton, null);
        }

        /// <summary>A spell of the spell tab dragged to a slot (<c>sub_557CF0</c>): only one the player knows.</summary>
        public void PutSpellOnHotkey(int spellId, int slot)
        {
            Spell spell = FindSpell(spellId);
            if (!IsHotkeySlot(slot) || spell == null) return;
            if (!KnowsTraySpell(spell)) return;
            EvictHotkey(slot);
            SetHotkey(slot, HotkeyKind.Spell, spellId, null);
        }

        public void PutItemSpellOnHotkey(WorldObject item, int id, int slot)
        {
            if (!IsHotkeySlot(slot) || ItemSpellById(item, id) == null) return;
            EvictHotkey(slot);
            SetHotkey(slot, HotkeyKind.ItemSpell, id, item);
        }

        private void RemoveItemSpellHotkeys(WorldObject item)
        {
            if (!item) return;
            for (int i = 0; i < HotkeySlots; i++)
                if (_hotkeyKinds[i] == HotkeyKind.ItemSpell && _hotkeyItems[i] == item)
                    SetHotkey(i, HotkeyKind.None, 0, null);
        }

        /// <summary>A slot dragged onto another: the second is replaced, the first emptied.</summary>
        public void MoveHotkey(int from, int to)
        {
            if (!IsHotkeySlot(from) || !IsHotkeySlot(to) || from == to || _hotkeyKinds[from] == HotkeyKind.None) return;
            if (_hotkeyKinds[from] == HotkeyKind.Item)
            {
                PutItemOnHotkey(_hotkeyItems[from], to);
                return;
            }

            HotkeyKind kind = _hotkeyKinds[from];
            int data = _hotkeyData[from];
            WorldObject source = _hotkeyItems[from];
            SetHotkey(from, HotkeyKind.None, 0, null);
            EvictHotkey(to);
            SetHotkey(to, kind, data, source);
        }

        /// <summary>A slot dragged off the bar. An item goes back to the pack. A skill or a spell is
        /// removed — retail only hides it until the game is loaded again; see
        /// documentation_unity/gameplay-options.md.</summary>
        public void ClearHotkey(int slot)
        {
            if (IsHotkeySlot(slot)) EvictHotkey(slot);
        }

        private int HotkeySlotOf(WorldObject item)
        {
            for (int i = 0; i < HotkeySlots; i++)
                if (_hotkeyKinds[i] == HotkeyKind.Item && _hotkeyItems[i] == item) return i;
            return -1;
        }

        public void RemoveSpellHotkeys(int id)
        {
            for (int i = 0; i < 2; i++)
                if (_recentKinds[i] == HotkeyKind.Spell && _recentData[i] == id)
                {
                    _recentKinds[i] = HotkeyKind.Skill;
                    _recentData[i] = 1 - i;
                    HotkeyVersion++;
                }
            for (int i = 0; i < HotkeySlots; i++)
                if (_hotkeyKinds[i] == HotkeyKind.Spell && _hotkeyData[i] == id) SetHotkey(i, HotkeyKind.None, 0, null);
        }

        private void SetHotkey(int slot, HotkeyKind kind, int data, WorldObject item)
        {
            _hotkeyKinds[slot] = kind;
            _hotkeyData[slot] = data;
            _hotkeyItems[slot] = item;
            _pendingHotkeyOids[slot] = null;
            HotkeyVersion++;
        }

        // What the slot held leaves it: an item goes back to the pack (item_drop + item_transfer in the
        // engine: its place is found when the pack is next laid out).
        private void EvictHotkey(int slot)
        {
            WorldObject old = HotkeyItemAt(slot);
            SetHotkey(slot, HotkeyKind.None, 0, null);
            if (old && _playerObject && old.ParentOid == _playerObject.Oid && old.InvLocation == FirstHotkeyLocation + slot)
                TrySetItemLocation(old, _playerObject, -1);
        }

        // intgame_notify_item_inserted_or_removed (0x5570D0): an item that is no longer the player's, or no
        // longer where the slot keeps it, empties its slot — and an item found at a hotkey location with
        // no slot to it (a loaded game) is given its slot back.
        public void SyncHotkeys()
        {
            if (!_playerObject) return;
            for (int i = 0; i < HotkeySlots; i++)
            {
                if (_hotkeyKinds[i] == HotkeyKind.ItemSpell)
                {
                    if (_playerObject.Inventory == null) continue;
                    string oid = _pendingHotkeyOids[i];
                    if (!string.IsNullOrEmpty(oid))
                    {
                        _hotkeyItems[i] = _playerObject.Inventory.Find(o => o && o.Oid == oid);
                        _pendingHotkeyOids[i] = null;
                    }
                    if (ItemSpellById(_hotkeyItems[i], _hotkeyData[i]) == null)
                        SetHotkey(i, HotkeyKind.None, 0, null);
                    continue;
                }
                if (_hotkeyKinds[i] != HotkeyKind.Item) continue;
                WorldObject item = _hotkeyItems[i];
                if (item && (item.ObjectFlags & 1u) == 0 && item.ParentOid == _playerObject.Oid
                    && item.InvLocation == FirstHotkeyLocation + i) continue;
                SetHotkey(i, HotkeyKind.None, 0, null);
            }

            if (_playerObject.Inventory == null) return;
            foreach (WorldObject item in _playerObject.Inventory)
            {
                if (!item || !IsHotkeyLocation(item.InvLocation)) continue;
                int slot = item.InvLocation - FirstHotkeyLocation;
                if (_hotkeyKinds[slot] == HotkeyKind.Item && _hotkeyItems[slot] == item) continue;
                if (_hotkeyKinds[slot] != HotkeyKind.None)
                {
                    item.InvLocation = -1; // the slot is taken: back to the pack
                    continue;
                }

                SetHotkey(slot, HotkeyKind.Item, 0, item);
            }
        }

        /// <summary>A slot is pressed — its key, or a click (<c>intgame_hotkey_activate</c>, retail
        /// 0x54FCF0). Nothing for a player that is dead, unconscious, stunned or paralysed. A skill is
        /// the skill bar's button, a spell the spell tab's. An item: every window closes; another item of
        /// the same prototype is spent before the slot's own; a usable one is used — on the player with
        /// <paramref name="onSelf"/> (Shift), else with no target, as from the use box; a weapon or a
        /// piece of armour is put on, and leaves the bar; anything else is taken in hand to be thrown.</summary>
        public void ActivateHotkey(int slot, bool onSelf)
        {
            if (!IsHotkeySlot(slot) || !CanPressHotkey() || _hotkeyKinds[slot] == HotkeyKind.None) return;
            if (_hotkeyKinds[slot] == HotkeyKind.Skill || _hotkeyKinds[slot] == HotkeyKind.Spell)
            {
                ActivateAction(_hotkeyKinds[slot], _hotkeyData[slot], onSelf);
                return;
            }

            SyncHotkeys();
            if (_hotkeyKinds[slot] == HotkeyKind.ItemSpell)
            {
                WorldObject source = _hotkeyItems[slot];
                if (!source) return;
                if (WornItem(_playerObject, EquipmentSlots.Weapon) != source)
                {
                    WieldFromHotkey(source, EquipmentSlots.Weapon);
                    if (WornItem(_playerObject, EquipmentSlots.Weapon) != source || !_hotkeyItems[slot]) return;
                }
                ActivateItemSpell(source, _hotkeyData[slot], onSelf);
                return;
            }

            WorldObject own = HotkeyItemAt(slot);
            if (!own) return;
            // intgame_mode_set(MAIN): the windows close and whatever was being aimed is given up.
            if (_windows != null) _windows.CloseAllWindows();
            CancelSpellTargeting();
            CancelSkillTargeting();
            CancelItemTargeting();
            CancelFollowerOrder();

            bool thrown = (own.ItemFlags & OifUseIsThrow) != 0;
            WorldObject used = own;
            if (own.Type != ObjectType.Written || (!IsUsable(own) && !thrown))
            {
                WorldObject twin = own.PrototypeNumber == GenericItemPrototype ? null
                    : _playerObject.Inventory?.Find(other => other && other != own && other.PrototypeNumber == own.PrototypeNumber);
                if (twin) used = twin;
            }

            if (IsUsable(used) && !thrown)
            {
                UseOwnItem(used, onSelf);
                return;
            }

            switch (used.Type)
            {
                case ObjectType.Weapon:
                    WieldFromHotkey(own, EquipmentSlots.Weapon);
                    break;
                case ObjectType.Armor:
                {
                    int natural = EquipmentSlots.NaturalSlot(own);
                    if (natural >= 0) WieldFromHotkey(own, natural);
                    else SyncHotkeys();
                    break;
                }
                case ObjectType.Ammo:
                case ObjectType.Gold:
                    break;
                default:
                    BeginThrowTargeting(used);
                    break;
            }
        }

        // ---- saved with the world (the engine's hotkey_ui_save, 0x57DB40: skills and spells by their
        // number; an item slot is the item's own location) ----

        private List<Saves.HotkeyRecord> SaveHotkeys()
        {
            var records = new List<Saves.HotkeyRecord>();
            for (int i = 0; i < 2; i++)
                if (_recentKinds[i] != HotkeyKind.Skill || _recentData[i] != 1 - i)
                    records.Add(new Saves.HotkeyRecord { Slot = -1 - i, Kind = (int)_recentKinds[i], Data = _recentData[i] });
            for (int i = 0; i < HotkeySlots; i++)
            {
                HotkeyKind kind = _hotkeyKinds[i];
                if (kind != HotkeyKind.Skill && kind != HotkeyKind.Spell && kind != HotkeyKind.ItemSpell) continue;
                records.Add(new Saves.HotkeyRecord
                {
                    Slot = i,
                    Kind = (int)kind,
                    Data = _hotkeyData[i],
                    ItemOid = kind == HotkeyKind.ItemSpell ? (_hotkeyItems[i] ? _hotkeyItems[i].Oid : _pendingHotkeyOids[i]) : null,
                });
            }

            return records.Count > 0 ? records : null;
        }

        private void RestoreHotkeys(Saves.WorldSaveData session)
        {
            for (int i = 0; i < HotkeySlots; i++) SetHotkey(i, HotkeyKind.None, 0, null);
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
                if (kind == HotkeyKind.ItemSpell && IsHotkeySlot(record.Slot))
                {
                    SetHotkey(record.Slot, kind, record.Data, null);
                    _pendingHotkeyOids[record.Slot] = record.ItemOid;
                }
                else if (kind == HotkeyKind.Skill || kind == HotkeyKind.Spell)
                {
                    if (IsHotkeySlot(record.Slot)) SetHotkey(record.Slot, kind, record.Data, null);
                    else if (record.Slot == -1 || record.Slot == -2)
                    {
                        _recentKinds[-1 - record.Slot] = kind;
                        _recentData[-1 - record.Slot] = record.Data;
                    }
                }
            }
        }

        /// <summary>The bar, for the developer tools: each slot's kind, what it holds and its count.</summary>
        public string DescribeHotkeys()
        {
            SyncHotkeys();
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < HotkeySlots; i++)
            {
                if (_hotkeyKinds[i] == HotkeyKind.None) continue;
                WorldObject item = HotkeyItemAt(i);
                text.Append($"{i}:{_hotkeyKinds[i]}:{(item ? item.PrototypeNumber : _hotkeyData[i])}:x{HotkeyCountAt(i)} ");
            }

            return text.Length > 0 ? text.ToString().TrimEnd() : "empty";
        }
    }
}
