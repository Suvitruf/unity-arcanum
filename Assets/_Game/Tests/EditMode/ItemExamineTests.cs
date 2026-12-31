using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The block of an item in the message window (<see cref="ItemExamine"/>, engine 0x554F10) and the
    /// corrected lines it may show (<see cref="RetailTextCorrections"/>).</summary>
    public sealed class ItemExamineTests
    {
        private const string Path = "mes/item_effect.mes";
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private WorldObject Item(ObjectType type)
        {
            var obj = new GameObject("ItemExamineTests");
            obj.SetActive(false);
            _objects.Add(obj);
            var item = obj.AddComponent<WorldObject>();
            item.Type = type;
            return item;
        }

        private static HudMessage Describe(WorldObject item, string effects = null)
            => ItemExamine.Describe(item, null, new ItemExamine.Texts
            {
                Name = "name",
                Effects = effects,
                Interface = line => "L" + line,
                Ammunition = type => "A" + type,
            });

        [Test]
        public void ArmorShowsItsLineWeightAndCondition()
        {
            WorldObject helm = Item(ObjectType.Armor);
            helm.ItemComplexity = -20;
            helm.Weight = 50;
            helm.HpPoints = 200;
            helm.HpDamage = 30;
            helm.ArmorAc = 18;
            HudMessage message = Describe(helm, "AC:18 PE:-1");
            Assert.That(message.Second, Is.EqualTo("AC:18 PE:-1"));
            Assert.That(message.Third, Is.EqualTo("L3: +0%"));
            Assert.That(message.Fourth, Is.EqualTo("L4: 50 L5"));
            Assert.That(message.FourthRight, Is.EqualTo("170/200"));
            Assert.That(message.HeaderTint, Is.EqualTo(HudTint.White));
        }

        [Test]
        public void ArmorWithoutALineShowsItsNumbersInTheOrderOfTheEngine()
        {
            WorldObject armor = Item(ObjectType.Armor);
            armor.ArmorAc = 12;
            armor.ArmorResist = new[] { 23, 5, -10, 7, 0 }; // normal, fire, electrical, poison, magic
            armor.ArmorSilentMove = -25;
            Assert.That(Describe(armor).Second, Is.EqualTo("L50:12  L51:+23  L52:+7  L53:+5  L54:-10  L56:-25"));
        }

        [Test]
        public void MagickIsToldOnlyOfAnIdentifiedItem()
        {
            WorldObject armor = Item(ObjectType.Armor);
            armor.ItemComplexity = 50;
            armor.ArmorAc = 12;
            armor.ArmorMagicAc = 10;
            armor.SpellMana = 5;
            HudMessage unknown = Describe(armor, "line");
            Assert.That(unknown.Second, Is.EqualTo("L50:12"));
            Assert.That(unknown.ThirdRight, Is.EqualTo("L19: ??"));
            Assert.That(unknown.Third, Is.Null);

            armor.ItemFlags = 1;
            Assert.That(Describe(armor, "line").Second, Is.EqualTo("line"));
            HudMessage known = Describe(armor);
            Assert.That(known.Second, Is.EqualTo("L50:12(+10)"));
            Assert.That(known.ThirdRight, Is.EqualTo("L19: 5"));
            Assert.That(known.Third, Is.EqualTo("L2: 100%"));
            Assert.That(known.HeaderTint, Is.EqualTo(HudTint.Blue));

            armor.SpellMana = -1;
            armor.ItemFlags = 0x41;
            Assert.That(Describe(armor).ThirdRight, Is.EqualTo("L19: +"));
            Assert.That(Describe(armor).HeaderTint, Is.EqualTo(HudTint.Orange));
        }

        [Test]
        public void WeaponShowsDamageSpeedAndAmmunition()
        {
            WorldObject bow = Item(ObjectType.Weapon);
            bow.WeaponData = new WeaponFields
            {
                SpeedFactor = 14,
                Range = 20,
                BonusToHit = 5,
                AmmoType = 0,
                AmmoConsumption = 1,
            };
            bow.WeaponData.DamageMin[0] = 1;
            bow.WeaponData.DamageMax[0] = 8;
            HudMessage message = Describe(bow);
            Assert.That(message.Second, Is.EqualTo("L43:1-8  L45:+5  L46:20"));
            Assert.That(message.HeaderRight, Is.EqualTo("L8: 14"));
            Assert.That(message.ThirdRight, Is.EqualTo("A0: 1"));
        }

        [Test]
        public void HealingKitTellsItsBonusAndTheUsesLeft()
        {
            WorldObject kit = Item(ObjectType.Generic);
            kit.GenericFlags = 8;
            kit.GenericUsageBonus = 20;
            kit.GenericUsageCountRemaining = 7;
            HudMessage message = Describe(kit);
            Assert.That(message.Second, Is.EqualTo("L72: +20%"));
            Assert.That(message.ThirdRight, Is.EqualTo("L19: 7"));
            Assert.That(message.FourthRight, Is.Null);
        }

        [Test]
        public void OnlyTheOriginalWordingIsCorrected()
        {
            MesFile stock = MesReader.Read("{8198}{AC:3}{8199}{AC:3 DR:7 PE:-1}");
            MesFile corrected = RetailTextCorrections.Apply(Path, stock);
            Assert.That(corrected.Get(8199), Is.EqualTo("AC:18 PE:-1"));
            Assert.That(corrected.Get(8198), Is.EqualTo("AC:3"));
            MesFile translated = MesReader.Read("{8199}{KZ:3 SU:7}");
            Assert.That(RetailTextCorrections.Apply(Path, translated), Is.SameAs(translated));
            Assert.That(RetailTextCorrections.Apply("mes/item.mes", stock), Is.SameAs(stock));
            Assert.That(RetailTextCorrections.Apply(Path, stock, number => true), Is.SameAs(stock), "a mod has mended the thing itself");
        }

        [Test]
        public void EveryCorrectionNamesItsLineOnceAndChangesIt()
        {
            var keys = new HashSet<string>();
            foreach (RetailTextCorrections.Line line in RetailTextCorrections.All)
            {
                Assert.That(keys.Add(line.Path + line.Key), Is.True, line.Key.ToString());
                Assert.That(line.Corrected, Is.Not.EqualTo(line.Original), line.Key.ToString());
            }
        }
    }
}
