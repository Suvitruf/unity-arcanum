using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the making of a character needs of the world (CharacterCreation).
    public sealed partial class ArcanumSectorDemo : ICreationWorld
    {
        void ICreationWorld.MakeNewPlayer()
        {
            _party.Remove(LocalCritter);
            ClearInventory(_playerObject);
            Destroy(_playerObject.gameObject);
            CreatePlayerData();
        }

        void ICreationWorld.LeaveForTitle() => ReturnToTitle(false);

        void ICreationWorld.ApplyScheme(PlayerCharacter hero, int scheme) => ApplyPlayerScheme(hero, scheme);

        void ICreationWorld.TakeEverything(WorldObject holder)
        {
            foreach (WorldObject item in new List<WorldObject>(holder.EnsureInventory()))
            {
                if (!item) continue;
                if (EquipmentSlots.IsWornLoc(item.InvLocation)) _packs.Remove(item, holder);
                NotifyObjectConsumed(item);
            }

            ClearInventory(holder);
        }

        void ICreationWorld.EnsurePurse(Critter hero) => _packs.PurseOf(hero);

        WorldObject ICreationWorld.GiveNewItem(int basicPrototype, bool isIdentified)
        {
            WorldObject item = CreateItemFromBasicPrototype(basicPrototype, $"START_{Guid.NewGuid():N}");
            if (!item) return null;
            if (isIdentified) item.ItemFlags |= 1;
            if (_packs.Insert(item, _playerObject)) return item;
            NotifyObjectConsumed(item);
            return null;
        }

        void ICreationWorld.WieldBest(WorldObject holder, int slot) => WieldBest(holder, null, slot);

        bool ICreationWorld.IsWorn(WorldObject holder, int slot) => WornItem(holder, slot);

        bool ICreationWorld.CanWield(WorldObject holder, WorldObject item, int slot) => _itemRules.CheckWield(holder, item, slot) == ItemRefusal.None;

        void ICreationWorld.DrawFromStock(WorldObject holder) => GenerateInventoryFromSource(holder);

        // Overrides, scripts, reaction, flags and stock as on a map, but outside of any sector, the simulation and the save.
        WorldObject ICreationWorld.Borrow(ObjectInstance source)
        {
            var host = new GameObject("Chargen" + source.Type);
            host.SetActive(false);
            host.transform.SetParent(transform, false);
            try
            {
                long location = source.Location ?? 0;
                uint art = source.CurrentArtId ?? _protos.Get(source.PrototypeNumber)?.CurrentArtId ?? 0;
                WorldObject body = _objects.Placed(host.AddComponent<SpriteRenderer>(), source,
                    (int)location, (int)(location >> 32), art, $"SHOP_{Guid.NewGuid():N}");
                body.EnsureInventory();
                _map.State.RegisterByOid(body);
                return body;
            }
            catch
            {
                Destroy(host);
                throw;
            }
        }

        void ICreationWorld.GiveBack(WorldObject borrowed)
        {
            if (!borrowed) return;
            if (borrowed.Critter != null) _sim?.Unregister(borrowed.Critter);
            ClearInventory(borrowed);
            _map.State.Deregister(borrowed);
            Destroy(borrowed.gameObject);
        }
    }
}
