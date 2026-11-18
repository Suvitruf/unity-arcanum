using System;
using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Table and key-range selection of the generated-dialog lines (dialog.c
    /// <c>dialog_copy_*_msg</c>): which <c>gd_*.mes</c> a line comes from for a given pair of speakers, and
    /// the social-class / race / story-state key arithmetic.</summary>
    public class GeneratedDialogTests
    {
        private readonly List<string> _loaded = new List<string>();

        // Every table answers any key with "<table>:<key>" for the keys listed, so a test can read back
        // which table and key the picker landed on.
        private GeneratedDialog Tables(params int[] keys)
        {
            _loaded.Clear();
            return new GeneratedDialog(name =>
            {
                _loaded.Add(name);
                var entries = new List<KeyValuePair<int, string>>();
                foreach (int key in keys) entries.Add(new KeyValuePair<int, string>(key, name + ":" + key));
                return new MesFile(entries);
            }, new Random(1));
        }

        [Test]
        public void TableNames_AreTheEngines32()
        {
            Assert.AreEqual(32, GeneratedDialog.TableNames.Count);
            Assert.AreEqual("mes/gd_pc2m.mes", GeneratedDialog.TablePath(GeneratedDialog.TableNames[0]));
            CollectionAssert.AllItemsAreUnique(GeneratedDialog.TableNames);
        }

        [Test]
        public void PcGeneric_PicksByNpcGenderAndPcDumbness()
        {
            GeneratedDialog gd = Tables(400);
            Assert.AreEqual("gd_pc2m:400", gd.PcGeneric(new DialogSpeakers(pcMale: true, npcMale: true), 400, 499));
            Assert.AreEqual("gd_pc2f:400", gd.PcGeneric(new DialogSpeakers(pcMale: true, npcMale: false), 400, 499));
            Assert.AreEqual("gd_dumb_pc2m:400",
                gd.PcGeneric(new DialogSpeakers(pcMale: false, npcMale: true, pcDumb: true), 400, 499));
            Assert.AreEqual("gd_dumb_pc2f:400",
                gd.PcGeneric(new DialogSpeakers(pcMale: false, npcMale: false, pcDumb: true), 400, 499));
        }

        [Test]
        public void Pick_StaysInsideTheRange_AndIsEmptyWhenTheRangeIs()
        {
            GeneratedDialog gd = Tables(399, 400, 401, 402, 500);
            var seen = new HashSet<string>();
            for (int i = 0; i < 60; i++) seen.Add(gd.PcGeneric(new DialogSpeakers(true, true), 400, 499));
            CollectionAssert.AreEquivalent(new[] { "gd_pc2m:400", "gd_pc2m:401", "gd_pc2m:402" }, seen);
            Assert.AreEqual("", gd.PcGeneric(new DialogSpeakers(true, true), 600, 699));
        }

        [Test]
        public void PcClassSpecific_OffsetsBySocialClass()
        {
            GeneratedDialog gd = Tables(1000, 1150);
            Assert.AreEqual("gd_cls_pc2m:1000", gd.PcClassSpecific(new DialogSpeakers(true, true), 1000));
            Assert.AreEqual("gd_cls_pc2f:1150",
                gd.PcClassSpecific(new DialogSpeakers(true, false, npcSocialClass: 3), 1000));
            Assert.AreEqual("gd_cls_dumb_pc2m:1150",
                gd.PcClassSpecific(new DialogSpeakers(true, true, pcDumb: true, npcSocialClass: 3), 1000));
        }

        [Test]
        public void NpcClassSpecific_UsesSpeakerDirection_AndDumbNpcHasNoClassOffset()
        {
            GeneratedDialog gd = Tables(3000, 3100);
            Assert.AreEqual("gd_cls_m2f:3100",
                gd.NpcClassSpecific(new DialogSpeakers(pcMale: false, npcMale: true, npcSocialClass: 2), 3000));
            Assert.AreEqual("gd_cls_f2m:3000",
                gd.NpcClassSpecific(new DialogSpeakers(pcMale: true, npcMale: false), 3000));
            Assert.AreEqual("gd_cls_dumb_f2f:3000",
                gd.NpcClassSpecific(new DialogSpeakers(false, false, npcDumb: true, npcSocialClass: 2), 3000));
        }

        [Test]
        public void NpcRaceSpecific_OffsetsByPcRaceOnlyWhenRacesDiffer()
        {
            GeneratedDialog gd = Tables(1000, 1100);
            Assert.AreEqual("gd_rce_m2m:1000",
                gd.NpcRaceSpecific(new DialogSpeakers(true, true, pcRace: 1, npcRace: 1), 1000));
            Assert.AreEqual("gd_rce_m2m:1100",
                gd.NpcRaceSpecific(new DialogSpeakers(true, true, pcRace: 1, npcRace: 0), 1000));
            Assert.AreEqual("gd_rce_dumb_m2m:1000",
                gd.NpcRaceSpecific(new DialogSpeakers(true, true, npcDumb: true, pcRace: 1, npcRace: 0), 1000));
        }

        [Test]
        public void NpcGeneric_UsesSpeakerDirection()
        {
            GeneratedDialog gd = Tables(100);
            Assert.AreEqual("gd_npc_f2f:100", gd.NpcGeneric(new DialogSpeakers(false, false), 100, 199));
            Assert.AreEqual("gd_npc_m2m:100", gd.NpcGeneric(new DialogSpeakers(true, true), 100, 199));
        }

        [Test]
        public void Story_KeysByStateAndNpcRace()
        {
            GeneratedDialog gd = Tables(1703, 302);
            Assert.AreEqual("gd_pc2m:1703", gd.PcStory(new DialogSpeakers(true, true), 3));
            // Retail (0x41A440): a male NPC speaking to a male PC reads gd_sto_m2m.
            Assert.AreEqual("gd_sto_m2m:302", gd.NpcStory(new DialogSpeakers(true, true, npcRace: 2), 3));
            Assert.AreEqual("gd_sto_m2f:302", gd.NpcStory(new DialogSpeakers(false, true, npcRace: 2), 3));
            Assert.AreEqual("gd_sto_f2m:302", gd.NpcStory(new DialogSpeakers(true, false, npcRace: 2), 3));
            Assert.AreEqual("", gd.NpcStory(new DialogSpeakers(true, true, npcRace: 9), 3));
        }

        [Test]
        public void OverrideLines_MatchTheEngine()
        {
            Assert.AreEqual(10000, GeneratedDialog.ClassOverrideLine(1000));
            Assert.AreEqual(10013, GeneratedDialog.ClassOverrideLine(14000));
            Assert.AreEqual(11000, GeneratedDialog.RaceOverrideLine(1000));
            Assert.AreEqual(12000, GeneratedDialog.GenericOverrideLine(100));
            Assert.AreEqual(12042, GeneratedDialog.GenericOverrideLine(4300));
            Assert.AreEqual(10007, GeneratedDialog.StoryOverrideLine(7));
        }

        [Test]
        public void Tables_LoadLazilyAndOnce()
        {
            GeneratedDialog gd = Tables(1);
            Assert.AreEqual(0, _loaded.Count);
            gd.PcGeneric(new DialogSpeakers(true, true), 1, 99);
            gd.PcGeneric(new DialogSpeakers(true, true), 1, 99);
            CollectionAssert.AreEqual(new[] { "gd_pc2m" }, _loaded);
        }
    }
}
