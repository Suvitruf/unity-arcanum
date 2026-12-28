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
    public sealed class AiFleeTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor, _target;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("flee rules");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _world.Map = new LoadedMap(null, new WorldState());
            _actor = Body("actor", ObjectType.Npc);
            _target = Body("target", ObjectType.Pc);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private void SetField(string name, object value)
            => typeof(ArcanumSectorDemo).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_world, value);

        private WorldObject Body(string name, ObjectType type)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = name;
            body.FollowerOids = new List<string>();
            _world.World.RegisterByOid(body);
            CritterStats stats = body.EnsureCritter().Stats;
            stats.HpAdj += 100 - stats.MaxHp;
            stats.RecalculateDerived();
            return body;
        }

        private void SetThresholds(string row)
        {
            var entries = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, row) };
            TestServices.TablesOf(_world).AiPackets = AiParamsTable.Read(new MesFile(entries));
        }

        [Test]
        public void FleeMagicPrefersChargedInventoryAtHalfFatigueAndFallsBackWhenNoEntriesExist()
        {
            Critter caster = _actor.Critter;
            caster.RestoreAptitudePoints(1, null);
            caster.Stats.SetBase(Stat.Intelligence, 10);
            caster.Stats.FatigueAdj += 100 - caster.Stats.MaxFatigue;
            caster.Stats.RecalculateDerived();
            var learned = new Spell { Id = 13, Level = 4, AiFlee = 3, FatigueCost = 25 };
            var stored = new Spell { Id = 69, Level = 5, AiFlee = 10, FatigueCost = 30 };
            TestServices.TablesOf(_world).PutSpells(new List<Spell> { learned, stored });
            caster.Spells.Learn(learned);
            var go = new GameObject("magick item");
            go.transform.SetParent(_root.transform, false);
            var wand = go.AddComponent<WorldObject>();
            wand.Type = ObjectType.Generic;
            wand.AdditionalItemSpells = new[] { -1, stored.Id, -1, -1 };
            wand.SpellMana = 1;
            _actor.Inventory = new List<WorldObject> { wand };
            _actor.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;

            caster.Stats.FatigueDamage = 49;
            Assert.IsTrue(_world.ChooseFleeMagic(caster, out Spell spell, out WorldObject source));
            Assert.AreSame(learned, spell);
            Assert.IsNull(source);
            caster.Stats.FatigueDamage = 50;
            Assert.IsTrue(_world.ChooseFleeMagic(caster, out spell, out source));
            Assert.AreSame(learned, spell); // cached before the fatigue threshold changed
            _world.InvalidateMagicChoices(_actor);
            Assert.IsTrue(_world.ChooseFleeMagic(caster, out spell, out source));
            Assert.AreSame(stored, spell);
            Assert.AreSame(wand, source);
            wand.SpellMana = 0;
            _world.InvalidateMagicChoices(_actor, wand);
            Assert.IsTrue(_world.ChooseFleeMagic(caster, out spell, out source));
            Assert.AreSame(learned, spell);
            Assert.IsNull(source);
        }

        [Test]
        public void IdleHealing_UsesKitBeforeLightMagicAndSkipsSleepingOrFleeing()
        {
            Critter actor = _actor.Critter;
            actor.RestoreAptitudePoints(1, null);
            var light = new Spell { Id = 60, AiHealLight = 1 };
            actor.Spells.Learn(light);
            actor.Stats.HpDamage = 11;
            Assert.IsFalse(_world.ChoosePatient(actor, true, out _));
            Assert.IsTrue(_world.ChoosePatient(actor, false, out var treatment));
            Assert.AreSame(light, treatment.Spell);
            WorldObject kit = new GameObject("kit").AddComponent<WorldObject>();
            kit.transform.SetParent(_root.transform, false);
            kit.Type = ObjectType.Generic;
            kit.GenericFlags = 8;
            _actor.Inventory = new List<WorldObject> { kit };
            Assert.IsTrue(_world.ChoosePatient(actor, false, out treatment));
            Assert.IsTrue(treatment.UseHealSkill);
            Assert.AreSame(kit, treatment.Item);
            _actor.CritterFlags |= WorldObject.OcfFleeing;
            Assert.IsFalse(_world.ChoosePatient(actor, false, out _));
            _actor.CritterFlags = 0x1000;
            Assert.IsFalse(_world.ChoosePatient(actor, false, out _));
            _actor.CritterFlags = 0;
            actor.Stats.HpDamage = 10;
            Assert.IsFalse(_world.ChoosePatient(actor, false, out _));
        }

        [Test]
        public void FleeMagicSkipsActiveSpellsAndRequiresIntelligenceWillpowerAndUnspentFatigue()
        {
            Critter caster = _actor.Critter;
            caster.RestoreAptitudePoints(1, null);
            var spell = new Spell { Id = 69, Level = 5, AiFlee = 10, MinWillpower = 18 };
            caster.Spells.Learn(spell);
            caster.Stats.SetBase(Stat.Intelligence, 4);
            caster.Stats.SetBase(Stat.Willpower, 18);
            Assert.IsFalse(_world.ChooseFleeMagic(caster, out _, out _));
            caster.Stats.SetBase(Stat.Intelligence, 5);
            caster.Stats.SetBase(Stat.Willpower, 17);
            Assert.IsFalse(_world.ChooseFleeMagic(caster, out _, out _));
            caster.Stats.SetBase(Stat.Willpower, 18);
            spell.FatigueCost = caster.Stats.Fatigue;
            Assert.IsFalse(_world.ChooseFleeMagic(caster, out _, out _));
            spell.FatigueCost--;
            Assert.IsTrue(_world.ChooseFleeMagic(caster, out _, out _));
            SpellMaintenance previous = Casting.Maintenance;
            try
            {
                Casting.Maintenance = new SpellMaintenance();
                Casting.Maintenance.Add(caster, caster, spell);
                Assert.IsFalse(_world.ChooseFleeMagic(caster, out _, out _));
            }
            finally { Casting.Maintenance = previous; }
        }

        [Test]
        public void PriorFleeSpellClearsTheFlagAndYieldsToTheRetreatGoal()
        {
            var brain = _actor.gameObject.AddComponent<NpcCombatant>();
            const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(NpcCombatant).GetField("_self", PrivateInstance).SetValue(brain, _actor);
            _actor.CritterFlags = WorldObject.OcfFleeing | 0x10000;
            Assert.IsFalse((bool)typeof(NpcCombatant).GetMethod("TryFleeMagic", PrivateInstance).Invoke(brain, null));
            Assert.AreEqual(WorldObject.OcfFleeing, _actor.CritterFlags);
        }

        [TestCase(30, 20, true)]
        [TestCase(31, 20, false)]
        [TestCase(5, 19, false)]
        public void TargetHpVetoPrecedesInclusiveOwnHpThreshold(int actorHp, int targetHp, bool expected)
        {
            SetThresholds("30 9 99 20");
            _actor.Critter.Stats.HpDamage = 100 - actorHp;
            _target.Critter.Stats.HpDamage = 100 - targetHp;
            Assert.AreEqual(expected, _world.ShouldFlee(_actor, _target));
        }

        [Test]
        public void MissingPacketFearlessnessMindControlAndLeaderCharismaVetoFlight()
        {
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            SetThresholds("100 0 0 0");
            _actor.AiPacket = 2;
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            _actor.AiPacket = 0;
            _actor.CritterFlags |= (int)AiKos.OcfNoFlee;
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            _actor.CritterFlags = 0;
            _actor.SpellFlags = FollowerRules.MindControlled;
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            _actor.SpellFlags = 0;
            WorldObject leader = Body("leader", ObjectType.Npc);
            _actor.LeaderOid = leader.Oid;
            leader.Critter.Stats.SetBase(Stat.Charisma, 20);
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            leader.Critter.Stats.SetBase(Stat.Charisma, 19);
            Assert.IsTrue(_world.ShouldFlee(_actor, _target));
        }

        [TestCase(9, 19, true)]
        [TestCase(10, 19, false)]
        [TestCase(15, 20, true)]
        [TestCase(16, 20, false)]
        [TestCase(34, 39, true)]
        [TestCase(35, 39, false)]
        [TestCase(40, 40, true)]
        [TestCase(41, 40, false)]
        public void SpellRestraintUsesExclusiveLevelBands(int actor, int target, bool stronger)
            => Assert.AreEqual(stronger, FollowerRules.StrongerTarget(actor, target));

        [Test]
        public void PartySizeAndLevelIncludeEachDescendantOnce()
        {
            WorldObject follower = Body("follower", ObjectType.Npc);
            WorldObject summon = Body("summon", ObjectType.Npc);
            _target.FollowerOids.Add(follower.Oid);
            follower.LeaderOid = _target.Oid;
            follower.FollowerOids.Add(summon.Oid);
            summon.LeaderOid = follower.Oid;
            summon.NpcFlags |= FollowerRules.ForcedFollower;
            _target.Critter.Level = 3;
            _actor.Critter.Level = 2;
            follower.Critter.Level = 20;
            summon.Critter.Level = 4;

            SetThresholds("0 2 99 0");
            Assert.IsTrue(_world.ShouldFlee(_actor, follower)); // target's immediate leader has three members
            SetThresholds("0 3 26 0");
            Assert.IsFalse(_world.ShouldFlee(_actor, _target));
            SetThresholds("0 3 25 0");
            Assert.IsTrue(_world.ShouldFlee(_actor, _target)); // 3 + 20 + 4 - 2

            var party = new Party();
            party.Add(_target.Critter);
            party.Add(follower.Critter);
            party.Add(summon.Critter);
            SetField("_playerObject", _target);
            SetField("_party", party);
            Assert.IsTrue(_world.ShouldFlee(_actor, follower));
            party.Remove(summon.Critter);
            Assert.IsFalse(_world.ShouldFlee(_actor, follower));
        }
    }
}
