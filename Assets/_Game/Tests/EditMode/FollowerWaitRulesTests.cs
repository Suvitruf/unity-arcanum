using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerWaitRulesTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private WorldObject Body(string oid, ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(oid); _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>(); body.Type = type; body.Oid = oid;
            return body;
        }
        private PlayerCharacter Leader()
        {
            WorldObject body = Body("leader", ObjectType.Pc);
            var pc = new PlayerCharacter(body, CritterStats.Default()); body.Critter = pc; return pc;
        }
        [TearDown] public void TearDown() { foreach (GameObject go in _objects) if (go) Object.DestroyImmediate(go); _objects.Clear(); }

        [TestCase(0, 0L)]
        [TestCase(1, 900000L)]
        [TestCase(2, 7200000L)]
        [TestCase(3, 86400000L)]
        [TestCase(4, 604800000L)]
        [TestCase(5, 2592000000L)]
        public void WaitRetainsLeaderAndUsesNativePatienceDelay(int patience, long delay)
        {
            WorldObject npc = Body("npc"); PlayerCharacter leader = Leader(); npc.NpcWait = patience;
            Assert.IsTrue(FollowerWaitRules.Begin(npc, leader, 1234));
            Assert.AreEqual("leader", npc.LeaderOid); Assert.AreEqual(1234 + delay, npc.WaitUntilMs);
            Assert.AreNotEqual(0, npc.NpcFlags & WorldObject.OnfAiWaitHere);
            Assert.IsFalse(FollowerWaitRules.Begin(npc, leader, 9999));
            Assert.AreEqual(1234 + delay, npc.WaitUntilMs);
        }

        [Test]
        public void PersuasionTrainingExtendsPatienceAndHighCharismaMakesItIndefinite()
        {
            PlayerCharacter leader = Leader(); leader.Skills.SetBasicTraining(BasicSkill.Persuasion, SkillTraining.Apprentice);
            WorldObject npc = Body("npc"); npc.NpcWait = 1;
            FollowerWaitRules.Begin(npc, leader, 0); Assert.AreEqual(7200000, npc.WaitUntilMs);
            WorldObject charmed = Body("charmed"); charmed.SpellFlags = 0x08000000u;
            FollowerWaitRules.Begin(charmed, leader, 0); Assert.AreEqual(-1, charmed.WaitUntilMs);
            leader.Stats.SetBase(Stat.Charisma, 20);
            WorldObject patient = Body("patient"); FollowerWaitRules.Begin(patient, leader, 0);
            Assert.AreEqual(-1, patient.WaitUntilMs);
        }

        [Test]
        public void ExpirationWaitsForLeaderResolutionThenJiltsAndAdjustsReactionOnce()
        {
            WorldObject npc = Body("npc"); PlayerCharacter leader = Leader(); npc.ReactionBase = 50;
            FollowerWaitRules.Begin(npc, leader, 100);
            Assert.IsFalse(FollowerWaitRules.Expire(npc, null, 100)); Assert.AreEqual(100, npc.WaitUntilMs);
            Assert.IsTrue(FollowerWaitRules.Expire(npc, leader, 100));
            Assert.AreEqual(0, npc.NpcFlags & WorldObject.OnfAiWaitHere);
            Assert.AreNotEqual(0, npc.NpcFlags & WorldObject.OnfJilted);
            Assert.AreEqual(26, ((NpcCharacter)npc.Critter).Reaction); Assert.IsNull(npc.LeaderOid);
            Assert.IsFalse(FollowerWaitRules.Expire(npc, leader, 1000));
        }

        [Test]
        public void WaitIdentityDeadlineAndAlignmentSurviveWorldDeltaRoundTrip()
        {
            WorldObject original = Body("npc"); var deltas = new WorldDeltas(); deltas.OnMaterialized(original, "map");
            original.LeaderOid = "leader"; original.WaitUntilMs = 123456789; original.NpcFlags |= WorldObject.OnfAiWaitHere;
            original.HpAdjustment = -3; original.StatBase = new int[20]; original.StatBase[19] = -17;
            deltas.Flush(original); var save = new WorldSaveData(); deltas.WriteTo(save);
            var restoredDeltas = new WorldDeltas(); restoredDeltas.LoadFrom(save);
            WorldObject restored = Body("npc"); restoredDeltas.OnMaterialized(restored, "map");
            Assert.AreEqual("leader", restored.LeaderOid); Assert.AreEqual(123456789, restored.WaitUntilMs);
            Assert.AreNotEqual(0, restored.NpcFlags & WorldObject.OnfAiWaitHere);
            Assert.AreEqual(-3, restored.HpAdjustment); Assert.AreEqual(-17, restored.StatBase[19]);
        }
    }
}
