using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class PlayerScriptSaveTests
    {
        private static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private WorldObject Player()
        {
            var obj = new GameObject("player script overlay");
            obj.SetActive(false);
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Type = ObjectType.Pc;
            body.Oid = "PLAYER";
            return body;
        }

        private static void Capture(WorldObject player, WorldSaveData save)
            => typeof(ArcanumSectorDemo).GetMethod("CapturePlayerScripts", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { player, save });

        private static void Restore(WorldObject player, WorldSaveData save)
            => typeof(ArcanumSectorDemo).GetMethod("RestorePlayerScripts", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { player, save });

        private static WorldSaveData Json(WorldSaveData save)
            => JsonConvert.DeserializeObject<WorldSaveData>(JsonConvert.SerializeObject(save));

        [Test]
        public void JsonReload_RestoresEveryPlayerAttachmentIncludingRemovalAndHighLocalCounterBits()
        {
            WorldObject original = Player();
            original.FollowerOids = new List<string> { "follower-b", "follower-a" };
            foreach (Sap sap in AttachmentPoints)
            {
                original.SetScriptNumber(sap, (int)sap % 3 == 0 ? 0 : 4000 + (int)sap);
                original.ScriptSlot((int)sap).Flags = 0x80000000u | (uint)sap;
                original.ScriptSlot((int)sap).Counters = 0xFF030200u | (uint)sap;
            }
            var saved = new WorldSaveData();
            Capture(original, saved);
            saved = Json(saved);
            Assert.AreEqual(AttachmentPoints.Length, saved.PlayerScriptNumbers.Count);
            Assert.AreEqual(AttachmentPoints.Length, saved.PlayerScriptSlots.Count);
            WorldObject restored = Player();
            foreach (Sap sap in AttachmentPoints) restored.SetScriptNumber(sap, 7000 + (int)sap);

            Restore(restored, saved);
            CollectionAssert.AreEqual(original.FollowerOids, restored.FollowerOids);
            Assert.AreNotSame(saved.PlayerFollowerOids, restored.FollowerOids);

            foreach (Sap sap in AttachmentPoints)
            {
                Assert.AreEqual(original.ScriptNumber(sap), restored.ScriptNumber(sap), sap.ToString());
                Assert.AreEqual(original.ScriptSlot((int)sap).Flags, restored.ScriptSlot((int)sap).Flags, sap.ToString());
                Assert.AreEqual(original.ScriptSlot((int)sap).Counters, restored.ScriptSlot((int)sap).Counters, sap.ToString());
            }
        }

        [Test]
        public void ScriptReplacementThenRemovalAndZeroedLocalsSurviveRepeatedSaves()
        {
            WorldObject player = Player();
            player.SetScriptNumber(Sap.TakingDamage, 1200);
            player.ScriptSlot((int)Sap.TakingDamage).Flags = uint.MaxValue;
            player.ScriptSlot((int)Sap.TakingDamage).Counters = uint.MaxValue;
            player.SetScriptNumber(Sap.TakingDamage, 2200);
            var saved = new WorldSaveData();
            Capture(player, saved);
            WorldObject replacement = Player();
            Restore(replacement, Json(saved));
            Assert.AreEqual(2200, replacement.ScriptNumber(Sap.TakingDamage));
            Assert.AreEqual(uint.MaxValue, replacement.ScriptSlot((int)Sap.TakingDamage).Counters);

            replacement.SetScriptNumber(Sap.TakingDamage, 0);
            replacement.ScriptSlot((int)Sap.TakingDamage).Flags = 0;
            replacement.ScriptSlot((int)Sap.TakingDamage).Counters = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                Capture(replacement, saved);
                WorldObject next = Player();
                next.SetScriptNumber(Sap.TakingDamage, 1200);
                next.ScriptSlot((int)Sap.TakingDamage).Flags = uint.MaxValue;
                next.ScriptSlot((int)Sap.TakingDamage).Counters = uint.MaxValue;
                Restore(next, Json(saved));
                Assert.AreEqual(0, next.ScriptNumber(Sap.TakingDamage));
                Assert.AreEqual(0u, next.ScriptSlot((int)Sap.TakingDamage).Flags);
                Assert.AreEqual(0u, next.ScriptSlot((int)Sap.TakingDamage).Counters);
                replacement = next;
            }
        }

        [Test]
        public void LegacyMissingOverlayPreservesDefaultsWhileExplicitEmptyOverlayClearsThem()
        {
            WorldObject player = Player();
            player.SetScriptNumber(Sap.Use, 1300);
            player.FollowerOids = new List<string> { "authored-follower" };
            player.SetScriptNumber(Sap.CriticalMiss, 1301);
            player.ScriptSlot((int)Sap.Use).Flags = 17;
            player.ScriptSlot((int)Sap.CriticalMiss).Counters = 23;
            var legacy = Json(new WorldSaveData());
            Assert.IsNull(legacy.PlayerScriptNumbers);
            Assert.IsNull(legacy.PlayerScriptSlots);
            Restore(player, legacy);
            Assert.AreEqual(1300, player.ScriptNumber(Sap.Use));
            Assert.AreEqual(1301, player.ScriptNumber(Sap.CriticalMiss));
            Assert.AreEqual(17u, player.ScriptSlot((int)Sap.Use).Flags);
            Assert.AreEqual(23u, player.ScriptSlot((int)Sap.CriticalMiss).Counters);
            CollectionAssert.AreEqual(new[] { "authored-follower" }, player.FollowerOids);

            legacy.PlayerScriptNumbers = new Dictionary<int, int>();
            legacy.PlayerScriptSlots = new Dictionary<int, long>();
            legacy.PlayerFollowerOids = new List<string>();
            Restore(player, Json(legacy));
            Assert.AreEqual(0, player.ScriptNumber(Sap.Use));
            Assert.AreEqual(0, player.ScriptNumber(Sap.CriticalMiss));
            Assert.AreEqual(0u, player.ScriptSlot((int)Sap.Use).Flags);
            Assert.AreEqual(0u, player.ScriptSlot((int)Sap.CriticalMiss).Counters);
            Assert.IsEmpty(player.FollowerOids);
        }

        [Test]
        public void CaptureAndWorldCloneDoNotSharePlayerScriptDictionariesOrLiveSlots()
        {
            WorldObject player = Player();
            player.SetScriptNumber(Sap.Dying, 1999);
            player.ScriptSlot((int)Sap.Dying).Flags = 11;
            player.ScriptSlot((int)Sap.Dying).Counters = 22;
            var saved = new WorldSaveData();
            Capture(player, saved);
            WorldSaveData clone = saved.Clone();
            clone.PlayerScriptNumbers[(int)Sap.Dying] = 0;
            clone.PlayerScriptSlots[(int)Sap.Dying] = 0;
            player.SetScriptNumber(Sap.Dying, 0);
            player.ScriptSlot((int)Sap.Dying).Counters = 0;

            Assert.AreEqual(1999, saved.PlayerScriptNumbers[(int)Sap.Dying]);
            Assert.AreEqual(11L | (22L << 32), saved.PlayerScriptSlots[(int)Sap.Dying]);
            Restore(player, saved);
            Assert.AreEqual(1999, player.ScriptNumber(Sap.Dying));
            Assert.AreEqual(22u, player.ScriptSlot((int)Sap.Dying).Counters);
            saved.PlayerScriptSlots[(int)Sap.Dying] = 0;
            Assert.AreEqual(22u, player.ScriptSlot((int)Sap.Dying).Counters);
        }
    }
}
