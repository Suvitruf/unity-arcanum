using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Arcanum.Script;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class AptitudePointsTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private Action<Critter> _previousChanged;

        [SetUp]
        public void SetUp()
        {
            _previousChanged = Advancement.AptitudePointsChanged;
            Advancement.AptitudePointsChanged = null;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
            Advancement.AptitudePointsChanged = _previousChanged;
        }

        private WorldObject Npc(string oid, int magick = 0, int tech = 0)
        {
            var go = new GameObject(oid);
            go.SetActive(false);
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = ObjectType.Npc;
            body.StatBase = new int[24];
            for (int i = 0; i < 8; i++) body.StatBase[i] = 8;
            body.StatBase[22] = magick;
            body.StatBase[23] = tech;
            return body;
        }

        [Test]
        public void PointAdjustmentPrecedesClampAndSectorBiasFollowsConversion()
        {
            WorldObject body = Npc("adjusted", 2, 1);
            var world = new WorldState();
            world.Register(body);
            Critter actor = body.EnsureCritter();
            int points = -4;
            world.StatAdjustment = (obj, stat) => stat == 22 ? points : stat == 16 ? 30 : stat == 6 ? -2 : 0;
            Assert.AreEqual(25, actor.MagickAptitude);
            Assert.AreEqual(actor.Stats.Base(Stat.Willpower) - 2, actor.Stats.Effective(Stat.Willpower));
            points = 4;
            Assert.AreEqual(54, actor.MagickAptitude);
            world.Deregister(body);
            Assert.AreEqual(4, actor.MagickAptitude);
            world.TrackPlayerSector(body, default);
            Assert.AreEqual(54, actor.MagickAptitude);
        }

        private static PlayerCharacter Pc() => new PlayerCharacter(null, CritterStats.Default());
        private static Spell FirstSpell() => new Spell { Id = 0, College = MagickCollege.Conveyance, Level = 1 };
        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

        [TestCase(22)]
        [TestCase(23)]
        public void NativeSetterClampsAndRewieldsEvenWhenTheClampedValueDoesNotChange(int stat)
        {
            PlayerCharacter pc = Pc();
            var observed = new List<int>();
            Advancement.AptitudePointsChanged = actor => observed.Add(stat == 22 ? actor.BaseMagickPoints : actor.BaseTechPoints);
            pc.SetAptitudePoints(stat, -9);
            pc.SetAptitudePoints(stat, 999);
            pc.SetAptitudePoints(stat, 210);
            pc.SetAptitudePoints(16, 50); // derived aptitude has no native base setter
            CollectionAssert.AreEqual(new[] { 0, 210, 210 }, observed);
        }

        [Test]
        public void AuthoredNpcPointsAreIndependentOfItsSpellBookAndTechDegrees()
        {
            Critter actor = Npc("authored", 7, 3).EnsureCritter();
            actor.Spells.Learn(FirstSpell());
            actor.TechDegrees[0] = 6;
            Assert.AreEqual(7, actor.BaseMagickPoints);
            Assert.AreEqual(3, actor.BaseTechPoints);
            Assert.AreEqual(18, actor.MagickAptitude); // (350 - 165) / 10
            WorldObject sparse = Npc("sparse");
            sparse.StatBase = new int[8];
            Critter empty = sparse.EnsureCritter();
            empty.Spells.Learn(FirstSpell());
            Assert.AreEqual(0, empty.BaseMagickPoints);
        }

        [Test]
        public void EffectChangesAdjustEffectivePointsWithoutReplayingWieldScripts()
        {
            PlayerCharacter pc = Pc();
            pc.RestoreAptitudePoints(2, 1);
            int callbacks = 0;
            Advancement.AptitudePointsChanged = _ => callbacks++;
            var effect = new Effect { MagickPointsDelta = 3, TechPointsDelta = 1 };
            pc.Effects.Add(effect);
            Assert.AreEqual(5, pc.MagickPoints);
            Assert.AreEqual(2, pc.TechPoints);
            Assert.AreEqual(14, pc.MagickAptitude);
            Assert.AreEqual(2, pc.BaseMagickPoints);
            pc.Effects.Remove(effect);
            Assert.AreEqual(4, pc.MagickAptitude);
            Assert.AreEqual(0, callbacks);
        }

        [Test]
        public void SpellPurchaseIncrementsExplicitBaseAndRewieldsBeforeAddingCollegeLevel()
        {
            PlayerCharacter pc = Pc();
            pc.UnspentPoints = 1;
            pc.RestoreAptitudePoints(10, null);
            int seenPoints = -1, seenSpells = -1;
            Advancement.AptitudePointsChanged = actor => { seenPoints = actor.BaseMagickPoints; seenSpells = actor.Spells.Known.Count; };
            Assert.IsTrue(Advancement.TryLearnSpell(pc, FirstSpell()));
            Assert.AreEqual(11, seenPoints);
            Assert.AreEqual(0, seenSpells);
            Assert.AreEqual(1, pc.Spells.Known.Count);
            Assert.AreEqual(0, pc.UnspentPoints);
        }

        [Test]
        public void SheetUndoRefundsOnlyTheLastPurchaseAboveTheEntryRank()
        {
            PlayerCharacter pc = Pc();
            pc.UnspentPoints = 2;
            pc.RestoreAptitudePoints(10, null);
            Spell first = FirstSpell();
            var second = new Spell { Id = 1, College = first.College, Level = 2 };
            Assert.IsTrue(Advancement.TryLearnSpell(pc, first));
            Assert.IsTrue(Advancement.TryLearnSpell(pc, second));
            Assert.IsFalse(Advancement.TryUndoSpell(pc, first, 0));
            Assert.IsTrue(Advancement.TryUndoSpell(pc, second, 1));
            Assert.IsFalse(Advancement.TryUndoSpell(pc, second, 1));
            Assert.IsFalse(Advancement.TryUndoSpell(pc, first, 1));
            Assert.AreEqual(1, pc.UnspentPoints);
            Assert.AreEqual(11, pc.BaseMagickPoints);
            Assert.IsTrue(pc.Spells.Knows(first));
            Assert.IsFalse(pc.Spells.Knows(second));
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(15)]
        public void SpellMasteryUsesPurchasedRanksAndSurvivesTwoLoads(int college)
        {
            WorldObject body = Npc("pc");
            body.Type = ObjectType.Pc;
            var pc = new PlayerCharacter(body, CritterStats.Default()) { Level = 15, UnspentPoints = 5 };
            body.Critter = pc;
            var host = body.gameObject.AddComponent<ArcanumSectorDemo>();
            Spell Resolve(int id) => new Spell { Id = id, College = (MagickCollege)(id / 5), Level = id % 5 + 1 };
            pc.Stats.SetBase(Stat.Intelligence, 4);
            Assert.IsFalse(Advancement.TryLearnSpell(pc, Resolve(college * 5)));
            Assert.AreEqual(5, pc.UnspentPoints);
            pc.Stats.SetBase(Stat.Intelligence, 5);
            for (int i = 0; i < 5; i++)
            {
                Assert.IsFalse(body.TryGrantSpellMastery(college));
                Assert.IsTrue(Advancement.TryLearnSpell(pc, Resolve(college * 5 + i)));
            }
            Assert.AreEqual(5, body.SpellCollegeLevel(college));
            Assert.AreEqual(5, pc.BaseMagickPoints);
            Assert.IsTrue(host.KnowsSpell(body, college * 5 + 4));
            Assert.AreEqual(-1, body.SpellMastery);
            var grant = new ScriptAction { Type = (int)Sat.GiveSpellMasteryInCollege };
            grant.OpType[0] = (byte)Sfo.Triggerer;
            grant.OpType[1] = (byte)Svt.Number;
            grant.OpValue[1] = college;
            var file = new ScriptFile();
            file.Entries.Add(new ScriptCondition { Type = (int)Sct.True, Action = grant, Els = new ScriptAction { Type = (int)Sat.DoNothing } });
            new ScriptVm(host).Execute(file, new ScriptContext { Triggerer = body });
            Assert.AreEqual(college, host.GetSpellMastery(body));
            for (int i = 0; i < 2; i++)
            {
                var save = new PlayerSaveData();
                PlayerSaveMapper.Capture(pc, save);
                body = Npc("loaded");
                body.Type = ObjectType.Pc;
                pc = new PlayerCharacter(body, CritterStats.Default());
                body.Critter = pc;
                PlayerSaveMapper.Apply(Json(save.Clone()), pc, resolveSpell: Resolve);
                Assert.AreEqual(college, host.GetSpellMastery(body));
                Assert.AreEqual(5, body.SpellCollegeLevel(college));
                Assert.AreEqual(5, pc.Spells.Known.Count);
                Assert.IsTrue(pc.Spells.Knows(Resolve(college * 5)));
                Assert.AreEqual(0, pc.UnspentPoints);
                Assert.AreEqual(5, pc.BaseMagickPoints);
            }
            int other = (college + 1) % 16;
            body.SetSpellCollegeLevel(other, 5);
            Assert.IsFalse(body.TryGrantSpellMastery(other));
            Assert.AreEqual(college, body.SpellMastery);
        }

        [Test]
        public void LegacyBookAndUnmaterializedNpcRespectMasterySentinel()
        {
            var body = Npc("legacy");
            body.Type = ObjectType.Pc;
            var pc = new PlayerCharacter(body, CritterStats.Default());
            body.Critter = pc;
            PlayerSaveMapper.Apply(JsonConvert.DeserializeObject<PlayerSaveData>("{\"knownSpells\":[0,1,2,3,4]}"), pc);
            Assert.AreEqual(-1, body.SpellMastery);
            Assert.IsTrue(body.KnowsSpell(4));
            var npc = Npc("unseeded");
            int[] prototype = { 5 };
            npc.SpellTech = prototype;
            Assert.IsNull(npc.Critter);
            Assert.IsTrue(npc.KnowsSpell(4));
            Assert.IsTrue(npc.TryGrantSpellMastery(0));
            Assert.AreNotSame(prototype, npc.SpellTech);
            Assert.IsTrue(npc.HasGrown);
            Assert.AreEqual(0, npc.SpellMastery);
            npc.SetSpellCollegeLevel(16, 5);
            Assert.AreEqual(0, npc.SpellMastery);
            npc.EnsureCritter().Spells.Learn(FirstSpell());
            npc.SetSpellCollegeLevel(0, 0);
            Assert.IsFalse(npc.KnowsSpell(0));
            Assert.IsFalse(npc.KnowsSpell(80));
        }

        [Test]
        public void TechPurchaseIncrementsExplicitBaseBeforeChangingDegree()
        {
            PlayerCharacter pc = Pc();
            pc.UnspentPoints = 1;
            pc.RestoreAptitudePoints(null, 12);
            int seenPoints = -1, seenDegree = -1;
            Advancement.AptitudePointsChanged = actor => { seenPoints = actor.BaseTechPoints; seenDegree = actor.TechDegrees[0]; };
            Assert.IsTrue(Advancement.TryRaiseTechDegree(pc, TechDiscipline.Herbology));
            Assert.AreEqual(13, seenPoints);
            Assert.AreEqual(0, seenDegree);
            Assert.AreEqual(1, pc.TechDegrees[0]);
            Assert.AreEqual(0, pc.UnspentPoints);
        }

        [Test]
        public void TechSkillPurchaseRewieldsAfterUpdatingSkillAndPreservesTraining()
        {
            PlayerCharacter pc = Pc();
            pc.UnspentPoints = 1;
            pc.RestoreAptitudePoints(null, 12);
            pc.Skills.SetTechTraining(TechSkill.Firearms, SkillTraining.Apprentice);
            int seenPoints = -1, seenSkill = -1;
            Advancement.AptitudePointsChanged = actor => { seenPoints = actor.BaseTechPoints; seenSkill = actor.Skills.Tech(TechSkill.Firearms); };
            Assert.IsTrue(Advancement.TryRaiseTechSkill(pc, TechSkill.Firearms));
            Assert.AreEqual(13, seenPoints);
            Assert.AreEqual(1, seenSkill);
            Assert.AreEqual(SkillTraining.Apprentice, pc.Skills.TechTraining(TechSkill.Firearms));
            Assert.AreEqual(0, pc.UnspentPoints);
        }

        [Test]
        public void LegacyPlayerSaveKeepsEarnedCountsButExplicitZeroSurvivesJsonAndClone()
        {
            PlayerCharacter legacy = Pc();
            PlayerSaveMapper.Apply(Json(new PlayerSaveData
            {
                TechDegrees = new[] { 3 },
                TechSkills = new[] { 0, 2 | ((int)SkillTraining.Expert << 6), 0, 0 },
            }), legacy);
            legacy.Spells.Learn(FirstSpell()); // world restores the catalog after applying scalar state
            Assert.AreEqual(1, legacy.BaseMagickPoints);
            Assert.AreEqual(5, legacy.BaseTechPoints);
            int callbacks = 0;
            Advancement.AptitudePointsChanged = _ => callbacks++;
            legacy.RestoreAptitudePoints(0, 0);
            var saved = new PlayerSaveData();
            PlayerSaveMapper.Capture(legacy, saved);
            PlayerCharacter restored = Pc();
            PlayerSaveMapper.Apply(Json(saved.Clone()), restored);
            restored.Spells.Learn(FirstSpell());
            Assert.AreEqual(0, restored.BaseMagickPoints);
            Assert.AreEqual(0, restored.BaseTechPoints);
            Assert.AreEqual(0, callbacks);
        }

        [TestCase(22)]
        [TestCase(23)]
        public void ScriptStatWriteRewieldsThroughTheLiveHostAndReadsEffectivePoints(int stat)
        {
            var go = new GameObject("aptitude script host");
            go.SetActive(false);
            _objects.Add(go);
            ArcanumSectorDemo host = go.AddComponent<ArcanumSectorDemo>();
            WorldObject holder = Npc("holder", 4, 4);
            WorldObject item = Npc("equipment");
            item.Type = ObjectType.Armor;
            item.InvLocation = EquipmentSlots.FirstLoc;
            holder.EnsureInventory();
            holder.Inventory.Add(item);
            var calls = new List<Sap>();
            var operations = new InventoryTransactions(null, (actor, equipped, sap, extra) =>
            {
                Assert.IsTrue(host.ItemsAreBeingRewielded());
                Assert.AreSame(holder, actor);
                Assert.AreSame(item, equipped);
                calls.Add(sap);
                return true;
            }, null, null, null, null);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ArcanumSectorDemo).GetField("_inventoryTransactions", flags).SetValue(host, operations);
            Advancement.AptitudePointsChanged = (Action<Critter>)Delegate.CreateDelegate(typeof(Action<Critter>), host,
                typeof(ArcanumSectorDemo).GetMethod("OnAptitudePointsChanged", flags));

            holder.EnsureCritter().Effects.Add(new Effect { MagickPointsDelta = 3, TechPointsDelta = 3 });
            host.AdjustStat(holder, stat, -2);
            Assert.AreEqual(5, host.GetStat(holder, stat), "writes use base points; reads include effects");
            CollectionAssert.AreEqual(new[] { Sap.WieldOff, Sap.WieldOn }, calls);
            Assert.IsFalse(host.ItemsAreBeingRewielded());
            Assert.AreSame(item, holder.Inventory[0]);
            Assert.AreEqual(EquipmentSlots.FirstLoc, item.InvLocation);
            calls.Clear();
            holder.Critter.RestoreAptitudePoints(0, 0);
            Assert.IsEmpty(calls, "save reconstruction must not repeat equipment scripts");
        }

        [Test]
        public void WorldDeltaPersistsExplicitZeroAgainstAuthoredPointsAcrossRepeatedReloads()
        {
            WorldObject body = Npc("actor", 8, 4);
            var store = new WorldDeltas();
            Assert.IsTrue(store.OnMaterialized(body, "map"));
            Critter actor = body.EnsureCritter();
            actor.SetAptitudePoints(22, 0);
            actor.SetAptitudePoints(23, 0);
            int callbacks = 0;
            Advancement.AptitudePointsChanged = _ => callbacks++;
            for (int pass = 0; pass < 2; pass++)
            {
                store.Flush(body);
                var save = new WorldSaveData();
                store.WriteTo(save);
                ObjectDelta delta = Json(save).Maps["map"]["actor"];
                Assert.IsFalse(delta.IsEmpty);
                Assert.AreEqual(0, delta.MagickPointsBase);
                Assert.AreEqual(0, delta.TechPointsBase);
                store = new WorldDeltas();
                store.LoadFrom(Json(save));
                body = Npc("actor", 8, 4);
                Assert.IsTrue(store.OnMaterialized(body, "map"));
                Assert.AreEqual(0, body.EnsureCritter().BaseMagickPoints);
                Assert.AreEqual(0, body.EnsureCritter().BaseTechPoints);
            }
            Assert.AreEqual(0, callbacks);
        }

        [Test]
        public void SpawnedActorCaptureAndFollowerCloneRetainPointOverrides()
        {
            WorldObject body = Npc("summon", 8, 2);
            body.EnsureCritter().RestoreAptitudePoints(0, 17);
            SpellObjectRecord summon = Json(SpellSaveMapper.CaptureObject(body, "map", Vector2Int.zero, 100f).Clone());
            Assert.AreEqual(0, summon.MagickPointsBase);
            Assert.AreEqual(17, summon.TechPointsBase);
            FollowerRecord follower = Json(new FollowerRecord { MagickPointsBase = 0, TechPointsBase = 17 }.Clone());
            Assert.AreEqual(0, follower.MagickPointsBase);
            Assert.AreEqual(17, follower.TechPointsBase);
            Assert.IsNull(Json(new FollowerRecord()).MagickPointsBase);
            Assert.IsNull(Json(new SpellObjectRecord()).TechPointsBase);
        }
    }
}
