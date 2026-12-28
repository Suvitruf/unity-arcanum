using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerCombatTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _leader, _enemy;
        private FollowerController _follower;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Follower combat fixture");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
            _leader = Actor("leader", ObjectType.Pc);
            typeof(ArcanumSectorDemo).GetField("_playerObject", Instance).SetValue(_world, _leader);
            _follower = Follows(Actor("follower"), _leader);
            _enemy = Actor("enemy");
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Actor(string oid, ObjectType type = ObjectType.Npc)
        {
            var obj = new GameObject(oid);
            obj.transform.SetParent(_root.transform, false);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = oid;
            body.FollowerOids = new List<string>();
            body.Critter = type == ObjectType.Pc ? new PlayerCharacter(body, CritterStats.Default())
                : new NpcCharacter(body, CritterStats.Default(), 0);
            _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private FollowerController Follows(WorldObject actor, WorldObject leader)
        {
            actor.LeaderOid = leader.Oid;
            leader.FollowerOids.Add(actor.Oid);
            actor.IsFollower = leader == _leader;
            var follower = actor.gameObject.AddComponent<FollowerController>();
            follower.Init(_world, actor, _world.RenderPixelsPerUnit, leader);
            return follower;
        }

        private void Notify(WorldObject attacker, WorldObject victim)
            => typeof(ArcanumSectorDemo).GetMethod("NotifyFollowerCombatFocus", Instance).Invoke(_world, new object[] { attacker, victim });

        [Test]
        public void BothLeadersNotifyTheirDirectFollowersAndTheCombatGoalSurvivesRebinding()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            FollowerController grandchild = Follows(Actor("grandchild"), ally);
            FollowerController enemyAlly = Follows(Actor("enemy follower"), _enemy);
            Notify(_leader, _enemy);
            Assert.AreSame(_enemy, _follower.CurrentTarget);
            Assert.AreSame(_leader, enemyAlly.CurrentTarget);
            Assert.IsNull(grandchild.CurrentTarget);

            NpcCombatant combat = ally.GetComponent<NpcCombatant>();
            typeof(ArcanumSectorDemo).GetMethod("RebindFollowerController", Instance).Invoke(_world, new object[] { ally });
            Notify(_leader, _enemy);
            Assert.AreEqual(1, ally.GetComponents<NpcCombatant>().Length);
            Assert.IsTrue(combat.enabled);
            Assert.AreSame(_enemy, combat.CurrentTarget);
        }

        [TestCase(ObjectType.Portal)]
        [TestCase(ObjectType.Container)]
        [TestCase(ObjectType.Scenery)]
        public void StructuralTargetsBypassObjectionsButRespectLocksAndBrokenObjects(ObjectType type)
        {
            WorldObject obj = Actor("obstacle", type);
            obj.Critter = null;
            WorldObject ally = _follower.GetComponent<WorldObject>();
            obj.Origin = ally.Origin = 3;
            obj.Invulnerable = true;
            Notify(_leader, obj);
            Assert.IsNull(_follower.CurrentTarget);
            obj.Invulnerable = false;
            Notify(_leader, _enemy);
            ally.CritterFlags2 |= WorldObject.Ocf2TargetLock;
            Notify(_leader, obj);
            Assert.AreSame(_enemy, _follower.CurrentTarget);
            ally.CritterFlags2 &= ~WorldObject.Ocf2TargetLock;
            Notify(_leader, obj);
            Assert.AreSame(obj, _follower.CurrentTarget);
            Assert.AreEqual(0, ally.CritterFlags2 & WorldObject.Ocf2TargetLock);
            obj.PortalFlags |= 0x80;
            obj.ContainerFlags |= 0x80;
            obj.SceneryFlags |= 2;
            Assert.IsFalse(ObjectBreakage.CanFocusObstacle(obj));
        }

        [Test]
        public void OriginRefusalAndWaitingFollowersDoNotAcquireTheLeadersOpponent()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            ally.Origin = _enemy.Origin = 3;
            Notify(_enemy, _leader);
            Assert.IsNull(_follower.CurrentTarget);
            ally.Origin = 0;
            _leader.FollowerOids.Clear();
            Notify(_enemy, _leader);
            Assert.IsNull(_follower.CurrentTarget);
            _leader.FollowerOids = null;
            Notify(_enemy, _leader);
            Assert.AreSame(_enemy, _follower.CurrentTarget);
        }

        [Test]
        public void APartyMemberCanRefuseItsLeadersTargetUntilMindControlled()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            Follows(_enemy, _leader);
            Notify(_leader, _enemy);
            Assert.IsNull(_follower.CurrentTarget);
            ally.SpellFlags |= FollowerRules.MindControlled;
            Notify(_leader, _enemy);
            Assert.AreSame(_enemy, _follower.CurrentTarget);
        }

        [Test]
        public void SurrenderedTargetKeepsTheFightAliveUntilTheFollowerDropsIt()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            _enemy.CritterFlags |= WorldObject.OcfSurrendered;
            _enemy.transform.position = IsoProjection.TileToWorld(20, 0, _world.RenderPixelsPerUnit);
            _follower.ConsiderCombatTarget(_enemy);
            Assert.IsFalse(_world.Combat.CombatActive);
            typeof(FollowerController).GetMethod("Update", Instance).Invoke(_follower, null);
            Assert.AreSame(_enemy, _follower.CurrentTarget);
            _world.Combat.Join(_leader.Critter);
            Assert.IsTrue(_world.ValidCombatFocus(ally, _enemy));
            MethodInfo check = typeof(ArcanumSectorDemo).GetMethod("EndCombatIfNoEnemies", Instance);
            check.Invoke(_world, null);
            Assert.IsTrue(_world.Combat.CombatActive);
            _enemy.transform.position = IsoProjection.TileToWorld(21, 0, _world.RenderPixelsPerUnit);
            Assert.IsFalse(_world.ValidCombatFocus(ally, _enemy));
            ally.GetComponent<NpcCombatant>().StopFighting();
            check.Invoke(_world, null);
            Assert.IsFalse(_world.Combat.CombatActive);
        }

        [Test]
        public void LostFocusGetsOneDecisionAndStandDownClearsTargetAndRetreatFlags()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            _world.Combat.Join(_leader.Critter);
            _follower.ConsiderCombatTarget(_enemy);
            ally.NpcFlags |= NpcCombatant.BackingOff;
            ally.CritterFlags2 |= WorldObject.Ocf2TargetLock;
            _enemy.Off = true;
            MethodInfo check = typeof(ArcanumSectorDemo).GetMethod("EndCombatIfNoEnemies", Instance);
            check.Invoke(_world, null);
            Assert.IsTrue(_world.Combat.CombatActive);
            ally.GetComponent<NpcCombatant>().StopFighting();
            Assert.AreEqual(0, ally.CritterFlags2 & WorldObject.Ocf2TargetLock);
            Assert.AreEqual(0, ally.NpcFlags & NpcCombatant.BackingOff);
            check.Invoke(_world, null);
            Assert.IsFalse(_world.Combat.CombatActive);
        }

        [Test]
        public void SentAwayInAFightFightsOnAndDoesNotTalk()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            _follower.ConsiderCombatTarget(_enemy);
            _world.DisbandFollower((NpcCharacter)ally.Critter);
            Assert.IsFalse(ally.IsFollower);
            Assert.AreNotEqual(0, ally.NpcFlags & CombatScriptCallbacks.FightingFlag);
            Assert.AreSame(_enemy, ally.GetComponent<NpcCombatant>().CurrentTarget);
            CollectionAssert.Contains(_world.Combat.Fighters, ally.Critter);
            Assert.AreEqual(2, _world.AiCanSpeak(ally, false), "AI_SPEAK_COMBAT");
        }

        [Test]
        public void SentAwayWithoutAnEnemyLeavesTheFightOfTheParty()
        {
            WorldObject ally = _follower.GetComponent<WorldObject>();
            _world.Combat.Join(_leader.Critter);
            _world.Combat.Join(ally.Critter);
            _world.Combat.Join(_enemy.Critter);
            _world.DisbandFollower((NpcCharacter)ally.Critter);
            CollectionAssert.DoesNotContain(_world.Combat.Fighters, ally.Critter);
            Assert.AreEqual(0, _world.AiCanSpeak(ally, false), "AI_SPEAK_OK");
        }

        [Test]
        public void WhoIsInTheMiddleOfABlowOrOnTheGroundDoesNotTalk()
        {
            const int ok = 0, engaged = 3;
            WorldObject ally = _follower.GetComponent<WorldObject>();
            var texture = new Texture2D(2, 2);
            var picture = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero);
            Sprite[] frames = { picture, picture, picture };
            SpriteFrameAnimator body = ally.GetComponent<SpriteFrameAnimator>();
            body.Init(frames, 10f, artId: 0u);
            Assert.AreEqual(ok, _world.AiCanSpeak(ally, false), "standing");
            Assert.IsTrue(body.Fidget(null));
            Assert.AreEqual(ok, _world.AiCanSpeak(ally, false), "a fidget gives way");
            body.PlayOnce(frames, 10f, null, actionFrame: 1);
            Assert.AreEqual(engaged, _world.AiCanSpeak(ally, false), "a blow");
            Assert.AreEqual(ok, _world.AiCanSpeak(ally, true), "asked without the look at what it does");
            body.InterruptAttack();
            body.Fall(frames, 10f, instant: true, posed: true);
            Assert.AreEqual(ok, _world.AiCanSpeak(ally, false), "a pose");
            body.Fall(frames, 10f, instant: true);
            Assert.AreEqual(engaged, _world.AiCanSpeak(ally, false), "knocked down");
            Object.DestroyImmediate(picture);
            Object.DestroyImmediate(texture);
        }

        [Test]
        public void FollowResumesAtTheLastCombatTile()
        {
            _follower.ConsiderCombatTarget(_enemy);
            WorldObject ally = _follower.GetComponent<WorldObject>();
            NpcCombatant combat = ally.GetComponent<NpcCombatant>();
            Vector2Int tile = new Vector2Int(1, 1);
            combat.WarpTo(tile);
            combat.StopFighting();
            combat.enabled = false;
            typeof(FollowerController).GetMethod("Update", Instance).Invoke(_follower, null);
            Assert.AreEqual(tile, typeof(FollowerController).GetField("_prevTile", Instance).GetValue(_follower));
            Assert.AreEqual(0, ally.NpcFlags & CombatScriptCallbacks.FightingFlag);
            Assert.IsNull(_follower.CurrentTarget);
        }
    }
}
