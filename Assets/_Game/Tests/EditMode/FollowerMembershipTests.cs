using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerMembershipTests
    {
        private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<GameObject> _objects = new List<GameObject>();

        private WorldObject Body(string oid, ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(oid);
            go.SetActive(false);
            _objects.Add(go);
            WorldObject obj = go.AddComponent<WorldObject>();
            obj.Oid = oid;
            obj.Type = type;
            return obj;
        }

        private ArcanumSectorDemo Host(WorldObject player, params WorldObject[] objects)
        {
            var go = new GameObject("follower membership host");
            go.SetActive(false);
            _objects.Add(go);
            ArcanumSectorDemo host = go.AddComponent<ArcanumSectorDemo>();
            var world = new WorldState();
            foreach (WorldObject obj in objects) { world.Register(obj); world.RegisterByOid(obj); }
            typeof(ArcanumSectorDemo).GetField("_worldState", PrivateInstance).SetValue(host, world);
            typeof(ArcanumSectorDemo).GetField("_playerObject", PrivateInstance).SetValue(host, player);
            return host;
        }

        private static IEnumerable<WorldObject> Followers(ArcanumSectorDemo host, WorldObject leader, bool recursive = false)
            => (IEnumerable<WorldObject>)typeof(ArcanumSectorDemo)
                .GetMethod(recursive ? "AllFollowersOf" : "DirectFollowersOf", PrivateInstance).Invoke(host, new object[] { leader });

        private static void Restore(WorldObject body, string leader, List<string> followers)
            => typeof(ArcanumSectorDemo).GetMethod("RestoreFollowerMembership", PrivateStatic)
                .Invoke(null, new object[] { body, leader, followers });

        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [Test]
        public void HostUsesAuthoritativeOrderedDirectListsRatherThanRegistryOrPartyOrder()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), a = Body("a"), b = Body("b"), child = Body("child");
            pc.FollowerOids = new List<string> { "b", "a" };
            a.FollowerOids = new List<string> { "child" };
            a.LeaderOid = b.LeaderOid = "pc";
            child.LeaderOid = "a";
            ArcanumSectorDemo host = Host(pc, a, child, b);
            CollectionAssert.AreEqual(new[] { b, a }, Followers(host, pc));
            CollectionAssert.AreEqual(new[] { b, a, child }, Followers(host, pc, true));
            pc.FollowerOids.Clear(); // explicit removal wins over retained leader pointers
            Assert.IsEmpty(Followers(host, pc));
        }

        [Test]
        public void HostLegacyMembershipExcludesWaitersAndRespectsImmediateNpcLeaders()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), a = Body("a"), waiting = Body("waiting"), child = Body("child");
            a.LeaderOid = waiting.LeaderOid = "pc";
            child.LeaderOid = "a";
            waiting.NpcFlags = WorldObject.OnfAiWaitHere;
            ArcanumSectorDemo host = Host(pc, waiting, child, a);
            CollectionAssert.AreEqual(new[] { a }, Followers(host, pc));
            CollectionAssert.AreEqual(new[] { child }, Followers(host, a));
            child.SpellFlags = FollowerRules.Summoned;
            Assert.IsTrue(host.HasBadAssociates(a));
            Assert.IsFalse(host.HasMaximumFollowers(pc));
            Assert.IsTrue(host.HasMaximumFollowers(a));
            Assert.IsTrue(host.IsFollowingPc(child, a));
            Assert.IsFalse(host.IsFollowingPc(child, pc));
            Assert.IsTrue(host.IsFollowingPc(waiting, pc), "native query retains a waiter's immediate leader");
        }

        [Test]
        public void HostRetainsUnresolvedOrderedIdentityUntilItsSectorLoads()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), b = Body("b");
            pc.FollowerOids = new List<string> { "a", "b" };
            ArcanumSectorDemo host = Host(pc, b);
            CollectionAssert.AreEqual(new[] { b }, Followers(host, pc));
            CollectionAssert.AreEqual(new[] { "a", "b" }, pc.FollowerOids);
            WorldObject a = Body("a");
            var world = (WorldState)typeof(ArcanumSectorDemo).GetField("_worldState", PrivateInstance).GetValue(host);
            world.Register(a); world.RegisterByOid(a);
            CollectionAssert.AreEqual(new[] { a, b }, Followers(host, pc));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DeathFreesCapacityAndResurrectionRechecksTheRetainedLeader(bool fillCapacity)
        {
            WorldObject pc = Body("pc", ObjectType.Pc), fallen = Body("fallen"), other = Body("other");
            var player = new PlayerCharacter(pc, CritterStats.Default()) { Level = 10 };
            pc.Critter = player;
            player.Stats.SetBase(Stat.Charisma, 4); // one ordinary follower
            ArcanumSectorDemo host = Host(pc, fallen, other);
            Assert.IsTrue(host.FollowCritter((NpcCharacter)fallen.EnsureCritter(), pc, force: true));
            typeof(ArcanumSectorDemo).GetMethod("DetachDeadFollower", PrivateInstance).Invoke(host, new object[] { fallen });
            fallen.IsDead = true;
            Assert.IsEmpty(Followers(host, pc));
            Assert.IsFalse(host.HasMaximumFollowers(pc));
            Assert.IsFalse(fallen.IsFollower);
            Assert.AreEqual("pc", fallen.LeaderOid);
            Assert.AreEqual(0, fallen.NpcFlags & FollowerRules.ForcedFollower);

            if (fillCapacity) Assert.IsTrue(host.FollowCritter((NpcCharacter)other.EnsureCritter(), pc, force: false));
            fallen.IsDead = false;
            typeof(ArcanumSectorDemo).GetMethod("RestoreRevivedFollower", PrivateInstance).Invoke(host, new object[] { fallen });
            Assert.AreEqual(!fillCapacity, fallen.IsFollower);
            Assert.AreEqual(fillCapacity ? null : "pc", fallen.LeaderOid);
            CollectionAssert.AreEqual(new[] { fillCapacity ? other : fallen }, Followers(host, pc));
            Assert.IsTrue(host.HasMaximumFollowers(pc));
        }

        [Test]
        public void WorldDeltaSnapshotsReorderingAndEmptyClearsAcrossJsonReload()
        {
            WorldObject npc = Body("leader");
            npc.FollowerOids = new List<string> { "a", "b" };
            npc.LeaderOid = "parent";
            var deltas = new WorldDeltas();
            deltas.OnMaterialized(npc, "map");
            deltas.Flush(npc);
            var unchanged = new WorldSaveData(); deltas.WriteTo(unchanged);
            Assert.IsFalse(unchanged.Maps.ContainsKey("map"));
            npc.FollowerOids.Reverse(); // mutating the live list must not mutate the baseline
            deltas.Flush(npc);
            var save = new WorldSaveData(); deltas.WriteTo(save);
            CollectionAssert.AreEqual(new[] { "b", "a" }, save.Maps["map"][npc.Oid].FollowerOids);
            var loaded = new WorldDeltas(); loaded.LoadFrom(Json(save));
            WorldObject restored = Body("leader");
            restored.FollowerOids = new List<string> { "a", "b" };
            restored.LeaderOid = "parent";
            loaded.OnMaterialized(restored, "map");
            CollectionAssert.AreEqual(new[] { "b", "a" }, restored.FollowerOids);
            restored.FollowerOids.Clear();
            restored.LeaderOid = null;
            loaded.Flush(restored); loaded.WriteTo(save);
            ObjectDelta clear = Json(save).Maps["map"][restored.Oid];
            Assert.IsNotNull(clear.FollowerOids);
            Assert.IsEmpty(clear.FollowerOids);
            Assert.AreEqual("", clear.LeaderOid);
            Assert.IsFalse(clear.IsEmpty);
            var final = new WorldDeltas(); final.LoadFrom(Json(save));
            WorldObject recreated = Body("leader");
            recreated.FollowerOids = new List<string> { "a", "b" }; recreated.LeaderOid = "parent";
            final.OnMaterialized(recreated, "map");
            Assert.IsEmpty(recreated.FollowerOids); Assert.IsNull(recreated.LeaderOid);
        }

        [Test]
        public void CaptureRestorePreservesImmediateLeaderOrderedChildrenAndLegacyNullSemantics()
        {
            WorldObject follower = Body("follower");
            follower.LeaderOid = "npc-leader";
            follower.FollowerOids = new List<string> { "second", "first" };
            object[] args = { follower, null, null };
            typeof(ArcanumSectorDemo).GetMethod("CaptureFollowerMembership", PrivateStatic).Invoke(null, args);
            var record = Json(new FollowerRecord { LeaderOid = (string)args[1], FollowerOids = (List<string>)args[2] });
            follower.FollowerOids.Clear();
            WorldObject restored = Body("restored");
            Restore(restored, record.LeaderOid, record.FollowerOids);
            Assert.AreEqual("npc-leader", restored.LeaderOid);
            CollectionAssert.AreEqual(new[] { "second", "first" }, restored.FollowerOids);
            record.FollowerOids.Clear();
            Assert.AreEqual(2, restored.FollowerOids.Count);
            Restore(restored, null, null);
            Assert.AreEqual("npc-leader", restored.LeaderOid);
            Assert.AreEqual(2, restored.FollowerOids.Count);
            Restore(restored, "", new List<string>());
            Assert.IsNull(restored.LeaderOid); Assert.IsEmpty(restored.FollowerOids);
        }

        [Test]
        public void PlayerFollowerSpellAndWorldCloneArraysAreIndependentAndJsonPreservesExplicitEmpty()
        {
            var world = new WorldSaveData { PlayerFollowerOids = new List<string> { "b", "a" } };
            world.Followers.Add(new FollowerRecord { LeaderOid = "pc", FollowerOids = new List<string> { "child" } });
            world.SpellObjects = new List<SpellObjectRecord>
            {
                new SpellObjectRecord { LeaderOid = "npc", FollowerOids = new List<string> { "summon" } },
            };
            world.Maps["map"] = new Dictionary<string, ObjectDelta>
            {
                ["npc"] = new ObjectDelta { FollowerOids = new List<string> { "authored" } },
            };
            WorldSaveData clone = world.Clone();
            clone.PlayerFollowerOids.Clear(); clone.Followers[0].FollowerOids.Clear();
            clone.SpellObjects[0].FollowerOids.Clear(); clone.Maps["map"]["npc"].FollowerOids.Clear();
            Assert.AreEqual(2, world.PlayerFollowerOids.Count);
            Assert.AreEqual(1, world.Followers[0].FollowerOids.Count);
            Assert.AreEqual(1, world.SpellObjects[0].FollowerOids.Count);
            Assert.AreEqual(1, world.Maps["map"]["npc"].FollowerOids.Count);
            WorldSaveData empty = Json(clone);
            Assert.IsNotNull(empty.PlayerFollowerOids); Assert.IsEmpty(empty.PlayerFollowerOids);
            Assert.IsNotNull(empty.Followers[0].FollowerOids); Assert.IsEmpty(empty.Followers[0].FollowerOids);
            Assert.IsNull(Json(new WorldSaveData()).PlayerFollowerOids);
            Assert.IsNull(Json(new FollowerRecord()).LeaderOid);
        }

        [Test]
        public void SpellObjectCaptureRetainsNpcOwnershipAndCopiesFollowerArray()
        {
            WorldObject obj = Body("summon");
            obj.LeaderOid = "npc-caster";
            obj.FollowerOids = new List<string> { "nested" };
            obj.NpcFlags = FollowerRules.ForcedFollower;
            SpellObjectRecord record = Json(SpellSaveMapper.CaptureObject(obj, "map", default, 100));
            obj.FollowerOids.Clear();
            Assert.AreEqual("npc-caster", record.LeaderOid);
            CollectionAssert.AreEqual(new[] { "nested" }, record.FollowerOids);
            Assert.AreEqual(FollowerRules.ForcedFollower, record.NpcFlags);
        }

        [Test]
        public void InstanceReaderPreservesFollowerOidOrderAndFollowingFieldBoundary()
        {
            byte[] a = new byte[24], b = new byte[24];
            a[0] = b[0] = 2; a[8] = 17; b[8] = 42;
            byte[] data = FollowerInstance(true, a, b);
            int offset = 0;
            ObjectInstance parsed = ObjectInstanceReader.Read(data, ref offset);
            CollectionAssert.AreEqual(new[] { ObjectInstance.OidKey(a), ObjectInstance.OidKey(b) }, parsed.FollowerOids);
            Assert.AreEqual(123, parsed.Faction);
            Assert.AreEqual(data.Length, offset);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InstanceReaderDistinguishesAbsentFollowerArrayFromExplicitEmpty(bool fieldPresent)
        {
            byte[] data = FollowerInstance(fieldPresent);
            int offset = 0;
            ObjectInstance parsed = ObjectInstanceReader.Read(data, ref offset);
            if (fieldPresent) { Assert.IsNotNull(parsed.FollowerOids); Assert.IsEmpty(parsed.FollowerOids); }
            else Assert.IsNull(parsed.FollowerOids);
            Assert.AreEqual(data.Length, offset);
        }

        private static byte[] FollowerInstance(bool followerField, params byte[][] followers)
        {
            var fields = new uint[ObjectFieldEngine.DwordCount[(int)ObjectType.Npc]];
            if (followerField) fields[ObjectFieldEngine.ChangeIdx[241]] |= ObjectFieldEngine.Mask[241];
            fields[ObjectFieldEngine.ChangeIdx[292]] |= ObjectFieldEngine.Mask[292];
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(119); writer.Write(new byte[24]); writer.Write(new byte[24]);
            writer.Write((int)ObjectType.Npc); writer.Write((short)0);
            foreach (uint field in fields) writer.Write(field);
            if (followerField)
            {
                writer.Write((byte)(followers.Length == 0 ? 0 : 1));
                if (followers.Length > 0)
                {
                    writer.Write(24); writer.Write(followers.Length); writer.Write(0);
                    foreach (byte[] oid in followers) writer.Write(oid);
                    writer.Write(1); writer.Write((1u << followers.Length) - 1u);
                }
            }
            writer.Write(123);
            return stream.ToArray();
        }
    }
}
