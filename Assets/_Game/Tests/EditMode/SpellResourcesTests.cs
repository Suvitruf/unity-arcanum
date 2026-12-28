using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellResourcesTests
    {
        private GameObject _root;
        private Critter _caster;
        private CastingWorldProbe _magick;

        [SetUp]
        public void SetUp()
        {
            Casting.World = _magick = new CastingWorldProbe();
            _root = new GameObject("spell-resource-tests");
            _root.SetActive(false);
            WorldObject body = _root.AddComponent<WorldObject>();
            body.Type = ObjectType.Pc;
            _caster = new PlayerCharacter(body, CritterStats.Default());
            body.Critter = _caster;
            body.EnsureInventory();
        }

        [TearDown]
        public void TearDown()
        {
            Casting.World = null;
            Object.DestroyImmediate(_root);
        }

        private WorldObject Item(int reserve, int slot = -1)
        {
            var go = new GameObject("item");
            go.transform.SetParent(_root.transform);
            WorldObject item = go.AddComponent<WorldObject>();
            item.Type = ObjectType.Generic;
            item.ManaStore = reserve;
            item.InvLocation = slot;
            _caster.Body.Inventory.Add(item);
            return item;
        }

        [Test]
        public void WornReservesDrainInSlotOrderBeforeFatigueAndRechargeOnGameTime()
        {
            WorldObject later = Item(10, 1002), first = Item(3, 1000), loose = Item(100);
            Assert.That(SpellResources.Pay(_caster, new Spell(), 7), Is.True);
            Assert.That(first.ManaStore, Is.Zero);
            Assert.That(later.ManaStore, Is.EqualTo(6));
            Assert.That(loose.ManaStore, Is.EqualTo(100));
            Assert.That(_caster.Stats.FatigueDamage, Is.Zero);
            SpellResources.Tick(59);
            Assert.That(first.ManaStore, Is.Zero);
            SpellResources.Tick(1);
            Assert.That(first.ManaStore, Is.EqualTo(3));
            Assert.That(later.ManaStore, Is.EqualTo(10));
            Assert.That(first.ManaRechargeDebt, Is.Zero);
        }

        [Test]
        public void RechargeRetainsExistingDeadlineAndRestoresEightPointsPerMinute()
        {
            WorldObject reserve = Item(30, 1000);
            SpellResources.Pay(_caster, new Spell(), 12);
            SpellResources.Tick(30);
            SpellResources.Pay(_caster, new Spell(), 10);
            SpellResources.Tick(30);
            Assert.That(reserve.ManaStore, Is.EqualTo(16));
            Assert.That(reserve.ManaRechargeDebt, Is.EqualTo(14));
            SpellResources.Tick(120);
            Assert.That(reserve.ManaStore, Is.EqualTo(30));
            Assert.That(reserve.ManaRechargeDebt, Is.Zero);
        }

        [Test]
        public void RejectedFatigueChargeStillConsumesAvailableWornReserve()
        {
            WorldObject reserve = Item(2, 1000);
            _caster.Stats.FatigueDamage = _caster.Stats.MaxFatigue + 14;
            Assert.IsFalse(SpellResources.CanPay(_caster, new Spell(), 5));
            Assert.AreEqual(2, reserve.ManaStore);
            Assert.Zero(reserve.ManaRechargeDebt);
            Assert.That(SpellResources.Pay(_caster, new Spell(), 5), Is.False);
            Assert.That(reserve.ManaStore, Is.Zero);
            Assert.That(reserve.ManaRechargeDebt, Is.EqualTo(2));
            Assert.That(_caster.Stats.Fatigue, Is.EqualTo(-14));
        }

        [TestCase(0, false, 0)]
        [TestCase(2, true, 1)]
        [TestCase(-1, true, -1)]
        public void StoredSpellUsesOneChargeAndLeavesFatigueAlone(int before, bool success, int after)
        {
            WorldObject item = Item(0);
            item.SpellMana = before;
            Assert.That(SpellResources.Pay(_caster, new Spell(), 20, item), Is.EqualTo(success));
            Assert.That(item.SpellMana, Is.EqualTo(after));
            Assert.That(_caster.Stats.FatigueDamage, Is.Zero);
        }

        [Test]
        public void CellCostsAggregateStacksAndDoNotSpendAnythingWhenInsufficient()
        {
            WorldObject a = Item(0), b = Item(0), device = Item(0);
            a.Type = b.Type = ObjectType.Ammo;
            a.AmmoItemType = b.AmmoItemType = 2;
            a.AmmoQuantity = 2;
            b.AmmoQuantity = 3;
            var spell = new Spell { ChargesFromCells = true };
            Assert.That(SpellResources.Pay(_caster, spell, 6, device), Is.False);
            Assert.That(a.AmmoQuantity + b.AmmoQuantity, Is.EqualTo(5));
            Assert.That(SpellResources.Pay(_caster, spell, 4, device), Is.True);
            Assert.That(a.AmmoQuantity, Is.Zero);
            Assert.That(b.AmmoQuantity, Is.EqualTo(1));
            Assert.That(_caster.Stats.FatigueDamage, Is.Zero);
        }

        [Test]
        public void TechnologyItemCostIncludesOwnersAptitudeAdjustment()
        {
            WorldObject battery = Item(0), device = Item(0);
            battery.Type = ObjectType.Ammo;
            battery.AmmoItemType = 2;
            battery.AmmoQuantity = 20;
            device.ItemComplexity = -50;
            _caster.MagickAptitudeBase = -50;
            Assert.That(SpellResources.Pay(_caster, new Spell { ChargesFromCells = true }, 4, device), Is.True);
            Assert.That(battery.AmmoQuantity, Is.EqualTo(12));
        }

        [Test]
        public void ExhaustedCellsNotifyOnceAndAllowInventoryRemovalDuringCallback()
        {
            WorldObject first = Item(0), second = Item(0);
            first.Type = second.Type = ObjectType.Ammo;
            first.AmmoItemType = second.AmmoItemType = 2;
            first.AmmoQuantity = 2;
            second.AmmoQuantity = 3;
            int removed = 0;
            _magick.ConsumableSpent = item =>
            {
                Assert.That(item.AmmoQuantity, Is.Zero);
                _caster.Body.Inventory.Remove(item);
                Object.DestroyImmediate(item.gameObject);
                removed++;
            };
            var spell = new Spell { ChargesFromCells = true };
            Assert.That(SpellResources.Pay(_caster, spell, 6), Is.False);
            Assert.That(removed, Is.Zero);
            Assert.That(SpellResources.Pay(_caster, spell, 4), Is.True);
            Assert.That(removed, Is.EqualTo(1));
            Assert.That(second.AmmoQuantity, Is.EqualTo(1));
            Assert.That(SpellResources.Pay(_caster, spell, 1), Is.True);
            Assert.That(removed, Is.EqualTo(2));
            Assert.That(_caster.Body.Inventory, Is.Empty);
            Assert.That(SpellResources.Pay(_caster, spell, 1), Is.False);
            Assert.That(removed, Is.EqualTo(2));
        }

        [Test]
        public void TeleportRulesUseNativeMapConversionAndStrictRegionBoundary()
        {
            MesFile mes = MesReader.Read(System.Text.Encoding.UTF8.GetBytes("{100}{100,200,1}{1000}{5002}{1001}{4}"));
            var rules = new AntiTeleportRules(mes);
            Assert.That(rules.Allows(3, true, 500, 500), Is.False);
            Assert.That(rules.Allows(5, true, 500, 500), Is.False);
            Assert.That(rules.Allows(1, true, 163, 200), Is.False);
            Assert.That(rules.Allows(1, true, 164, 200), Is.True);
            Assert.That(rules.Allows(1, true, 500, 500, 100, 200), Is.False);
            Assert.That(rules.Allows(2, false, 500, 500), Is.False);
            Assert.That(new AntiTeleportRules(null).Allows(2, false, 0, 0), Is.True);
        }
    }
}
