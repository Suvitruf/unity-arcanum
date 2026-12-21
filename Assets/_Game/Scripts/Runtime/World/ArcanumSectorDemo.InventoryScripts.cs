using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private InventoryTransactions _inventoryTransactions;
        private InventoryTransactions InventoryOperations => _inventoryTransactions ??= new InventoryTransactions(
            FindSpellObject, RunAttachedScript, NotifyItemMoved, NotifyItemDropped, RefreshEquipment,
            item => _worldItems.IsRemoved(item.Oid))
        {
            WearChanged = NotifySpellWear,
            PossessionChanged = NotifySpellPossession,
            LoadLevel = EncumbranceLevelOf,
            LoadChanged = ReweighLoad,
            CheckInsert = (item, holder) => (CheckInsert(item, holder, out int cell), cell),
            HasRoomAt = HasRoomAt,
            FreeCellWithout = (item, holder, without) => FreeCellFor(item, holder, without),
            Refused = OnTransferRefused,
            StackFor = StackFor,
            JoinStack = JoinStack,
            Destroy = TryConsumeSkillItem,
            Changed = holder =>
            {
                InvalidateMagicChoices(holder);
                InventoryChanged?.Invoke(holder);
            },
            Arriving = (holder, item) =>
            {
                if (item.Type == ObjectType.KeyRing && IsCritter(holder)) KeyRingArrives(holder, item);
            },
            Arrived = (holder, item) =>
            {
                if (item.Type == ObjectType.Key && IsCritter(holder)) KeyArrived(holder, item);
            },
        };

        /// <summary>A holder's inventory has changed — an item in, out or moved.</summary>
        public event Action<WorldObject> InventoryChanged;

        public bool TryTransferItem(WorldObject item, WorldObject holder, int invLocation = -1, Func<bool> approve = null)
        {
            // Coins that come to a creature join its money (OBJ_F_CRITTER_GOLD): the object is there to
            // be joined before the insert looks for it.
            if (item && item.Type == ObjectType.Gold && IsCritter(holder) && !holder.GoldPurse
                && holder.EnsureCritter() is Critter taker) EnsureGoldPurse(taker);
            bool moved = InventoryOperations.Transfer(item, holder, invLocation, approve);
            if (moved) NormalizeTransferredGold(item, holder);
            // sub_461CA0 (item.c:837): an item that has changed hands is set to decay in two days —
            // which comes to something only where things decay, in a junk pile.
            if (moved && item && holder && holder.PrototypeNumber == JunkPilePrototype) ScheduleSpilledItemDecay(item);
            return moved;
        }

        bool IDialogHost.TryTransferItem(WorldObject item, WorldObject from, WorldObject to)
            => TryTransferItem(item, to);

        IEnumerable<WorldObject> IDialogHost.DialogItemHolders(NpcCharacter npc, bool pcSide)
        {
            if (pcSide)
            {
                yield return _playerObject;
                foreach (WorldObject follower in DirectFollowersOf(_playerObject)) yield return follower;
                yield break;
            }

            WorldObject body = npc?.Body;
            yield return body;
            // critter_substitute_inventory_get: none for an NPC that has a leader.
            WorldObject store = body ? SubstituteInventoryOf(body) : null;
            if (store) yield return store;
        }

        // The `in` effect when item_transfer fails (dialog.c:2098-2130): given to the PC, the item is put
        // down at the PC's feet; given to an NPC, at the NPC's feet when a PC leads it — otherwise it is
        // destroyed. Either way it has left the giver.
        void IDialogHost.DialogItemNotTaken(WorldObject item, WorldObject receiver)
        {
            if (!item || !receiver) return;
            bool toGround = receiver == _playerObject || FollowerRules.PcLeader(receiver, FindNpcLeader);
            if (!toGround)
            {
                NotifyObjectConsumed(item);
                return;
            }

            InventoryOperations.Drop(item, LiveTileOf(receiver), null, (dropped, tile) =>
            {
                dropped.ParentOid = null;
                ScatterBrokenContainerItem(dropped, tile);
            });
        }

        public bool InsertCreatedItem(WorldObject item, WorldObject holder, int invLocation = -1)
        {
            bool inserted = InventoryOperations.Insert(item, holder, invLocation);
            if (inserted) NormalizeTransferredGold(item, holder);
            return inserted;
        }

        private void NormalizeTransferredGold(WorldObject item, WorldObject holder)
        {
            if (item && item.Type == ObjectType.Gold && holder && holder.Inventory != null
                && holder.Inventory.Contains(item) && holder.EnsureCritter() is Critter actor)
                EnsureGoldPurse(actor);
        }

        public bool TryDropItem(WorldObject item, Vector2Int tile) => InventoryOperations.Drop(item, tile);

        /// <summary>The drop box (<c>item_drop</c>, item.c:695): the item is put down where its holder
        /// stands — onto the junk pile there, or into a new one when something already lies loose on
        /// the tile — and begins its two days to decay (<c>sub_466E50</c>, item.c:3906).</summary>
        public bool DropItemAtFeet(WorldObject item)
        {
            WorldObject holder = item ? FindSpellObject(item.ParentOid) : null;
            if (!holder) return false;
            return InventoryOperations.Drop(item, LiveTileOf(holder), null, (dropped, tile) =>
            {
                dropped.ParentOid = null;
                ScatterBrokenContainerItem(dropped, tile);
            });
        }

        public bool TrySetItemLocation(WorldObject item, WorldObject holder, int invLocation)
            => InventoryOperations.SetLocation(item, holder, invLocation);

        public bool ItemsAreBeingRewielded() => _inventoryTransactions?.IsRewielding ?? false;

        public void RewieldEquipment(WorldObject holder) => InventoryOperations.Rewield(holder);

        private void OnAptitudePointsChanged(Critter actor) => RewieldEquipment(actor?.Body);

        private void RefreshEquipment(WorldObject holder)
        {
            if (!holder) return;
            if (holder == _playerObject && _playerCtrl) _playerCtrl.ApplyEquipment(holder);
            holder.GetComponent<FollowerController>()?.RefreshEquipment();
            holder.GetComponent<NpcCombatant>()?.RefreshEquipment();
        }
    }
}
