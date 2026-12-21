using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ItemInitializationTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [Test]
        public void InstanceZeroOverridesPrototypeWithoutLosingInheritedItemData()
        {
            var prototype = new ObjectProtoInfo(12001, ObjectType.Written, 0, flags: 0x400802,
                weight: 12, worth: 90, useScriptNum: 500, examineScriptNum: 501, heartbeatScriptNum: 502)
            {
                GoldQuantity = 100,
                AmmoQuantity = 50,
                AmmoItemType = 2,
                ItemSpell = 15,
                SpellMana = 7,
                ManaStore = 20,
                ItemFlags = 0x40,
                ItemComplexity = 10,
                WrittenSubtype = 5,
                TextStartLine = 600,
                NameIndex = 601,
                Material = 3,
                SoundEffect = 35,
                DyingScriptNum = 504,
                ResurrectScriptNum = 505,
            };
            var instance = new ObjectInstance(ObjectType.Written, 12001, null, null, 0, 0,
                flags: 0, weight: 0, worth: 0)
            {
                GoldQuantity = 0,
                AmmoQuantity = 0,
                ItemSpell = 10000,
                SpellMana = 0,
                ManaStore = 0,
                ItemFlags = 0,
                ItemComplexity = 0,
                TextStartLine = 700,
                NameIndex = 0,
                ExamineScriptNum = 800,
                FirstHeartbeatScriptNum = 801,
                HpDamage = 2,
            };
            WorldObject item = Item();
            item.Oid = "authored";
            item.ParentOid = "chest";
            item.ArtId = 0x60001000;
            item.InvLocation = 33;
            Initialize(item, instance, prototype);

            Assert.That(item.Weight, Is.Zero);
            Assert.That(item.Worth, Is.Zero);
            Assert.That(item.GoldQuantity, Is.Zero);
            Assert.That(item.AmmoQuantity, Is.Zero);
            Assert.That(item.ItemSpell, Is.EqualTo(-1));
            Assert.That(item.SpellMana, Is.Zero);
            Assert.That(item.ManaStore, Is.Zero);
            Assert.That(item.ItemFlags, Is.Zero);
            Assert.That(item.ItemComplexity, Is.Zero);
            Assert.That(item.NameIndex, Is.Zero);
            Assert.That(item.Off || item.Invulnerable || item.ClickThrough, Is.False);
            Assert.That(item.AmmoItemType, Is.EqualTo(2));
            Assert.That(item.WrittenSubtype, Is.EqualTo(5));
            Assert.That(item.WrittenStartLine, Is.EqualTo(700));
            Assert.That(item.Material, Is.EqualTo(3));
            Assert.That(item.SoundEffect, Is.EqualTo(35));
            Assert.That(item.HpDamage, Is.EqualTo(2));
            Assert.That(item.UseScriptNum, Is.EqualTo(500));
            Assert.That(item.ExamineScriptNum, Is.EqualTo(800));
            Assert.That(item.HeartbeatScriptNum, Is.EqualTo(502));
            Assert.That(item.FirstHeartbeatScriptNum, Is.EqualTo(801));
            Assert.That(item.DyingScriptNum, Is.EqualTo(504));
            Assert.That(item.ResurrectScriptNum, Is.EqualTo(505));
            Assert.That(item.Oid, Is.EqualTo("authored"));
            Assert.That(item.ParentOid, Is.EqualTo("chest"));
            Assert.That(item.ArtId, Is.EqualTo(0x60001000u));
            Assert.That(item.InvLocation, Is.EqualTo(33));
        }

        [Test]
        public void PrototypeOnlyInitializationRetainsGoldChargesAndEveryScriptAttachmentInSave()
        {
            var prototype = new ObjectProtoInfo(12001, ObjectType.Gold, 0, flags: 0x400802,
                dialogNum: 100, useScriptNum: 101, examineScriptNum: 102,
                heartbeatScriptNum: 103, firstHeartbeatScriptNum: 104)
            {
                GoldQuantity = 97,
                AmmoQuantity = 11,
                AmmoItemType = 4,
                ItemSpell = 12,
                SpellMana = -1,
                ManaStore = 24,
                SpellFlags = 0x4000,
                DyingScriptNum = 105,
                ResurrectScriptNum = 106,
                EnterCombatScriptNum = 107,
                NewSectorScriptNum = 108,
                WillKosScriptNum = 109,
                BuyObjectScriptNum = 110,
                DialogOverrideNum = 111,
            };
            WorldObject source = Item();
            Initialize(source, null, prototype);
            WorldObject restored = Item();
            ItemSaveMapper.Apply(ItemSaveMapper.Capture(source), restored);

            Assert.That(restored.GoldQuantity, Is.EqualTo(97));
            Assert.That(restored.AmmoQuantity, Is.EqualTo(11));
            Assert.That(restored.AmmoItemType, Is.EqualTo(4));
            Assert.That(restored.ItemSpell, Is.EqualTo(12));
            Assert.That(restored.SpellMana, Is.EqualTo(-1));
            Assert.That(restored.ManaStore, Is.EqualTo(24));
            Assert.That(restored.Off && restored.Invulnerable && restored.ClickThrough, Is.True);
            Assert.That(restored.IsSummoned, Is.True);
            Assert.That(new[]
            {
                restored.DialogNum, restored.UseScriptNum, restored.ExamineScriptNum,
                restored.HeartbeatScriptNum, restored.FirstHeartbeatScriptNum, restored.DyingScriptNum,
                restored.ResurrectScriptNum, restored.EnterCombatScriptNum, restored.NewSectorScriptNum,
                restored.WillKosScriptNum, restored.BuyObjectScriptNum, restored.DialogOverrideNum,
            }, Is.EqualTo(new[] { 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111 }));
        }

        [Test]
        public void InitializedWeaponAndArmorDataAreIndependentOfOtherInstancesAndPrototype()
        {
            var weapon = new WeaponFields { BonusToHit = 7, AmmoConsumption = 3 };
            weapon.DamageMin[0] = 2;
            weapon.DamageMax[0] = 9;
            var prototype = new ObjectProtoInfo(12001, ObjectType.Weapon, 0, weapon: weapon)
            {
                ArmorAc = 10,
                ArmorResist = new[] { 5, 15 },
            };
            WorldObject first = Item(), second = Item();
            Initialize(first, null, prototype);
            Initialize(second, null, prototype);
            first.WeaponData.DamageMax[0] = 99;
            first.ArmorResist[0] = 99;
            Assert.That(second.WeaponData.DamageMax[0], Is.EqualTo(9));
            Assert.That(prototype.Weapon.DamageMax[0], Is.EqualTo(9));
            Assert.That(second.ArmorResist[0], Is.EqualTo(5));
            Assert.That(prototype.ArmorResist[0], Is.EqualTo(5));

            var overrideWeapon = new WeaponFields { BonusToHit = -4 };
            overrideWeapon.DamageMin[3] = 12;
            var instance = new ObjectInstance(ObjectType.Weapon, 12001, null, null, 0, 0)
            {
                Weapon = overrideWeapon,
                ArmorAc = 0,
                ArmorResist = new int[0],
            };
            Initialize(first, instance, prototype);
            Assert.That(first.WeaponData.BonusToHit, Is.EqualTo(-4));
            Assert.That(first.WeaponData.DamageMin[3], Is.EqualTo(12));
            Assert.That(first.WeaponData, Is.Not.SameAs(overrideWeapon));
            Assert.That(first.ArmorAc, Is.Zero);
            Assert.That(first.ArmorResist, Is.Empty);
        }

        private WorldObject Item()
        {
            var obj = new GameObject("ItemInitializationTests");
            obj.SetActive(false);
            _objects.Add(obj);
            return obj.AddComponent<WorldObject>();
        }

        private static void Initialize(WorldObject item, ObjectInstance instance, ObjectProtoInfo prototype)
        {
            typeof(ArcanumSectorDemo).GetMethod("InitializeItemData", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { item, instance, prototype });
        }
    }
}
