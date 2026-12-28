using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerLifecycleTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<GameObject> _objects = new List<GameObject>();
        private ArcanumSectorDemo _host;
        private WorldState _world;
        private Party _party;
        private WorldObject _pc;

        private WorldObject Body(string oid, ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(oid);
            go.SetActive(false);
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = type;
            body.FollowerOids = new List<string>();
            body.Critter = type == ObjectType.Pc
                ? new PlayerCharacter(body, CritterStats.Default())
                : new NpcCharacter(body, CritterStats.Default(), 0);
            _world.Register(body); _world.RegisterByOid(body);
            return body;
        }

        [SetUp]
        public void SetUp()
        {
            _world = new WorldState();
            _party = new Party();
            var go = new GameObject("follower lifecycle");
            go.SetActive(false);
            _objects.Add(go);
            _host = go.AddServed<ArcanumSectorDemo>();
            _pc = Body("PLAYER", ObjectType.Pc);
            _party.Add(_pc.Critter);
            _host.Map = new LoadedMap(null, _world); Set("_party", _party); Set("_playerObject", _pc);
            TestServices.TablesOf(_host).AiPackets = AiParamsTable.Read(new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(0, "0 0 0 0 0 20 300 400 5 0 0 0 0 0 0 0 0"),
            }));
        }

        private void Set(string field, object value) => typeof(ArcanumSectorDemo).GetField(field, PrivateInstance).SetValue(_host, value);
        private void Invoke(string method, params object[] args) => typeof(ArcanumSectorDemo).GetMethod(method, PrivateInstance).Invoke(_host, args);
        private static NpcCharacter Npc(WorldObject body) => (NpcCharacter)body.Critter;

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private PlayerCharacter Pc => (PlayerCharacter)_pc.Critter;

        // The PC's alignment as the game changes it: the story clamps and reports, the host flags the followers.
        private void SetAlignment(int value)
        {
            int old = Pc.Story.Alignment;
            Pc.Story.Alignment = value;
            if (Pc.Story.Alignment != old) Invoke("OnPlayerAlignmentChanged", old, Pc.Story.Alignment);
        }

        [Test]
        public void AlignmentChangeMakesDirectFollowersLookAtTheLeaderAgain()
        {
            WorldObject a = Body("a"), stranger = Body("stranger");
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));

            SetAlignment(50);
            Assert.AreNotEqual(0, a.NpcFlags & WorldObject.OnfCheckLeader);
            Assert.AreEqual(WorldObject.Ocf2CheckAlignGood, a.CritterFlags2 & WorldObject.Ocf2CheckLeaderReasons);
            Assert.AreEqual(0, stranger.NpcFlags & WorldObject.OnfCheckLeader, "only followers are asked");

            a.CritterFlags2 = 0;
            SetAlignment(-50);
            Assert.AreEqual(WorldObject.Ocf2CheckAlignBad, a.CritterFlags2 & WorldObject.Ocf2CheckLeaderReasons);
        }

        [Test]
        public void FollowerIsWarnedNearTheLimitAndLeavesBeyondIt()
        {
            // Packet: leaves at reaction <= 20, PC more than 300 better or 400 worse, 5 levels above.
            WorldObject a = Body("a");
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));

            SetAlignment(250); // within 100 of the limit: a warning, nothing more
            Invoke("CheckFollowerLoyalty", a);
            Assert.AreEqual("PLAYER", a.LeaderOid);
            Assert.AreEqual(0, a.NpcFlags & WorldObject.OnfCheckLeader, "the request is consumed");
            Assert.AreEqual(0u, a.CritterFlags2 & WorldObject.Ocf2CheckLeaderReasons);
            Assert.AreEqual(0, a.NpcFlags & WorldObject.OnfJilted);

            SetAlignment(301); // past the limit: it would no longer join, so it leaves
            Invoke("CheckFollowerLoyalty", a);
            Assert.IsNull(a.LeaderOid);
            Assert.AreNotEqual(0, a.NpcFlags & WorldObject.OnfJilted);
            Assert.IsFalse(a.IsFollower);
            CollectionAssert.DoesNotContain(_pc.FollowerOids, "a");
            Assert.IsFalse(_party.Contains(a.Critter));
        }

        [Test]
        public void LeaderHitsApplyThePacketPenaltyOnlyForDeliberateHitsAndAlwaysCheckMembership()
        {
            WorldObject a = Body("a");
            _host.AiParamsFor(a).Values[9] = -20;
            Npc(a).Reaction = 35;
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));
            _host.HitByLeader(a, _pc, true);
            Assert.AreEqual(35, Npc(a).Reaction);
            Assert.IsTrue(a.IsFollower);
            _host.HitByLeader(a, _pc, false);
            Assert.AreEqual(15, Npc(a).Reaction);
            Assert.IsFalse(a.IsFollower);
            Assert.AreNotEqual(0, a.NpcFlags & WorldObject.OnfJilted);

            WorldObject b = Body("b");
            Assert.IsTrue(_host.FollowCritter(Npc(b), _pc, false));
            Npc(b).Reaction = 20;
            _host.HitByLeader(b, _pc, true);
            Assert.IsFalse(b.IsFollower);
            Assert.AreEqual(20, Npc(b).Reaction);
        }

        [Test]
        public void FollowerLeavesOverReactionAndLevelToo()
        {
            WorldObject sour = Body("sour"), veteran = Body("veteran");
            Assert.IsTrue(_host.FollowCritter(Npc(sour), _pc, false));
            Assert.IsTrue(_host.FollowCritter(Npc(veteran), _pc, false));

            Npc(sour).Reaction = 20;
            Invoke("CheckFollowerLoyalty", sour);
            Assert.IsNull(sour.LeaderOid);

            veteran.Critter.Level = _pc.Critter.Level + 5;
            Invoke("CheckFollowerLoyalty", veteran);
            Assert.IsNull(veteran.LeaderOid);
        }

        [Test]
        public void ExtraordinaryLeaderAndForcedFollowersAreNotLeft()
        {
            WorldObject loyal = Body("loyal"), forced = Body("forced");
            Assert.IsTrue(_host.FollowCritter(Npc(loyal), _pc, false));
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(forced, _pc);
            Npc(forced).Reaction = 0;
            Invoke("CheckFollowerLoyalty", forced);
            Assert.AreEqual("PLAYER", forced.LeaderOid, "ai_check_follow excuses a forced follower");

            Npc(loyal).Reaction = 0;
            _pc.Critter.Stats.SetBase(Stat.Charisma, 20);
            Invoke("CheckFollowerLoyalty", loyal);
            Assert.AreEqual("PLAYER", loyal.LeaderOid, "critter_disband refuses under an extraordinary leader");
            Assert.AreEqual(0, loyal.NpcFlags & WorldObject.OnfJilted);
        }

        [Test]
        public void LoweredReactionFlagsOnlyTheLeadersOwnFollower()
        {
            WorldObject a = Body("a"), stranger = Body("stranger");
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));

            _host.AdjustReaction(a, _pc, 5);
            Assert.AreEqual(0, a.NpcFlags & WorldObject.OnfCheckLeader, "a raised reaction asks nothing");

            _host.AdjustReaction(a, _pc, -5);
            Assert.AreEqual(50, Npc(a).Reaction);
            Assert.AreNotEqual(0, a.NpcFlags & WorldObject.OnfCheckLeader);
            Assert.AreEqual(WorldObject.Ocf2CheckReactionBad, a.CritterFlags2 & WorldObject.Ocf2CheckLeaderReasons);

            _host.AdjustReaction(stranger, _pc, -5);
            Assert.AreEqual(45, Npc(stranger).Reaction);
            Assert.AreEqual(0, stranger.NpcFlags & WorldObject.OnfCheckLeader);

            // reaction.c:279 — an extraordinary leader's own followers never think less of it; strangers still do.
            _pc.Critter.Stats.SetBase(Stat.Charisma, 20);
            int before = Npc(a).Reaction;
            _host.AdjustReaction(a, _pc, -10);
            Assert.AreEqual(before, Npc(a).Reaction);
            _host.AdjustReaction(stranger, _pc, -10);
            Assert.AreEqual(35, Npc(stranger).Reaction);
        }

        [Test]
        public void NpcMadeAtRunTimeGetsAnIdentityWhenItJoins()
        {
            // A script-created NPC has no object id; the leader's list must not end up with an empty entry.
            WorldObject made = Body("made");
            made.Oid = null;
            Assert.IsTrue(_host.FollowCritter(Npc(made), _pc, false));
            Assert.IsFalse(string.IsNullOrEmpty(made.Oid));
            CollectionAssert.AreEqual(new[] { made.Oid }, _pc.FollowerOids);
            Assert.AreSame(made, _world.ByOid(made.Oid));

            ((PlayerCharacter)_pc.Critter).Story.Alignment = 10;
            Invoke("OnPlayerAlignmentChanged", 0, 10);
            Assert.AreNotEqual(0, made.NpcFlags & WorldObject.OnfCheckLeader, "and it is found again through that list");
        }

        [Test]
        public void LeaderKillingNotifiesOnlyThePlayersDirectFollowers()
        {
            WorldObject ally = Body("ally"), child = Body("child");
            Assert.IsTrue(_host.FollowCritter(Npc(ally), _pc, true));
            Assert.IsTrue(_host.FollowCritter(Npc(child), ally, true));
            Assert.IsTrue(_party.Contains(child.Critter));

            var mark = new ScriptAction { Type = (int)Sat.AssignNum };
            mark.OpType[0] = (byte)Svt.Counter;
            mark.OpType[1] = (byte)Svt.Number;
            mark.OpValue[1] = 1;
            var file = new ScriptFile();
            file.Entries.Add(new ScriptCondition { Type = (int)Sct.True, Action = mark, Els = new ScriptAction() });
            var database = ScriptDatabase.Load(null);
            var scripts = (Dictionary<int, ScriptFile>)typeof(ScriptDatabase).GetField("_byNum", PrivateInstance).GetValue(database);
            scripts[1234] = file;
            Set("_scriptDb", database);
            ally.SetScriptNumber(Sap.LeaderKilling, 1234);
            child.SetScriptNumber(Sap.LeaderKilling, 1234);
            _host.NotifyLeaderKilling(Body("victim"), _pc);
            Assert.AreEqual(1, ally.ScriptSlot((int)Sap.LeaderKilling).Counters);
            Assert.AreEqual(0, child.ScriptSlot((int)Sap.LeaderKilling).Counters);
        }

        [TestCase("none")]
        [TestCase("mobile")]
        [TestCase("map")]
        public void SummonRemovalOnlyKeepsAnIdNeededByRemoteFollowers(string source)
        {
            WorldObject leader = Body("elemental");
            leader.IsSummoned = true;
            var actors = (Dictionary<string, WorldActorRecord>)typeof(ArcanumSectorDemo).GetField("_worldActors", PrivateInstance).GetValue(_host);
            if (source == "mobile")
                actors.Add("child", new WorldActorRecord { Actor = new FollowerRecord { LeaderOid = leader.Oid } });
            if (source == "map")
            {
                var world = new WorldSaveData();
                world.Maps["remote"] = new Dictionary<string, ObjectDelta>
                {
                    ["child"] = new ObjectDelta { LeaderOid = leader.Oid }
                };
                var deltas = (WorldDeltas)typeof(ArcanumSectorDemo).GetField("_worldDeltas", PrivateInstance).GetValue(_host);
                deltas.LoadFrom(world);
            }

            Invoke("ReleaseDestroyedLeader", leader);
            Assert.AreEqual(source != "none", actors.TryGetValue(leader.Oid, out WorldActorRecord marker));
            if (marker != null) Assert.IsTrue(marker.Removed && marker.Destroyed);
        }

        [Test]
        public void DestroyedLeaderReleasesOnlyItsImmediateChildrenIncludingRemoteWaits()
        {
            WorldObject leader = Body("leader"), child = Body("child"), nested = Body("nested");
            Assert.IsTrue(_host.FollowCritter(Npc(leader), _pc, true));
            Assert.IsTrue(_host.FollowCritter(Npc(child), leader, true));
            Assert.IsTrue(_host.FollowCritter(Npc(nested), child, true));
            Invoke("ReleaseDestroyedLeader", leader);
            Assert.IsNull(child.LeaderOid);
            Assert.IsEmpty(leader.FollowerOids);
            Assert.IsFalse(_party.Contains(child.Critter));
            Assert.IsFalse(_party.Contains(nested.Critter));
            Assert.AreEqual(child.Oid, nested.LeaderOid);
            Assert.AreEqual(child, nested.GetComponent<FollowerController>().Leader);

            _world.Deregister(leader);
            WorldObject remote = Body("waiting");
            remote.LeaderOid = leader.Oid;
            remote.NpcFlags |= WorldObject.OnfAiWaitHere;
            remote.WaitUntilMs = 123456;
            Invoke("RebindFollowerController", remote);
            Assert.IsNull(remote.LeaderOid);
            Assert.AreEqual(-1, remote.WaitUntilMs);
            Assert.AreEqual(0, remote.NpcFlags & WorldObject.OnfAiWaitHere);
        }

        [Test]
        public void ChangingLeadersReleasesTheOldFamiliarSlotAndSpeedEffect()
        {
            const uint tempusFugit = 0x04000000, familiar = 0x40000000;
            WorldObject pet = Body("pet"), other = Body("other");
            _pc.SpellFlags |= tempusFugit | familiar;
            pet.NpcFlags |= FollowerRules.Familiar;
            Assert.IsTrue(_host.FollowCritter(Npc(pet), _pc, true));
            Assert.AreNotEqual(0, pet.SpellFlags & tempusFugit);
            Assert.IsTrue(_host.FollowCritter(Npc(pet), other, true));
            Assert.AreEqual(0, pet.SpellFlags & tempusFugit);
            Assert.AreEqual(0, _pc.SpellFlags & familiar);
            CollectionAssert.DoesNotContain(_pc.FollowerOids, pet.Oid);
            CollectionAssert.AreEqual(new[] { pet.Oid }, other.FollowerOids);
        }

        [Test]
        public void LeavingGivesBackTheLeadersTempusFugit()
        {
            const uint tempusFugit = 0x04000000;
            WorldObject a = Body("a");
            _pc.SpellFlags |= tempusFugit;
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));
            Assert.AreNotEqual(0u, a.SpellFlags & tempusFugit);
            _host.DisbandFollower(Npc(a));
            Assert.AreEqual(0u, a.SpellFlags & tempusFugit, "critter_disband_internal -> sub_459EA0");
        }

        [Test]
        public void NormalRecruitmentHonorsCapacityWhileScriptedForcedFollowersDoNotConsumeIt()
        {
            WorldObject a = Body("a"), b = Body("b"), forced = Body("forced"), refused = Body("refused");
            Assert.IsTrue(_host.FollowCritter(Npc(a), _pc, false));
            Assert.IsTrue(_host.FollowCritter(Npc(b), _pc, false));
            Assert.IsFalse(_host.FollowCritter(Npc(refused), _pc, false));
            Assert.IsNull(refused.LeaderOid); Assert.IsFalse(refused.IsFollower);
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(forced, _pc);
            Assert.AreNotEqual(0, forced.NpcFlags & FollowerRules.ForcedFollower);
            Assert.AreEqual(2, FollowerRules.CountFollowers(new[] { a, b, forced }));
            CollectionAssert.AreEqual(new[] { "a", "b", "forced" }, _pc.FollowerOids);
            Assert.IsTrue(_party.Contains(forced.Critter));
            _host.DisbandFollower(Npc(a));
            Assert.IsTrue(_host.FollowCritter(Npc(refused), _pc, false));
            CollectionAssert.AreEqual(new[] { "b", "forced", "refused" }, _pc.FollowerOids);
        }

        [Test]
        public void NpcLeaderAndItsDescendantsTravelWithItsPcAncestorAndLeaveTogether()
        {
            WorldObject leader = Body("leader"), child = Body("child"), outsider = Body("outsider");
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(leader, _pc);
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(child, leader);
            Assert.AreEqual("leader", child.LeaderOid);
            Assert.AreSame(leader, child.GetComponent<FollowerController>().Leader);
            Assert.IsTrue(child.IsFollower); Assert.IsTrue(_party.Contains(child.Critter));
            CollectionAssert.AreEqual(new[] { "leader" }, _pc.FollowerOids);
            CollectionAssert.AreEqual(new[] { "child" }, leader.FollowerOids);
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(leader, outsider);
            Assert.IsFalse(leader.IsFollower); Assert.IsFalse(child.IsFollower);
            Assert.IsFalse(_party.Contains(leader.Critter)); Assert.IsFalse(_party.Contains(child.Critter));
            Assert.IsEmpty(_pc.FollowerOids);
            CollectionAssert.AreEqual(new[] { "leader" }, outsider.FollowerOids);
            Assert.AreSame(leader, child.GetComponent<FollowerController>().Leader);
        }

        [Test]
        public void WaitingRetainsLeaderButRemovesDirectMembershipAndForcedStatusThenChecksCapacityToReturn()
        {
            WorldObject follower = Body("follower"), child = Body("child");
            follower.NpcWait = 2;
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(follower, _pc); TestServices.PartOf<ScriptHost>(_host).CritterFollow(child, follower);
            _host.WaitFollower(Npc(follower));
            Assert.AreEqual("PLAYER", follower.LeaderOid);
            Assert.IsEmpty(_pc.FollowerOids);
            Assert.AreEqual(0, follower.NpcFlags & FollowerRules.ForcedFollower);
            Assert.AreNotEqual(0, follower.NpcFlags & WorldObject.OnfAiWaitHere);
            Assert.IsFalse(follower.IsFollower); Assert.IsFalse(child.IsFollower);
            Assert.IsFalse(follower.GetComponent<FollowerController>().enabled);
            Assert.AreEqual(7200000, follower.WaitUntilMs);
            _host.FollowCritter(Npc(Body("a")), _pc, false);
            _host.FollowCritter(Npc(Body("b")), _pc, false);
            _host.UnwaitFollower(Npc(follower), false);
            Assert.AreNotEqual(0, follower.NpcFlags & WorldObject.OnfAiWaitHere);
            _host.UnwaitFollower(Npc(follower), true);
            Assert.AreEqual(0, follower.NpcFlags & WorldObject.OnfAiWaitHere);
            Assert.AreNotEqual(0, follower.NpcFlags & FollowerRules.ForcedFollower);
            Assert.AreEqual(-1, follower.WaitUntilMs);
            Assert.IsTrue(follower.IsFollower); Assert.IsTrue(child.IsFollower);
            CollectionAssert.AreEqual(new[] { "a", "b", "follower" }, _pc.FollowerOids);
        }

        [Test]
        public void SilentReloadPreservesSavedOrderFlagsAndLeaderDespiteAdmissionFailure()
        {
            WorldObject a = Body("a"), b = Body("b");
            a.LeaderOid = b.LeaderOid = "PLAYER";
            a.NpcFlags = FollowerRules.ForcedFollower | WorldObject.OnfJilted;
            a.Critter.Level = 100;
            _pc.FollowerOids.AddRange(new[] { "b", "a" });
            _host.RecruitFollower(Npc(a), restoring: true);
            _host.RecruitFollower(Npc(b), restoring: true);
            _host.RecruitFollower(Npc(a), restoring: true);
            CollectionAssert.AreEqual(new[] { "b", "a" }, _pc.FollowerOids);
            Assert.AreEqual(FollowerRules.ForcedFollower | WorldObject.OnfJilted, a.NpcFlags);
            Assert.AreEqual("PLAYER", a.LeaderOid);
            Assert.IsTrue(_party.Contains(a.Critter));
        }

        [Test]
        public void SavedNpcLeaderCanMaterializeLaterWithoutFallbackRecruitmentOrSaveLoss()
        {
            WorldObject child = Body("child");
            child.LeaderOid = "later";
            child.NpcFlags = FollowerRules.ForcedFollower;
            _pc.FollowerOids.Add("later");
            _host.RecruitFollower(Npc(child), restoring: true);
            Assert.AreEqual("later", child.LeaderOid);
            Assert.IsTrue(_party.Contains(child.Critter), "pending saved followers must still be captured by the party save");
            Assert.IsFalse(child.GetComponent<FollowerController>());
            CollectionAssert.AreEqual(new[] { "later" }, _pc.FollowerOids);
            WorldObject leader = Body("later");
            leader.LeaderOid = "PLAYER";
            leader.FollowerOids.Add("child");
            _host.RecruitFollower(Npc(leader), restoring: true);
            Invoke("RetryPendingFollowerBindings");
            Assert.AreSame(leader, child.GetComponent<FollowerController>().Leader);
            Assert.AreEqual(FollowerRules.ForcedFollower, child.NpcFlags);
            Assert.IsTrue(child.IsFollower);
            CollectionAssert.AreEqual(new[] { "later" }, _pc.FollowerOids);
            CollectionAssert.AreEqual(new[] { "child" }, leader.FollowerOids);
        }

        [Test]
        public void SpellFollowAndControlExpiryMutateNpcLeadersDirectMembership()
        {
            WorldObject caster = Body("caster"), controlled = Body("controlled");
            var run = new MaintainedSpell { Caster = caster.Critter };
            TestServices.PartOf<SpellEffects>(_host).FollowCaster(run, Npc(controlled));
            Assert.AreEqual("caster", controlled.LeaderOid);
            Assert.AreNotEqual(0, controlled.NpcFlags & FollowerRules.ForcedFollower);
            CollectionAssert.AreEqual(new[] { "controlled" }, caster.FollowerOids);
            Assert.IsFalse(controlled.IsFollower);
            TestServices.PartOf<SpellEffects>(_host).FlagChanged(run, controlled, "obj_f_spell_flags", FollowerRules.MindControlled, false);
            Assert.IsNull(controlled.LeaderOid);
            Assert.IsEmpty(caster.FollowerOids);
            Assert.AreEqual(0, controlled.NpcFlags & FollowerRules.ForcedFollower);
            Assert.IsFalse(controlled.GetComponent<FollowerController>().enabled);
        }

        [Test]
        public void AuthoredLevelParticipatesInFollowerAdmission()
        {
            WorldObject npc = Body("high-level");
            npc.Critter = null;
            npc.StatBase = new int[28]; npc.StatBase[17] = 20;
            Assert.AreEqual(20, npc.EnsureCritter().Level);
            Assert.AreEqual(FollowResult.LowLevel, _host.CheckFollowerAdmission(Npc(npc), _pc));
        }

        [Test]
        public void DisbandWithoutLeaderDoesNotEraseAuthoredForcedFollowerFlag()
        {
            WorldObject npc = Body("not-yet-recruited");
            npc.NpcFlags = FollowerRules.ForcedFollower;
            _host.DisbandFollower(Npc(npc));
            Assert.AreEqual(FollowerRules.ForcedFollower, npc.NpcFlags);
        }

        [Test]
        public void DialogAdapterUsesLiveCapacityAndForceOnlySkipsThatGate()
        {
            _host.FollowCritter(Npc(Body("a")), _pc, false);
            _host.FollowCritter(Npc(Body("b")), _pc, false);
            WorldObject candidate = Body("candidate");
            var context = new DialogContextAdapter((PlayerCharacter)_pc.Critter, Npc(candidate), new GameState(), _host);
            Assert.AreEqual((int)FollowResult.LimitReached, context.CheckNpcFollow(false));
            Assert.AreEqual((int)FollowResult.Ok, context.CheckNpcFollow(true));
            Npc(candidate).Reaction = 0;
            Assert.AreEqual((int)FollowResult.Dislike, context.CheckNpcFollow(true));
        }

        [Test]
        public void DialogFollowingGateComparesImmediateLeaderIncludingWaitingPointer()
        {
            WorldObject leader = Body("leader"), child = Body("child");
            TestServices.PartOf<ScriptHost>(_host).CritterFollow(leader, _pc); TestServices.PartOf<ScriptHost>(_host).CritterFollow(child, leader);
            var childContext = new DialogContextAdapter((PlayerCharacter)_pc.Critter, Npc(child), new GameState(), _host);
            var directContext = new DialogContextAdapter((PlayerCharacter)_pc.Critter, Npc(leader), new GameState(), _host);
            Assert.IsFalse(childContext.IsNpcFollowingPc);
            Assert.IsTrue(directContext.IsNpcFollowingPc);
            _host.WaitFollower(Npc(leader));
            Assert.IsFalse(leader.IsFollower);
            Assert.IsTrue(directContext.IsNpcFollowingPc);
        }
    }
}
