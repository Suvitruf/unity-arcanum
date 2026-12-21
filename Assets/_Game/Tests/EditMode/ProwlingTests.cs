using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    /// <summary>The arithmetic of Prowling and of what it brings in a fight: the difficulty of being seen
    /// and heard (skill.c:2210), the reach of a sound through walls (ai.c:4138), the backstab
    /// (combat.c:370, :2644; skill.c:2100, :2326).</summary>
    public sealed class ProwlingTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly Dictionary<Vector2Int, List<WorldObject>> _tiles = new Dictionary<Vector2Int, List<WorldObject>>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _objects)
                if (go) Object.DestroyImmediate(go);
            _objects.Clear();
            _tiles.Clear();
        }

        private WorldObject Body(ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(type.ToString());
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = Guid.NewGuid().ToString();
            if (type == ObjectType.Npc)
            {
                Critter actor = body.EnsureCritter();
                for (int i = 0; i < 8; i++) actor.Stats.SetBase((Stat)i, 8);
            }

            return body;
        }

        private WorldObject Put(Vector2Int tile, ObjectType type, int facing)
        {
            WorldObject obj = Body(type);
            obj.ArtId = (uint)(facing << 11);
            if (!_tiles.TryGetValue(tile, out List<WorldObject> list)) _tiles[tile] = list = new List<WorldObject>();
            list.Add(obj);
            return obj;
        }

        private IReadOnlyList<WorldObject> At(Vector2Int tile) => _tiles.TryGetValue(tile, out List<WorldObject> list) ? list : null;

        // ---- the difficulty of the moment ----

        [TestCase(SkillTraining.None, 50)]       // nothing to hide behind
        [TestCase(SkillTraining.Apprentice, 50)]
        [TestCase(SkillTraining.Expert, 0)]      // an Expert needs no cover
        public void Seeing_WithNothingAlongTheLine(SkillTraining training, int expected)
        {
            WorldObject prowler = Body(), observer = Body();
            prowler.Critter.Skills.SetBasicTraining(BasicSkill.Prowling, training);
            Assert.AreEqual(expected, SkillActions.ProwlingDifficulty(prowler.Critter, observer, true, null));
        }

        [Test]
        public void Seeing_SomethingInTheLineReplacesEverything()
        {
            WorldObject prowler = Body(), observer = Body();
            prowler.CritterFlags |= 0x80; // blinded: +30, were it counted
            var environment = new SkillActionEnvironment { SightCover = (who, whom) => -1 };
            Assert.AreEqual(-100, SkillActions.ProwlingDifficulty(prowler.Critter, observer, true, environment));
        }

        [Test]
        public void Seeing_CoverIsTakenOff()
        {
            WorldObject prowler = Body(), observer = Body();
            var environment = new SkillActionEnvironment { SightCover = (who, whom) => 70 };
            Assert.AreEqual(-70, SkillActions.ProwlingDifficulty(prowler.Critter, observer, true, environment));
        }

        // The light is the light on the prowler; it counts for the untrained only, and the other way
        // round to an observer with dark sight.
        [TestCase(255, false, SkillTraining.None, 80)]
        [TestCase(0, false, SkillTraining.None, 50)]
        [TestCase(0, true, SkillTraining.None, 80)]
        [TestCase(255, true, SkillTraining.None, 50)]
        [TestCase(255, false, SkillTraining.Apprentice, 50)]
        public void Seeing_Light(int luminance, bool darkSight, SkillTraining training, int expected)
        {
            WorldObject prowler = Body(), observer = Body();
            prowler.Critter.Skills.SetBasicTraining(BasicSkill.Prowling, training);
            var environment = new SkillActionEnvironment { Luminance = body => luminance, HasDarkSight = critter => darkSight };
            Assert.AreEqual(expected, SkillActions.ProwlingDifficulty(prowler.Critter, observer, true, environment));
        }

        [TestCase(0x1000, -50)] // asleep
        [TestCase(0x40, -50)]   // paralysed
        [TestCase(0x20, -30)]   // stunned
        public void TheObserversStateEasesIt(int observerFlags, int ease)
        {
            WorldObject prowler = Body(), observer = Body();
            observer.CritterFlags = observerFlags;
            Assert.AreEqual(50 + ease, SkillActions.ProwlingDifficulty(prowler.Critter, observer, true, null));
            Assert.AreEqual(ease, SkillActions.ProwlingDifficulty(prowler.Critter, observer, false, null));
        }

        [Test]
        public void ExhaustionDoesNotMakeAnUndeadObserverUnconscious()
        {
            WorldObject actor = Body(), observer = Body();
            observer.Critter.Stats.FatigueDamage = observer.Critter.Stats.MaxFatigue;
            Assert.AreEqual(-50, SkillActions.ProwlingDifficulty(actor.Critter, observer, false, null));
            observer.CritterFlags |= WorldObject.OcfUndead;
            Assert.AreEqual(0, SkillActions.ProwlingDifficulty(actor.Critter, observer, false, null));
        }

        // Each piece of worn armour adds its noise (its adjustment is negative); halved from Apprentice.
        [TestCase(SkillTraining.None, 115)]
        [TestCase(SkillTraining.Apprentice, 57)] // −90 / 2 and −25 / 2, each cut towards zero
        public void Hearing_WornArmourIsHeard(SkillTraining training, int expected)
        {
            WorldObject prowler = Body(), observer = Body();
            prowler.Critter.Skills.SetBasicTraining(BasicSkill.Prowling, training);
            WorldObject plate = Body(ObjectType.Armor), boots = Body(ObjectType.Armor), spare = Body(ObjectType.Armor);
            plate.ArmorSilentMove = -90; plate.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Armor);
            boots.ArmorSilentMove = -25; boots.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Boots);
            spare.ArmorSilentMove = -80; spare.InvLocation = 3; // carried, not worn
            prowler.EnsureInventory().AddRange(new[] { plate, boots, spare });
            Assert.AreEqual(expected, SkillActions.ProwlingDifficulty(prowler.Critter, observer, false, null));
        }

        [Test]
        public void Hearing_KnowsNeitherLightNorCover()
        {
            WorldObject prowler = Body(), observer = Body();
            var environment = new SkillActionEnvironment { Luminance = body => 255, SightCover = (who, whom) => -1 };
            Assert.AreEqual(0, SkillActions.ProwlingDifficulty(prowler.Critter, observer, false, environment));
        }

        // ---- sound through walls ----

        [Test]
        public void Sound_CostsNothingInTheOpen()
        {
            Assert.AreEqual(0, SpellGeometry.SoundCost(new Vector2Int(5, 5), new Vector2Int(5, 5), At, null));
            Assert.AreEqual(0, SpellGeometry.SoundCost(new Vector2Int(5, 5), new Vector2Int(9, 6), At, null));
        }

        [Test]
        public void Sound_WallsDoorsAndSoundproofFloors()
        {
            var from = new Vector2Int(10, 10);
            const int Edge = 1; // a step straight across one edge of the tile
            Vector2Int to = from + IsoProjection.DirDelta[Edge];
            Put(from, ObjectType.Wall, Edge);
            Assert.AreEqual(2, SpellGeometry.SoundCost(from, to, At, null), "a wall on the edge left");

            WorldObject door = Put(to, ObjectType.Portal, (Edge + 4) % 8);
            Assert.AreEqual(3, SpellGeometry.SoundCost(from, to, At, null), "and a shut door on the edge entered");
            door.IsOpen = true;
            Assert.AreEqual(2, SpellGeometry.SoundCost(from, to, At, null), "an open door costs nothing");
            door.IsOpen = false;
            door.ArtId |= 0x200;
            Assert.AreEqual(2, SpellGeometry.SoundCost(from, to, At, null), "nor does one broken down");

            Assert.AreEqual(10, SpellGeometry.SoundCost(from, to, At, tile => tile == to), "a soundproof floor costs eight");
            Put(from, ObjectType.Wall, Edge + 2);
            Assert.AreEqual(2, SpellGeometry.SoundCost(from, to, At, null), "a wall on another edge is not in the way");
        }

        // ---- the backstab ----

        private static Weapon Dagger()
        {
            var dagger = new Weapon();
            dagger.DamageMin[0] = 3;
            dagger.DamageMax[0] = 3;
            return dagger;
        }

        [TestCase(Backstab.None, 0)]
        [TestCase(Backstab.Positional, 1)]  // one point a level
        [TestCase(Backstab.Unaware, 5)]     // five points a level
        public void Backstab_AddsToTheNormalDamage(Backstab kind, int perLevel)
        {
            Critter attacker = Body().Critter, target = Body().Critter;
            attacker.Skills.SetBasic(BasicSkill.Backstab, 1);
            int level = Advancement.SkillLevel(attacker, BasicSkill.Backstab);
            Assume.That(level, Is.GreaterThan(0));
            AttackResult result = CombatMath.ResolveAttack(attacker, target, Dagger(), rng: (min, max) => min,
                rollDamage: false, backstab: kind);
            Assert.AreEqual(level * perLevel, result.BackstabDamage);

            var plain = new int[Weapon.DamageTypeCount];
            var stabbed = new int[Weapon.DamageTypeCount];
            CombatMath.ComputeDamage(attacker, target, Dagger(), default, false, (min, max) => min, plain);
            CombatMath.ComputeDamage(attacker, target, Dagger(), new CombatMath.AttackOptions { BackstabDamage = result.BackstabDamage },
                false, (min, max) => min, stabbed);
            Assert.AreEqual(plain[0] + level * perLevel, stabbed[0]);
            Assert.AreEqual(plain[4], stabbed[4], "only the normal damage grows");
        }

        // skill.c:2326: only a TRAINED backstabber's strike at an unaware target goes round the armour.
        [TestCase(Backstab.Unaware, SkillTraining.Apprentice, 0)]
        [TestCase(Backstab.Unaware, SkillTraining.None, 20)]
        [TestCase(Backstab.Positional, SkillTraining.Master, 20)]
        public void Backstab_ArmourClass(Backstab kind, SkillTraining training, int armourTerm)
        {
            Critter attacker = Body().Critter, target = Body().Critter;
            attacker.Skills.SetBasicTraining(BasicSkill.Backstab, training);
            var options = new CombatMath.AttackOptions { TargetAc = 80, Backstab = kind };
            Assert.AreEqual(armourTerm, CombatMath.ToHitDifficulty(attacker, target, new Weapon(), options, 50));
        }

        // skill.c:2289: the first that holds — and one who is down is as easy as one stunned.
        [Test]
        public void ToHit_TheTargetsState()
        {
            Critter attacker = Body().Critter, target = Body().Critter;
            var weapon = new Weapon();
            var unaware = new CombatMath.AttackOptions { TargetUnaware = true };
            Assert.AreEqual(-30, CombatMath.ToHitDifficulty(attacker, target, weapon, unaware, 50), "unaware");
            target.Body.CritterFlags = 0x1000;
            Assert.AreEqual(-50, CombatMath.ToHitDifficulty(attacker, target, weapon, unaware, 50), "asleep comes first");
            target.Body.CritterFlags = 0;
            target.Status.Knockdown(5f);
            Assert.AreEqual(-30, CombatMath.ToHitDifficulty(attacker, target, weapon, default, 50), "down");
            target.Status.Tick(10f);
            // combat.c:919: a sleeper turned out of its bed by the attack — the modifier of thirty, which
            // the retail roll counts twice.
            var bed = new CombatMath.AttackOptions { TurnedOutOfBed = true };
            Assert.AreEqual(-60, CombatMath.ToHitDifficulty(attacker, target, weapon, bed, 50), "turned out of bed");
        }
    }
}
