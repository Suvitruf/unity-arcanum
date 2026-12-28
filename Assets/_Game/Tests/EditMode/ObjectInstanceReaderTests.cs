using System.IO;
using Arcanum.Formats.Objects;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Surfacing of the in-scope object fields (HP_PTS, ITEM_FLAGS, GOLD_QUANTITY, CRITTER_FLAGS, NPC_FACTION,
    /// portal/container lock-and-key, written text). Builds minimal synthetic <i>instance</i> records — only the
    /// chosen fields' change-bitmap bits are set, so the reader reads exactly those — and asserts the values land
    /// AND the cursor finishes exactly at the record end (no field-walk desync).
    /// </summary>
    public sealed class ObjectInstanceReaderTests
    {
        private const int OdTypeInt32 = 3; // ObjectFieldData.OdType code for OD_TYPE_INT32

        // Every field we newly surface must be INT32 — a wrong ordinal (non-INT32) would desync the walk.
        [Test]
        public void SurfacedFieldsAreInt32()
        {
            int[] fields = { 20, 27, 46, 47, 48, 56, 57, 58, 87, 92, 165, 186, 202, 203, 204, 218, 219, 231, 285, 286, 292 };
            foreach (int f in fields)
                Assert.That(ObjectFieldData.OdType[f], Is.EqualTo(OdTypeInt32), $"field ordinal {f} must be INT32");
        }

        [Test]
        public void SceneryReadsDestroyedArtAndSignedRespawnDelayWithoutDisturbingTheNextField()
        {
            var record = BuildInstance(ObjectType.Scenery, (25, unchecked((int)0xD0000001u)), (69, 0x20), (71, -3));
            int offset = 0;
            var obj = ObjectInstanceReader.Read(record, ref offset);
            Assert.AreEqual(0xD0000001u, obj.DestroyedArtId);
            Assert.AreEqual(-3, obj.SceneryRespawnDelay);
            Assert.AreEqual(0x20, obj.SceneryFlags);
            Assert.AreEqual(record.Length, offset);
        }

        [Test]
        public void ReadsHowThePictureIsLaidDown()
        {
            int offset = 0;
            byte[] record = BuildInstance(ObjectType.Npc, (9, 0x100), (11, 95), (12, 50));
            var obj = ObjectInstanceReader.Read(record, ref offset);
            Assert.AreEqual(0x100u, obj.BlitFlags);
            Assert.AreEqual(95, obj.BlitAlpha);
            Assert.AreEqual(50, obj.BlitScale);
            Assert.AreEqual(record.Length, offset);
            offset = 0;
            Assert.IsNull(ObjectInstanceReader.Read(BuildInstance(ObjectType.Npc), ref offset).BlitScale);
        }

        [Test]
        public void ReadsHowHardATrapIs()
        {
            int offset = 0;
            var trap = ObjectInstanceReader.Read(BuildInstance(ObjectType.Trap, (307, 1), (308, 40)), ref offset);
            Assert.AreEqual(new int?[] { 1, 40 }, new[] { trap.TrapFlags, trap.TrapDifficulty });
        }

        [TestCase(ObjectType.Portal, 49, 42)]
        [TestCase(ObjectType.Portal, 49, 0)]
        [TestCase(ObjectType.Container, 62, -1)]
        public void ReadsNotificationOwnerFromTheCorrectObjectType(ObjectType type, int field, int owner)
        {
            int offset = 0;
            byte[] record = BuildInstance(type, (field, owner));
            Assert.AreEqual(owner, ObjectInstanceReader.Read(record, ref offset).NotifyNpc);
            Assert.AreEqual(record.Length, offset);
            offset = 0;
            Assert.IsNull(ObjectInstanceReader.Read(BuildInstance(type), ref offset).NotifyNpc);
        }

        [TestCase(0)]
        [TestCase(30)]
        public void ReadsUnarmedBonusFromArmor(int bonus)
        {
            byte[] record = BuildInstance(ObjectType.Armor, (158, bonus));
            int offset = 0;
            Assert.AreEqual(bonus, ObjectInstanceReader.Read(record, ref offset).UnarmedBonusDamage);
            Assert.AreEqual(record.Length, offset);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReadsSparseNpcDamagePairsAndPreservesAnExplicitlyEmptyOverride(bool present)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(119); writer.Write(new byte[24]); writer.Write(new byte[24]);
            writer.Write((int)ObjectType.Npc); writer.Write((short)0);
            var bits = new uint[ObjectFieldEngine.DwordCount[(int)ObjectType.Npc]];
            bits[ObjectFieldEngine.ChangeIdx[303]] = ObjectFieldEngine.Mask[303];
            foreach (uint word in bits) writer.Write(word);
            writer.Write(present ? (byte)1 : (byte)0);
            if (present)
            {
                writer.Write(4); writer.Write(3); writer.Write(0);
                writer.Write(2); writer.Write(6); writer.Write(9);
                writer.Write(1); writer.Write(0x103u); // normal min/max, fatigue min
            }
            int offset = 0;
            ObjectInstance instance = ObjectInstanceReader.Read(stream.ToArray(), ref offset);
            Assert.AreEqual(stream.Length, offset);
            int[] expected = present ? new[] { 2, 6, 0, 0, 0, 0, 0, 0, 9, 0 } : System.Array.Empty<int>();
            CollectionAssert.AreEqual(expected, instance.NaturalDamage);
        }

        [Test]
        public void SparseWeaponInheritsRangeAndKeepsExplicitZeroSpeedAndSignedMagicSpeed()
        {
            var proto = new WeaponFields { SpeedFactor = 18, MagicSpeedAdjustment = 7, MagicCritHitChance = 8, MagicCritMissChance = 10, Range = 9, AmmoType = 1 };
            proto.DamageMax[0] = 15;
            byte[] rec = BuildInstance(ObjectType.Weapon, (115, 3), (119, 0), (120, -4), (133, 0));
            int offset = 0;
            WeaponFields result = ObjectInstanceReader.ResolveWeapon(ObjectInstanceReader.Read(rec, ref offset), proto);
            Assert.AreEqual(rec.Length, offset);
            Assert.AreEqual(0, result.SpeedFactor);
            Assert.AreEqual(-4, result.MagicSpeedAdjustment);
            Assert.AreEqual(3, result.MagicHitAdjustment);
            Assert.AreEqual(8, result.MagicCritHitChance);
            Assert.AreEqual(0, result.MagicCritMissChance);
            Assert.AreEqual(9, result.Range);
            Assert.AreEqual(1, result.AmmoType);
            Assert.AreEqual(15, result.DamageMax[0]);
            Assert.AreNotSame(result.DamageMax, proto.DamageMax);
        }

        [Test]
        public void ReadsGoldItemAndCommonFields()
        {
            // Gold (type 8) enumerates common + ITEM parent group + gold group.
            byte[] rec = BuildInstance(ObjectType.Gold, (27, 999), (87, 0x40), (165, 4200)); // HP_PTS, ITEM_FLAGS, GOLD_QUANTITY
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.HpPoints, Is.EqualTo(999));
            Assert.That(inst.ItemFlags, Is.EqualTo(0x40));
            Assert.That(inst.GoldQuantity, Is.EqualTo(4200));
            Assert.That(off, Is.EqualTo(rec.Length), "cursor landed exactly at the record end");
        }

        [Test]
        public void ReadsGenericSkillToolOverridesAndDurabilityWithoutLosingZeroCharges()
        {
            byte[] rec = BuildInstance(ObjectType.Generic, (27, 50), (28, -7), (211, 10), (212, 25), (213, 0));
            int offset = 0;
            ObjectInstance item = ObjectInstanceReader.Read(rec, ref offset);
            Assert.AreEqual(50, item.HpPoints); Assert.AreEqual(-7, item.HpAdjustment);
            Assert.AreEqual(10, item.GenericFlags); Assert.AreEqual(25, item.GenericUsageBonus);
            Assert.AreEqual(0, item.GenericUsageCountRemaining); Assert.AreEqual(rec.Length, offset);
        }

        [Test]
        public void ReadsNpcWaitPatienceSeparatelyFromNpcFlags()
        {
            byte[] rec = BuildInstance(ObjectType.Npc, (280, 0x400), (300, 5));
            int offset = 0;
            ObjectInstance npc = ObjectInstanceReader.Read(rec, ref offset);
            Assert.AreEqual(5, npc.NpcWait); Assert.AreEqual(rec.Length, offset);
        }

        [Test]
        public void ReadsNpcCritterAndFactionFields()
        {
            byte[] rec = BuildInstance(ObjectType.Npc, (27, 30), (218, 0x01), (231, 17), (292, 5)); // HP_PTS, CRITTER_FLAGS, PORTRAIT, FACTION
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.HpPoints, Is.EqualTo(30));
            Assert.That(inst.CritterFlags, Is.EqualTo(0x01));
            Assert.That(inst.Portrait, Is.EqualTo(17));
            Assert.That(inst.Faction, Is.EqualTo(5));
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [TestCase(157, 157)]
        [TestCase(157, 0)]
        [TestCase(0, 0)]
        public void ReadsNpcExperienceWorthAndPool_WithoutLosingExplicitZero(int worth, int pool)
        {
            // Include a later field so a bad field ordinal/width cannot silently desynchronize the record.
            byte[] rec = BuildInstance(ObjectType.Npc, (285, worth), (286, pool), (292, 5));
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.ExperienceWorth, Is.EqualTo(worth));
            Assert.That(inst.ExperiencePool, Is.EqualTo(pool));
            Assert.That(inst.Faction, Is.EqualTo(5));
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [TestCase(285)]
        [TestCase(286)]
        public void NpcExperienceOverrides_AreIndependentlyNullable(int field)
        {
            byte[] rec = BuildInstance(ObjectType.Npc, (field, 0));
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.ExperienceWorth, Is.EqualTo(field == 285 ? (int?)0 : null));
            Assert.That(inst.ExperiencePool, Is.EqualTo(field == 286 ? (int?)0 : null));
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [Test]
        public void AbsentNpcExperienceFields_RemainNullForPrototypeInheritance()
        {
            byte[] rec = BuildInstance(ObjectType.Npc);
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.ExperienceWorth, Is.Null);
            Assert.That(inst.ExperiencePool, Is.Null);
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [Test]
        public void ReadsPortalLockAndKey()
        {
            byte[] rec = BuildInstance(ObjectType.Portal, (46, 0x02), (47, 25), (48, 1234)); // FLAGS, LOCK_DIFFICULTY, KEY_ID
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.PortalFlags, Is.EqualTo(0x02));
            Assert.That(inst.LockDifficulty, Is.EqualTo(25));
            Assert.That(inst.KeyId, Is.EqualTo(1234));
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [Test]
        public void ReadsSpellFlagsAndManaStore_WithoutLosingHighBitsOrExplicitZero()
        {
            byte[] rec = BuildInstance(ObjectType.Weapon, (20, unchecked((int)0x80000400u)), (92, 0));
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.SpellFlags, Is.EqualTo(0x80000400u));
            Assert.That(inst.ManaStore, Is.EqualTo(0));
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        [Test]
        public void AbsentFieldsAreNull()
        {
            byte[] rec = BuildInstance(ObjectType.Gold); // no overridden fields
            int off = 0;
            ObjectInstance inst = ObjectInstanceReader.Read(rec, ref off);
            Assert.That(inst.HpPoints, Is.Null);
            Assert.That(inst.GoldQuantity, Is.Null);
            Assert.That(inst.ItemFlags, Is.Null);
            Assert.That(inst.SpellFlags, Is.Null);
            Assert.That(inst.ManaStore, Is.Null);
            Assert.That(off, Is.EqualTo(rec.Length));
        }

        // Builds a minimal instance: header + the type's change bitmap (bits set for the given fields) + each
        // field's INT32 value. Fields MUST be passed in field-enum order (ascending ordinal works here, since each
        // is either a common field or in one of the type's groups). Uses the real engine tables via InternalsVisibleTo.
        private static byte[] BuildInstance(ObjectType type, params (int fld, int val)[] int32Fields)
        {
            int typeRaw = (int)type;
            int ndw = ObjectFieldEngine.DwordCount[typeRaw];
            var field48 = new uint[ndw];
            foreach (var (fld, _) in int32Fields)
                field48[ObjectFieldEngine.ChangeIdx[fld]] |= ObjectFieldEngine.Mask[fld];

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(119);          // version
            w.Write(new byte[24]); // prototype_oid
            w.Write(new byte[24]); // object_oid
            w.Write(typeRaw);      // type
            w.Write((short)0);     // num_fields (instance only; value unused by the reader)
            foreach (uint d in field48) w.Write(d);
            foreach (var (_, val) in int32Fields) w.Write(val); // only the set fields, in enum order
            return ms.ToArray();
        }
    }
}
