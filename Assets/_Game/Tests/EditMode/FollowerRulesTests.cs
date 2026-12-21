using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerRulesTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly Dictionary<WorldObject, List<WorldObject>> _followers = new Dictionary<WorldObject, List<WorldObject>>();
        private readonly Dictionary<WorldObject, WorldObject> _leaders = new Dictionary<WorldObject, WorldObject>();

        private WorldObject Body(string name, ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = name;
            body.Critter = type == ObjectType.Pc
                ? new PlayerCharacter(body, CritterStats.Default())
                : new NpcCharacter(body, CritterStats.Default(), 0);
            return body;
        }

        private void Follow(WorldObject follower, WorldObject leader)
        {
            if (!_followers.TryGetValue(leader, out List<WorldObject> list)) _followers[leader] = list = new List<WorldObject>();
            list.Add(follower);
            _leaders[follower] = leader;
        }

        private IEnumerable<WorldObject> Direct(WorldObject leader) => _followers.TryGetValue(leader, out List<WorldObject> list)
            ? list : System.Array.Empty<WorldObject>();
        private WorldObject Leader(WorldObject follower) => _leaders.TryGetValue(follower, out WorldObject leader) ? leader : null;
        private bool Bad(WorldObject body) => FollowerRules.HasBadAssociates(body, Leader, Direct);

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
            _followers.Clear();
            _leaders.Clear();
        }

        [TestCase(1, SkillTraining.None, 1)]
        [TestCase(8, SkillTraining.None, 2)]
        [TestCase(11, SkillTraining.Apprentice, 2)]
        [TestCase(12, SkillTraining.Expert, 4)]
        [TestCase(12, SkillTraining.Master, 4)]
        public void MaximumUsesEffectiveCharismaExpertBonusAndNativeBounds(int charisma, SkillTraining training, int expected)
        {
            Critter pc = Body("pc", ObjectType.Pc).Critter;
            pc.Stats.SetBase(Stat.Charisma, charisma);
            pc.Skills.SetBasicTraining(BasicSkill.Persuasion, training);
            Assert.AreEqual(expected, DerivedStats.MaxFollowers(pc));
        }

        [Test]
        public void MaximumParsesAddPercentAndBoundsAfterTrainingAndCharismaEffects()
        {
            Critter pc = Body("pc", ObjectType.Pc).Critter;
            pc.Skills.SetBasicTraining(BasicSkill.Persuasion, SkillTraining.Expert);
            var mes = new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(10, "ch +4 maxfollowers +1 maxfollowers +50%"),
                new KeyValuePair<int, string>(11, "maxfollowers -99"),
                new KeyValuePair<int, string>(12, "maxfollowers +99"),
                new KeyValuePair<int, string>(13, "maxfollowers max 3"),
            });
            Effect adjustment = RaceStatsResolver.BuildEffect(mes, 10, "follower effect", EffectCause.Background, 0);
            pc.Effects.Add(adjustment);
            Assert.AreEqual(7, DerivedStats.MaxFollowers(pc)); // ((8+4)/4 + 1) * 150% + 1
            pc.Effects.Remove(adjustment);
            Effect lower = RaceStatsResolver.BuildEffect(mes, 11, "penalty", EffectCause.Background, 0);
            pc.Effects.Add(lower);
            Assert.AreEqual(1, DerivedStats.MaxFollowers(pc));
            pc.Effects.Remove(lower);
            pc.Effects.Add(RaceStatsResolver.BuildEffect(mes, 12, "bonus", EffectCause.Item, 0));
            Assert.AreEqual(7, DerivedStats.MaxFollowers(pc));
            pc.Effects.Add(RaceStatsResolver.BuildEffect(mes, 13, "effect cap", EffectCause.Background, 0));
            Assert.AreEqual(3, DerivedStats.MaxFollowers(pc));
        }

        [Test]
        public void MaximumCountsDirectOrdinaryFollowersIncludingDeadAndOffButExcludesForced()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), ordinary = Body("ordinary"), forced = Body("forced"), grandchild = Body("grandchild");
            Follow(ordinary, pc);
            Follow(forced, pc);
            Follow(grandchild, ordinary);
            forced.NpcFlags |= FollowerRules.ForcedFollower;
            ordinary.IsDead = true;
            ordinary.Off = true;
            Assert.AreEqual(1, FollowerRules.CountFollowers(Direct(pc)));
            Assert.AreEqual(2, FollowerRules.CountFollowers(Direct(pc), false));
            Assert.IsFalse(FollowerRules.HasMaximumFollowers(pc, Direct(pc)));
            Follow(Body("second"), pc);
            Assert.IsTrue(FollowerRules.HasMaximumFollowers(pc, Direct(pc)));
            Assert.IsTrue(FollowerRules.HasMaximumFollowers(ordinary, Direct(ordinary)));
            Assert.IsTrue(FollowerRules.HasMaximumFollowers(Body("container", ObjectType.Container), null));
        }

        [Test]
        public void RecursiveFollowersPreserveNativeDirectThenDescendantOrderAndAvoidCycles()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), a = Body("a"), b = Body("b"), aa = Body("aa"), ab = Body("ab"), aaa = Body("aaa"), ba = Body("ba");
            Follow(a, pc); Follow(b, pc); Follow(aa, a); Follow(ab, a); Follow(aaa, aa); Follow(ba, b);
            CollectionAssert.AreEqual(new[] { a, b, aa, ab, aaa, ba }, FollowerRules.AllFollowers(pc, Direct));
            Follow(pc, aaa);
            CollectionAssert.AreEqual(new[] { a, b, aa, ab, aaa, ba }, FollowerRules.AllFollowers(pc, Direct));
            Assert.AreSame(pc, FollowerRules.PcLeader(aaa, Leader));
            Assert.IsNull(FollowerRules.PcLeader(pc, Leader));
        }

        [Test]
        public void BadAssociatesResolvePcAncestorAndScanItsRecursiveFollowersOnly()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), ally = Body("ally"), summon = Body("summon"), outsider = Body("outsider");
            Follow(ally, pc);
            Follow(summon, ally);
            summon.SpellFlags |= FollowerRules.Summoned;
            Assert.IsTrue(Bad(pc));
            Assert.IsTrue(Bad(ally));
            Assert.IsTrue(Bad(summon));
            Assert.IsFalse(Bad(outsider));
            Assert.IsFalse(Bad(Body("container", ObjectType.Container)));
            _followers[ally].Clear(); // a waiting NPC can retain its leader without being a listed follower
            Assert.IsFalse(Bad(pc));
        }

        [Test]
        public void BadAssociatesUseAuthoredFlagsAndExcludeOnlyFamiliarAnimalOffOrDontDraw()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), summon = Body("summon");
            Follow(summon, pc);
            summon.IsSummoned = true; // runtime origin alone is not the native test
            Assert.IsFalse(Bad(pc));
            summon.SpellFlags = FollowerRules.Summoned;
            summon.NpcFlags = FollowerRules.Familiar;
            Assert.IsFalse(Bad(pc));
            summon.NpcFlags = 0;
            summon.CritterFlags = WorldObject.OcfAnimal;
            Assert.IsFalse(Bad(pc));
            summon.CritterFlags = 0;
            summon.ObjectFlags = 2;
            Assert.IsFalse(Bad(pc));
            summon.ObjectFlags = 0x100;
            Assert.IsFalse(Bad(pc));
            summon.ObjectFlags = 0x80; // shrunk is not hidden
            summon.IsDead = true;
            summon.NpcFlags = FollowerRules.ForcedFollower;
            Assert.IsTrue(Bad(pc)); // forced/dead do not exclude an associate
            summon.Off = true;
            Assert.IsFalse(Bad(pc));
        }

        [Test]
        public void PcLeaderTerminatesMalformedNpcCycles()
        {
            WorldObject a = Body("a"), b = Body("b");
            Follow(a, b); Follow(b, a);
            Assert.IsNull(FollowerRules.PcLeader(a, Leader));
            Assert.IsFalse(Bad(a));
        }

        private static AiParams AdmissionParameters()
        {
            var values = new int[AiParams.Count];
            values[5] = 20; values[6] = 300; values[7] = 400; values[8] = 5;
            return new AiParams(values);
        }

        [Test]
        public void LeaderCheckWarnsOnlyForTheReasonRaisedAndOnlyCloseToTheLimit()
        {
            // ai_check_leader (ai.c:3206): reaction within 20 of the threshold, alignment within 100 of the limit.
            WorldObject pc = Body("pc", ObjectType.Pc), npc = Body("npc");
            AiParams parameters = AdmissionParameters(); // reaction 20, too good 300, too bad 400
            FollowResult Check(uint reasons, int reaction = 50, int alignment = 0)
            {
                npc.CritterFlags2 = reasons | 0x400u; // an unrelated bit must survive
                FollowResult result = FollowerRules.CheckLeader(npc, pc, null, false, parameters, reaction, 0, alignment);
                Assert.AreEqual(0x400u, npc.CritterFlags2, "the three reason bits are consumed, nothing else");
                return result;
            }

            Assert.AreEqual(FollowResult.Dislike, Check(WorldObject.Ocf2CheckReactionBad, reaction: 40));
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckReactionBad, reaction: 41));
            Assert.AreEqual(FollowResult.Ok, Check(0, reaction: 0), "no reason raised, nothing to say");

            Assert.AreEqual(FollowResult.TooGood, Check(WorldObject.Ocf2CheckAlignGood, alignment: 201));
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckAlignGood, alignment: 200));
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckAlignBad, alignment: 201), "the leader got worse, yet is still the better one");

            Assert.AreEqual(FollowResult.TooBad, Check(WorldObject.Ocf2CheckAlignBad, alignment: -301));
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckAlignBad, alignment: -300));
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckAlignGood, alignment: -301));

            npc.NpcFlags = FollowerRules.ForcedFollower;
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckAlignGood, alignment: 1000), "a forced follower has no say");
            npc.NpcFlags = 0;
            pc.Critter.Skills.SetBasicTraining(BasicSkill.Persuasion, SkillTraining.Master);
            Assert.AreEqual(FollowResult.Ok, Check(WorldObject.Ocf2CheckReactionBad, reaction: 0), "a master of persuasion is never warned");
        }

        [Test]
        public void LeavingAndWarningSpeakFromDifferentRanges()
        {
            // Retail floats the won't-follow line when a follower leaves (0x4AC49B) and the warning line only
            // after the leader check; arcanum-ce uses the warning for both.
            Assert.AreEqual(1600, FollowerRules.WontFollowLineRange(FollowResult.TooGood));
            Assert.AreEqual(1700, FollowerRules.WontFollowLineRange(FollowResult.TooBad));
            Assert.AreEqual(1800, FollowerRules.WontFollowLineRange(FollowResult.Dislike));
            Assert.AreEqual(2900, FollowerRules.WontFollowLineRange(FollowResult.LowLevel));
            Assert.AreEqual(0, FollowerRules.WontFollowLineRange(FollowResult.Ok));
            Assert.AreEqual(5200, FollowerRules.WarningLineRange(FollowResult.TooGood));
            Assert.AreEqual(5300, FollowerRules.WarningLineRange(FollowResult.TooBad));
            Assert.AreEqual(5400, FollowerRules.WarningLineRange(FollowResult.Dislike));
            Assert.AreEqual(0, FollowerRules.WarningLineRange(FollowResult.LowLevel), "the leader check has no level test");
        }

        [Test]
        public void FollowAdmissionUsesNativeReactionAlignmentLevelAndCapacityBoundaries()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), npc = Body("npc");
            AiParams parameters = AdmissionParameters();
            FollowResult Check(int reaction = 21, int alignment = 0, int count = 0, bool ignore = false)
                => FollowerRules.CheckFollow(npc, pc, null, null, false, parameters, reaction, 0, alignment, count, ignore);
            Assert.AreEqual(FollowResult.Dislike, Check(reaction: 20));
            Assert.AreEqual(FollowResult.Ok, Check(alignment: 300));
            Assert.AreEqual(FollowResult.TooGood, Check(alignment: 301));
            Assert.AreEqual(FollowResult.Ok, Check(alignment: -400));
            Assert.AreEqual(FollowResult.TooBad, Check(alignment: -401));
            npc.Critter.Level = pc.Critter.Level + 5;
            Assert.AreEqual(FollowResult.LowLevel, Check());
            npc.Critter.Level--;
            Assert.AreEqual(FollowResult.LimitReached, Check(count: 2));
            Assert.AreEqual(FollowResult.Ok, Check(count: 2, ignore: true));
            Assert.AreEqual(FollowResult.Dislike, Check(reaction: 0, ignore: true));
        }

        [Test]
        public void MindControlMasterPersuasionAndForcedAdmissionRespectNativeBypassOrder()
        {
            WorldObject pc = Body("pc", ObjectType.Pc), npc = Body("npc"), other = Body("other", ObjectType.Pc);
            FollowResult Check(WorldObject controller = null, bool hasPcLeader = false)
                => FollowerRules.CheckFollow(npc, pc, other, controller, hasPcLeader,
                    AdmissionParameters(), 0, 0, 1000, 99);
            npc.NpcFlags = FollowerRules.ForcedFollower;
            Assert.AreEqual(FollowResult.AlreadyInGroup, Check()); // ownership check precedes forced bypass
            pc.Critter.Stats.SetBase(Stat.Charisma, 9);
            Assert.AreEqual(FollowResult.Ok, Check());
            npc.NpcFlags = 0;
            pc.Critter.Stats.SetBase(Stat.Charisma, 8);
            pc.Critter.Skills.SetBasicTraining(BasicSkill.Persuasion, SkillTraining.Master);
            Assert.AreEqual(FollowResult.Ok, Check());
            pc.Critter.Skills.SetBasicTraining(BasicSkill.Persuasion, SkillTraining.None);
            npc.SpellFlags = FollowerRules.MindControlled;
            Assert.AreEqual(FollowResult.Ok, Check(pc));
            Assert.AreEqual(FollowResult.Ok, Check(hasPcLeader: true));
            Assert.AreEqual(FollowResult.AlreadyInGroup, Check(other, true));
        }
    }
}
