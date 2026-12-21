using System.Collections.Generic;
using System.Linq;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The weight a critter carries (critter.c 0x45F790-0x45F820): the seven levels, what a
    /// level costs, the fatigue tick of the three heaviest, and when the load is weighed again.</summary>
    public sealed class EncumbranceTests
    {
        private const int Strength = 8, CarryWeight = 4000; // 500 a point of strength

        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private WorldObject Make(string name, ObjectType type)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            _objects.Add(go);
            WorldObject obj = go.AddComponent<WorldObject>();
            obj.Oid = name;
            obj.Type = type;
            return obj;
        }

        private WorldObject Carrier(int load)
        {
            WorldObject body = Make("carrier", ObjectType.Npc);
            body.StatBase = new int[24];
            for (int i = 0; i < 8; i++) body.StatBase[i] = Strength;
            if (load > 0) Item(body, load);
            return body;
        }

        private WorldObject Item(WorldObject holder, int weight, string name = "load")
        {
            WorldObject item = Make(name, ObjectType.Generic);
            item.Weight = weight;
            item.ParentOid = holder.Oid;
            holder.EnsureInventory().Add(item);
            return item;
        }

        [TestCase(0, 0)]
        [TestCase(599, 0)]
        [TestCase(600, 1)]    // the level is the first whose share the load stays UNDER
        [TestCase(1199, 1)]
        [TestCase(1200, 2)]
        [TestCase(1800, 3)]
        [TestCase(2399, 3)]
        [TestCase(2400, 4)]   // 60%: no more running, and fatigue from here on
        [TestCase(3000, 5)]
        [TestCase(3600, 6)]
        [TestCase(4000, 6)]
        [TestCase(9000, 6)]
        public void TheLevelIsTheShareOfTheCarryWeight(int weight, int level)
        {
            Assert.AreEqual(level, Encumbrance.LevelFor(weight, CarryWeight));
        }

        [Test]
        public void ALevelCostsSpeedOncePerLevelAndTwiceMoreAtTheHeaviest()
        {
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 5, 8 },
                new[] { 0, 1, 2, 3, 4, 5, 6 }.Select(Encumbrance.PenaltyCount));
            CollectionAssert.AreEqual(new[] { 0, 0, 0, 0, 600, 60, 5 },
                new[] { 0, 1, 2, 3, 4, 5, 6 }.Select(Encumbrance.FatigueDelay));
            Assert.AreEqual(2400, Encumbrance.UpperBound(Encumbrance.Medium, CarryWeight));
        }

        [Test]
        public void TheLoadIsEverythingInTheInventoryAndGoldWeighsNothing()
        {
            WorldObject body = Carrier(1000);
            Item(body, 500, "worn").InvLocation = EquipmentSlots.FirstLoc;
            WorldObject gold = Make("gold", ObjectType.Gold);
            gold.Weight = 700;
            body.Inventory.Add(gold);
            Critter critter = body.EnsureCritter();
            Assert.AreEqual(1500, Encumbrance.TotalWeight(body, critter));
            Assert.AreEqual(Encumbrance.Moderate, Encumbrance.Level(body, critter));
            Assert.IsTrue(CritterMovement.CanRun(body, critter));
            Item(body, 900, "more");
            Assert.IsFalse(CritterMovement.CanRun(body, critter), "from the significant load on a critter only walks");
        }

        [Test]
        public void AStackOfAmmoIsMultipliedBeforeItIsDivided()
        {
            // Retail 0x4613ED: (weight * quantity) / 4. arcanum-ce divides the quantity first.
            WorldObject body = Carrier(0);
            WorldObject ammo = Item(body, 2, "bullets");
            ammo.Type = ObjectType.Ammo;
            ammo.AmmoItemType = 0;
            ammo.AmmoQuantity = 10;
            Assert.AreEqual(5, CritterMovement.ItemWeight(ammo, body.EnsureCritter()));
        }

        [Test]
        public void PendingFatigueChargeSurvivesReloadEvenIfStrengthChanges()
        {
            Critter original = Carrier(2400).EnsureCritter();
            Encumbrance.Arm(original.Stats, Encumbrance.Significant);
            Encumbrance.Tick(original, 300.5f);
            var saved = SpellSaveMapper.CaptureStatus(original);
            string json = JsonConvert.SerializeObject(saved.Clone());
            Critter restored = Carrier(2400).EnsureCritter();
            SpellSaveMapper.RestoreStatus(JsonConvert.DeserializeObject<CritterStatusRecord>(json), restored);
            Assert.IsTrue(saved.SameAs(SpellSaveMapper.CaptureStatus(restored)));
            Assert.IsFalse(Encumbrance.Arm(restored.Stats, Encumbrance.Heavy));
            foreach (Critter c in new[] { original, restored })
            {
                c.Stats.SetBase(Stat.Strength, 18);
                Encumbrance.Tick(c, 299f);
                Assert.AreEqual(0, c.Stats.FatigueDamage);
                Encumbrance.Tick(c, 0.5f);
                Assert.AreEqual(7, c.Stats.FatigueDamage);
                Assert.AreEqual(-1f, c.Stats.EncumbranceDamageSeconds);
            }
        }

        [Test]
        public void LegacyStatusLeavesTheFirstHeartbeatFreeToArmTheLoad()
        {
            Critter actor = Carrier(2400).EnsureCritter();
            SpellSaveMapper.RestoreStatus(JsonConvert.DeserializeObject<CritterStatusRecord>("{}"), actor);
            Assert.AreEqual(-1f, actor.Stats.EncumbranceDamageSeconds);
            Assert.IsTrue(Encumbrance.Arm(actor.Stats, Encumbrance.Significant));
            Assert.AreEqual(600f, actor.Stats.EncumbranceDamageSeconds);
        }

        [Test]
        public void ASignificantLoadCostsSevenPointsEveryTenGameMinutes()
        {
            WorldObject body = Carrier(2400);
            Critter critter = body.EnsureCritter();
            Assert.IsTrue(Encumbrance.Arm(critter.Stats, Encumbrance.Level(body, critter)));
            Assert.AreEqual(600f, critter.Stats.EncumbranceDamageSeconds);

            Encumbrance.Tick(critter, 599f);
            Assert.AreEqual(0, critter.Stats.FatigueDamage);
            Encumbrance.Tick(critter, 1f);
            Assert.AreEqual(7, critter.Stats.FatigueDamage, "600 game seconds in units of eighty");
            Assert.AreEqual(600f, critter.Stats.EncumbranceDamageSeconds, "and the next tick is armed from the level it finds");
        }

        [Test]
        public void TheHeavierLevelsCostAPointAMinuteAndAPointEveryFiveSeconds()
        {
            WorldObject body = Carrier(3000);
            Critter critter = body.EnsureCritter();
            Encumbrance.Arm(critter.Stats, Encumbrance.Heavy);
            Encumbrance.Tick(critter, 60f);
            Assert.AreEqual(1, critter.Stats.FatigueDamage);

            Item(body, 1000, "more"); // severe now: the tick that was armed for a minute is not hurried
            Assert.IsFalse(Encumbrance.Arm(critter.Stats, Encumbrance.Severe));
            Assert.AreEqual(60f, critter.Stats.EncumbranceDamageSeconds);
            Encumbrance.Tick(critter, 60f);
            Assert.AreEqual(2, critter.Stats.FatigueDamage);
            Assert.AreEqual(5f, critter.Stats.EncumbranceDamageSeconds, "from now on every five seconds");
        }

        [Test]
        public void ALoadAloneNeverKnocksAnybodyOut()
        {
            WorldObject body = Carrier(3600);
            Critter critter = body.EnsureCritter();
            critter.Stats.FatigueDamage = critter.Stats.MaxFatigue - 5;
            Encumbrance.Arm(critter.Stats, Encumbrance.Severe);
            Encumbrance.Tick(critter, 5f);
            Assert.AreEqual(4, critter.Stats.Fatigue, "the last point it takes leaves four");
            Encumbrance.Tick(critter, 5f);
            Assert.AreEqual(4, critter.Stats.Fatigue, "below five it takes nothing");
            Assert.AreEqual(5f, critter.Stats.EncumbranceDamageSeconds, "yet it keeps ticking");
        }

        [Test]
        public void AJumpOfTheClockCostsTheWholeWaitOnceOrOnePointNearTheFloor()
        {
            WorldObject body = Carrier(2400);
            body.FatiguePoints = 20; // a pool deep enough to take the whole hour
            Critter critter = body.EnsureCritter();
            Encumbrance.Arm(critter.Stats, Encumbrance.Significant);
            Encumbrance.Tick(critter, 3600f); // an hour slept
            Assert.AreEqual(3600 / 8 / 10, critter.Stats.FatigueDamage);

            critter.Stats.FatigueDamage = critter.Stats.MaxFatigue - 20;
            Encumbrance.Tick(critter, 3600f);
            Assert.AreEqual(19, critter.Stats.Fatigue, "forty-five points would go below five: one is taken");
        }

        [Test]
        public void TheLoadPutDownStillCostsTheTickThatWasDueAndThenNoMore()
        {
            WorldObject body = Carrier(2400);
            Critter critter = body.EnsureCritter();
            Encumbrance.Arm(critter.Stats, Encumbrance.Significant);
            body.Inventory.Clear();
            Encumbrance.Tick(critter, 600f);
            Assert.AreEqual(7, critter.Stats.FatigueDamage);
            Assert.AreEqual(-1f, critter.Stats.EncumbranceDamageSeconds);
        }

        [Test]
        public void TheDeadPayNothingAndTheirTickEnds()
        {
            WorldObject body = Carrier(3600);
            Critter critter = body.EnsureCritter();
            Encumbrance.Arm(critter.Stats, Encumbrance.Severe);
            critter.Stats.HpDamage = critter.Stats.MaxHp;
            Encumbrance.Tick(critter, 5f);
            Assert.AreEqual(0, critter.Stats.FatigueDamage);
            Assert.AreEqual(-1f, critter.Stats.EncumbranceDamageSeconds);
        }

        [Test]
        public void AnItemGoingInOrOutHasTheHolderWeighedAgainstTheLevelItWasAt()
        {
            WorldObject body = Carrier(1000);
            var weighed = new List<(int before, bool quiet)>();
            var operations = new InventoryTransactions(_ => null, (a, b, sap, c) => true,
                (item, holder) =>
                {
                    item.ParentOid = holder.Oid;
                    if (!holder.EnsureInventory().Contains(item)) holder.Inventory.Add(item);
                },
                (item, tile) => item.ParentOid = null, _ => { }, null)
            {
                LoadLevel = holder => Encumbrance.Level(holder, holder.EnsureCritter()),
                LoadChanged = (holder, before, quiet) => weighed.Add((before, quiet)),
            };

            WorldObject crate = Make("crate", ObjectType.Generic);
            crate.Weight = 1500;
            Assert.IsTrue(operations.Insert(crate, body));
            CollectionAssert.AreEqual(new[] { (Encumbrance.Light, false) }, weighed);

            operations.Remove(crate, body);
            Assert.AreEqual((Encumbrance.Significant, false), weighed[1]);

            // An item changing places leaves and comes back: weighed at each step, without a word.
            weighed.Clear();
            WorldObject sword = Item(body, 100, "sword");
            sword.Type = ObjectType.Weapon;
            Assert.IsTrue(operations.SetLocation(sword, body, EquipmentSlots.FirstLoc));
            Assert.AreEqual(2, weighed.Count);
            Assert.IsTrue(weighed.TrueForAll(w => w.quiet));
        }

        [Test]
        public void ThePenaltyIsSavedWithTheCritterWhileOtherItemEffectsAreNot()
        {
            // The engine keeps it in the critter's effect list and weighs nobody at a load.
            WorldObject body = Carrier(0);
            Critter critter = body.EnsureCritter();
            critter.Effects.SetCount(Encumbrance.EffectId, 3, () => new Effect
            {
                Id = Encumbrance.EffectId,
                Cause = EffectCause.Item,
                Modifiers = new[] { new EffectModifier { Attribute = "speed", Operation = EffectOperation.Add, Value = -2 } },
            });
            critter.Effects.Add(new Effect { Id = 7, Cause = EffectCause.Item, Source = body }); // a worn item's
            int speed = Arcanum.Runtime.Combat.CombatStats.Speed(critter);

            List<Arcanum.Runtime.Saves.ActiveEffectRecord> saved = Arcanum.Runtime.Saves.SpellSaveMapper.CaptureEffects(critter);
            Assert.AreEqual(3, saved.Count);

            WorldObject loaded = Carrier(0);
            Critter restored = loaded.EnsureCritter();
            Arcanum.Runtime.Saves.SpellSaveMapper.RestoreEffects(saved, restored);
            Assert.AreEqual(3, restored.Effects.Count(Encumbrance.EffectId));
            Assert.AreEqual(speed, Arcanum.Runtime.Combat.CombatStats.Speed(restored));
        }

        [Test]
        public void TheSpeedPenaltyIsSetToTheCountOfTheLevel()
        {
            WorldObject body = Carrier(0);
            Critter critter = body.EnsureCritter();
            Effect Penalty() => new Effect
            {
                Id = Encumbrance.EffectId,
                Cause = EffectCause.Item,
                Modifiers = new[] { new EffectModifier { Attribute = "speed", Operation = EffectOperation.Add, Value = -2 } },
            };
            int speed = Arcanum.Runtime.Combat.CombatStats.Speed(critter);

            critter.Effects.SetCount(Encumbrance.EffectId, Encumbrance.PenaltyCount(Encumbrance.Severe), Penalty);
            Assert.AreEqual(8, critter.Effects.Count(Encumbrance.EffectId));
            Assert.AreEqual(System.Math.Max(1, speed - 16), Arcanum.Runtime.Combat.CombatStats.Speed(critter));

            critter.Effects.SetCount(Encumbrance.EffectId, Encumbrance.PenaltyCount(Encumbrance.Light), Penalty);
            Assert.AreEqual(1, critter.Effects.Count(Encumbrance.EffectId));
            Assert.AreEqual(speed - 2, Arcanum.Runtime.Combat.CombatStats.Speed(critter));

            critter.Effects.SetCount(Encumbrance.EffectId, 0, Penalty);
            Assert.AreEqual(speed, Arcanum.Runtime.Combat.CombatStats.Speed(critter));
        }
    }
}
