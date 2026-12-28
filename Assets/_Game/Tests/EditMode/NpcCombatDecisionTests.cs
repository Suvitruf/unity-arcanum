using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class NpcCombatDecisionTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor, _enemy;
        private Random.State _randomState;

        [SetUp]
        public void SetUp()
        {
            _randomState = Random.state;
            Random.InitState(714);
            _root = new GameObject("Combat decision fixture");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
            _actor = Body("actor");
            _enemy = Body("enemy");
            _actor.Critter.RestoreAptitudePoints(10, null);
            _actor.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Random.state = _randomState;
        }

        private void SetField(string name, object value)
            => typeof(ArcanumSectorDemo).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_world, value);

        private WorldObject Body(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc;
            body.Oid = name;
            body.FollowerOids = new List<string>();
            _world.World.RegisterByOid(body);
            CritterStats stats = body.EnsureCritter().Stats;
            stats.HpAdj += 100 - stats.MaxHp;
            stats.FatigueAdj += 100 - stats.MaxFatigue;
            stats.RecalculateDerived();
            return body;
        }

        private void Packet(int healChance, int defensiveThreshold = 0)
        {
            var row = new int[17];
            row[13] = defensiveThreshold;
            row[14] = healChance;
            var entries = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, string.Join(" ", row)) };
            TestServices.TablesOf(_world).AiPackets = AiParamsTable.Read(new MesFile(entries));
        }

        private NpcMagicAction Choose() => _world.ChooseCombatMagic(_actor.Critter, _enemy, out NpcMagicAction action) ? action : default;

        private NpcMagicAction ChooseAfterCastRoll()
        {
            for (int i = 0; i < 128; i++)
            {
                NpcMagicAction action = Choose();
                if (action.Spell != null || action.Item) return action;
            }
            Assert.Fail("No combat magic selected in 128 decisions");
            return default;
        }

        [TestCase(30, 0, true)]
        [TestCase(31, 0, false)]
        [TestCase(31, 100, true)]
        [TestCase(40, 100, false)]
        public void HealingChancePrecedesHeavyTier(int health, int chance, bool expected)
        {
            Packet(chance);
            _actor.Critter.Stats.HpDamage = 100 - health;
            var heavy = new Spell { Id = 64, AiHealHeavy = 1 };
            _actor.Critter.Spells.Learn(heavy);
            Assert.AreEqual(expected ? heavy : null, Choose().Spell);
        }

        [Test]
        public void HealingChecksSelfThenLeaderThenFollowersAndCuresPoisonBeforeLight()
        {
            Packet(100);
            WorldObject leader = Body("leader"), other = Body("other");
            _actor.LeaderOid = leader.Oid;
            leader.FollowerOids.Add(_actor.Oid);
            leader.FollowerOids.Add(other.Oid);
            var cure = new Spell { Id = 61, AiCurePoison = 1 };
            var light = new Spell { Id = 60, AiHealLight = 1 };
            _actor.Critter.Spells.Learn(cure);
            _actor.Critter.Spells.Learn(light);
            foreach (WorldObject body in new[] { _actor, leader, other }) body.Critter.Stats.HpDamage = 40;
            _actor.Critter.Stats.PoisonLevel = 5;
            NpcMagicAction action = Choose();
            Assert.AreSame(cure, action.Spell);
            Assert.AreSame(_actor, action.Target);
            _actor.Critter.Stats.HpDamage = 0;
            _actor.Critter.Stats.PoisonLevel = 0;
            Assert.AreSame(leader, Choose().Target);
            leader.Critter.Stats.HpDamage = 0;
            Assert.AreSame(other, Choose().Target);
        }

        [Test]
        public void SummonPrecedesDefensiveAndOffensiveAndDefensive2TargetsEnemy()
        {
            Packet(0);
            var summon = new Spell { Id = 70, AiSummon = 1 };
            var defensive = new Spell { Id = 71, AiDefensive = 1, AiDefensive2 = 1 };
            var offensive = new Spell { Id = 72, AiOffensive = 1 };
            foreach (Spell spell in new[] { summon, defensive, offensive }) _actor.Critter.Spells.Learn(spell);
            NpcMagicAction action = ChooseAfterCastRoll();
            Assert.AreSame(summon, action.Spell);
            Assert.AreSame(_actor, action.Target);
            _actor.FollowerOids.Add(Body("summon").Oid);
            action = ChooseAfterCastRoll();
            Assert.AreSame(defensive, action.Spell);
            Assert.AreSame(_enemy, action.Target);
            Packet(0, 100);
            Assert.AreSame(offensive, ChooseAfterCastRoll().Spell);
        }

        [Test]
        public void RetargetingPrefersConsciousCritterAndKeepsCurrentOnEqualScores()
        {
            var next = Body("new attacker");
            Assert.AreSame(_enemy, _world.ChooseCombatTarget(_actor, _enemy, next));
            _enemy.Critter.Stats.FatigueDamage = _enemy.Critter.Stats.MaxFatigue;
            Assert.AreSame(next, _world.ChooseCombatTarget(_actor, _enemy, next));
            _enemy.Critter.Stats.FatigueDamage = 0;
            _actor.Critter.Stats.SetBase(Stat.Intelligence, 4);
            next.NameIndex = 6719;
            Assert.AreSame(next, _world.ChooseCombatTarget(_actor, _enemy, next));
        }

        [Test]
        public void GrenadeRequestIsDeferredWhileBackingOffAndClearedOnTheFirstAttempt()
        {
            const int CheckGrenade = 0x40000000, BackingOff = 0x10000000;
            _actor.NpcFlags = CheckGrenade | BackingOff;
            Assert.IsFalse(_world.TryAiGrenade(_actor, _enemy));
            Assert.AreEqual(CheckGrenade | BackingOff, _actor.NpcFlags);
            _actor.NpcFlags = CheckGrenade;
            Assert.IsFalse(_world.TryAiGrenade(_actor, _enemy));
            Assert.Zero(_actor.NpcFlags);
        }
    }
}
