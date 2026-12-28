using System.Collections.Generic;
using System.Linq;
using System.Text;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Saves;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Rules\map.patch (map.c, retail 0x410D10 and 0x411940): corrections of single objects by id.</summary>
    public sealed class ObjectPatchTests
    {
        private const string Guid = "G_49794656_F91D_4271_8EF8_8A697F9EA583";

        // OID_TYPE_GUID, its padding, and the GUID with its first three groups low byte first.
        private static readonly byte[] Oid =
        {
            2, 0, 0, 0, 0, 0, 0, 0, 0x56, 0x46, 0x79, 0x49, 0x1D, 0xF9, 0x71, 0x42, 0x8E, 0xF8, 0x8A, 0x69, 0x7F, 0x9E, 0xA5, 0x83,
        };

        private static ObjectPatch Patch(params string[] lines)
            => ObjectPatch.Read(Encoding.ASCII.GetBytes("# comment\r\n\r\n" + string.Join("\r\n", lines.Select(line => Guid + ": " + line)) + "\r\n"));

        private static ObjectInstance Record(ObjectType type, int? flags = null) => new ObjectInstance(type, 1, null, null, 0, 0, oid: Oid, flags: flags);

        private static ScriptFile Script(int number)
        {
            if (number != 3089) return null;
            var file = new ScriptFile { HeaderFlags = 5 };
            file.Counters[0] = 7;
            return file;
        }

        [Test]
        public void ALineFindsItsObjectByTheBytesOfTheId()
        {
            ObjectInstance record = Record(ObjectType.Npc);
            Assert.IsTrue(Patch("faction 12").Apply(record, null, null));
            Assert.AreEqual(12, record.Faction);
            byte[] other = (byte[])Oid.Clone();
            other[23]++;
            var stranger = new ObjectInstance(ObjectType.Npc, 1, null, null, 0, 0, oid: other);
            Assert.IsFalse(Patch("faction 12").Apply(stranger, null, null));
            Assert.IsNull(stranger.Faction);
        }

        [Test]
        public void SeveralAttributesOfOneLineAndSeveralLinesOfOneObjectAllCount()
        {
            ObjectInstance record = Record(ObjectType.Npc);
            Patch("internal_name 801 origin 0 alignment -250", "daystand 32319 62515 nightstand 60 78").Apply(record, null, null);
            Assert.AreEqual(801, record.NameIndex);
            Assert.AreEqual(0, record.Origin);
            Assert.AreEqual(-250, record.StatBase[19]);
            Assert.AreEqual(32319L | (62515L << 32), record.StandpointDay);
            Assert.AreEqual(60L | (78L << 32), record.StandpointNight);
        }

        [Test]
        public void AFlagIsRaisedOrLoweredWhateverTheCaseOfItsName()
        {
            ObjectInstance record = Record(ObjectType.Npc, flags: 0x4030);
            record.NpcFlags = 0x3002;
            Patch("obj_flag OF_OFF critter_flag ocf_no_flee npc_flag !ONF_WANDERS npc_flag !onf_wanders_in_dark npc_flag onf_aloof").Apply(record, null, null);
            Assert.AreEqual(0x4032, record.Flags);
            Assert.AreEqual(1 << 27, record.CritterFlags);
            Assert.AreEqual(0x20002, record.NpcFlags);
        }

        [Test]
        public void AnUnknownFlagChangesNothingAndAnUnknownAttributeEndsTheLine()
        {
            ObjectInstance record = Record(ObjectType.Weapon);
            record.ItemFlags = 17;
            Patch("item_flag OIF_NONSENSE item_flag OIF_HEXED colour 3 item_flag OIF_IS_MAGICAL").Apply(record, null, null);
            Assert.AreEqual(17 | 0x40, record.ItemFlags);
        }

        [Test]
        public void AScriptIsAttachedWithTheHeaderOfItsFileAndOneThatIsNotThereIsNot()
        {
            ObjectInstance record = Record(ObjectType.Npc);
            record.ScriptAttachments = new List<ObjectScriptAttachment> { new ObjectScriptAttachment { AttachmentPoint = 9, Number = 30009 } };
            Patch("script 19 3089 script 9 0 script 12 4").Apply(record, null, Script);
            Assert.AreEqual(3089, record.HeartbeatScriptNum);
            CollectionAssert.AreEquivalent(new[] { (9, 30009, 0u, 0u), (19, 3089, 5u, 7u) },
                record.ScriptAttachments.Select(slot => (slot.AttachmentPoint, slot.Number, slot.Flags, slot.Counters)));
        }

        [TestCase(5, 5)]                   // Donn Throgg: no training yet, expert is two steps up
        [TestCase(3 | 1 << 6, 3 | 2 << 6)] // an apprentice at level 12
        [TestCase(2 | 1 << 6, 2 | 1 << 6)] // … and one at level 8: an expert needs 9
        public void TrainingGoesUpOneStepForASkillGoodEnough(int stored, int expected)
        {
            ObjectInstance record = Record(ObjectType.Npc);
            record.TechSkills = new[] { 0, stored, 0, 0 };
            Patch("training st_expert ts_firearms critter_flag ocf_no_flee").Apply(record, null, null);
            Assert.AreEqual(expected, record.TechSkills[1]);
            Assert.AreEqual(1 << 27, record.CritterFlags, "the rest of the line is read either way");
        }

        [Test]
        public void AWeaponTakesTheAdjustmentAndKeepsTheRestOfItsPrototype()
        {
            ObjectInstance record = Record(ObjectType.Weapon);
            Patch("magic_hit_adjust 5").Apply(record, null, null);
            WeaponFields weapon = ObjectInstanceReader.ResolveWeapon(record, new WeaponFields { BonusToHit = 3, Range = 4 });
            Assert.AreEqual((5, 3, 4), (weapon.MagicHitAdjustment, weapon.BonusToHit, weapon.Range));
        }

        [Test]
        public void ThePatchHasTheLastWordOverWhatASaveChanged()
        {
            string key = ObjectInstance.OidKey(Oid);
            var saved = new ObjectDelta
            {
                Off = false,
                ObjectFlags = 0x4030,
                NpcFlags = 0x3002,
                Alignment = 40,
                StandpointDay = 1,
                HpDamage = 6,
                ScriptNumbers = new Dictionary<int, int> { { 19, 0 }, { 12, 44 } },
                HeartbeatRemoved = true,
            };
            var world = new WorldSaveData { Maps = new Dictionary<string, Dictionary<string, ObjectDelta>> { { "maps/a", new Dictionary<string, ObjectDelta> { { key, saved } } } } };
            var deltas = new WorldDeltas();
            deltas.LoadFrom(world);
            deltas.Patch("maps/b", Patch("obj_flag OF_OFF"), Script);
            Assert.AreSame(saved, deltas.RecordsFor("maps/a")[key], "another map is left alone");

            deltas.Patch("maps/a", Patch("script 19 3089 obj_flag OF_OFF npc_flag !ONF_WANDERS alignment -250 daystand 3 4"), Script);
            ObjectDelta patched = deltas.RecordsFor("maps/a")[key];
            Assert.AreEqual(true, patched.Off);
            Assert.AreEqual(0x4032u, patched.ObjectFlags);
            Assert.AreEqual(0x2002, patched.NpcFlags);
            Assert.IsNull(patched.Alignment);
            Assert.IsNull(patched.StandpointDay);
            Assert.IsNull(patched.HeartbeatRemoved);
            Assert.AreEqual(6, patched.HpDamage, "what the patch does not name stays");
            CollectionAssert.AreEqual(new[] { 12 }, patched.ScriptNumbers.Keys);
            Assert.AreEqual(false, saved.Off, "a stored difference is never written to");
            Assert.AreEqual(2, saved.ScriptNumbers.Count);
        }

        [Test]
        public void ASavedChangeThePatchTakesBackLeavesNoRecord()
        {
            string key = ObjectInstance.OidKey(Oid);
            var deltas = new WorldDeltas();
            deltas.LoadFrom(new WorldSaveData { Maps = new Dictionary<string, Dictionary<string, ObjectDelta>> { { "maps/a", new Dictionary<string, ObjectDelta> { { key, new ObjectDelta { StandpointNight = 9 } } } } } });
            deltas.Patch("maps/a", Patch("nightstand 60 78"), Script);
            CollectionAssert.IsEmpty(deltas.RecordsFor("maps/a").Keys);
        }
    }
}
