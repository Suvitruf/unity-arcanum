using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The effects an NPC is made with (<c>OBJ_F_CRITTER_EFFECTS_IDX</c> and its causes) and
    /// what of a critter's effects a save keeps.</summary>
    public sealed class AuthoredEffectsTests
    {
        private const int CauseRace = 0, CauseClass = 2, CauseItem = 5, CauseGender = 9;
        private const int HumanRace = 64, ClassWithIntelligence = 78, Female = 330;

        private readonly List<GameObject> _made = new List<GameObject>();
        private CastingWorldProbe _magick;

        [SetUp]
        public void SetUp()
        {
            Casting.World = _magick = new CastingWorldProbe();
            // rules/effect.mes: 78 "st +1, in +4, pe +1", 330 "st -1, cn +1", 158 "speed -2"; 64 is empty.
            _magick.BuildAuthoredEffect = (number, cause) => number switch
            {
                ClassWithIntelligence => Stats(number, cause, (Stat.Strength, 1), (Stat.Intelligence, 4), (Stat.Perception, 1)),
                Female => Stats(number, cause, (Stat.Strength, -1), (Stat.Constitution, 1)),
                Encumbrance.EffectId => new Effect
                {
                    Id = number,
                    Cause = (EffectCause)cause,
                    Modifiers = new[] { new EffectModifier { Attribute = "speed", Operation = EffectOperation.Add, Value = -2 } },
                },
                _ => null,
            };
        }

        [TearDown]
        public void TearDown()
        {
            Casting.World = null;
            foreach (GameObject go in _made)
                if (go) Object.DestroyImmediate(go);
            _made.Clear();
        }

        [Test]
        public void SavedWoundCanExceedTheUnmodifiedMaximumUntilTheBonusReturns()
        {
            WorldObject body = Npc(8, null, null);
            body.Oid = "wounded";
            var store = new WorldDeltas();
            store.OnMaterialized(body, "city");
            Critter actor = body.EnsureCritter();
            int original = actor.Stats.MaxHp;
            actor.Effects.Add(new Effect { MaxHpDelta = 5, Cause = EffectCause.Injury, Duration = 10 });
            actor.Stats.HpDamage = actor.Stats.MaxHp - 1;
            store.Flush(body);
            var save = new WorldSaveData();
            store.WriteTo(save);
            store = new WorldDeltas();
            store.LoadFrom(save.Clone());
            WorldObject restored = Npc(8, null, null);
            restored.Oid = body.Oid;
            store.OnMaterialized(restored, "city");
            actor = restored.EnsureCritter();
            Assert.AreEqual(original + 5, actor.Stats.MaxHp);
            Assert.AreEqual(1, actor.Stats.Hp);
            actor.Effects.Tick(10);
            Assert.AreEqual(original, actor.Stats.MaxHp);
            Assert.AreEqual(1, actor.Stats.Hp);
        }

        [Test]
        public void FatigueAloneSurvivesAWorldDeltaAndCanBeCleared()
        {
            WorldObject body = Npc(8, new int[0], new int[0]);
            body.Oid = "test";
            var store = new WorldDeltas();
            store.OnMaterialized(body, "city");
            body.EnsureCritter().Stats.FatigueDamage = 6;
            foreach (int expected in new[] { 6, 0 })
            {
                store.Flush(body);
                var save = new WorldSaveData();
                store.WriteTo(save);
                store = new WorldDeltas();
                store.LoadFrom(save.Clone());
                body = Npc(8, new int[0], new int[0]);
                body.Oid = "test";
                store.OnMaterialized(body, "city");
                Assert.AreEqual(expected, body.EnsureCritter().Stats.FatigueDamage);
                body.Critter.Stats.FatigueDamage = 0;
            }
        }

        [Test]
        public void AnNpcIsBuiltWithTheEffectsOfItsRaceClassAndGender()
        {
            // Sebastian: base intelligence 9, class effect 78 (+4) and the human race → 13, which is
            // exactly what his degree 4 asks for (tech.c: minimum intelligence 13).
            WorldObject body = Npc(intelligence: 9, new[] { ClassWithIntelligence, HumanRace }, new[] { CauseClass, CauseRace });
            body.SpellTech = new int[25];
            body.SpellTech[17 + (int)TechDiscipline.Electric] = 4;
            Critter sebastian = body.EnsureCritter();

            Assert.That(sebastian.Stats.Base(Stat.Intelligence), Is.EqualTo(9));
            Assert.That(sebastian.Stats.Effective(Stat.Intelligence), Is.EqualTo(13));
            Assert.That(Advancement.TechLevelPct(sebastian, TechDiscipline.Electric), Is.EqualTo(50),
                "degree 4 at full intelligence is level 50; at 9 it counted as degree 2, level 20");
            Assert.That(sebastian.Effects.Active.Count, Is.EqualTo(1), "the human race changes nothing and is not laid on");
            Assert.That(sebastian.Effects.Active[0].IsAuthored, Is.True);
            Assert.That(sebastian.Effects.Active[0].Cause, Is.EqualTo(EffectCause.Class));
        }

        [Test]
        public void WithoutAListOrWithoutTheFileNothingIsLaidOn()
        {
            Assert.That(Npc(9, null, null).EnsureCritter().Stats.Effective(Stat.Intelligence), Is.EqualTo(9));
            _magick.BuildAuthoredEffect = null;
            Critter bare = Npc(9, new[] { ClassWithIntelligence }, new[] { CauseClass }).EnsureCritter();
            Assert.That(bare.Stats.Effective(Stat.Intelligence), Is.EqualTo(9));
            Assert.That(bare.Effects.Active, Is.Empty);
        }

        [Test]
        public void TheEffectsOfWhatACritterIsAreNotSavedAndAreLaidOnAgain()
        {
            WorldObject body = Npc(9, new[] { ClassWithIntelligence, Female }, new[] { CauseClass, CauseGender });
            Critter critter = body.EnsureCritter();
            Assert.That(SpellSaveMapper.CaptureEffects(critter), Is.Empty);
            Assert.That(body.HasLiveAuthoredEffects, Is.False);

            // A load builds the critter anew and then lays the saved list over it: both are still there.
            Critter rebuilt = Npc(9, new[] { ClassWithIntelligence, Female }, new[] { CauseClass, CauseGender }).EnsureCritter();
            SpellSaveMapper.RestoreEffects(new List<ActiveEffectRecord>(), rebuilt);
            Assert.That(rebuilt.Stats.Effective(Stat.Intelligence), Is.EqualTo(13));
            Assert.That(rebuilt.Stats.Effective(Stat.Constitution), Is.EqualTo(rebuilt.Stats.Base(Stat.Constitution) + 1));
        }

        [Test]
        public void AnAuthoredSpeedPenaltyIsTheLoadsOwnEffectAndIsSaved()
        {
            // 162 placed NPCs carry effect 158 with cause "item": the cost of the load they stand with.
            WorldObject body = Npc(9, new[] { HumanRace, Encumbrance.EffectId, Encumbrance.EffectId },
                new[] { CauseRace, CauseItem, CauseItem });
            Critter critter = body.EnsureCritter();
            Assert.That(critter.Effects.Count(Encumbrance.EffectId), Is.EqualTo(2));
            Assert.That(body.HasLiveAuthoredEffects, Is.True);
            Assert.That(critter.Effects.Active[0].IsAuthored, Is.False);
            Assert.That(SpellSaveMapper.CaptureEffects(critter).Count, Is.EqualTo(2));

            // The next weighing takes one off; the save then holds one, and the load ends with one —
            // not with the two the object was made with.
            critter.Effects.SetCount(Encumbrance.EffectId, 1, () => _magick.BuildAuthoredEffect(Encumbrance.EffectId, CauseItem));
            List<ActiveEffectRecord> saved = SpellSaveMapper.CaptureEffects(critter);
            Critter rebuilt = Npc(9, new[] { HumanRace, Encumbrance.EffectId, Encumbrance.EffectId },
                new[] { CauseRace, CauseItem, CauseItem }).EnsureCritter();
            SpellSaveMapper.RestoreEffects(saved, rebuilt, null, (id, duration) => _magick.BuildAuthoredEffect(id, CauseItem));
            Assert.That(rebuilt.Effects.Count(Encumbrance.EffectId), Is.EqualTo(1));
        }

        [Test]
        public void WhatAnItemsScriptLaidOnIsSavedAndWhatIsBoundToAnItemIsNot()
        {
            // A technical manual's insert script (30017) lays "expertise… +1" on its carrier with the
            // cause "item"; nothing replays the script at a load, so the effect itself is saved.
            WorldObject body = Npc(9, null, null);
            Critter carrier = body.EnsureCritter();
            for (int i = 0; i < 3; i++)
                carrier.Effects.Add(new Effect
                {
                    Id = 169,
                    Cause = EffectCause.Item,
                    Modifiers = new[] { new EffectModifier { Attribute = "expertisechemistry", Operation = EffectOperation.Add, Value = 1 } },
                });
            carrier.Effects.Add(new Effect { Id = 7, Cause = EffectCause.Item, Source = body }); // goes with its item

            List<ActiveEffectRecord> saved = SpellSaveMapper.CaptureEffects(carrier);
            Assert.That(saved.Count, Is.EqualTo(3));
            Assert.That(saved.TrueForAll(record => record.Id == 169 && record.Cause == (int)EffectCause.Item), Is.True);

            Critter loaded = Npc(9, null, null).EnsureCritter();
            SpellSaveMapper.RestoreEffects(saved, loaded);
            Assert.That(Advancement.TechLevelPct(loaded, TechDiscipline.Chemistry), Is.EqualTo(3),
                "a layman with three points of manual expertise");
        }

        [Test]
        public void ThePlayersRaceAndBackgroundAreStillLeftToTheirOwnRecords()
        {
            // The profile lays the player's race and background on at a load, bound to their source.
            Critter pc = Npc(9, null, null).EnsureCritter();
            pc.Effects.Add(new Effect { Id = 65, Cause = EffectCause.Race, Source = new object() });
            pc.Effects.Add(new Effect { Id = 345, Cause = EffectCause.Background, Source = new object() });
            pc.Effects.Add(new Effect { Id = 4, Cause = EffectCause.Bless, Source = new object() });
            pc.Effects.Add(new Effect { Id = 9, Cause = EffectCause.Curse, Source = new object() });
            pc.Effects.Add(new Effect { Id = 200, Cause = EffectCause.Spell });
            // Script 30155 (the barbarian armour) lays effect 245 on with the cause "race": saved.
            pc.Effects.Add(new Effect { Id = 245, Cause = EffectCause.Race });
            List<ActiveEffectRecord> saved = SpellSaveMapper.CaptureEffects(pc);
            Assert.That(saved.ConvertAll(record => record.Id), Is.EqualTo(new[] { 4, 9, 200, 245 }));
        }

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void AMarksEffectComesFromTheListAndFromTheJournalOnlyInAnOlderProfile(bool withMarks, int expected)
        {
            // The load lays the journal's marks on first. This one's effect was taken off by a script.
            Critter pc = Npc(9, null, null).EnsureCritter();
            pc.Effects.Add(new Effect { Id = 4, Cause = EffectCause.Bless, Source = new object() });
            var saved = new List<ActiveEffectRecord>
            {
                SpellSaveMapper.CaptureEffect(new Effect { Id = 50, Cause = EffectCause.Item }),
                SpellSaveMapper.CaptureEffect(new Effect { Id = 50, Cause = EffectCause.Injury }),
            };
            SpellSaveMapper.RestoreEffects(saved, pc, withMarks: withMarks);
            Assert.AreEqual(expected, pc.Effects.Count(4));
            Assert.AreEqual(2, pc.Effects.Count(50));
        }

        [Test]
        public void ScriptCausesSurviveAlongsideProfileEffectsAndLegacyGenderRecords()
        {
            Critter pc = Npc(9, null, null).EnsureCritter();
            object source = new object();
            var gender = new Effect { Id = Female, Name = "Female", Cause = EffectCause.Gender, Source = source };
            pc.Effects.Add(gender);
            pc.Effects.Add(new Effect { Id = 4, Cause = EffectCause.Bless });
            pc.Effects.Add(new Effect { Id = 9, Cause = EffectCause.Curse });
            List<ActiveEffectRecord> saved = SpellSaveMapper.CaptureEffects(pc);
            Assert.AreEqual(2, saved.Count);
            saved.Add(SpellSaveMapper.CaptureEffect(gender));
            SpellSaveMapper.RestoreEffects(saved, pc);
            Assert.AreEqual(1, pc.Effects.Count(4));
            Assert.AreEqual(1, pc.Effects.Count(9));
            Assert.AreEqual(1, pc.Effects.Count(Female));
            Assert.AreEqual(1, pc.Effects.RemoveBySource(source));
        }

        [Test]
        public void AStatReadsNoHigherThanTheRacesMaximum()
        {
            // stat_level_get cuts to stat_level_max (0x4B0FD0): 104 placed guards have strength 20 and a
            // class effect of +2 — they read 20; a half-ogre may read 24, an ogre 26.
            _magick.BuildAuthoredEffect = (number, cause) => Stats(number, cause, (Stat.Strength, 6));
            WorldObject guard = Npc(9, new[] { 80 }, new[] { CauseClass });
            guard.StatBase[(int)Stat.Strength] = 20;
            Assert.That(guard.EnsureCritter().Stats.Effective(Stat.Strength), Is.EqualTo(20));

            WorldObject halfOgre = Npc(9, new[] { 80 }, new[] { CauseClass });
            halfOgre.StatBase[(int)Stat.Strength] = 20;
            halfOgre.StatBase[27] = 7; // RACE_HALF_OGRE
            Assert.That(halfOgre.EnsureCritter().Stats.Effective(Stat.Strength), Is.EqualTo(24));

            WorldObject ogre = Npc(9, new[] { 80 }, new[] { CauseClass });
            ogre.StatBase[(int)Stat.Strength] = 22;
            ogre.StatBase[27] = 9; // RACE_OGRE
            Assert.That(ogre.EnsureCritter().Stats.Effective(Stat.Strength), Is.EqualTo(26));
        }

        [Test]
        public void AFollowerRebuiltFromItsPrototypeGetsItsOwnListBack()
        {
            // The body comes from the prototype (race 70 half-orc + class 78); the record holds the
            // follower's own list (class 78 + human 64).
            _magick.BuildAuthoredEffect = (number, cause) => number switch
            {
                ClassWithIntelligence => Stats(number, cause, (Stat.Intelligence, 4)),
                70 => Stats(number, cause, (Stat.Strength, 1), (Stat.Beauty, -2)),
                _ => null,
            };
            WorldObject own = Npc(9, new[] { ClassWithIntelligence, HumanRace }, new[] { CauseClass, CauseRace });
            own.EnsureCritter();
            CritterGrowthRecord record = CritterGrowthRecord.Capture(own, always: true);

            WorldObject rebuilt = Npc(9, new[] { 70, ClassWithIntelligence }, new[] { CauseRace, CauseClass });
            Critter critter = rebuilt.EnsureCritter();
            Assert.That(critter.Stats.Effective(Stat.Beauty), Is.EqualTo(6), "the prototype's half-orc");
            record.Restore(rebuilt);
            Assert.That(critter.Stats.Effective(Stat.Beauty), Is.EqualTo(8));
            Assert.That(critter.Stats.Effective(Stat.Strength), Is.EqualTo(8));
            Assert.That(critter.Stats.Effective(Stat.Intelligence), Is.EqualTo(13));
            Assert.That(critter.Effects.Active.Count, Is.EqualTo(1));
        }

        private static Effect Stats(int number, int cause, params (Stat stat, int amount)[] changes)
        {
            var deltas = new int[CritterStats.BasicCount];
            foreach ((Stat stat, int amount) in changes) deltas[(int)stat] = amount;
            return new Effect { Id = number, Cause = (EffectCause)cause, StatDeltas = deltas };
        }

        private WorldObject Npc(int intelligence, int[] effects, int[] causes)
        {
            var go = new GameObject("authored npc");
            _made.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc;
            body.StatBase = new int[28];
            for (int stat = 0; stat < 8; stat++) body.StatBase[stat] = 8;
            body.StatBase[(int)Stat.Intelligence] = intelligence;
            body.StatBase[17] = 1; // STAT_LEVEL
            body.AuthoredEffects = effects;
            body.AuthoredEffectCauses = causes;
            return body;
        }
    }
}
