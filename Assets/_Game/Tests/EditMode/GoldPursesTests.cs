using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class GoldPursesTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private WorldObject Body(ObjectType type, string oid)
        {
            var go = new GameObject(oid); _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>(); body.Type = type; body.Oid = oid;
            return body;
        }
        private static void Move(WorldObject item, WorldObject holder)
        {
            item.ParentOid = holder.Oid;
            if (!holder.EnsureInventory().Contains(item)) holder.Inventory.Add(item);
            GoldPurses.BindRestored(item, holder);
        }
        [TearDown] public void TearDown() { foreach (GameObject go in _objects) if (go) Object.DestroyImmediate(go); _objects.Clear(); }

        [Test]
        public void FirstPurseKeepsAuthoredIdentityAndCombinesScalarOnlyOnce()
        {
            WorldObject holder = Body(ObjectType.Npc, "actor"), coins = Body(ObjectType.Gold, "authored-gold");
            Critter actor = holder.EnsureCritter(); actor.Gold = 50; coins.GoldQuantity = 100; Move(coins, holder);
            WorldObject purse = GoldPurses.Ensure(actor, () => throw new Exception("Must reuse authored pile"), Move, item => false);
            Assert.AreSame(coins, purse); Assert.AreEqual(150, actor.Gold);
            GoldPurses.Ensure(actor, null, Move, item => false);
            Assert.AreEqual(150, actor.Gold);
            actor.Gold -= 25;
            Assert.AreEqual(125, purse.GoldQuantity);
            purse.GoldQuantity += 7;
            Assert.AreEqual(132, actor.Gold);
        }

        [Test]
        public void SavedPurseQuantityIsAuthoritativeOverSavedScalar()
        {
            WorldObject original = Body(ObjectType.Gold, "gold"), restored = Body(ObjectType.Gold, "new"), holder = Body(ObjectType.Npc, "actor");
            original.PrototypeNumber = GoldPurses.GoldPrototype; original.IsGoldPurse = true; original.GoldQuantity = 417;
            ItemRecord record = ItemSaveMapper.Capture(original);
            holder.EnsureCritter().Gold = 417;
            ItemSaveMapper.Apply(record, restored); Move(restored, holder);
            GoldPurses.Ensure(holder.Critter, null, Move, item => false);
            Assert.AreEqual("gold", restored.Oid); Assert.AreEqual(9056, restored.PrototypeNumber);
            Assert.AreEqual(417, holder.Critter.Gold); Assert.AreSame(restored, holder.GoldPurse);
        }

        [Test]
        public void RefusedPileDestructionCannotDuplicateCurrencyOnRepeatedConsolidation()
        {
            WorldObject holder = Body(ObjectType.Npc, "actor"), purse = Body(ObjectType.Gold, "purse"), extra = Body(ObjectType.Gold, "vetoed");
            holder.EnsureCritter(); purse.IsGoldPurse = true; purse.GoldQuantity = 10; extra.GoldQuantity = 30;
            Move(purse, holder); Move(extra, holder);
            for (int i = 0; i < 3; i++) GoldPurses.Ensure(holder.Critter, null, Move, item => false);
            Assert.AreEqual(10, holder.Critter.Gold); Assert.AreEqual(30, extra.GoldQuantity);
            GoldPurses.Ensure(holder.Critter, null, Move, item => { holder.Inventory.Remove(item); item.ObjectFlags |= 1; return true; });
            Assert.AreEqual(40, holder.Critter.Gold);
        }

        [Test]
        public void PartialTheftRetainsVictimPurseAndNotifiesActualSourceItem()
        {
            WorldObject source = Body(ObjectType.Gold, "victim"), destination = Body(ObjectType.Gold, "thief");
            source.GoldQuantity = 257; destination.GoldQuantity = 12; int notifications = 0;
            Assert.IsTrue(GoldPurses.Transfer(source, destination, 100,
                item => { Assert.AreSame(source, item); notifications++; }, item => throw new Exception("Partial transfer must not destroy")));
            Assert.AreEqual(157, source.GoldQuantity); Assert.AreEqual(112, destination.GoldQuantity); Assert.AreEqual(1, notifications);
        }

        [Test]
        public void CompleteTheftHonorsDestructionVetoWithoutCreditingRecipient()
        {
            WorldObject source = Body(ObjectType.Gold, "victim"), destination = Body(ObjectType.Gold, "thief");
            source.GoldQuantity = 100;
            Assert.IsFalse(GoldPurses.Transfer(source, destination, 100, null, item => false));
            Assert.AreEqual(100, source.GoldQuantity); Assert.AreEqual(0, destination.GoldQuantity);
            Assert.IsTrue(GoldPurses.Transfer(source, destination, 100, null, item => { item.ObjectFlags |= 1; return true; }));
            Assert.AreEqual(100, destination.GoldQuantity);
        }

        [Test]
        public void FullTransferResolvesReplacementPurseAfterDestructionCallback()
        {
            WorldObject source = Body(ObjectType.Gold, "source");
            WorldObject original = Body(ObjectType.Gold, "old-recipient");
            WorldObject replacement = Body(ObjectType.Gold, "new-recipient");
            source.GoldQuantity = 100;
            WorldObject current = original;
            Assert.IsTrue(GoldPurses.Transfer(source, original, 100, null,
                item =>
                {
                    item.ObjectFlags |= 1u;
                    original.ObjectFlags |= 1u;
                    current = replacement;
                    return true;
                }, () => current));
            Assert.AreEqual(100, replacement.GoldQuantity);
            Assert.AreEqual(0, original.GoldQuantity);
        }

        [Test]
        public void RemovingBoundPurseClearsScalarFallback()
        {
            WorldObject holder = Body(ObjectType.Npc, "actor"), purse = Body(ObjectType.Gold, "purse");
            Critter actor = holder.EnsureCritter(); actor.Gold = 350; purse.IsGoldPurse = true; purse.GoldQuantity = 350;
            Move(purse, holder); GoldPurses.Detach(purse, holder);
            Assert.IsFalse(holder.GoldPurse); Assert.AreEqual(0, actor.Gold);
        }

        [Test]
        public void ReplacingPurseWhileOldObjectStillLivesKeepsSavedMarkerAndAvoidsDoubleCounting()
        {
            WorldObject holder = Body(ObjectType.Npc, "actor"), old = Body(ObjectType.Gold, "old");
            Critter actor = holder.EnsureCritter();
            actor.Gold = 150;
            old.IsGoldPurse = true;
            old.GoldQuantity = 150;
            Move(old, holder);

            WorldObject savedPurse = Body(ObjectType.Gold, "saved-purse");
            savedPurse.PrototypeNumber = GoldPurses.GoldPrototype;
            savedPurse.IsGoldPurse = true;
            savedPurse.GoldQuantity = 417;
            ItemRecord record = ItemSaveMapper.Capture(savedPurse);

            // ClearInventory must detach before scheduling destruction. Keep the old object alive
            // here to model Unity's deferred Destroy, which otherwise rejects the replacement binding.
            GoldPurses.Detach(old, holder);
            holder.Inventory.Clear();
            WorldObject replacement = Body(ObjectType.Gold, "replacement");
            ItemSaveMapper.Apply(record, replacement);
            Move(replacement, holder);
            actor.Gold = 417; // follower overlay reapplies its scalar after inventory reconstruction
            Assert.IsTrue(old);
            Assert.IsTrue(replacement.IsGoldPurse);
            Assert.AreSame(replacement, holder.GoldPurse);
            Assert.AreEqual(417, GoldPurses.Ensure(actor, null, Move, item => false).GoldQuantity);
            Assert.AreEqual(417, actor.Gold);
            Assert.AreEqual("saved-purse", replacement.Oid);
        }

        [Test]
        public void InsertCallbackDestroyingDestinationDoesNotDebitSource()
        {
            WorldObject source = Body(ObjectType.Gold, "victim"), destination = Body(ObjectType.Gold, "thief");
            source.GoldQuantity = 200;
            Assert.IsFalse(GoldPurses.Transfer(source, destination, 100, item => destination.ObjectFlags |= 1, item => true));
            Assert.AreEqual(200, source.GoldQuantity);
        }

        [Test]
        public void ItemSaveKeepsToolChargesAndRepairDurability()
        {
            WorldObject source = Body(ObjectType.Generic, "kit"), loaded = Body(ObjectType.Generic, "loaded");
            source.GenericFlags = 10; source.GenericUsageBonus = 27; source.GenericUsageCountRemaining = 3;
            source.HpPoints = 50; source.HpAdjustment = -7; source.HpDamage = 9;
            ItemSaveMapper.Apply(ItemSaveMapper.Capture(source), loaded);
            Assert.AreEqual(10, loaded.GenericFlags); Assert.AreEqual(27, loaded.GenericUsageBonus);
            Assert.AreEqual(3, loaded.GenericUsageCountRemaining); Assert.AreEqual(50, loaded.HpPoints);
            Assert.AreEqual(-7, loaded.HpAdjustment); Assert.AreEqual(9, loaded.HpDamage);
        }
    }
}
