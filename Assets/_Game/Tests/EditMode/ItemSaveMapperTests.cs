using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ItemSaveMapperTests
    {
        private sealed class NoPictures : IObjectPictures
        {
            Sprite IObjectPictures.PictureOf(WorldObject obj) => throw new System.InvalidOperationException("Mapping must not render or invoke gameplay");
        }

        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [Test]
        public void LegacyItemRetainsPrototypeOverridesAndDoesNotChangeOwnership()
        {
            WorldObject item = Item();
            item.ArtId = 123;
            item.NameIndex = 456;
            item.DisplayName = "Prototype name";
            item.Weight = 12;
            item.Worth = 100;
            item.GoldQuantity = 9;
            item.SpellMana = 7;
            item.AmmoQuantity = 8;
            item.ItemSpell = 5;
            item.WrittenSubtype = 5;
            item.WrittenStartLine = 300;
            item.ObjectFlags = 0x200;
            item.IsSummoned = true;
            item.UseScriptNum = 42;
            item.ScriptSlot((int)Sap.Use).Flags = 8;
            var weapon = new WeaponFields { BonusToHit = 11 };
            item.WeaponData = weapon;
            item.ArmorAc = 13;
            item.ArmorResist = new[] { 1, 2, 3 };
            item.ParentOid = "holder";
            item.Tile = new Vector2Int(4, 5);

            ItemRecord legacy = JsonConvert.DeserializeObject<ItemRecord>(
                "{\"Oid\":\"original-item\",\"Proto\":12001,\"InvLocation\":21}");
            ItemSaveMapper.Apply(legacy, item);

            Assert.That(item.Oid, Is.EqualTo("original-item"));
            Assert.That(item.PrototypeNumber, Is.EqualTo(12001));
            Assert.That(item.InvLocation, Is.EqualTo(21));
            Assert.That(item.ArtId, Is.EqualTo(123u));
            Assert.That(item.NameIndex, Is.EqualTo(456));
            Assert.That(item.DisplayName, Is.EqualTo("Prototype name"));
            Assert.That(item.Weight, Is.EqualTo(12));
            Assert.That(item.Worth, Is.EqualTo(100));
            Assert.That(item.GoldQuantity, Is.EqualTo(9));
            Assert.That(item.SpellMana, Is.EqualTo(7));
            Assert.That(item.AmmoQuantity, Is.EqualTo(8));
            Assert.That(item.ItemSpell, Is.EqualTo(5));
            Assert.That(item.WrittenSubtype, Is.EqualTo(5));
            Assert.That(item.WrittenStartLine, Is.EqualTo(300));
            Assert.That(item.ObjectFlags, Is.EqualTo(0x200u));
            Assert.That(item.IsSummoned, Is.True);
            Assert.That(item.UseScriptNum, Is.EqualTo(42));
            Assert.That(item.ScriptSlot((int)Sap.Use).Flags, Is.EqualTo(8u));
            Assert.That(item.WeaponData, Is.SameAs(weapon));
            Assert.That(item.ArmorAc, Is.EqualTo(13));
            Assert.That(item.ArmorResist, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(item.ParentOid, Is.EqualTo("holder"));
            Assert.That(item.Tile, Is.EqualTo(new Vector2Int(4, 5)));
        }

        [Test]
        public void JsonPreservesWrittenInstanceIdentityAndExplicitClearedState()
        {
            WorldObject source = Item();
            source.ArtId = 0x60001000;
            source.NameIndex = 720;
            source.DisplayName = "Inscribed blueprint";
            source.UnidentifiedDescription = 30874;
            source.EffectsLine = 30806;
            source.WrittenSubtype = 5;
            source.WrittenStartLine = 405;
            source.ItemSpell = -1;
            source.FirstHeartbeatDone = true;
            source.UseScriptNum = 0;
            source.ExamineScriptNum = 230;
            source.ScriptSlot((int)Sap.Examine).Flags = 0x80000000;
            source.ScriptSlot((int)Sap.Examine).Counters = 0xFFFFFFFF;
            source.ManaRechargeDebt = 8;
            source.ManaRechargeElapsed = 19.25f;
            source.HpDamage = 3;
            source.Material = 6;
            source.SoundEffect = 50;
            source.IsSummoned = true;
            ItemRecord saved = Json(ItemSaveMapper.Capture(source));

            WorldObject target = Item();
            target.Weight = target.Worth = target.GoldQuantity = target.SpellMana = target.AmmoQuantity = 99;
            target.ItemFlags = target.ItemComplexity = target.ManaStore = 99;
            target.ObjectFlags = target.SpellFlags = 0xFFFFFFFF;
            target.Off = target.Invulnerable = target.Blocks = target.ClickThrough = true;
            target.UseScriptNum = 123;
            target.ScriptSlot((int)Sap.Use).Flags = 7;
            target.ParentOid = "destination-container";
            var pictures = new NoPictures();
            target.Pictures = new System.WeakReference<IObjectPictures>(pictures);
            ItemSaveMapper.Apply(saved, target);
            System.GC.KeepAlive(pictures);

            Assert.That(target.ArtId, Is.EqualTo(source.ArtId));
            Assert.That(target.NameIndex, Is.EqualTo(720));
            Assert.That(target.DisplayName, Is.EqualTo("Inscribed blueprint"));
            Assert.That(target.UnidentifiedDescription, Is.EqualTo(30874));
            Assert.That(target.EffectsLine, Is.EqualTo(30806));
            Assert.That(target.WrittenSubtype, Is.EqualTo(5));
            Assert.That(target.WrittenStartLine, Is.EqualTo(405));
            Assert.That(target.ItemSpell, Is.EqualTo(-1));
            Assert.That(target.FirstHeartbeatDone, Is.True);
            Assert.That(target.UseScriptNum, Is.Zero, "removed attachment must override the prototype script");
            Assert.That(target.ExamineScriptNum, Is.EqualTo(230));
            Assert.That(target.ScriptSlot((int)Sap.Use).Flags, Is.Zero, "snapshot clears stale local state");
            Assert.That(target.ScriptSlot((int)Sap.Examine).Flags, Is.EqualTo(0x80000000u));
            Assert.That(target.ScriptSlot((int)Sap.Examine).Counters, Is.EqualTo(0xFFFFFFFFu));
            Assert.That(target.Weight + target.Worth + target.GoldQuantity + target.SpellMana + target.AmmoQuantity, Is.Zero);
            Assert.That(target.ItemFlags + target.ItemComplexity + target.ManaStore, Is.Zero);
            Assert.That(target.ObjectFlags | target.SpellFlags, Is.Zero);
            Assert.That(target.Off || target.Invulnerable || target.Blocks || target.ClickThrough, Is.False);
            Assert.That(target.ManaRechargeDebt, Is.EqualTo(8));
            Assert.That(target.ManaRechargeElapsed, Is.EqualTo(19.25f));
            Assert.That(target.HpDamage, Is.EqualTo(3));
            Assert.That(target.Material, Is.EqualTo(6));
            Assert.That(target.SoundEffect, Is.EqualTo(50));
            Assert.That(target.IsSummoned, Is.True);
            Assert.That(target.ParentOid, Is.EqualTo("destination-container"));
        }

        [Test]
        public void WeaponAndArmorOverridesOwnTheirArraysThroughCaptureCloneJsonAndApply()
        {
            WorldObject source = Item();
            source.WeaponData = new WeaponFields
            {
                Flags = 4,
                BonusToHit = 7,
                SpeedFactor = 12,
                MagicSpeedAdjustment = 7,
                MagicHitAdjustment = 3,
                MagicCritHitChance = 10,
                MagicCritMissChance = -2,
                CritHitChart = 3,
                CritMissChart = 8,
                MagicCritHitEffect = 6,
                MagicCritMissEffect = -4,
                Range = 15,
                MinStrength = 6,
                AmmoType = 2,
                AmmoConsumption = 3,
                MissileAid = 50,
                MagicTechComplexity = -20,
            };
            source.WeaponData.DamageMin[1] = 8;
            source.WeaponData.DamageMax[1] = 18;
            source.ArmorAc = 0;
            source.ArmorResist = new[] { 10, 0, 20 };
            ItemRecord saved = ItemSaveMapper.Capture(source);
            ItemRecord clone = saved.Clone();
            source.WeaponData.DamageMin[1] = 99;
            source.ArmorResist[0] = 99;
            saved.WeaponData.DamageMax[1] = 77;
            saved.ArmorResist[2] = 77;

            WorldObject target = Item();
            target.ArmorAc = 45;
            ItemSaveMapper.Apply(Json(clone), target);
            Assert.That(target.WeaponData.Flags, Is.EqualTo(4));
            Assert.That(target.WeaponData.BonusToHit, Is.EqualTo(7));
            Assert.That(target.WeaponData.SpeedFactor, Is.EqualTo(12));
            Assert.That(target.WeaponData.MagicSpeedAdjustment, Is.EqualTo(7));
            Assert.AreEqual(3, target.WeaponData.MagicHitAdjustment);
            Assert.AreEqual(10, target.WeaponData.MagicCritHitChance);
            Assert.AreEqual(-2, target.WeaponData.MagicCritMissChance);
            Assert.AreEqual(3, target.WeaponData.CritHitChart);
            Assert.AreEqual(8, target.WeaponData.CritMissChart);
            Assert.AreEqual(6, target.WeaponData.MagicCritHitEffect);
            Assert.AreEqual(-4, target.WeaponData.MagicCritMissEffect);
            Assert.That(target.WeaponData.Range, Is.EqualTo(15));
            Assert.That(target.WeaponData.MinStrength, Is.EqualTo(6));
            Assert.That(target.WeaponData.AmmoType, Is.EqualTo(2));
            Assert.That(target.WeaponData.AmmoConsumption, Is.EqualTo(3));
            Assert.That(target.WeaponData.MissileAid, Is.EqualTo(50));
            Assert.That(target.WeaponData.MagicTechComplexity, Is.EqualTo(-20));
            Assert.That(target.WeaponData.DamageMin[1], Is.EqualTo(8));
            Assert.That(target.WeaponData.DamageMax[1], Is.EqualTo(18));
            Assert.That(target.ArmorAc, Is.Zero);
            Assert.That(target.ArmorResist, Is.EqualTo(new[] { 10, 0, 20 }));

            ItemSaveMapper.Apply(clone, target);
            target.WeaponData.DamageMax[1] = 55;
            target.ArmorResist[0] = 55;
            Assert.That(clone.WeaponData.DamageMax[1], Is.EqualTo(18));
            Assert.That(clone.ArmorResist[0], Is.EqualTo(10));
            ItemSaveMapper.Apply(new ItemRecord { Proto = 12001, ArmorResist = new int[0] }, target);
            Assert.That(target.ArmorResist, Is.Empty, "explicit empty array clears prototype resistance bonuses");
        }

        [Test]
        public void WorldCloneOwnsEveryItemSnapshotAndPreservesRemovedRecords()
        {
            WorldObject source = Item();
            source.UseScriptNum = 42;
            source.ScriptSlot((int)Sap.Use).Counters = 11;
            source.WeaponData = new WeaponFields();
            source.WeaponData.DamageMax[0] = 9;
            source.ArmorResist = new[] { 3 };
            ItemRecord item = ItemSaveMapper.Capture(source);
            var world = new WorldSaveData
            {
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = source.Oid, Map = "map-b", ParentOid = "chest-b", GlobalX = 12, GlobalY = 34, Item = item },
                    new WorldItemRecord { Oid = "consumed", Map = "map-a", Removed = true },
                    new WorldItemRecord { Oid = "carried", Carried = true, Item = item },
                },
            };
            world.PlayerItems.Add(item);
            world.Followers.Add(new FollowerRecord { Oid = "companion", Items = new List<ItemRecord> { item } });
            WorldSaveData clone = world.Clone();
            foreach (ItemRecord copy in new[] { clone.WorldItems[0].Item, clone.PlayerItems[0], clone.Followers[0].Items[0] })
            {
                copy.ScriptNumbers[(int)Sap.Use] = 99;
                copy.ScriptSlots[(int)Sap.Use] = 99;
                copy.WeaponData.DamageMax[0] = 99;
                copy.ArmorResist[0] = 99;
            }
            Assert.That(item.ScriptNumbers[(int)Sap.Use], Is.EqualTo(42));
            Assert.That(item.ScriptSlots[(int)Sap.Use], Is.EqualTo(11L << 32));
            Assert.That(item.WeaponData.DamageMax[0], Is.EqualTo(9));
            Assert.That(item.ArmorResist[0], Is.EqualTo(3));
            Assert.That(clone.WorldItems[2].Item.ArmorResist[0], Is.EqualTo(3), "each ownership record owns its snapshot");
            WorldSaveData restored = Json(world);
            Assert.That(restored.WorldItems[0].ParentOid, Is.EqualTo("chest-b"));
            Assert.That(restored.WorldItems[0].Map, Is.EqualTo("map-b"));
            Assert.That(restored.WorldItems[0].GlobalX, Is.EqualTo(12));
            Assert.That(restored.WorldItems[0].GlobalY, Is.EqualTo(34));
            Assert.That(restored.WorldItems[1].Removed, Is.True);
            Assert.That(restored.WorldItems[1].Item, Is.Null);
            Assert.That(restored.WorldItems[2].Carried, Is.True);
        }

        [Test]
        public void AWholeRecordIsWrittenWithoutItsZerosAndReadsBackTheSame()
        {
            WorldObject source = Item();
            source.SpellMana = 5;
            source.ArmorAc = 0; // not the same as having none
            source.ArmorResist = new int[0];
            source.UseScriptNum = 42;
            source.WeaponData = new WeaponFields { BonusToHit = 3 };
            string text = JsonConvert.SerializeObject(ItemSaveMapper.Capture(source));
            foreach (string absent in new[] { "ManaStore", "Blocks", "ScriptSlots", "SpeedFactor", "MagicHitAdjustment", "PendingThrow", "KeyId", "ArmorMagicAc" })
                Assert.That(text, Does.Not.Contain(absent));
            Assert.That(text, Does.Contain("\"ArmorAc\":0").And.Contain("\"ArmorResist\":[]").And.Contain("\"ScriptNumbers\":{\"" + (int)Sap.Use + "\":42}"));

            ItemRecord read = JsonConvert.DeserializeObject<ItemRecord>(text);
            Assert.IsTrue(ItemSaveMapper.IsCurrent(read, source));
            Assert.That(read.ManaStore, Is.Zero);
            Assert.That(read.Blocks, Is.False);
            Assert.That(read.ScriptSlots, Is.Empty);
            Assert.That(read.WeaponData.MagicHitAdjustment, Is.Zero);
            Assert.IsNull(read.ArmorMagicAc);
            Assert.AreEqual(text, JsonConvert.SerializeObject(read));

            read.ManaStore = null;
            read.Weight = 0;
            text = JsonConvert.SerializeObject(read);
            Assert.That(text, Does.Contain("\"Unknown\":[\"ManaStore\"]").And.Not.Contain("Weight"));
            Assert.IsNull(JsonConvert.DeserializeObject<ItemRecord>(text).ManaStore);
            Assert.That(JsonConvert.DeserializeObject<ItemRecord>(text).Weight, Is.Zero);
        }

        [Test]
        public void ARecordOfAnOlderSaveKeepsWhatItDoesNotKnow()
        {
            const string Old = "{\"Oid\":\"old\",\"Proto\":7,\"InvLocation\":0,\"SpellMana\":0,\"WeaponData\":{\"Range\":4},\"SomethingElse\":{\"A\":[1]},\"HpDamage\":2}";
            ItemRecord read = JsonConvert.DeserializeObject<ItemRecord>(Old);
            Assert.That(read.SpellMana, Is.Zero);
            Assert.AreEqual(2, read.HpDamage);
            Assert.IsNull(read.ManaStore);
            Assert.IsNull(read.ScriptNumbers);
            Assert.IsNull(read.WeaponData.CritHitChart);
            ItemRecord again = Json(read);
            Assert.That(again.SpellMana, Is.Zero, "a zero is still a zero after the record was written again");
            Assert.IsNull(again.ManaStore);
            Assert.IsNull(again.ScriptNumbers);
            Assert.AreEqual(4, again.WeaponData.Range);
            Assert.IsNull(again.WeaponData.CritHitChart);
        }

        [Test]
        public void AbsentWorldItemSectionStaysDistinctFromAnEmptyOwnershipTable()
        {
            WorldSaveData legacy = JsonConvert.DeserializeObject<WorldSaveData>("{}");
            Assert.That(legacy.WorldItems, Is.Null);
            Assert.That(Json(legacy.Clone()).WorldItems, Is.Null);
            legacy.WorldItems = new List<WorldItemRecord>();
            Assert.That(Json(legacy.Clone()).WorldItems, Is.Empty);
        }

        private WorldObject Item()
        {
            var obj = new GameObject("ItemSaveMapperTests");
            obj.SetActive(false);
            _objects.Add(obj);
            WorldObject item = obj.AddComponent<WorldObject>();
            item.Oid = "test-item";
            item.PrototypeNumber = 12001;
            item.Type = ObjectType.Written;
            return item;
        }

        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));
    }
}
