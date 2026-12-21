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
    public sealed class WorldItemIntegrationTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _demo;
        private WorldState _state;
        private WorldDeltas _deltas;
        private WorldItemStore _items;
        private Dictionary<Vector2Int, SectorHandle> _sectors;
        private WorldObject _player;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("world item integration");
            _root.SetActive(false); // Keep Awake from mounting the licensed game installation.
            _demo = _root.AddComponent<ArcanumSectorDemo>();
            _state = new WorldState();
            SetField("_worldState", _state);
            SetField("_mapFolder", "map-a");
            _deltas = Field<WorldDeltas>("_worldDeltas");
            _deltas.RenderOrigin = new Vector2Int(4096, -2048);
            _items = Field<WorldItemStore>("_worldItems");
            _sectors = Field<Dictionary<Vector2Int, SectorHandle>>("_sectors");
            _player = Body("PLAYER", ObjectType.Pc, new Vector2Int(6, 7));
            SetField("_playerObject", _player);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) Object.DestroyImmediate(_root);
        }

        private T Field<T>(string name)
            => (T)typeof(ArcanumSectorDemo).GetField(name, PrivateInstance).GetValue(_demo);

        private void SetField(string name, object value)
            => typeof(ArcanumSectorDemo).GetField(name, PrivateInstance).SetValue(_demo, value);

        private void Flush(WorldObject holder)
            => typeof(ArcanumSectorDemo).GetMethod("FlushWithInventory", PrivateInstance)
                .Invoke(_demo, new object[] { holder });

        private WorldObject Body(string oid, ObjectType type, Vector2Int tile, Transform parent = null)
        {
            var go = new GameObject(oid ?? "generated item");
            go.transform.SetParent(parent ? parent : _root.transform, false);
            go.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, 100f);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = type;
            body.Tile = tile;
            body.PrototypeNumber = 12345;
            body.View = go.AddComponent<SpriteRenderer>();
            _state.RegisterByOid(body);
            return body;
        }

        private SectorHandle Sector(Vector2Int sector)
        {
            var handle = new SectorHandle { Sector = sector, Root = new GameObject("sector " + sector) };
            handle.Root.transform.SetParent(_root.transform, false);
            _sectors.Add(sector, handle);
            _state.MarkSectorLoaded(sector);
            return handle;
        }

        private WorldObject GroundItem(string oid, Vector2Int tile, SectorHandle sector)
        {
            WorldObject item = Body(oid, ObjectType.Weapon, tile, sector.Root.transform);
            _state.Register(item);
            sector.Objects.Add(item);
            return item;
        }

        private WorldSaveData Snapshot()
        {
            var saved = new WorldSaveData();
            _items.WriteTo(saved);
            _deltas.WriteTo(saved);
            return JsonConvert.DeserializeObject<WorldSaveData>(JsonConvert.SerializeObject(saved));
        }

        private static WorldItemRecord Record(WorldSaveData saved, string oid)
        {
            List<WorldItemRecord> matches = saved.WorldItems.FindAll(item => item.Oid == oid);
            Assert.AreEqual(1, matches.Count, "Each instance must have exactly one canonical location: " + oid);
            return matches[0];
        }

        [Test]
        public void NotifyItemMoved_RemovesAuthoredItemFromEverySectorAndSurvivesOldSectorDestruction()
        {
            SectorHandle original = Sector(Vector2Int.zero);
            SectorHandle stale = Sector(Vector2Int.right);
            WorldObject item = GroundItem("MOB:authored-blade", new Vector2Int(3, 4), original);
            Assert.IsTrue(_deltas.OnMaterialized(item, "map-a"));
            original.Objects.Add(item); // Stale stream bookkeeping must not retain any reference.
            stale.Objects.Add(item);

            _demo.NotifyItemMoved(item, _player);

            Assert.IsEmpty(original.Objects);
            Assert.IsEmpty(stale.Objects);
            CollectionAssert.DoesNotContain(_state.Objects, item);
            Assert.IsNull(_state.ObjectsAt(new Vector2Int(3, 4)));
            Assert.AreSame(item, _state.ByOid("MOB:authored-blade"));
            CollectionAssert.AreEqual(new[] { item }, _player.Inventory);
            Assert.AreEqual(_player.Oid, item.ParentOid);
            Assert.AreNotEqual(0u, item.ObjectFlags & 0x1000u);
            Assert.AreSame(_player.transform, item.transform.parent);
            Assert.IsFalse(item.gameObject.activeSelf);
            Assert.IsFalse(item.View.enabled);

            Flush(_player);
            WorldSaveData saved = Snapshot();
            WorldItemRecord record = Record(saved, item.Oid);
            Assert.IsTrue(record.Carried);
            Assert.IsNull(record.Map);
            Assert.AreEqual(_player.Oid, record.ParentOid);
            Assert.AreEqual(_player.Oid, saved.Maps["map-a"][item.Oid].ParentOid);
            Object.DestroyImmediate(original.Root);
            Object.DestroyImmediate(stale.Root);
            Assert.IsTrue(item);
            Assert.AreSame(item, _state.ByOid(record.Oid));
        }

        [Test]
        public void NotifyItemMoved_TransfersBetweenHoldersWithoutDuplicateInventoryOrChangedIdentity()
        {
            SectorHandle sector = Sector(Vector2Int.zero);
            WorldObject first = Body("CHEST:A", ObjectType.Container, new Vector2Int(2, 3), sector.Root.transform);
            WorldObject second = Body("CHEST:B", ObjectType.Container, new Vector2Int(10, 11), sector.Root.transform);
            WorldObject item = GroundItem("MOB:transfer", new Vector2Int(4, 5), sector);
            _demo.NotifyItemMoved(item, first);
            item.SpellMana = 0;
            item.ManaStore = 9;
            item.InvLocation = 203;

            _demo.NotifyItemMoved(item, second);
            _demo.NotifyItemMoved(item, second);

            Assert.IsEmpty(first.Inventory);
            CollectionAssert.AreEqual(new[] { item }, second.Inventory);
            Assert.AreSame(second.transform, item.transform.parent);
            Assert.AreEqual(second.Oid, item.ParentOid);
            Assert.AreEqual("MOB:transfer", item.Oid);
            Assert.AreSame(item, _state.ByOid(item.Oid));
            CollectionAssert.DoesNotContain(_state.Objects, item);
            Assert.IsEmpty(sector.Objects);
            WorldItemRecord record = Record(Snapshot(), item.Oid);
            Assert.IsFalse(record.Carried);
            Assert.AreEqual("map-a", record.Map);
            Assert.AreEqual(second.Oid, record.ParentOid);
            Assert.AreEqual(4106, record.GlobalX);
            Assert.AreEqual(-2037, record.GlobalY);
            Assert.AreEqual(0, record.Item.SpellMana);
            Assert.AreEqual(9, record.Item.ManaStore);
            Assert.AreEqual(203, record.Item.InvLocation);
        }

        [Test]
        public void NotifyItemDropped_ThenMovedAcrossSectorsAndPickedUpKeepsOneObjectAndTileIndex()
        {
            SectorHandle first = Sector(Vector2Int.zero);
            SectorHandle second = Sector(Vector2Int.right);
            WorldObject item = Body("ITEM:generated", ObjectType.Weapon, Vector2Int.zero);
            _demo.NotifyItemMoved(item, _player);
            item.InvLocation = 22;
            Vector2Int firstTile = new Vector2Int(8, 9);
            Vector2Int secondTile = new Vector2Int(WorldState.SectorSize + 4, 5);

            _demo.NotifyItemDropped(item, firstTile);

            Assert.IsEmpty(_player.Inventory);
            Assert.IsNull(item.ParentOid);
            Assert.AreEqual(0u, item.ObjectFlags & 0x1000u);
            Assert.AreEqual(-1, item.InvLocation);
            Assert.AreSame(first.Root.transform, item.transform.parent);
            Assert.IsTrue(item.gameObject.activeSelf);
            Assert.IsTrue(item.View.enabled);
            CollectionAssert.AreEqual(new[] { item }, _state.ObjectsAt(firstTile));
            CollectionAssert.AreEqual(new[] { item }, first.Objects);

            _demo.NotifyItemDropped(item, secondTile);
            _demo.NotifyItemDropped(item, secondTile);

            Assert.IsNull(_state.ObjectsAt(firstTile));
            Assert.IsEmpty(first.Objects);
            CollectionAssert.AreEqual(new[] { item }, _state.ObjectsAt(secondTile));
            CollectionAssert.AreEqual(new[] { item }, _state.Objects);
            CollectionAssert.AreEqual(new[] { item }, second.Objects);
            Assert.AreSame(second.Root.transform, item.transform.parent);
            Assert.AreEqual(IsoProjection.TileToWorld(secondTile.x, secondTile.y, 100f), item.transform.localPosition);
            WorldItemRecord ground = Record(Snapshot(), item.Oid);
            Assert.IsFalse(ground.Carried);
            Assert.IsNull(ground.ParentOid);
            Assert.AreEqual("map-a", ground.Map);
            Assert.AreEqual(secondTile.x + _deltas.RenderOrigin.x, ground.GlobalX);
            Assert.AreEqual(secondTile.y + _deltas.RenderOrigin.y, ground.GlobalY);

            _demo.NotifyItemMoved(item, _player);

            Assert.IsEmpty(second.Objects);
            Assert.IsEmpty(_state.Objects);
            Assert.IsNull(_state.ObjectsAt(secondTile));
            Assert.AreSame(item, _state.ByOid("ITEM:generated"));
            CollectionAssert.AreEqual(new[] { item }, _player.Inventory);
            Assert.IsTrue(Record(Snapshot(), item.Oid).Carried);
        }

        [Test]
        public void NotifyItemDropped_RecapturesNestedInventoryAsMapOwnedAfterPartyTransfer()
        {
            SectorHandle sector = Sector(Vector2Int.zero);
            WorldObject bag = Body("ITEM:bag", ObjectType.Generic, Vector2Int.zero);
            WorldObject child = Body("ITEM:contents", ObjectType.Scroll, Vector2Int.zero);
            _demo.NotifyItemMoved(child, bag);
            _demo.NotifyItemMoved(bag, _player);
            Assert.IsTrue(Record(Snapshot(), child.Oid).Carried);
            child.SpellMana = 0;

            _demo.NotifyItemDropped(bag, new Vector2Int(4, 5));

            WorldSaveData saved = Snapshot();
            WorldItemRecord contents = Record(saved, child.Oid);
            Assert.IsFalse(contents.Carried);
            Assert.AreEqual("map-a", contents.Map);
            Assert.AreEqual(bag.Oid, contents.ParentOid);
            Assert.AreEqual(0, contents.Item.SpellMana);
            CollectionAssert.AreEqual(new[] { child }, bag.Inventory);
            Assert.AreSame(bag.transform, child.transform.parent);
            Assert.AreSame(child, _state.ByOid(child.Oid));
            CollectionAssert.AreEqual(new[] { bag }, _state.Objects);
            CollectionAssert.AreEqual(new[] { bag }, sector.Objects);
        }

        [Test]
        public void FlushWithInventory_CapturesLatestGeneratedNestedStateBeforeSectorObjectsAreDestroyed()
        {
            SectorHandle sector = Sector(Vector2Int.zero);
            WorldObject chest = Body("CHEST:deposit", ObjectType.Container, new Vector2Int(12, 13), sector.Root.transform);
            Assert.IsTrue(_deltas.OnMaterialized(chest, "map-a"));
            WorldObject bag = Body(null, ObjectType.Generic, Vector2Int.zero);
            WorldObject item = Body(null, ObjectType.Weapon, Vector2Int.zero);
            _demo.NotifyItemMoved(item, bag);
            _demo.NotifyItemMoved(bag, chest);
            string bagOid = bag.Oid;
            string itemOid = item.Oid;
            Assert.IsNotEmpty(bagOid);
            Assert.IsNotEmpty(itemOid);
            Assert.IsFalse(_deltas.HasBaseline(itemOid));
            Assert.IsFalse(_deltas.HasBaseline(bagOid));
            bag.DisplayName = "renamed bag";
            item.ParentOid = "STALE:previous-holder"; // The inventory list is authoritative when flushing.
            item.SpellMana = 0;
            item.ManaStore = 0;
            item.ManaRechargeDebt = 8;
            item.ManaRechargeElapsed = 3.5f;
            item.HpDamage = 7;
            item.ItemFlags = 0x80;
            item.WeaponData = new WeaponFields { BonusToHit = 9 };
            item.WeaponData.DamageMin[0] = 4;
            item.WeaponData.DamageMax[0] = 12;
            item.ArmorResist = new[] { 1, 2, 3, 4, 5 };
            item.SetScriptNumber(Sap.Use, 77);
            item.ScriptSlot((int)Sap.Use).Flags = 3;
            item.ScriptSlot((int)Sap.Use).Counters = 0x01020304;

            Flush(chest);
            WorldSaveData saved = Snapshot();
            Object.DestroyImmediate(sector.Root);

            Assert.IsFalse(item);
            Assert.IsFalse(bag);
            Assert.AreEqual(2, saved.WorldItems.Count);
            WorldItemRecord savedBag = Record(saved, bagOid);
            Assert.AreEqual("CHEST:deposit", savedBag.ParentOid);
            Assert.AreEqual("renamed bag", savedBag.Item.DisplayName);
            Assert.AreEqual(4108, savedBag.GlobalX);
            Assert.AreEqual(-2035, savedBag.GlobalY);
            WorldItemRecord savedItem = Record(saved, itemOid);
            Assert.AreEqual(bagOid, savedItem.ParentOid);
            Assert.IsFalse(savedItem.Carried);
            Assert.AreEqual("map-a", savedItem.Map);
            Assert.AreEqual(0, savedItem.Item.SpellMana);
            Assert.AreEqual(0, savedItem.Item.ManaStore);
            Assert.AreEqual(8, savedItem.Item.ManaRechargeDebt);
            Assert.AreEqual(3.5f, savedItem.Item.ManaRechargeElapsed);
            Assert.AreEqual(7, savedItem.Item.HpDamage);
            Assert.AreEqual(0x80, savedItem.Item.ItemFlags);
            Assert.AreEqual(9, savedItem.Item.WeaponData.BonusToHit);
            Assert.AreEqual(4, savedItem.Item.WeaponData.DamageMin[0]);
            Assert.AreEqual(12, savedItem.Item.WeaponData.DamageMax[0]);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, savedItem.Item.ArmorResist);
            Assert.AreEqual(77, savedItem.Item.ScriptNumbers[(int)Sap.Use]);
            Assert.AreEqual(3L | (0x01020304L << 32), savedItem.Item.ScriptSlots[(int)Sap.Use]);
        }
    }
}
