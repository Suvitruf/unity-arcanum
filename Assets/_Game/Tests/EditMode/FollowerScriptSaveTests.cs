using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerScriptSaveTests
    {
        private static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [Test]
        public void PortraitColumnDefaultsToOpenAndSurvivesSnapshotAndJson()
        {
            var save = JsonConvert.DeserializeObject<WorldSaveData>("{}");
            Assert.IsFalse(save.FollowersFolded);
            Assert.AreEqual(0, save.FirstFollower);
            save.FollowersFolded = true;
            save.FirstFollower = 2;
            WorldSaveData copy = JsonConvert.DeserializeObject<WorldSaveData>(JsonConvert.SerializeObject(save.Clone()));
            Assert.IsTrue(copy.FollowersFolded);
            Assert.AreEqual(2, copy.FirstFollower);
        }

        private WorldObject Follower()
        {
            var obj = new GameObject("cross-map follower scripts");
            obj.SetActive(false);
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Oid = "FOLLOWER:original-mob";
            body.Type = ObjectType.Npc;
            body.IsFollower = true;
            body.EnsureCritter();
            return body;
        }

        private static FollowerRecord Capture(WorldObject follower)
        {
            var record = new FollowerRecord { Oid = follower.Oid };
            typeof(ArcanumSectorDemo).GetMethod("CaptureFollowerScripts", PrivateStatic)
                .Invoke(null, new object[] { follower, record });
            return record;
        }

        private static void Restore(WorldObject follower, FollowerRecord record)
            => typeof(ArcanumSectorDemo).GetMethod("RestoreFollowerScripts", PrivateStatic)
                .Invoke(null, new object[] { follower, record });

        private static FollowerRecord Json(FollowerRecord record)
            => JsonConvert.DeserializeObject<FollowerRecord>(JsonConvert.SerializeObject(record));

        [Test]
        public void CrossMapJsonReload_RestoresAllAttachmentsLocalStateAndFirstHeartbeatWithoutBaseline()
        {
            WorldObject original = Follower();
            original.FirstHeartbeatDone = true;
            foreach (Sap sap in AttachmentPoints)
            {
                original.SetScriptNumber(sap, (int)sap % 4 == 0 ? 0 : 4100 + (int)sap);
                original.ScriptSlot((int)sap).Flags = 0x80000000u | (uint)sap;
                original.ScriptSlot((int)sap).Counters = 0xFF030200u | (uint)sap;
            }
            FollowerRecord saved = Json(Capture(original));
            Assert.AreEqual(36, saved.ScriptNumbers.Count);
            Object.DestroyImmediate(original.gameObject);
            WorldObject recreated = Follower();
            foreach (Sap sap in AttachmentPoints) recreated.SetScriptNumber(sap, 5000 + (int)sap);

            Restore(recreated, saved);

            Assert.IsTrue(recreated.FirstHeartbeatDone);
            foreach (Sap sap in AttachmentPoints)
            {
                Assert.AreEqual((int)sap % 4 == 0 ? 0 : 4100 + (int)sap, recreated.ScriptNumber(sap), sap.ToString());
                Assert.AreEqual(0x80000000u | (uint)sap, recreated.ScriptSlot((int)sap).Flags, sap.ToString());
                Assert.AreEqual(0xFF030200u | (uint)sap, recreated.ScriptSlot((int)sap).Counters, sap.ToString());
            }
            Assert.AreEqual(recreated.DialogNum, ((NpcCharacter)recreated.Critter).DialogNum);
        }

        [Test]
        public void ExplicitRemovalZeroedLocalsAndPendingFirstHeartbeatSurviveRepeatedReloads()
        {
            WorldObject follower = Follower();
            follower.SetScriptNumber(Sap.StartCombat, 0);
            follower.ScriptSlot((int)Sap.StartCombat).Flags = 0;
            follower.ScriptSlot((int)Sap.StartCombat).Counters = 0;
            follower.FirstHeartbeatDone = false;
            for (int pass = 0; pass < 2; pass++)
            {
                FollowerRecord saved = Json(Capture(follower));
                WorldObject next = Follower();
                next.SetScriptNumber(Sap.StartCombat, 1818);
                next.ScriptSlot((int)Sap.StartCombat).Flags = uint.MaxValue;
                next.ScriptSlot((int)Sap.StartCombat).Counters = uint.MaxValue;
                next.FirstHeartbeatDone = true;
                Restore(next, saved);
                Assert.AreEqual(0, next.ScriptNumber(Sap.StartCombat));
                Assert.AreEqual(0u, next.ScriptSlot((int)Sap.StartCombat).Flags);
                Assert.AreEqual(0u, next.ScriptSlot((int)Sap.StartCombat).Counters);
                Assert.IsFalse(next.FirstHeartbeatDone);
                follower = next;
            }
        }

        [Test]
        public void LegacyRecord_PreservesAuthoredOtherScriptsLocalsAndFirstHeartbeatAndRestoresDialog()
        {
            WorldObject follower = Follower();
            follower.SetScriptNumber(Sap.TakingDamage, 555);
            follower.ScriptSlot((int)Sap.TakingDamage).Flags = 33;
            follower.ScriptSlot((int)Sap.TakingDamage).Counters = 44;
            follower.FirstHeartbeatDone = true;
            FollowerRecord legacy = Json(new FollowerRecord { DialogNum = 777 });
            Assert.IsNull(legacy.ScriptNumbers);
            Assert.IsNull(legacy.ScriptSlots);
            Assert.IsNull(legacy.FirstHeartbeatDone);

            Restore(follower, legacy);

            Assert.AreEqual(555, follower.ScriptNumber(Sap.TakingDamage));
            Assert.AreEqual(33u, follower.ScriptSlot((int)Sap.TakingDamage).Flags);
            Assert.AreEqual(44u, follower.ScriptSlot((int)Sap.TakingDamage).Counters);
            Assert.IsTrue(follower.FirstHeartbeatDone);
            Assert.AreEqual(777, follower.DialogNum);
            Assert.AreEqual(777, ((NpcCharacter)follower.Critter).DialogNum);
            legacy.ScriptNumbers = new Dictionary<int, int>();
            legacy.ScriptSlots = new Dictionary<int, long>();
            Restore(follower, legacy);
            Assert.AreEqual(0, follower.ScriptNumber(Sap.TakingDamage));
            Assert.AreEqual(0, follower.DialogNum); // explicit complete overlay takes precedence over legacy field
            Assert.AreEqual(0u, follower.ScriptSlot((int)Sap.TakingDamage).Counters);
        }

        [Test]
        public void FollowerAndWorldClonesIsolateAttachmentDictionaries()
        {
            WorldObject follower = Follower();
            follower.SetScriptNumber(Sap.WieldOn, 900);
            follower.ScriptSlot((int)Sap.WieldOn).Flags = 5;
            follower.ScriptSlot((int)Sap.WieldOn).Counters = 6;
            follower.FirstHeartbeatDone = true;
            FollowerRecord original = Capture(follower);
            FollowerRecord clone = original.Clone();
            var world = new WorldSaveData();
            world.Followers.Add(original);
            FollowerRecord worldClone = world.Clone().Followers[0];
            foreach (FollowerRecord copy in new[] { clone, worldClone })
            {
                copy.ScriptNumbers[(int)Sap.WieldOn] = 0;
                copy.ScriptSlots[(int)Sap.WieldOn] = 0;
                copy.FirstHeartbeatDone = false;
            }
            follower.SetScriptNumber(Sap.WieldOn, 0);
            follower.ScriptSlot((int)Sap.WieldOn).Counters = 0;
            Assert.AreEqual(900, original.ScriptNumbers[(int)Sap.WieldOn]);
            Assert.AreEqual(5L | (6L << 32), original.ScriptSlots[(int)Sap.WieldOn]);
            Assert.AreEqual(true, original.FirstHeartbeatDone);
        }

        [Test]
        public void RestoreFollowerInventory_AppliesScriptOverlayBeforeConsumingCrossMapRecord()
        {
            var root = new GameObject("follower restore host");
            root.SetActive(false);
            _objects.Add(root);
            ArcanumSectorDemo demo = root.AddComponent<ArcanumSectorDemo>();
            WorldObject follower = Follower();
            follower.SetScriptNumber(Sap.EnterCombat, 111);
            var record = new FollowerRecord
            {
                Oid = follower.Oid,
                DialogNum = 999,
                ScriptNumbers = new Dictionary<int, int> { [(int)Sap.EnterCombat] = 0, [(int)Sap.TakingDamage] = 777 },
                ScriptSlots = new Dictionary<int, long> { [(int)Sap.TakingDamage] = 9L | (10L << 32) },
                FirstHeartbeatDone = true,
                LeaderOid = "NPC_LEADER",
                FollowerOids = new List<string> { "second", "first" },
                MagickPointsBase = 0,
                TechPointsBase = 11,
            };
            var data = new CharacterSaveData();
            data.World.Followers.Add(Json(record));
            var saves = new SaveSystem(); // no Init: this fixture performs no disk IO or worker startup
            PropertyInfo saveData = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Data));
            saveData.SetValue(saves, data);
            typeof(ArcanumSectorDemo).GetField("_saves", PrivateInstance).SetValue(demo, saves);
            try
            {
                typeof(ArcanumSectorDemo).GetMethod("RestoreFollowerInventory", PrivateInstance)
                    .Invoke(demo, new object[] { follower });
                Assert.AreEqual(0, follower.ScriptNumber(Sap.EnterCombat));
                Assert.AreEqual(777, follower.ScriptNumber(Sap.TakingDamage));
                Assert.AreEqual(9u, follower.ScriptSlot((int)Sap.TakingDamage).Flags);
                Assert.AreEqual(10u, follower.ScriptSlot((int)Sap.TakingDamage).Counters);
                Assert.IsTrue(follower.FirstHeartbeatDone);
                Assert.AreEqual("NPC_LEADER", follower.LeaderOid);
                CollectionAssert.AreEqual(new[] { "second", "first" }, follower.FollowerOids);
                Assert.AreEqual(0, follower.Critter.BaseMagickPoints);
                Assert.AreEqual(11, follower.Critter.BaseTechPoints);
                Assert.IsEmpty(data.World.Followers);
            }
            finally
            {
                saveData.SetValue(saves, null); // keep shutdown from writing an uninitialized save path
                saves.Dispose();
            }
        }
    }
}
