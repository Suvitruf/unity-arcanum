using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private bool InCreationMenu => IsCreatingCharacter && _windows && _windows.InCharacterCreation;

        private const int GenericPlayer = 16066;
        internal int PregenCount { get; private set; }
        internal int PregenIndex { get; private set; }
        internal bool CanSelectGender => PregenCount == 12;

        private int CountPregens()
        {
            // mainmenu_ui.c sub_549A80 probes the first female PC and her current art.
            ObjectProtoInfo firstFemale = _protos?.Get(GenericPlayer + 9 + BasicPrototypeOffset);
            return firstFemale != null && NpcEquipmentArtExists(firstFemale.CurrentArtId) ? 12 : 8;
        }

        internal bool PreviewPregen(int index)
        {
            PregenIndex = 0;
            if (!InCreationMenu || index < 1 || index > PregenCount) return false;
            int number = GenericPlayer + index + BasicPrototypeOffset;
            ObjectProtoInfo proto = _protos?.Get(number);
            if (proto == null || proto.Type != ObjectType.Pc || proto.StatBase == null || proto.StatBase.Length < 28
                || string.IsNullOrEmpty(proto.PlayerName) || LocalCritter is not PlayerCharacter pc) return false;
            PregenIndex = index;
            SetPlayerRaceGender((Race)proto.StatBase[27], proto.StatBase[26] == 0);
            SetPlayerName(proto.PlayerName);
            SetPlayerPortrait(proto.Portrait ?? -1);
            SetPlayerBackground(_backgrounds?.Find(proto.Background ?? 0));
            pc.Body.PrototypeNumber = number;
            pc.Body.AutoLevelScheme = proto.AutoLevelScheme ?? 0;
            pc.BaseAge = proto.StatBase[25];
            pc.Story.Alignment = proto.StatBase[19];
            for (int i = 0; i < CritterStats.BasicCount; i++) pc.Stats.SetBase((Stat)i, proto.StatBase[i]);
            pc.UnspentPoints = proto.StatBase[21];
            pc.RecomputeDerived();
            return true;
        }

        private bool StartPregen()
        {
            if (PregenIndex <= 0 || LocalCritter is not PlayerCharacter pc) return false;
            ObjectProtoInfo proto = _protos.Get(pc.Body.PrototypeNumber);
            if (proto == null) return false;

            // level_set(1) restores default investments before applying the prototype scheme.
            CritterStats defaults = CritterStats.Default();
            for (int i = 0; i < CritterStats.BasicCount; i++) pc.Stats.SetBase((Stat)i, defaults.Base((Stat)i));
            pc.Level = 1;
            pc.Xp = 0;
            pc.UnspentPoints = 5;
            pc.RecomputeDerived();
            if (pc.Body.AutoLevelScheme != 0) ApplyPlayerScheme(pc, pc.Body.AutoLevelScheme);
            pc.Stats.HpDamage = pc.Stats.FatigueDamage = 0;
            pc.Body.InventorySource = proto.InventorySource ?? 0;
            GenerateInventoryFromSource(pc.Body);
            pc.Body.InventorySource = 0;
            if (pc.Gold > 0) EnsureGoldPurse(pc);

            var menu = ReadMes("mes/mainmenu.mes");
            for (int i = 1; i <= PregenCount; i++)
                if (int.TryParse(menu?.Get(550 + i), out int flag) && flag >= 0)
                    _gameState.SetGlobalFlag(flag, i == PregenIndex ? 1 : 0);
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++) WieldBest(pc.Body, null, slot);
            return true;
        }

        // item_armor_size. The values are the size bits in OBJ_F_ARMOR_FLAGS.
        private static int ArmorSize(int race) => race switch { 1 or 4 or 5 => 1, 7 or 9 => 4, _ => 2 };

        // Basic prototypes from item_generate_inventory (0x460FF0) and descriptions.h.
        private static int StartingClothing(int size, bool female) => size switch
        {
            1 => female ? 8134 : 8065,
            4 => female ? 8135 : 8069,
            _ => female ? 8133 : 8049,
        };

        private static int FallbackClothing(int size) => size switch { 1 => 8118, 4 => 8126, _ => 8110 };

        private void GenerateStartingInventory()
        {
            Critter pc = LocalCritter;
            WorldObject body = pc.Body;
            // Each visit discards even persistent items and unwields anything worn during barter.
            foreach (WorldObject item in new List<WorldObject>(body.EnsureInventory()))
            {
                if (!item) continue;
                if (EquipmentSlots.IsWornLoc(item.InvLocation)) InventoryOperations.Remove(item, body);
                NotifyObjectConsumed(item);
            }
            ClearInventory(body);
            pc.Gold = PlayerBackground?.Gold ?? 0;
            if (pc.Gold > 0) EnsureGoldPurse(pc);
            if (PlayerBackground != null)
                foreach (int basic in PlayerBackground.Items) GiveCreationItem(basic, true);

            if (!body.Inventory.Exists(item => item && EquipmentSlots.CanWear(item, EquipmentSlots.Armor)))
            {
                int size = ArmorSize((int)pc.Race);
                WorldObject clothes = GiveCreationItem(StartingClothing(size, PlayerFemale), false);
                if (clothes && WieldRefusal(body, clothes, EquipmentSlots.Armor) != ItemRefusal.None)
                {
                    NotifyObjectConsumed(clothes);
                    GiveCreationItem(FallbackClothing(size), false);
                }
            }
            if (pc.Skills.Tech(TechSkill.PickLocks) > 0) GiveCreationItem(15178, false);
            if (pc.Skills.Basic(BasicSkill.Heal) > 0) GiveCreationItem(15179, false);
        }

        private WorldObject GiveCreationItem(int basic, bool identified)
        {
            WorldObject item = CreateItemFromBasicPrototype(basic, $"START_{Guid.NewGuid():N}");
            if (!item) return null;
            if (identified) item.ItemFlags |= 1;
            if (InsertCreatedItem(item, _playerObject)) return item;
            NotifyObjectConsumed(item);
            return null;
        }

        private void EquipStartingItems()
        {
            if (!WornItem(_playerObject, EquipmentSlots.Weapon)) WieldBest(_playerObject, null, EquipmentSlots.Weapon);
            if (!WornItem(_playerObject, EquipmentSlots.Armor)) WieldBest(_playerObject, null, EquipmentSlots.Armor);
        }

        private WorldObject CreateShopObject(ObjectInstance obj)
        {
            // Resolve placed overrides, scripts, reaction, flags and inventory source just as on a map.
            // Keep the object out of sector publication, the simulation and the save overlay.
            var go = new GameObject("Chargen" + obj.Type);
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            try
            {
                long location = obj.Location ?? 0;
                uint art = obj.CurrentArtId ?? _protos.Get(obj.PrototypeNumber)?.CurrentArtId ?? 0;
                WorldObject body = CreateWorldObject(go.AddComponent<SpriteRenderer>(), obj,
                    (int)location, (int)(location >> 32), art, $"SHOP_{Guid.NewGuid():N}");
                body.EnsureInventory();
                _worldState.RegisterByOid(body);
                return body;
            }
            catch
            {
                Destroy(go);
                throw;
            }
        }

        private void RetireShopObject(WorldObject body)
        {
            if (!body) return;
            if (body.Critter != null) _sim?.Unregister(body.Critter);
            ClearInventory(body);
            _worldState.Deregister(body);
            Destroy(body.gameObject);
        }
    }
}
