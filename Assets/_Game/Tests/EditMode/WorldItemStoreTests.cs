using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WorldItemStoreTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private WorldObject Item(string oid = null)
        {
            var go = new GameObject("world item persistence");
            go.SetActive(false);
            _objects.Add(go);
            WorldObject item = go.AddComponent<WorldObject>();
            item.Type = ObjectType.Weapon;
            item.Oid = oid;
            item.PrototypeNumber = 12345;
            item.DisplayName = "modified blade";
            item.SpellMana = 0;
            item.ManaStore = 7;
            item.ManaRechargeDebt = 9;
            item.ManaRechargeElapsed = 12.5f;
            item.ItemFlags = 0x80;
            item.HpDamage = 3;
            item.ArmorResist = new[] { 11, 22, 33, 44, 55 };
            item.WeaponData = new WeaponFields { BonusToHit = 6 };
            item.WeaponData.DamageMin[0] = 4;
            item.WeaponData.DamageMax[0] = 10;
            item.SetScriptNumber(Sap.Use, 777);
            item.ScriptSlot((int)Sap.Use).Flags = 3;
            item.ScriptSlot((int)Sap.Use).Counters = 0x01020304;
            return item;
        }

        private static WorldSaveData Snapshot(WorldItemStore store)
        {
            var world = new WorldSaveData();
            store.WriteTo(world);
            return world.Clone(); // the store shares its records with the model it writes to
        }

        private static WorldSaveData Json(WorldSaveData world)
            => JsonConvert.DeserializeObject<WorldSaveData>(JsonConvert.SerializeObject(world));

        private static WorldItemStore Reload(WorldItemStore store)
        {
            var loaded = new WorldItemStore();
            loaded.LoadFrom(Json(Snapshot(store)));
            return loaded;
        }

        private WorldObject Restore(WorldItemRecord record, WorldObject parent, Vector2Int tile,
            Dictionary<string, WorldObject> live)
        {
            WorldObject item = Item(record.Oid);
            ItemSaveMapper.Apply(record.Item, item);
            item.ParentOid = parent ? parent.Oid : null;
            item.Tile = tile;
            if (parent) parent.EnsureInventory().Add(item);
            live[item.Oid] = item;
            return item;
        }

        [Test]
        public void RestoreIndexFollowsMovesAndSkipsAbsentDestinations()
        {
            var store = new WorldItemStore();
            var item = Item("gear");
            store.Capture(item, "a", "missing", Vector2Int.zero, false);
            store.Capture(item, "b", null, new Vector2Int(-65, 0), false);
            int lookups = 0;
            WorldObject Find(string id) { lookups++; return null; }
            WorldObject Create(WorldItemRecord record, WorldObject parent, Vector2Int tile) => item;
            Assert.AreEqual(0, store.RestoreAvailable("a", Vector2Int.zero, Find, s => true, Create));
            Assert.AreEqual(0, store.RestoreAvailable("b", Vector2Int.zero, Find, s => false, Create));
            Assert.AreEqual(0, lookups);
            Assert.AreEqual(1, store.RestoreAvailable("b", new Vector2Int(-64, 0), Find, s => s.x == -1, Create));
            store.MarkRemoved(item);
            Assert.AreEqual(0, store.RestoreAvailable("b", Vector2Int.zero, Find, s => true, Create));
        }

        [Test]
        public void RestoreAvailable_WaitsForSectorCreatesOnceAndRecreatesAfterUnloadAndJsonReload()
        {
            var store = new WorldItemStore();
            WorldObject original = Item("ITEM:dropped");
            store.Capture(original, "map-a", null, new Vector2Int(1001, -999), carried: false);
            Object.DestroyImmediate(original.gameObject);
            var live = new Dictionary<string, WorldObject>();
            var sectors = new HashSet<Vector2Int>();
            Vector2Int origin = new Vector2Int(960, -1024);
            int creations = 0;
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject found) ? found : null;
            WorldObject Create(WorldItemRecord record, WorldObject parent, Vector2Int tile)
            {
                creations++;
                Assert.IsFalse(parent);
                return Restore(record, parent, tile, live);
            }

            Assert.AreEqual(0, store.RestoreAvailable("map-a", origin, Find, sectors.Contains, Create));
            Assert.AreEqual(0, creations);
            Assert.AreEqual(1, store.ForMap("map-a").Count);
            sectors.Add(Vector2Int.zero);
            Assert.AreEqual(1, store.RestoreAvailable("map-a", origin, Find, sectors.Contains, Create));
            Assert.AreEqual(new Vector2Int(41, 25), live["ITEM:dropped"].Tile);
            Assert.AreEqual(0, store.RestoreAvailable("map-a", origin, Find, sectors.Contains, Create));
            Assert.AreEqual(1, creations);

            Object.DestroyImmediate(live["ITEM:dropped"].gameObject);
            live.Clear(); // the streamed sector, its views and OID entries have been removed
            store = Reload(store);
            origin = new Vector2Int(896, -1024);
            sectors.Clear();
            sectors.Add(new Vector2Int(1, 0));
            Assert.AreEqual(1, store.RestoreAvailable("map-a", origin, Find, sectors.Contains, Create));
            Assert.AreEqual(new Vector2Int(105, 25), live["ITEM:dropped"].Tile);
            Assert.AreEqual(2, creations);
            Assert.AreEqual(1, Snapshot(store).WorldItems.Count);
        }

        [Test]
        public void RestoreAvailable_DefersMissingHolderAcrossSaveThenAttachesExactlyOnce()
        {
            var store = new WorldItemStore();
            WorldObject original = Item("ITEM:deposit");
            store.Capture(original, "map-b", "CHEST:not-streamed", new Vector2Int(900, 800), carried: false);
            var live = new Dictionary<string, WorldObject>();
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject found) ? found : null;
            int creations = 0;
            WorldObject Create(WorldItemRecord record, WorldObject parent, Vector2Int tile)
            {
                creations++;
                return Restore(record, parent, tile, live);
            }
            Assert.AreEqual(0, store.RestoreAvailable("map-b", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreEqual(0, creations);
            store = Reload(store);
            WorldObject chest = Item("CHEST:not-streamed");
            chest.Type = ObjectType.Container;
            live[chest.Oid] = chest;
            Assert.AreEqual(1, store.RestoreAvailable("map-b", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreEqual(1, chest.Inventory.Count);
            Assert.AreSame(live["ITEM:deposit"], chest.Inventory[0]);
            Assert.AreEqual(chest.Oid, chest.Inventory[0].ParentOid);
            Assert.AreEqual(0, store.RestoreAvailable("map-b", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreEqual(1, creations);
            Assert.AreEqual(1, chest.Inventory.Count);
        }

        [Test]
        public void RestoreAvailable_ResolvesNestedHolderDependenciesWithinOnePassSequence()
        {
            var saved = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = "ITEM:bag", Map = "map-a", GlobalX = 2, GlobalY = 3,
                        Item = new ItemRecord { Oid = "ITEM:bag", Proto = 1 } },
                    new WorldItemRecord { Oid = "ITEM:inner", Map = "map-a", ParentOid = "ITEM:bag",
                        Item = new ItemRecord { Oid = "ITEM:inner", Proto = 2 } },
                    new WorldItemRecord { Oid = "ITEM:deepest", Map = "map-a", ParentOid = "ITEM:inner",
                        Item = new ItemRecord { Oid = "ITEM:deepest", Proto = 3 } },
                },
            };
            var store = new WorldItemStore();
            store.LoadFrom(Json(saved));
            var live = new Dictionary<string, WorldObject>();
            var creations = new Dictionary<string, int>();
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject found) ? found : null;
            WorldObject Create(WorldItemRecord record, WorldObject parent, Vector2Int tile)
            {
                creations.TryGetValue(record.Oid, out int count);
                creations[record.Oid] = count + 1;
                return Restore(record, parent, tile, live);
            }
            Assert.AreEqual(3, store.RestoreAvailable("map-a", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreSame(live["ITEM:inner"], live["ITEM:bag"].Inventory[0]);
            Assert.AreSame(live["ITEM:deepest"], live["ITEM:inner"].Inventory[0]);
            foreach (int count in creations.Values) Assert.AreEqual(1, count);
            Assert.AreEqual(0, store.RestoreAvailable("map-a", Vector2Int.zero, Find, sector => true, Create));
        }

        [Test]
        public void RestoreAvailable_PreservesFailedFactoriesAndCarriedItemsAwaitingTheirOwner()
        {
            var store = new WorldItemStore();
            WorldObject original = Item("ITEM:carried");
            store.Capture(original, "old-map", "FOLLOWER:one", Vector2Int.zero, carried: true);
            var live = new Dictionary<string, WorldObject>();
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject found) ? found : null;
            int attempts = 0;
            WorldObject Fail(WorldItemRecord record, WorldObject parent, Vector2Int tile)
            {
                attempts++;
                return null;
            }
            Assert.AreEqual(0, store.RestoreAvailable("new-map", Vector2Int.zero, Find, sector => false, Fail));
            Assert.AreEqual(0, attempts); // absent carried holder does not fall back to the ground
            WorldObject follower = Item("FOLLOWER:one");
            follower.Type = ObjectType.Npc;
            live[follower.Oid] = follower;
            Assert.AreEqual(0, store.RestoreAvailable("new-map", Vector2Int.zero, Find, sector => false, Fail));
            Assert.AreEqual(1, attempts);
            store = Reload(store);
            Assert.IsTrue(store.Owns(original.Oid));
            Assert.AreEqual(1, store.RestoreAvailable("new-map", Vector2Int.zero, Find, sector => false,
                (record, parent, tile) => Restore(record, parent, tile, live)));
            Assert.AreEqual(1, follower.Inventory.Count);
            Assert.AreEqual("ITEM:carried", follower.Inventory[0].Oid);
            Assert.AreEqual(1, Snapshot(store).WorldItems.Count);
        }

        [Test]
        public void GeneratedDeposit_RestoresCompleteInstanceAfterObjectsAndSectorAreGone()
        {
            var store = new WorldItemStore();
            WorldObject item = Item();
            store.Capture(item, "map-a", "CHEST:A", new Vector2Int(4137, -2071), carried: false);
            string oid = item.Oid;
            Assert.IsNotEmpty(oid);
            Object.DestroyImmediate(item.gameObject); // no live source or authored baseline remains

            store = Reload(store);
            WorldItemRecord deposited = store.ForMap("map-a")[0];
            Assert.AreEqual(oid, deposited.Oid);
            Assert.AreEqual("CHEST:A", deposited.ParentOid);
            Assert.AreEqual(4137, deposited.GlobalX);
            Assert.AreEqual(-2071, deposited.GlobalY);
            Assert.IsFalse(deposited.Carried);
            WorldObject restored = Item("prototype-default");
            restored.SpellMana = 99;
            restored.ManaStore = 0;
            restored.WeaponData.DamageMax[0] = 1;
            restored.SetScriptNumber(Sap.Use, 888);
            ItemSaveMapper.Apply(deposited.Item, restored);
            Assert.AreEqual(oid, restored.Oid);
            Assert.AreEqual(0, restored.SpellMana); // spent charges override the prototype, not just positive values
            Assert.AreEqual(7, restored.ManaStore);
            Assert.AreEqual(9, restored.ManaRechargeDebt);
            Assert.AreEqual(12.5f, restored.ManaRechargeElapsed);
            Assert.AreEqual(3, restored.HpDamage);
            Assert.AreEqual(10, restored.WeaponData.DamageMax[0]);
            Assert.AreEqual(777, restored.ScriptNumber(Sap.Use));
            Assert.AreEqual(0x01020304u, restored.ScriptSlot((int)Sap.Use).Counters);
        }

        [Test]
        public void AuthoredItemRelocation_SuppressesOriginalMapAndRestoresOnlyDestination()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("MOB:authored-on-map-a");
            store.Capture(item, "map-a", null, new Vector2Int(1, 2), carried: false);
            store.Capture(item, "map-b", "CHEST:B", new Vector2Int(900, 901), carried: false);
            store = Reload(store);

            Assert.IsTrue(store.Owns(item.Oid), "Authored materialization must consult global ownership even on the source map.");
            Assert.IsEmpty(store.ForMap("map-a"));
            Assert.IsEmpty(store.ForMap("map-c"));
            List<WorldItemRecord> destination = store.ForMap("map-b");
            Assert.AreEqual(1, destination.Count);
            Assert.AreEqual(item.Oid, destination[0].Oid);
            Assert.AreEqual("CHEST:B", destination[0].ParentOid);
            Assert.AreEqual(900, destination[0].GlobalX);
            Assert.AreEqual(1, Snapshot(store).WorldItems.Count);
        }

        [Test]
        public void UnresolvedHolderAndUnloadedMapRecords_SurviveRepeatedUnrelatedSaves()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:waiting-for-holder");
            store.Capture(item, "map-not-loaded", "HOLDER:not-loaded", new Vector2Int(-400, 700), carried: false);
            Object.DestroyImmediate(item.gameObject);
            for (int save = 0; save < 3; save++)
            {
                Assert.IsEmpty(store.ForMap("current-map"));
                // Querying a record does not consume it, including a failed holder lookup by the caller.
                Assert.AreEqual(1, store.ForMap("map-not-loaded").Count);
                store = Reload(store);
            }
            WorldItemRecord unresolved = store.ForMap("map-not-loaded")[0];
            Assert.AreEqual("HOLDER:not-loaded", unresolved.ParentOid);
            Assert.AreEqual("ITEM:waiting-for-holder", unresolved.Oid);
            Assert.AreEqual(-400, unresolved.GlobalX);
            Assert.AreEqual(700, unresolved.GlobalY);
        }

        [Test]
        public void TransferBetweenContainersPlayerAndFollower_KeepsOneCanonicalIdentity()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("MOB:one-item");
            store.Capture(item, "map-a", "CHEST:A", new Vector2Int(10, 10), carried: false);
            store.Capture(item, "map-b", "CHEST:B", new Vector2Int(20, 20), carried: false);
            store.Capture(item, "map-b", "PLAYER", new Vector2Int(21, 20), carried: true);
            store = Reload(store);
            WorldItemRecord playerItem = store.ForMap("different-map")[0];
            Assert.IsTrue(playerItem.Carried);
            Assert.IsNull(playerItem.Map);
            Assert.AreEqual("PLAYER", playerItem.ParentOid);
            store.Capture(item, "map-c", "FOLLOWER:virgil", new Vector2Int(30, 30), carried: true);
            store = Reload(store);
            WorldSaveData saved = Snapshot(store);
            Assert.AreEqual(1, saved.WorldItems.Count);
            Assert.AreEqual("MOB:one-item", saved.WorldItems[0].Oid);
            Assert.AreEqual("FOLLOWER:virgil", saved.WorldItems[0].ParentOid);
            store.Capture(item, "map-c", null, new Vector2Int(31, 32), carried: false);
            store = Reload(store);
            Assert.IsEmpty(store.ForMap("map-a"));
            Assert.IsEmpty(store.ForMap("map-b"));
            Assert.AreEqual(1, store.ForMap("map-c").Count);
            Assert.IsFalse(store.ForMap("map-c")[0].Carried);
            Assert.IsNull(store.ForMap("map-c")[0].ParentOid);
        }

        [Test]
        public void ConsumedGeneratedItem_KeepsTombstoneWithoutAnAuthoredBaseline()
        {
            var store = new WorldItemStore();
            WorldObject item = Item();
            store.MarkRemoved(item); // consuming before the first world snapshot is supported
            string oid = item.Oid;
            Assert.IsNotEmpty(oid);
            Object.DestroyImmediate(item.gameObject);
            store = Reload(store);
            Assert.IsTrue(store.Owns(oid));
            Assert.IsEmpty(store.ForMap("any-map"));
            WorldSaveData saved = Snapshot(store);
            Assert.IsEmpty(saved.Maps);
            Assert.AreEqual(1, saved.WorldItems.Count);
            Assert.AreEqual(oid, saved.WorldItems[0].Oid);
            Assert.IsTrue(saved.WorldItems[0].Removed);
            Assert.IsNull(saved.WorldItems[0].Item);
        }

        [Test]
        public void DeferredDestructionAndStaleSectorFlush_CannotResurrectConsumedIdentity()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:consumed-before-frame-end");
            store.Capture(item, "map-a", "CHEST:A", Vector2Int.zero, carried: false);
            store.MarkRemoved(item);
            // Unity destruction can be deferred until the end of the frame; the live object is still visible to a flush.
            store.Capture(item, "map-a", "CHEST:A", Vector2Int.zero, carried: false);
            store = Reload(store);
            store.Capture(item, "map-b", "PLAYER", Vector2Int.one, carried: true);
            Assert.IsTrue(store.Owns(item.Oid));
            Assert.IsEmpty(store.ForMap("map-a"));
            Assert.IsEmpty(store.ForMap("map-b"));
            Assert.AreEqual(1, Snapshot(store).WorldItems.Count);
            Assert.IsTrue(Snapshot(store).WorldItems[0].Removed);
        }

        [Test]
        public void InventoryRestoreAdmission_RequiresCurrentCanonicalOwnerAndRejectsTombstones()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:transferred");
            Assert.IsTrue(store.CanRestoreInventoryItem("legacy-unrecorded", "PLAYER"));
            store.Capture(item, "map-a", "PLAYER", Vector2Int.zero, carried: true);
            Assert.IsTrue(store.CanRestoreInventoryItem(item.Oid, "PLAYER"));
            Assert.IsFalse(store.CanRestoreInventoryItem(item.Oid, "FOLLOWER:one"));
            store.Capture(item, "map-b", "FOLLOWER:one", Vector2Int.one, carried: true);
            store = Reload(store);
            Assert.IsFalse(store.CanRestoreInventoryItem(item.Oid, "PLAYER"));
            Assert.IsTrue(store.CanRestoreInventoryItem(item.Oid, "FOLLOWER:one"));
            store.Capture(item, "map-b", "CHEST:B", Vector2Int.one, carried: false);
            Assert.IsFalse(store.CanRestoreInventoryItem(item.Oid, "FOLLOWER:one"));
            Assert.IsTrue(store.CanRestoreInventoryItem(item.Oid, "CHEST:B"));
            store.MarkRemoved(item);
            Assert.IsFalse(store.CanRestoreInventoryItem(item.Oid, "CHEST:B"));
            Assert.IsFalse(store.CanRestoreInventoryItem(item.Oid, "PLAYER"));
        }

        [Test]
        public void CaptureLoadQueryAndSaveSnapshots_IsolateNestedMutableItemState()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:isolated");
            store.Capture(item, "map-a", null, Vector2Int.zero, carried: false);
            item.ArmorResist[0] = 90;
            item.WeaponData.DamageMin[0] = 90;
            item.ScriptSlot((int)Sap.Use).Counters = 90;
            WorldSaveData saved = Snapshot(store);
            var loaded = new WorldItemStore();
            loaded.LoadFrom(saved);
            saved.WorldItems[0].Item.ArmorResist[0] = 80;
            saved.WorldItems[0].Item.WeaponData.DamageMin[0] = 80;
            saved.WorldItems[0].Item.ScriptNumbers[(int)Sap.Use] = 80;
            WorldItemRecord exposed = loaded.ForMap("map-a")[0];
            exposed.ParentOid = "wrong-owner";
            exposed.Item.ArmorResist[0] = 70;
            exposed.Item.WeaponData.DamageMax[0] = 70;
            exposed.Item.ScriptSlots[(int)Sap.Use] = 70;
            WorldSaveData written = Snapshot(loaded);
            WorldSaveData cloned = written.Clone();
            cloned.WorldItems[0].Item.ArmorResist[0] = 60;
            cloned.WorldItems[0].Item.WeaponData.DamageMin[0] = 60;
            cloned.WorldItems[0].Item.ScriptSlots[(int)Sap.Use] = 60;
            Assert.AreEqual(11, written.WorldItems[0].Item.ArmorResist[0]);
            written.WorldItems[0].Item.WeaponData.DamageMin[0] = 50;

            WorldItemRecord current = loaded.ForMap("map-a")[0];
            Assert.IsNull(current.ParentOid);
            Assert.AreEqual(11, current.Item.ArmorResist[0]);
            Assert.AreEqual(4, current.Item.WeaponData.DamageMin[0]);
            Assert.AreEqual(10, current.Item.WeaponData.DamageMax[0]);
            Assert.AreEqual(777, current.Item.ScriptNumbers[(int)Sap.Use]);
            Assert.AreEqual(3L | ((long)0x01020304 << 32), current.Item.ScriptSlots[(int)Sap.Use]);
        }

        [Test]
        public void LegacyPlayerAndFollowerInventory_SeedGlobalOwnershipAcrossMaps()
        {
            var legacy = new WorldSaveData();
            legacy.PlayerItems.Add(new ItemRecord { Oid = "MOB:pc-item", Proto = 1, SpellMana = 0 });
            legacy.Followers.Add(new FollowerRecord
            {
                Oid = "FOLLOWER:one",
                Items = new List<ItemRecord> { new ItemRecord { Oid = "MOB:follower-item", Proto = 2 } },
            });
            Assert.IsNull(legacy.WorldItems);
            var store = new WorldItemStore();
            store.LoadFrom(Json(legacy));
            Assert.IsTrue(store.Owns("MOB:pc-item"));
            Assert.IsTrue(store.Owns("MOB:follower-item"));
            List<WorldItemRecord> carried = store.ForMap("their-unloaded-source-map");
            Assert.AreEqual(2, carried.Count);
            Assert.AreEqual("PLAYER", carried.Find(record => record.Oid == "MOB:pc-item").ParentOid);
            Assert.AreEqual("FOLLOWER:one", carried.Find(record => record.Oid == "MOB:follower-item").ParentOid);
            Assert.IsTrue(carried.TrueForAll(record => record.Carried));
            Assert.AreEqual(2, Snapshot(Reload(store)).WorldItems.Count);
        }

        [Test]
        public void AWriterSnapshotKeepsItsMomentWhileTheStoreGoesOn()
        {
            var store = new WorldItemStore();
            WorldObject blade = Item("ITEM:blade");
            WorldObject thrown = Item("ITEM:thrown");
            thrown.PendingThrow = new ThrownItemRecord { Sample = 4 };
            store.Capture(blade, "map-a", "CHEST", Vector2Int.zero, carried: false);
            store.Capture(thrown, "map-a", null, Vector2Int.zero, carried: false);
            var world = new WorldSaveData();
            store.WriteTo(world);
            WorldSaveData snapshot = world.Snapshot();

            blade.HpDamage = 9;
            blade.ArmorResist[0] = 99;
            thrown.PendingThrow.Sample = 12; // a flight advances in place
            store.Capture(blade, "map-a", "CHEST", Vector2Int.zero, carried: false);
            store.MarkRemoved(thrown);
            store.WriteTo(world);

            Assert.AreEqual(2, snapshot.WorldItems.Count);
            Assert.AreEqual(3, snapshot.WorldItems[0].Item.HpDamage);
            Assert.AreEqual(11, snapshot.WorldItems[0].Item.ArmorResist[0]);
            Assert.AreEqual(4, snapshot.WorldItems[1].Item.PendingThrow.Sample);
            Assert.IsFalse(snapshot.WorldItems[1].Removed);
            Assert.AreEqual(9, world.WorldItems[0].Item.HpDamage);
            Assert.IsTrue(world.WorldItems[1].Removed);
        }

        [Test]
        public void AnUnchangedItemKeepsItsRecordAndEveryChangeMakesANewOne()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:steady");
            item.KeyRingIds = new[] { 4 };
            item.AdditionalItemSpells = new[] { 5 };
            item.ArmorMagicResist = new[] { 1, 2, 3, 4, 5 };
            ItemRecord Captured(Vector2Int tile)
            {
                store.Capture(item, "map-a", null, tile, carried: false);
                return store.Records[item.Oid].Item;
            }
            ItemRecord first = Captured(Vector2Int.zero);
            Assert.AreSame(first, Captured(Vector2Int.zero));
            Assert.AreSame(first, Captured(new Vector2Int(9, 9)), "a move changes the place, not the item");
            Assert.AreEqual(9, store.Records[item.Oid].GlobalX);
            Assert.AreEqual(0, new List<string>(Differences(first, item)).Count);

            item.ScriptSlot((int)Sap.Use).Counters++;
            ItemRecord second = Captured(new Vector2Int(9, 9));
            Assert.AreNotSame(first, second);
            Assert.AreEqual(3 | (0x01020304L << 32), first.ScriptSlots[(int)Sap.Use]);
            item.SetScriptNumber(Sap.Use, 0);
            Assert.IsEmpty(Captured(new Vector2Int(9, 9)).ScriptNumbers);
            Assert.AreSame(store.Records[item.Oid].Item, Captured(new Vector2Int(9, 9)));
        }

        [Test]
        public void AnItemAsPlacedNeedsNoRecordUntilTheFirstOne()
        {
            WorldObject held = Item("MOB:held");
            held.ParentOid = "CHEST";
            WorldItemStore.NotePlacement(held, "map-a", default);
            Assert.IsTrue(WorldItemStore.IsAsPlaced(held, "map-a", "CHEST", Vector2Int.one), "a held item is where its holder is");
            Assert.IsFalse(WorldItemStore.IsAsPlaced(held, "map-a", "OTHER", Vector2Int.one));
            Assert.IsFalse(WorldItemStore.IsAsPlaced(held, "map-b", "CHEST", Vector2Int.one));
            held.HpDamage++;
            Assert.IsFalse(WorldItemStore.IsAsPlaced(held, "map-a", "CHEST", Vector2Int.one));
            held.HpDamage--;

            WorldObject ground = Item("MOB:ground");
            WorldItemStore.NotePlacement(ground, "map-a", Vector2Int.one);
            Assert.IsTrue(WorldItemStore.IsAsPlaced(ground, "map-a", null, Vector2Int.one));
            Assert.IsFalse(WorldItemStore.IsAsPlaced(ground, "map-a", null, Vector2Int.zero));
            Assert.IsFalse(WorldItemStore.IsAsPlaced(ground, "map-a", "CHEST", Vector2Int.one));

            var store = new WorldItemStore();
            store.Capture(held, "map-a", "CHEST", Vector2Int.one, carried: false);
            Assert.IsFalse(WorldItemStore.IsAsPlaced(held, "map-a", "CHEST", Vector2Int.one), "the store has it from now on");
        }

        [Test]
        public void OnlyARecordThatSaysWhatTheMapSaysIsForgotten()
        {
            WorldObject blade = Item("MOB:blade");
            blade.ParentOid = "CHEST";
            WorldItemRecord Recorded(System.Action<WorldItemRecord> change)
            {
                var record = new WorldItemRecord { Oid = blade.Oid, Map = "map-a", ParentOid = "CHEST", GlobalX = 7, Item = ItemSaveMapper.Capture(blade) };
                change(record);
                return record;
            }
            bool IsForgotten(System.Action<WorldItemRecord> change)
            {
                var store = new WorldItemStore();
                store.LoadFrom(Json(new WorldSaveData { WorldItems = new List<WorldItemRecord> { Recorded(change) } }));
                WorldItemStore.NotePlacement(blade, "map-a", default);
                bool forgotten = store.ForgetIfAsPlaced(blade);
                Assert.AreEqual(!forgotten, store.Owns(blade.Oid));
                if (forgotten) Assert.AreEqual(0, store.RestoreAvailable("map-a", Vector2Int.zero, _ => blade, _ => true, (_, _, _) => blade));
                return forgotten;
            }

            Assert.IsTrue(IsForgotten(_ => { }));
            Assert.IsFalse(IsForgotten(record => record.Removed = true));
            Assert.IsFalse(IsForgotten(record => record.Carried = true));
            Assert.IsFalse(IsForgotten(record => record.Map = "map-b"));
            Assert.IsFalse(IsForgotten(record => record.ParentOid = "OTHER"));
            Assert.IsFalse(IsForgotten(record => record.Item.Worth++));
            Assert.IsTrue(IsForgotten(record =>
            {
                record.Item.Worth = null;
                record.Item.PaperDollArtId = null;
                record.Item.WeaponData.CritHitChart = null;
            }), "an older save says nothing of a value it does not know");
        }

        [Test]
        public void ForgettingARecordLeavesTheOrderOfTheOthers()
        {
            var store = new WorldItemStore();
            var made = new List<string>();
            foreach (string name in new[] { "A", "B", "C" }) store.Capture(Item(name), "map-a", null, Vector2Int.zero, carried: false);
            WorldObject first = Item("A");
            WorldItemStore.NotePlacement(first, "map-a", Vector2Int.zero);
            Assert.IsTrue(store.ForgetIfAsPlaced(first));
            store.Capture(Item("D"), "map-a", null, Vector2Int.zero, carried: false);
            store.RestoreAvailable("map-a", Vector2Int.zero, _ => null, _ => true, (record, _, _) =>
            {
                made.Add(record.Oid);
                return first;
            });
            CollectionAssert.AreEqual(new[] { "D", "C", "B" }, made); // a pass goes from the last to the first
        }

        // Names of the fields of a fresh record whose change the comparison does not see.
        private static IEnumerable<string> Differences(ItemRecord record, WorldObject item)
        {
            Assert.IsTrue(ItemSaveMapper.IsCurrent(record, item));
            foreach (FieldInfo field in typeof(ItemRecord).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.FieldType == typeof(ItemWeaponRecord)) continue;
                ItemRecord changed = record.Clone();
                field.SetValue(changed, Other(field.FieldType, field.GetValue(record)));
                if (ItemSaveMapper.IsCurrent(changed, item)) yield return field.Name;
            }
            foreach (FieldInfo field in typeof(ItemWeaponRecord).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                ItemRecord changed = record.Clone();
                field.SetValue(changed.WeaponData, Other(field.FieldType, field.GetValue(record.WeaponData)));
                if (ItemSaveMapper.IsCurrent(changed, item)) yield return "WeaponData." + field.Name;
            }
        }

        private static object Other(System.Type type, object value)
        {
            type = System.Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(string)) return value + "x";
            if (type == typeof(bool)) return !(value as bool? ?? false);
            if (type == typeof(int)) return (value as int? ?? 0) + 1;
            if (type == typeof(uint)) return (value as uint? ?? 0u) + 1u;
            if (type == typeof(long)) return (value as long? ?? 0L) + 1L;
            if (type == typeof(float)) return (value as float? ?? 0f) + 1f;
            if (type == typeof(ThrownItemRecord)) return new ThrownItemRecord();
            if (type == typeof(int[]))
            {
                var values = (int[])((int[])value).Clone();
                values[values.Length - 1]++;
                return values;
            }
            if (type == typeof(Dictionary<int, long>)) return new Dictionary<int, long> { [77] = 1 };
            if (type == typeof(Dictionary<int, int>)) return new Dictionary<int, int> { [(int)Sap.Use] = 78 };
            throw new AssertionException("No other value for " + type);
        }

        [Test]
        public void AnItemCapturedInPlaceIsStillFoundAtItsPlaceAndMovesFromIt()
        {
            var store = new WorldItemStore();
            WorldObject item = Item("ITEM:ground");
            WorldObject chest = Item("CHEST");
            var live = new Dictionary<string, WorldObject> { ["CHEST"] = chest };
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject obj) ? obj : null;
            WorldObject Create(WorldItemRecord record, WorldObject holder, Vector2Int tile) => Restore(record, holder, tile, live);
            var near = new Vector2Int(5, 5);
            store.Capture(item, "map-a", null, near, carried: false);
            store.Capture(item, "map-a", null, near, carried: false);
            Assert.AreEqual(1, Reload(store).RestoreAvailable("map-a", Vector2Int.zero, Find, sector => sector == Vector2Int.zero, Create));

            live.Remove(item.Oid);
            store.Capture(item, "map-a", "CHEST", near, carried: false);
            store.Capture(item, "map-a", "CHEST", near, carried: false);
            Assert.AreEqual(1, store.RestoreAvailable("map-a", Vector2Int.zero, Find, sector => false, Create), "it follows its holder now");
            Assert.AreSame(live[item.Oid], chest.Inventory[0]);
        }

        [Test]
        public void InterruptedTransferRecoversThePayloadAndKeepsTheNewOwner()
        {
            var oldItem = new ItemRecord { Oid = "ITEM:wand", Proto = 123, SpellMana = 0 };
            var save = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    null,
                    new WorldItemRecord { Oid = oldItem.Oid, Carried = true, ParentOid = "FOLLOWER" },
                },
                PlayerItems = new List<ItemRecord> { null, oldItem, oldItem },
                Followers = new List<FollowerRecord> { null, new FollowerRecord { Oid = "FOLLOWER", Items = null } },
            };
            var store = new WorldItemStore();
            store.LoadFrom(Json(save).Clone());
            Assert.IsNull(store.ResolveInventoryRecord(oldItem, "PLAYER"));
            Assert.IsNull(save.WorldItems[1].Item);
            Assert.AreEqual(0, store.ResolveInventoryRecord(oldItem, "FOLLOWER").SpellMana);
            var live = new Dictionary<string, WorldObject> { ["FOLLOWER"] = Item("FOLLOWER") };
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject obj) ? obj : null;
            WorldObject Create(WorldItemRecord record, WorldObject holder, Vector2Int tile) => Restore(record, holder, tile, live);
            Assert.AreEqual(1, store.RestoreAvailable("map-a", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreSame(live[oldItem.Oid], live["FOLLOWER"].Inventory[0]);
            Assert.AreEqual(0, Reload(store).RestoreAvailable("map-a", Vector2Int.zero, Find, sector => true, Create));
        }

        [Test]
        public void ConflictingIdsAndDuplicateRecordsCannotAliasOrResurrectAnItem()
        {
            var payload = new ItemRecord { Oid = "OTHER", Proto = 123 };
            var save = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = "A", Item = payload, ParentOid = "PLAYER", Carried = true },
                    new WorldItemRecord { Oid = "A", ParentOid = "FOLLOWER", Carried = true },
                    new WorldItemRecord { Oid = "B", Removed = true },
                    new WorldItemRecord { Oid = "B", Item = payload, Carried = true },
                    new WorldItemRecord { Item = new ItemRecord { Oid = "C", Proto = 456 }, Carried = true },
                },
            };
            var store = new WorldItemStore();
            store.LoadFrom(save);
            WorldItemStore loaded = Reload(store);
            Assert.AreEqual("OTHER", payload.Oid);
            Assert.IsFalse(loaded.Owns("OTHER"));
            Assert.IsTrue(loaded.IsRemoved("B"));
            Assert.IsTrue(loaded.Owns("C"));
            Assert.AreEqual(3, Snapshot(loaded).WorldItems.Count);
            WorldItemRecord moved = loaded.ForMap("map").Find(record => record.Oid == "A");
            Assert.AreEqual("FOLLOWER", moved.ParentOid);
            Assert.AreEqual("A", moved.Item.Oid);
            Assert.AreEqual(123, moved.Item.Proto);
        }

        [Test]
        public void AnonymousLegacyItemsReceiveSeparateIdentitiesWithoutEditingTheSave()
        {
            var store = new WorldItemStore();
            var legacy = new ItemRecord { Proto = 123, InvLocation = 0 };
            ItemRecord first = store.ResolveInventoryRecord(legacy, "PLAYER");
            ItemRecord second = store.ResolveInventoryRecord(legacy, "FOLLOWER");
            Assert.IsNull(legacy.Oid);
            Assert.IsNotEmpty(first.Oid);
            Assert.AreNotEqual(first.Oid, second.Oid);
        }

        [Test]
        public void CyclicAndIncompleteItemsRemainPendingWhileHealthyItemsLoad()
        {
            var save = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = "A", ParentOid = "B", Map = "map", Item = new ItemRecord { Proto = 1 } },
                    new WorldItemRecord { Oid = "B", ParentOid = "A", Map = "map", Item = new ItemRecord { Proto = 2 } },
                    new WorldItemRecord { Oid = "C", ParentOid = "C", Map = "map", Item = new ItemRecord { Proto = 3 } },
                    new WorldItemRecord { Oid = "D", Map = "map" },
                    new WorldItemRecord { Oid = "OK", Map = "map", Item = new ItemRecord { Proto = 4 } },
                },
            };
            var store = new WorldItemStore();
            store.LoadFrom(save);
            var live = new Dictionary<string, WorldObject>();
            WorldObject Find(string oid) => live.TryGetValue(oid, out WorldObject obj) ? obj : null;
            WorldObject Create(WorldItemRecord record, WorldObject holder, Vector2Int tile) => Restore(record, holder, tile, live);
            Assert.AreEqual(1, store.RestoreAvailable("map", Vector2Int.zero, Find, sector => true, Create));
            Assert.IsTrue(live.ContainsKey("OK"));
            WorldItemStore loaded = Reload(store);
            Assert.AreEqual(0, loaded.RestoreAvailable("map", Vector2Int.zero, Find, sector => true, Create));
            Assert.AreEqual(5, Snapshot(loaded).WorldItems.Count);
        }

        [Test]
        public void CanonicalRecords_WinOverStaleLegacyInventoryIncludingConsumedItems()
        {
            var save = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = "ITEM:consumed", Removed = true },
                    new WorldItemRecord { Oid = "ITEM:deposited", Map = "map-b", ParentOid = "CHEST:B",
                        Item = new ItemRecord { Oid = "ITEM:deposited", Proto = 5 } },
                },
            };
            save.PlayerItems.Add(new ItemRecord { Oid = "ITEM:consumed", Proto = 1 });
            save.Followers.Add(new FollowerRecord
            {
                Oid = "FOLLOWER:old-owner",
                Items = new List<ItemRecord> { new ItemRecord { Oid = "ITEM:deposited", Proto = 2 } },
            });
            var store = new WorldItemStore();
            store.LoadFrom(Json(save));
            Assert.IsTrue(store.Owns("ITEM:consumed"));
            Assert.IsEmpty(store.ForMap("map-a"));
            List<WorldItemRecord> onMap = store.ForMap("map-b");
            Assert.AreEqual(1, onMap.Count);
            Assert.AreEqual("CHEST:B", onMap[0].ParentOid);
            Assert.AreEqual(5, onMap[0].Item.Proto);
            Assert.IsFalse(onMap[0].Carried);
        }
    }
}
