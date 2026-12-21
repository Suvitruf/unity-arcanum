using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class NpcCombatFocusTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor;
        private Random.State _randomState;

        [SetUp]
        public void SetUp()
        {
            _randomState = Random.state;
            _root = new GameObject("Combat focus test");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            typeof(ArcanumSectorDemo).GetField("_worldState", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_world, new WorldState());
            _actor = Body("actor", 0);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Random.state = _randomState;
        }

        private WorldObject Body(string oid, int x, ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(oid);
            go.transform.SetParent(_root.transform, false);
            var body = go.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = type;
            body.FollowerOids = new List<string>();
            body.Tile = new Vector2Int(x, 0);
            go.transform.position = IsoProjection.TileToWorld(x, 0, _world.RenderPixelsPerUnit);
            _world.World.Register(body);
            _world.World.RegisterByOid(body);
            body.EnsureCritter();
            return body;
        }

        [TestCase(20, true)]
        [TestCase(21, false)]
        public void InvalidatesLockedFocusBeyondActorOrLeaderRange(int distance, bool valid)
        {
            WorldObject target = Body("focus", distance);
            _world.RememberCombatFocus(_actor, target);
            _actor.CritterFlags2 = 0x00200000;
            Assert.AreEqual(valid ? target : null, _world.SelectCombatFocus(_actor));
            Assert.AreEqual(valid, (_actor.CritterFlags2 & 0x00200000) != 0);
            _actor.LeaderOid = Body("leader", -1).Oid;
            Assert.IsFalse(_world.ValidCombatFocus(_actor, target));
        }

        [Test]
        public void ReacquiresInOrderOfFocusThenVisibleEnemyThenLastAttackerThenList()
        {
            WorldObject focus = Body("focus", 5), last = Body("last", 14), remembered = Body("older", 15),
                farther = Body("farther", 2), near = Body("near", 1);
            _actor.NpcFlags |= AiKos.OnfKos;
            _world.RememberCombatFocus(_actor, focus);
            _world.RememberAttack(remembered, _actor, false);
            _world.RememberAttack(last, _actor, false);
            Assert.AreSame(focus, _world.SelectCombatFocus(_actor));
            focus.IsDead = true;
            Assert.AreSame(near, _world.SelectCombatFocus(_actor));
            near.Off = true;
            Assert.AreSame(farther, _world.SelectCombatFocus(_actor));
            farther.Off = true;
            Assert.AreSame(last, _world.SelectCombatFocus(_actor));
            last.SpellFlags |= 0x10000;
            Assert.AreSame(remembered, _world.SelectCombatFocus(_actor));
            remembered.Invulnerable = true;
            Assert.IsNull(_world.SelectCombatFocus(_actor));
        }

        [Test]
        public void DistinguishesKnockedOutTargetsFromCorpsesAndPrefersConsciousThreat()
        {
            WorldObject fallen = Body("unconscious", 1), awake = Body("awake", 2);
            fallen.Critter.Stats.FatigueDamage = fallen.Critter.Stats.MaxFatigue;
            _world.RememberCombatFocus(_actor, fallen);
            _actor.NpcFlags = AiKos.OnfKos;
            Assert.AreSame(awake, _world.SelectCombatFocus(_actor));
            awake.Off = true;
            Assert.AreSame(fallen, _world.SelectCombatFocus(_actor));
            _actor.CritterFlags |= 0x10000000;
            Assert.IsNull(_world.SelectCombatFocus(_actor));
        }

        [Test]
        public void RetainsPreviousAttackerOnAccidentalFriendlyFireAndAddsEnemyPartyOnlyOnce()
        {
            WorldObject pc = Body("pc", 1, ObjectType.Pc), follower = Body("companion", 2), ally = Body("ally", 3);
            pc.FollowerOids.Add(follower.Oid);
            follower.LeaderOid = pc.Oid;
            _actor.Faction = ally.Faction = 7;
            _world.RememberAttack(follower, _actor, false);
            _world.RememberAttack(follower, _actor, false);
            _world.RememberAttack(ally, _actor, true);
            Assert.AreEqual(follower.Oid, _actor.CombatMemory.LastAttacker);
            CollectionAssert.AreEqual(new[] { pc.Oid, follower.Oid, ally.Oid }, _actor.CombatMemory.Enemies);
            CollectionAssert.AreEqual(new[] { _actor.Oid }, follower.CombatMemory.Enemies);
            var peer = Body("peer", 4);
            peer.LeaderOid = pc.Oid;
            _world.RememberAttack(peer, follower, true);
            CollectionAssert.AreEqual(new[] { _actor.Oid }, follower.CombatMemory.Enemies);
        }

        [Test]
        public void ExplicitStopClearsOpponentTeamAndRetainsOtherOpponent()
        {
            WorldObject pc = Body("pc", 0, ObjectType.Pc), follower = Body("follower", 1), unrelated = Body("other", 2);
            pc.FollowerOids.Add(follower.Oid);
            follower.LeaderOid = pc.Oid;
            _world.RememberAttack(unrelated, _actor, false);
            _world.RememberAttack(follower, _actor, false);
            _world.RememberCombatFocus(_actor, follower);
            _world.RememberCombatFocus(follower, _actor);
            _actor.CritterFlags2 |= 0x00200000;
            _world.StopAttacking(_actor);
            Assert.IsNull(_actor.CombatMemory.Focus);
            Assert.IsNull(_actor.CombatMemory.LastAttacker);
            Assert.AreEqual(0u, _actor.CritterFlags2 & 0x00200000u);
            CollectionAssert.AreEqual(new[] { unrelated.Oid }, _actor.CombatMemory.Enemies);
            Assert.IsNull(follower.CombatMemory.Focus);
            Assert.IsEmpty(follower.CombatMemory.Enemies);
        }

        [Test]
        public void RechecksCorpseFocusAtTenGameMinutesAndClearsAtThirtyTiles()
        {
            WorldObject killer = Body("killer", 29);
            _actor.IsDead = true;
            _actor.CombatMemory = new NpcCombatMemory { Focus = killer.Oid, WipeAtMs = 600000 };
            _world.CheckCorpseFocus(_actor, 600000);
            Assert.AreEqual(1200000, _actor.CombatMemory.WipeAtMs);
            killer.transform.position = IsoProjection.TileToWorld(30, 0, _world.RenderPixelsPerUnit);
            _world.CheckCorpseFocus(_actor, 1199999);
            Assert.AreEqual(killer.Oid, _actor.CombatMemory.Focus);
            _world.CheckCorpseFocus(_actor, 1200000);
            Assert.IsNull(_actor.CombatMemory.Focus);
            Assert.AreEqual(0, _actor.CombatMemory.WipeAtMs);
        }

        [Test]
        public void MissingHandlesAreRemovedBySwapAndRememberedEnemiesAreCheckedCyclically()
        {
            WorldObject a = Body("a", 16), b = Body("b", 17), c = Body("c", 18);
            _actor.CombatMemory = new NpcCombatMemory { Enemies = new List<string> { "missing", a.Oid, b.Oid, c.Oid } };
            var selected = new HashSet<WorldObject>();
            Random.InitState(234);
            for (int i = 0; i < 50; i++) selected.Add(_world.SelectCombatFocus(_actor));
            CollectionAssert.AreEquivalent(new[] { a, b, c }, selected);
            CollectionAssert.AreEqual(new[] { c.Oid, a.Oid, b.Oid }, _actor.CombatMemory.Enemies);
        }

        [Test]
        public void SaveAndReloadPreserveTheOrderedListAndAnExplicitWipe()
        {
            _actor.CombatMemory = new NpcCombatMemory { Focus = "authored" };
            var deltas = new WorldDeltas();
            deltas.OnMaterialized(_actor, "map");
            _actor.CombatMemory.Focus = "updated";
            _actor.CombatMemory.LastAttacker = "other";
            _actor.CombatMemory.Remember("first");
            _actor.CombatMemory.Remember("second");
            _actor.CombatMemory.WipeAtMs = 1234567;
            deltas.Flush(_actor);
            var save = new WorldSaveData();
            deltas.WriteTo(save);
            var loaded = new WorldDeltas();
            loaded.LoadFrom(JsonConvert.DeserializeObject<WorldSaveData>(JsonConvert.SerializeObject(save)));
            _actor.CombatMemory = new NpcCombatMemory { Focus = "authored" };
            loaded.OnMaterialized(_actor, "map");
            Assert.AreEqual("updated", _actor.CombatMemory.Focus);
            Assert.AreEqual("other", _actor.CombatMemory.LastAttacker);
            Assert.AreEqual(1234567, _actor.CombatMemory.WipeAtMs);
            CollectionAssert.AreEqual(new[] { "first", "second" }, _actor.CombatMemory.Enemies);
            _actor.CombatMemory = null;
            loaded.Flush(_actor);
            loaded.WriteTo(save);
            Assert.IsNotNull(save.Maps["map"][_actor.Oid].CombatMemory);
            Assert.IsNull(save.Maps["map"][_actor.Oid].CombatMemory.Focus);
        }

        [Test]
        public void ReadsBothNpcHandlesAndOrderedEnemyArrayFromNativeInstance()
        {
            byte[] a = new byte[24], b = new byte[24];
            a[0] = b[0] = 2;
            a[8] = 75;
            b[8] = 27;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(119); writer.Write(new byte[24]); writer.Write(new byte[24]);
            writer.Write((int)ObjectType.Npc); writer.Write((short)0);
            var bits = new uint[ObjectFieldEngine.DwordCount[(int)ObjectType.Npc]];
            foreach (int field in new[] { 283, 284, 304 }) bits[ObjectFieldEngine.ChangeIdx[field]] |= ObjectFieldEngine.Mask[field];
            foreach (uint word in bits) writer.Write(word);
            writer.Write((byte)1); writer.Write(a);
            writer.Write((byte)1); writer.Write(b);
            writer.Write((byte)1); writer.Write(24); writer.Write(2); writer.Write(0);
            writer.Write(b); writer.Write(a); writer.Write(1); writer.Write(3u);
            int offset = 0;
            ObjectInstance instance = ObjectInstanceReader.Read(stream.ToArray(), ref offset);
            Assert.AreEqual(stream.Length, offset);
            CollectionAssert.AreEqual(a, instance.CombatFocus);
            CollectionAssert.AreEqual(b, instance.LastAttacker);
            CollectionAssert.AreEqual(new[] { ObjectInstance.OidKey(b), ObjectInstance.OidKey(a) }, instance.EnemyOids);
        }
    }
}
