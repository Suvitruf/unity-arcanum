using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class InventoryTransactionsTests
    {
        private readonly Dictionary<string, WorldObject> _objects = new Dictionary<string, WorldObject>();
        private readonly List<Sap> _events = new List<Sap>();
        private Func<WorldObject, WorldObject, Sap, WorldObject, bool> _script;
        private InventoryTransactions _operations;
        private int _equipmentChanges;

        [SetUp]
        public void SetUp()
        {
            _operations = new InventoryTransactions(
                oid => oid != null && _objects.TryGetValue(oid, out WorldObject obj) ? obj : null,
                (triggerer, attachee, sap, extra) =>
                {
                    _events.Add(sap);
                    return _script?.Invoke(triggerer, attachee, sap, extra) ?? true;
                },
                (item, holder) =>
                {
                    item.ParentOid = holder.Oid;
                    if (!holder.EnsureInventory().Contains(item)) holder.Inventory.Add(item);
                },
                (item, tile) => { item.ParentOid = null; item.Tile = tile; },
                holder => _equipmentChanges++, null);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (WorldObject obj in _objects.Values) if (obj) Object.DestroyImmediate(obj.gameObject);
            _objects.Clear();
            _events.Clear();
            _script = null;
            _equipmentChanges = 0;
        }

        private WorldObject Body(string oid, WorldObject parent = null, int location = -1)
        {
            WorldObject obj = new GameObject(oid).AddComponent<WorldObject>();
            obj.Oid = oid;
            obj.Type = parent ? ObjectType.Weapon : ObjectType.Npc;
            obj.InvLocation = location;
            _objects.Add(oid, obj);
            if (parent)
            {
                obj.ParentOid = parent.Oid;
                parent.EnsureInventory().Add(obj);
            }
            return obj;
        }

        [Test]
        public void RecipientTransferVetoPrecedesPaymentAndAllOwnershipChanges()
        {
            WorldObject seller = Body("seller"), buyer = Body("buyer"), item = Body("item", seller);
            bool charged = false;
            _script = (triggerer, attachee, sap, extra) =>
            {
                Assert.AreSame(seller, triggerer);
                Assert.AreSame(buyer, attachee);
                Assert.AreSame(item, extra);
                Assert.AreEqual(Sap.Transfer, sap);
                return false;
            };
            Assert.IsFalse(_operations.Transfer(item, buyer, approve: () => charged = true));
            Assert.IsFalse(charged);
            Assert.AreEqual(seller.Oid, item.ParentOid);
            Assert.Contains(item, seller.Inventory);
            Assert.That(_events, Is.EqualTo(new[] { Sap.Transfer }));
        }

        [Test]
        public void SpellPossessionEventsBracketWearChangesAndSkipGridMoves()
        {
            WorldObject source = Body("source"), recipient = Body("recipient");
            int loc = EquipmentSlots.LocOf(EquipmentSlots.Weapon);
            WorldObject item = Body("weapon", source, loc);
            var events = new List<string>();
            _operations.PossessionChanged = (owner, obj, added) => events.Add(owner.Oid + (added ? " pickup" : " drop"));
            _operations.WearChanged = (owner, obj, worn) => events.Add(owner.Oid + (worn ? " wear" : " unwear"));
            Assert.IsTrue(_operations.Transfer(item, recipient, loc));
            Assert.That(events, Is.EqualTo(new[] { "source unwear", "source drop", "recipient pickup", "recipient wear" }));
            Assert.IsTrue(_operations.SetLocation(item, recipient, 1));
            events.Clear();
            Assert.IsTrue(_operations.SetLocation(item, recipient, 2));
            Assert.IsEmpty(events);
        }

        [Test]
        public void HeldEquipmentTransferRunsCallbacksInNativeOrderWithNativeObjects()
        {
            WorldObject source = Body("source"), recipient = Body("recipient");
            WorldObject item = Body("weapon", source, EquipmentSlots.LocOf(EquipmentSlots.Weapon));
            _script = (triggerer, attachee, sap, extra) =>
            {
                if (sap == Sap.Transfer)
                {
                    Assert.AreSame(source, triggerer);
                    Assert.AreSame(recipient, attachee);
                    Assert.AreSame(item, extra);
                    Assert.Contains(item, source.Inventory);
                }
                else
                {
                    Assert.AreSame(item, attachee);
                    Assert.IsFalse(extra);
                    bool removal = sap == Sap.WieldOff || sap == Sap.RemoveItem;
                    Assert.AreSame(removal ? source : recipient, triggerer);
                    Assert.That(source.Inventory, Has.No.Member(item));
                    if (removal) Assert.AreEqual(-1, item.InvLocation);
                    else Assert.Contains(item, recipient.Inventory);
                }
                return sap == Sap.Transfer; // notification vetoes must not cancel ownership changes
            };
            Assert.IsTrue(_operations.Transfer(item, recipient, EquipmentSlots.LocOf(EquipmentSlots.Weapon)));
            Assert.That(_events, Is.EqualTo(new[] { Sap.Transfer, Sap.WieldOff, Sap.RemoveItem, Sap.WieldOn, Sap.InsertItem }));
            Assert.AreEqual(recipient.Oid, item.ParentOid);
            Assert.AreEqual(2, _equipmentChanges);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LooseItemGetCanVetoBeforeInsertion(bool allow)
        {
            WorldObject actor = Body("actor"), item = Body("item");
            _script = (triggerer, attachee, sap, extra) =>
            {
                Assert.AreSame(actor, triggerer);
                Assert.AreSame(item, attachee);
                return sap != Sap.Get || allow;
            };
            Assert.AreEqual(allow, _operations.Transfer(item, actor));
            Assert.AreEqual(allow ? actor.Oid : null, item.ParentOid);
            Assert.That(_events, Is.EqualTo(allow ? new[] { Sap.Get, Sap.InsertItem } : new[] { Sap.Get }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DropVetoPrecedesRemovalAndPlacement(bool allow)
        {
            WorldObject holder = Body("holder"), item = Body("item", holder, EquipmentSlots.FirstLoc);
            bool placed = false;
            _script = (triggerer, attachee, sap, extra) => sap != Sap.Drop || allow;
            Assert.AreEqual(allow, _operations.Drop(item, new Vector2Int(20, 30), () => placed = true));
            Assert.AreEqual(allow, placed);
            Assert.AreEqual(allow ? null : holder.Oid, item.ParentOid);
            Assert.That(_events, Is.EqualTo(allow ? new[] { Sap.Drop, Sap.WieldOff, Sap.RemoveItem } : new[] { Sap.Drop }));
        }

        [Test]
        public void WornSlotReplacementUnwieldsBothItemsBeforeWieldingReplacement()
        {
            WorldObject holder = Body("holder");
            int slot = EquipmentSlots.LocOf(EquipmentSlots.Weapon);
            WorldObject previous = Body("previous", holder, slot), replacement = Body("replacement", holder, 2);
            Assert.IsTrue(_operations.SetLocation(replacement, holder, slot));
            Assert.AreEqual(-1, previous.InvLocation);
            Assert.AreEqual(slot, replacement.InvLocation);
            Assert.That(_events, Is.EqualTo(new[] { Sap.RemoveItem, Sap.WieldOff, Sap.RemoveItem, Sap.InsertItem, Sap.WieldOn, Sap.InsertItem }));
            Assert.That(holder.Inventory.Count, Is.EqualTo(2));
        }

        [Test]
        public void GridRearrangementDoesNotEmitOwnershipScripts()
        {
            WorldObject holder = Body("holder"), item = Body("item", holder, 1);
            Assert.IsTrue(_operations.SetLocation(item, holder, 7));
            Assert.AreEqual(7, item.InvLocation);
            Assert.IsEmpty(_events);
            Assert.AreEqual(0, _equipmentChanges);
        }

        [Test]
        public void RemovalCallbackConsumptionDoesNotReinsertItem()
        {
            WorldObject holder = Body("holder"), recipient = Body("recipient"), item = Body("item", holder);
            _script = (triggerer, attachee, sap, extra) =>
            {
                if (sap == Sap.RemoveItem) attachee.ObjectFlags |= 1u;
                return true;
            };
            Assert.IsTrue(_operations.Transfer(item, recipient));
            Assert.That(holder.Inventory, Has.No.Member(item));
            Assert.IsNull(recipient.Inventory);
            Assert.That(_events, Is.EqualTo(new[] { Sap.Transfer, Sap.RemoveItem }));
        }

        [Test]
        public void NoDropBlocksUnequippingAndDroppingButNotScriptedTransfers()
        {
            WorldObject holder = Body("holder"), recipient = Body("recipient"), item = Body("item", holder, EquipmentSlots.FirstLoc);
            item.ItemFlags = 0x20;
            Assert.IsFalse(_operations.SetLocation(item, holder, 1));
            Assert.IsFalse(_operations.Drop(item, Vector2Int.zero));
            Assert.AreEqual(EquipmentSlots.FirstLoc, item.InvLocation);
            Assert.Contains(item, holder.Inventory);
            Assert.IsTrue(_operations.Transfer(item, recipient));
            Assert.AreEqual(recipient.Oid, item.ParentOid);
            Assert.That(holder.Inventory, Has.No.Member(item));
        }

        [Test]
        public void NestedRewieldKeepsFlagSetWithoutChangingInventory()
        {
            WorldObject holder = Body("holder"), item = Body("item", holder, EquipmentSlots.FirstLoc);
            bool nested = false;
            _script = (triggerer, attachee, sap, extra) =>
            {
                Assert.IsTrue(_operations.IsRewielding);
                Assert.AreSame(holder, triggerer);
                Assert.AreSame(item, attachee);
                Assert.Contains(item, holder.Inventory);
                if (!nested)
                {
                    nested = true;
                    _operations.Rewield(holder);
                    Assert.IsTrue(_operations.IsRewielding);
                }
                return true;
            };
            _operations.Rewield(holder);
            Assert.IsFalse(_operations.IsRewielding);
            Assert.That(_events, Is.EqualTo(new[] { Sap.WieldOff, Sap.WieldOff, Sap.WieldOn, Sap.WieldOn }));
            Assert.AreEqual(EquipmentSlots.FirstLoc, item.InvLocation);
        }

        [Test]
        public void RewieldUsesWornSlotOrderRegardlessOfInventoryInsertionOrder()
        {
            WorldObject holder = Body("holder");
            WorldObject boots = Body("boots", holder, EquipmentSlots.LastLoc);
            WorldObject helmet = Body("helmet", holder, EquipmentSlots.FirstLoc);
            var items = new List<WorldObject>();
            _script = (triggerer, attachee, sap, extra) => { items.Add(attachee); return true; };
            _operations.Rewield(holder);
            Assert.That(items, Is.EqualTo(new[] { helmet, helmet, boots, boots }));
        }

        [Test]
        public void RewieldFlagClearsIfAScriptThrows()
        {
            WorldObject holder = Body("holder");
            Body("item", holder, EquipmentSlots.FirstLoc);
            _script = (triggerer, attachee, sap, extra) => throw new InvalidOperationException();
            Assert.Throws<InvalidOperationException>(() => _operations.Rewield(holder));
            Assert.IsFalse(_operations.IsRewielding);
        }
    }
}
