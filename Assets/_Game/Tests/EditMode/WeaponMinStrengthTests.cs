using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The strength a weapon asks (item.c <c>item_weapon_min_strength</c>, retail 0x465E90): its
    /// own figure, and for a weapon whose count of hands is not fixed 4 more when two-handed with the
    /// shield slot taken, 2 less when one-handed with it empty.</summary>
    public class WeaponMinStrengthTests
    {
        private const int TwoHanded = 0x4, HandCountFixed = 0x8;
        private GameObject _go;

        [SetUp]
        public void SetUp() => _go = new GameObject("min-strength");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_go);

        private WorldObject Weapon(int minStrength, int flags)
        {
            var item = new GameObject("weapon").AddComponent<WorldObject>();
            item.transform.SetParent(_go.transform);
            item.Type = ObjectType.Weapon;
            item.WeaponData = new WeaponFields { MinStrength = minStrength, Flags = flags };
            return item;
        }

        private WorldObject Wearer(bool withShield)
        {
            var body = new GameObject("wearer").AddComponent<WorldObject>();
            body.transform.SetParent(_go.transform);
            body.Type = ObjectType.Npc;
            body.EnsureInventory();
            if (withShield)
            {
                var shield = new GameObject("shield").AddComponent<WorldObject>();
                shield.transform.SetParent(_go.transform);
                shield.Type = ObjectType.Armor;
                shield.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Shield);
                body.Inventory.Add(shield);
            }

            return body;
        }

        [Test]
        public void WithNobodyHoldingIt_TheWeaponsOwnFigure()
        {
            Assert.AreEqual(9, WeaponResolver.MinStrength(Weapon(9, 0), null));
        }

        [Test]
        public void OneHanded_WithoutAShield_AsksTwoLess()
        {
            Assert.AreEqual(7, WeaponResolver.MinStrength(Weapon(9, 0), Wearer(withShield: false)));
            Assert.AreEqual(9, WeaponResolver.MinStrength(Weapon(9, 0), Wearer(withShield: true)));
        }

        [Test]
        public void TwoHanded_WithTheShieldSlotTaken_AsksFourMore()
        {
            Assert.AreEqual(13, WeaponResolver.MinStrength(Weapon(9, TwoHanded), Wearer(withShield: true)));
            Assert.AreEqual(9, WeaponResolver.MinStrength(Weapon(9, TwoHanded), Wearer(withShield: false)));
        }

        [Test]
        public void AFixedCountOfHands_ChangesNothing()
        {
            Assert.AreEqual(9, WeaponResolver.MinStrength(Weapon(9, HandCountFixed), Wearer(withShield: false)));
            Assert.AreEqual(9, WeaponResolver.MinStrength(Weapon(9, TwoHanded | HandCountFixed), Wearer(withShield: true)));
        }

        [Test]
        public void WhatIsNoWeapon_AsksOne()
        {
            var plain = new GameObject("plain").AddComponent<WorldObject>();
            plain.transform.SetParent(_go.transform);
            Assert.AreEqual(1, WeaponResolver.MinStrength(plain, null));
        }
    }
}
