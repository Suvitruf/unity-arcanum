using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SaveStateTests
    {
        private const string Map = "maps/save-test";
        private const string NpcOid = "save-test-npc";
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [Test]
        public void ChangedSchedulePreservesExplicitZeroAndLegacyDefaults()
        {
            WorldObject body = CreateBody();
            body.StandpointDay = 55;
            body.WaypointCurrent = 2;
            var store = new WorldDeltas();
            store.OnMaterialized(body, Map);
            store.Flush(body);
            Assert.That(Snapshot(store).Maps, Is.Empty);

            body.StandpointDay = 0;
            body.StandpointNight = 7L << 32;
            body.WaypointCurrent = 0;
            body.TeleportMap = 27;
            store.Flush(body);
            var next = new WorldDeltas();
            next.LoadFrom(Snapshot(store).Clone());
            WorldObject restored = CreateBody();
            restored.StandpointDay = 55;
            restored.WaypointCurrent = 2;
            next.OnMaterialized(restored, Map);
            Assert.AreEqual(0, restored.StandpointDay);
            Assert.AreEqual(7L << 32, restored.StandpointNight);
            Assert.AreEqual(0, restored.WaypointCurrent);
            Assert.AreEqual(27, restored.TeleportMap);
        }

        [Test]
        public void ATravellingPatrolOwnsItsSavedRoute()
        {
            var record = new FollowerRecord { Waypoints = new long[] { 11, 12 }, WaypointCurrent = 1 };
            FollowerRecord saved = record.Clone();
            record.Waypoints[1] = 100;
            FollowerRecord restored = RoundTrip(saved);
            Assert.AreEqual(12, restored.Waypoints[restored.WaypointCurrent.Value]);
        }

        [Test]
        public void AnUntouchedThingIsSkippedAndEveryChangeOfItIsNoticed()
        {
            // What only a critter has: Flush reads these from its critter, and an NPC never takes the short way.
            var ofCritters = new HashSet<string>
            {
                "Met", "Reaction", "Gold", "FatigueDamage", "MagickPointsBase", "TechPointsBase", "Status", "Tile", "PoisonLevel",
                "PoisonDamageSeconds", "PoisonRecoverySeconds", "StandpointDay", "StandpointNight", "TeleportMap", "WaypointCurrent",
            };
            // The bookkeeping of the baseline itself, and the scripts, which are compared by what they hold.
            var ofTheStore = new HashSet<string> { "Store", "Oid", "HasRecord", "Map", "ScriptNumbers", "ScriptSlots" };
            WorldObject wall = CreateBody();
            wall.Type = ObjectType.Wall;
            var store = new WorldDeltas();
            store.OnMaterialized(wall, Map);
            WorldDeltas.Baseline baseline = wall.SaveBaseline;
            Assert.IsTrue(WorldDeltas.IsUntouched(wall, baseline));

            foreach (System.Reflection.FieldInfo field in typeof(WorldDeltas.Baseline).GetFields())
            {
                if (ofCritters.Contains(field.Name) || ofTheStore.Contains(field.Name)) continue;
                object before = field.GetValue(baseline);
                field.SetValue(baseline, Other(field.FieldType, before));
                Assert.IsFalse(WorldDeltas.IsUntouched(wall, baseline), field.Name);
                field.SetValue(baseline, before);
            }

            Assert.IsTrue(WorldDeltas.IsUntouched(wall, baseline));
            wall.SetScriptNumber(Sap.Use, 12);
            Assert.IsFalse(WorldDeltas.IsUntouched(wall, baseline), "a script it did not have");
            baseline.ScriptNumbers = new Dictionary<int, int> { [(int)Sap.Use] = 12 };
            Assert.IsTrue(WorldDeltas.IsUntouched(wall, baseline), "the script it was made with");
            wall.SetScriptNumber(Sap.Use, 0);
            Assert.IsFalse(WorldDeltas.IsUntouched(wall, baseline), "a script taken away");
            baseline.ScriptNumbers = null;
            Assert.IsTrue(WorldDeltas.IsUntouched(wall, baseline));
            wall.ScriptSlot((int)Sap.Use).Flags = 1;
            Assert.IsFalse(WorldDeltas.IsUntouched(wall, baseline), "script slots");
            store.Flush(wall);
            Assert.AreEqual(1, Snapshot(store).Maps[Map][NpcOid].ScriptSlots.Count);
            wall.ScriptSlot((int)Sap.Use).Flags = 0;
            wall.OriginalShapeArt = 5;
            store.Flush(wall);
            Assert.AreEqual(5u, Snapshot(store).Maps[Map][NpcOid].OriginalShapeArt);
            wall.OriginalShapeArt = null;
            wall.AdditionalLockEvents = new List<long> { 9 };
            store.Flush(wall);
            Assert.AreEqual(1, Snapshot(store).Maps[Map][NpcOid].AdditionalLockEvents.Length);
            wall.AdditionalLockEvents = null;
            store.Flush(wall);
            Assert.That(Snapshot(store).Maps, Is.Empty);
        }

        private static object Other(System.Type type, object value)
        {
            if (type == typeof(string)) return value + "x";
            if (type == typeof(bool)) return !(bool)value;
            if (type == typeof(int)) return (int)value + 1;
            if (type == typeof(uint)) return (uint)value + 1u;
            if (type == typeof(long)) return (long)value + 1L;
            if (type == typeof(float)) return (float)value + 1f;
            return System.Activator.CreateInstance(type); // was null: a script table, a combat memory, followers
        }

        [Test]
        public void ADeltaGoesWhenItsObjectIsBackToTheMapData()
        {
            WorldObject body = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(body, Map);
            body.SceneryFlags = 8;
            store.Flush(body);
            Assert.AreEqual(8u, Snapshot(store).Maps[Map][NpcOid].SceneryFlags);

            // The same placement with a new body, as a visited sector makes it: changed by the delta, then changed back.
            WorldObject second = CreateBody();
            store.OnMaterialized(second, Map);
            Assert.AreEqual(8u, second.SceneryFlags);
            second.SceneryFlags = 0;
            store.Flush(second);
            Assert.That(Snapshot(store).Maps, Is.Empty);

            // A body that was made anew without the map data is known by its id alone.
            WorldObject third = CreateBody();
            third.Oid = new string(NpcOid.ToCharArray());
            third.SceneryFlags = 5;
            store.Flush(third);
            Assert.AreEqual(5u, Snapshot(store).Maps[Map][NpcOid].SceneryFlags);
            third.SceneryFlags = 0;
            store.Flush(third);
            Assert.That(Snapshot(store).Maps, Is.Empty);
        }

        [Test]
        public void ALoadedDeltaOfALiveObjectIsKnownToTheNextFlush()
        {
            WorldObject body = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(body, Map);
            store.LoadFrom(new WorldSaveData
            {
                Maps = new Dictionary<string, Dictionary<string, ObjectDelta>>
                {
                    [Map] = new Dictionary<string, ObjectDelta> { [NpcOid] = new ObjectDelta { HpDamage = 4 } },
                },
            });
            store.Flush(body);
            Assert.That(Snapshot(store).Maps, Is.Empty);
        }

        [Test]
        public void AWriterSnapshotOfTheDeltasKeepsItsMoment()
        {
            WorldObject body = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(body, Map);
            body.HpDamage = 8;
            store.Flush(body);
            var world = new WorldSaveData();
            store.WriteTo(world);
            WorldSaveData snapshot = world.Snapshot();
            body.HpDamage = 12;
            store.Flush(body);
            store.WriteTo(world);
            Assert.AreEqual(8, snapshot.Maps[Map][NpcOid].HpDamage);
            Assert.AreEqual(12, world.Maps[Map][NpcOid].HpDamage);
        }

        [Test]
        public void EmptyFlushesNeverReuseAPublishedDelta()
        {
            WorldObject first = CreateBody();
            WorldObject second = CreateBody();
            second.Oid = "other";
            var store = new WorldDeltas();
            store.OnMaterialized(first, Map);
            store.OnMaterialized(second, Map);
            store.Flush(first);
            store.Flush(second);
            first.HpDamage = 8;
            store.Flush(first);
            var prior = new WorldSaveData();
            store.WriteTo(prior);

            first.HpDamage = 0;
            store.Flush(first);
            second.SceneryFlags = 4;
            store.Flush(second);
            store.Flush(first);
            var current = Snapshot(store);
            Assert.AreEqual(1, current.Maps[Map].Count);
            Assert.AreEqual(4u, current.Maps[Map][second.Oid].SceneryFlags);
            Assert.IsNull(current.Maps[Map][second.Oid].HpDamage);
            Assert.IsNull(prior.Maps[Map][first.Oid].SceneryFlags);
            Assert.AreEqual(8, prior.Maps[Map][first.Oid].HpDamage);
        }

        [Test]
        public void HostileOnlyDeltaSurvivesJsonAndQueuesRearming()
        {
            WorldObject source = CreateBody();
            var store = new WorldDeltas();
            Assert.That(store.OnMaterialized(source, Map), Is.True);
            source.gameObject.AddComponent<NpcCombatant>();
            store.Flush(source);

            WorldSaveData saved = Snapshot(store);
            ObjectDelta delta = saved.Maps[Map][NpcOid];
            Assert.That(delta.Hostile, Is.True);
            Assert.That(delta.IsEmpty, Is.False);
            Assert.That(delta.HpDamage, Is.Null);
            Assert.That(delta.ScriptNumbers, Is.Null);

            var restoredStore = new WorldDeltas();
            restoredStore.LoadFrom(saved);
            WorldObject restored = CreateBody();
            Assert.That(restoredStore.OnMaterialized(restored, Map), Is.True);
            Assert.That(restoredStore.PendingHostile, Is.EqualTo(new[] { restored }));
        }

        [Test]
        public void SurrenderRetainsDangerSourceWithoutRestoringHostility()
        {
            WorldObject source = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            source.FleeingFromOid = "PLAYER";
            source.CritterFlags |= WorldObject.OcfSurrendered;
            store.Flush(source);

            var loaded = new WorldDeltas();
            loaded.LoadFrom(Snapshot(store));
            WorldObject restored = CreateBody();
            loaded.OnMaterialized(restored, Map);
            Assert.AreEqual(source.FleeingFromOid, restored.FleeingFromOid);
            Assert.AreEqual(WorldObject.OcfSurrendered, restored.CritterFlags & WorldObject.OcfSurrendered);
            Assert.IsEmpty(loaded.PendingHostile);
        }

        [TestCase(Sap.Use)]
        [TestCase(Sap.Examine)]
        [TestCase(Sap.Dialog)]
        [TestCase(Sap.Heartbeat)]
        [TestCase(Sap.FirstHeartbeat)]
        [TestCase(Sap.Dying)]
        [TestCase(Sap.EnterCombat)]
        [TestCase(Sap.NewSector)]
        [TestCase(Sap.WillKos)]
        [TestCase(Sap.BuyObject)]
        [TestCase(Sap.DialogOverride)]
        public void ChangedAndRemovedScriptsSurviveRepeatedMaterialization(Sap sap)
        {
            int authored = 1000 + (int)sap;
            WorldObject source = CreateBody();
            source.SetScriptNumber(sap, authored);
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            source.SetScriptNumber(sap, 2000);
            source.ScriptSlot((int)sap).Flags = 4;
            source.ScriptSlot((int)sap).Counters = 0x030201FF;
            store.Flush(source);

            WorldSaveData saved = Snapshot(store);
            Assert.That(saved.Maps[Map][NpcOid].ScriptNumbers[(int)sap], Is.EqualTo(2000));
            var secondStore = new WorldDeltas();
            secondStore.LoadFrom(saved);
            WorldObject second = CreateBody();
            second.SetScriptNumber(sap, authored);
            secondStore.OnMaterialized(second, Map);
            Assert.That(second.ScriptNumber(sap), Is.EqualTo(2000));
            Assert.That(second.ScriptSlot((int)sap).Flags, Is.EqualTo(4));
            Assert.That(second.ScriptSlot((int)sap).Counters, Is.EqualTo(0x030201FF));

            // The second baseline is authored data, so removal must be written as an explicit zero.
            second.SetScriptNumber(sap, 0);
            secondStore.Flush(second);
            WorldSaveData removed = Snapshot(secondStore);
            Assert.That(removed.Maps[Map][NpcOid].ScriptNumbers[(int)sap], Is.Zero);
            var thirdStore = new WorldDeltas();
            thirdStore.LoadFrom(removed);
            WorldObject third = CreateBody();
            third.SetScriptNumber(sap, authored);
            thirdStore.OnMaterialized(third, Map);
            Assert.That(third.ScriptNumber(sap), Is.Zero);
        }

        [Test]
        public void ScriptAssignmentFromEmptySlotAndReversionDiffAgainstAuthoredState()
        {
            WorldObject source = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            source.SetScriptNumber(Sap.Dying, 1700);
            store.Flush(source);
            Assert.That(Snapshot(store).Maps[Map][NpcOid].ScriptNumbers[(int)Sap.Dying], Is.EqualTo(1700));

            source.SetScriptNumber(Sap.Dying, 0);
            store.Flush(source);
            Assert.That(Snapshot(store).Maps.ContainsKey(Map), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LegacyHeartbeatRemovalLoadsAndExplicitReplacementTakesPrecedence(bool hasReplacement)
        {
            ObjectDelta delta = JsonConvert.DeserializeObject<ObjectDelta>("{\"HeartbeatRemoved\":true}");
            if (hasReplacement) delta.ScriptNumbers = new Dictionary<int, int> { [(int)Sap.Heartbeat] = 1700 };
            var saved = new WorldSaveData();
            saved.Maps[Map] = new Dictionary<string, ObjectDelta> { [NpcOid] = delta };
            var store = new WorldDeltas();
            store.LoadFrom(RoundTrip(saved));
            WorldObject source = CreateBody();
            source.HeartbeatScriptNum = 1000;
            store.OnMaterialized(source, Map);
            Assert.That(source.HeartbeatScriptNum, Is.EqualTo(hasReplacement ? 1700 : 0));

            // Re-saving a legacy removal upgrades it to the general script-number overlay.
            store.Flush(source);
            Assert.That(Snapshot(store).Maps[Map][NpcOid].ScriptNumbers[(int)Sap.Heartbeat],
                Is.EqualTo(hasReplacement ? 1700 : 0));
        }

        [TestCase(250, 0)]
        [TestCase(0, 100)]
        [TestCase(180, 40)]
        public void HealedNpcKeepsSpentExperienceAcrossSaveAndMaterialization(int worth, int pool)
        {
            WorldObject source = CreateBody();
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            source.ExperienceWorth = worth;
            source.ExperiencePool = pool;
            source.HpDamage = 0; // fully healed; HP alone must not determine whether XP state is saved
            store.Flush(source);
            WorldSaveData saved = Snapshot(store);
            Assert.That(saved.Maps[Map][NpcOid].HpDamage, Is.Null);

            var secondStore = new WorldDeltas();
            secondStore.LoadFrom(saved);
            WorldObject second = CreateBody();
            secondStore.OnMaterialized(second, Map);
            Assert.That(second.ExperienceWorth, Is.EqualTo(worth));
            Assert.That(second.ExperiencePool, Is.EqualTo(pool));
            secondStore.Flush(second);

            var thirdStore = new WorldDeltas();
            thirdStore.LoadFrom(Snapshot(secondStore));
            WorldObject third = CreateBody();
            thirdStore.OnMaterialized(third, Map);
            Assert.That(third.ExperienceWorth, Is.EqualTo(worth));
            Assert.That(third.ExperiencePool, Is.EqualTo(pool));
        }

        [Test]
        public void LegacyDeltaLeavesAuthoredExperienceAndScriptsIntact()
        {
            var saved = new WorldSaveData();
            saved.Maps[Map] = new Dictionary<string, ObjectDelta>
            {
                [NpcOid] = JsonConvert.DeserializeObject<ObjectDelta>("{\"Off\":true}")
            };
            var store = new WorldDeltas();
            store.LoadFrom(saved);
            WorldObject source = CreateBody();
            source.SetScriptNumber(Sap.Use, 1000);
            store.OnMaterialized(source, Map);
            Assert.That(source.ExperienceWorth, Is.EqualTo(250));
            Assert.That(source.ExperiencePool, Is.EqualTo(100));
            Assert.That(source.ScriptNumber(Sap.Use), Is.EqualTo(1000));
        }

        [Test]
        public void CloneOwnsItsScriptNumberDictionary()
        {
            var saved = new WorldSaveData();
            saved.Maps[Map] = new Dictionary<string, ObjectDelta>
            {
                [NpcOid] = new ObjectDelta
                {
                    ScriptNumbers = new Dictionary<int, int> { [(int)Sap.Dialog] = 0 },
                    ExperienceWorth = 0,
                    ExperiencePool = 0
                }
            };
            WorldSaveData clone = saved.Clone();
            clone.Maps[Map][NpcOid].ScriptNumbers[(int)Sap.Dialog] = 2000;
            Assert.That(saved.Maps[Map][NpcOid].ScriptNumbers[(int)Sap.Dialog], Is.Zero);
            Assert.That(clone.Maps[Map][NpcOid].ExperienceWorth, Is.EqualTo(0));
            Assert.That(clone.Maps[Map][NpcOid].ExperiencePool, Is.EqualTo(0));
        }

        [Test]
        public void TheMapArrivalSurvivesJson()
        {
            WorldSaveData restored = RoundTrip(new WorldSaveData { MapEnteredAtMs = 147600000 });
            Assert.That(restored.MapEnteredAtMs, Is.EqualTo(147600000));

            WorldSaveData legacy = JsonConvert.DeserializeObject<WorldSaveData>("{}");
            Assert.That(legacy.MapEnteredAtMs, Is.EqualTo(-1), "a save from before the arrival was kept");
        }

        [Test]
        public void OptionalFollowerExperienceAndItemOverridesDistinguishZeroFromLegacy()
        {
            FollowerRecord legacyFollower = JsonConvert.DeserializeObject<FollowerRecord>("{}");
            ItemRecord legacyItem = JsonConvert.DeserializeObject<ItemRecord>("{}");
            Assert.That(legacyFollower.ExperienceWorth, Is.Null);
            Assert.That(legacyFollower.ExperiencePool, Is.Null);
            Assert.That(legacyItem.ItemFlags, Is.Null);
            Assert.That(legacyItem.ItemComplexity, Is.Null);

            var follower = new FollowerRecord { ExperienceWorth = 0, ExperiencePool = 0 };
            follower.Items.Add(new ItemRecord { ItemFlags = 0, ItemComplexity = 0 });
            FollowerRecord restored = RoundTrip(follower.Clone());
            Assert.That(restored.ExperienceWorth, Is.EqualTo(0));
            Assert.That(restored.ExperiencePool, Is.EqualTo(0));
            Assert.That(restored.Items[0].ItemFlags, Is.EqualTo(0));
            Assert.That(restored.Items[0].ItemComplexity, Is.EqualTo(0));
        }

        [TestCase(80, 23, 80, 23)]
        [TestCase(0, 0, 0, 0)]
        [TestCase(null, null, 130, 75)]
        public void HomeMapFollowerOverlayOverridesStaleDeltaBeforeRecordIsConsumed(
            int? savedWorth, int? savedPool, int expectedWorth, int expectedPool)
        {
            var saved = new CharacterSaveData();
            saved.World.Maps[Map] = new Dictionary<string, ObjectDelta>
            {
                [NpcOid] = new ObjectDelta { Follower = true, ExperienceWorth = 130, ExperiencePool = 75 }
            };
            saved.World.Followers.Add(new FollowerRecord { Oid = "another-follower" });
            saved.World.Followers.Add(new FollowerRecord
            {
                Oid = NpcOid,
                ExperienceWorth = savedWorth,
                ExperiencePool = savedPool,
                HpDamage = 17,
                FatigueDamage = 8,
                Gold = 33,
                Reaction = 68,
            });
            saved = RoundTrip(saved);

            // Materialize the home-map NPC from authored data plus its older per-map delta.
            WorldObject body = CreateBody();
            var store = new WorldDeltas();
            store.LoadFrom(saved.World);
            store.OnMaterialized(body, Map);
            Assert.That(body.ExperienceWorth, Is.EqualTo(130));
            Assert.That(body.ExperiencePool, Is.EqualTo(75));

            var demoGo = new GameObject("SaveStateTests_FollowerRestore");
            demoGo.SetActive(false); // no world boot, archive access or gameplay callbacks
            _objects.Add(demoGo);
            ArcanumSectorDemo demo = demoGo.AddServed<ArcanumSectorDemo>();
            var saves = new SaveSystem();
            PropertyInfo data = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Data));
            const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                // Seed an in-memory save without Init (which starts the on-disk save writer).
                data.SetValue(saves, saved);
                typeof(ArcanumSectorDemo).GetField("_saves", PrivateInstance).SetValue(demo, saves);
                typeof(ArcanumSectorDemo).GetMethod("RestoreFollowerInventory", PrivateInstance)
                    .Invoke(demo, new object[] { body });

                Assert.That(body.ExperienceWorth, Is.EqualTo(expectedWorth));
                Assert.That(body.ExperiencePool, Is.EqualTo(expectedPool));
                Assert.That(body.Critter.Stats.HpDamage, Is.EqualTo(17));
                Assert.That(body.Critter.Stats.FatigueDamage, Is.EqualTo(8));
                Assert.That(body.Critter.Gold, Is.EqualTo(33));
                Assert.That(((NpcCharacter)body.Critter).Reaction, Is.EqualTo(68));
                Assert.That(saved.World.Followers.Count, Is.EqualTo(1));
                Assert.That(saved.World.Followers[0].Oid, Is.EqualTo("another-follower"));

                // The newer overlay now becomes the per-map state on the next save too.
                store.Flush(body);
                ObjectDelta next = Snapshot(store).Maps[Map][NpcOid];
                Assert.That(next.ExperienceWorth, Is.EqualTo(expectedWorth));
                Assert.That(next.ExperiencePool, Is.EqualTo(expectedPool));
            }
            finally
            {
                data.SetValue(saves, null); // disposing must not write this fixture to the player's save
                saves.Dispose();
            }
        }

        [Test]
        public void PcVariablesCaptureCloneAndJsonRestoreIndependentlyOfFlags()
        {
            var source = new PlayerCharacter(null, CritterStats.Default());
            source.Story.SetVar(7, -123);
            source.Story.SetVar(8, 0);
            source.Story.SetFlag(7, 1);
            var saved = new PlayerSaveData();
            saved.PcVars[99] = 999; // stale snapshot data is replaced during capture
            PlayerSaveMapper.Capture(source, saved);
            Assert.That(saved.PcVars.ContainsKey(99), Is.False);

            PlayerSaveData clone = saved.Clone();
            saved.PcVars[7] = 42;
            PlayerSaveData restored = RoundTrip(clone);
            var target = new PlayerCharacter(null, CritterStats.Default());
            PlayerSaveMapper.Apply(restored, target);
            Assert.That(target.Story.Var(7), Is.EqualTo(-123));
            Assert.That(target.Story.Var(8), Is.Zero);
            Assert.That(restored.PcVars.ContainsKey(8), Is.True);
            Assert.That(target.Story.Flag(7), Is.EqualTo(1));
        }

        [TestCase("{}")]
        [TestCase("{\"pcVars\":null}")]
        public void LegacyPcSaveHasNoVariables(string json)
        {
            PlayerSaveData saved = JsonConvert.DeserializeObject<PlayerSaveData>(json);
            var pc = new PlayerCharacter(null, CritterStats.Default());
            PlayerSaveMapper.Apply(saved, pc);
            Assert.That(saved.PcVars, Is.Empty);
            Assert.That(pc.Story.Var(7), Is.Zero);
        }

        [Test]
        public void ExperienceEventSeesTheIncrementedTotal()
        {
            var pc = new PlayerCharacter(null, CritterStats.Default()) { Xp = 10 };
            int calls = 0;
            pc.ExperienceAwarded += amount =>
            {
                calls++;
                Assert.That(amount, Is.EqualTo(7));
                Assert.That(pc.Xp, Is.EqualTo(17));
            };
            pc.GiveExperience(0);
            pc.GiveExperience(-1);
            pc.GiveExperience(7);
            Assert.That(calls, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DeadPcReceivesNoExperienceOrNotification(bool deadBody)
        {
            WorldObject body = deadBody ? CreateBody() : null;
            var pc = new PlayerCharacter(body, CritterStats.Default()) { Xp = 10 };
            if (deadBody) body.IsDead = true;
            else pc.Stats.HpDamage = pc.Stats.MaxHp;
            int calls = 0;
            pc.ExperienceAwarded += amount => calls++;
            pc.GiveExperience(7);
            Assert.That(pc.Xp, Is.EqualTo(10));
            Assert.That(calls, Is.Zero);
        }

        // A door out of a sector's own object list: no object id, so the sector's id and its place in
        // the list name it (the engine's OBJ_F_TEMP_ID, sector_object_list.c:166).
        private WorldObject CreateSectorDoor(long sector, int ordinal, uint art)
        {
            WorldObject door = CreateBody();
            door.Type = ObjectType.Portal;
            door.ExperienceWorth = door.ExperiencePool = 0;
            door.Oid = WorldDeltas.SectorObjectKey(sector, ordinal);
            door.ArtId = art;
            return door;
        }

        [Test]
        public void ObjectsWithoutAnIdAreSavedEachUnderItsSectorKey()
        {
            const long Sector = 0x1488000581;
            const uint Closed = 0x31E80800, Open = 0x31E8C800;
            Assert.That(WorldDeltas.SectorObjectKey(Sector, 0x26), Is.EqualTo("s1488000581.26"));
            Assert.That(WorldDeltas.IsSectorObjectKey("s1488000581.26"), Is.True);
            Assert.That(WorldDeltas.IsSectorObjectKey("02-00-00-00-00-00-00-00-66-74-72-AF-34-24-D4-11-8F-1D-00-E0-29-20-22-0C"), Is.False);
            Assert.That(WorldDeltas.IsSectorObjectKey(NpcOid), Is.False, "a made-up id that happens to begin with the letter");
            Assert.That(WorldDeltas.IsSectorObjectKey("s1488000581."), Is.False);
            Assert.That(WorldDeltas.IsSectorObjectKey("s.26"), Is.False);

            var store = new WorldDeltas();
            WorldObject opened = CreateSectorDoor(Sector, 0x26, Closed);
            WorldObject unlocked = CreateSectorDoor(Sector, 0x27, Closed);
            WorldObject untouched = CreateSectorDoor(Sector, 0x28, Closed);
            unlocked.PortalFlags = ObjectLocks.Locked;
            foreach (WorldObject door in new[] { opened, unlocked, untouched }) store.OnMaterialized(door, Map);

            opened.ArtId = Open;
            unlocked.PortalFlags = 0;
            unlocked.RelockAtMs = 3_600_000;
            // The order the world flushes them in must not matter: each has its own baseline.
            foreach (WorldObject door in new[] { opened, unlocked, untouched }) store.Flush(door);

            WorldSaveData saved = Snapshot(store);
            Assert.That(saved.Maps[Map].Keys, Is.EquivalentTo(new[] { opened.Oid, unlocked.Oid }), "an untouched object writes nothing");
            Assert.That(JsonConvert.SerializeObject(saved.Maps[Map][opened.Oid]), Is.EqualTo("{\"ArtId\":" + Open + "}"));

            var restoredStore = new WorldDeltas();
            restoredStore.LoadFrom(saved);
            WorldObject first = CreateSectorDoor(Sector, 0x26, Closed), second = CreateSectorDoor(Sector, 0x27, Closed),
                third = CreateSectorDoor(Sector, 0x28, Closed);
            second.PortalFlags = ObjectLocks.Locked;
            foreach (WorldObject door in new[] { first, second, third }) restoredStore.OnMaterialized(door, Map);
            Assert.That(first.ArtId, Is.EqualTo(Open));
            Assert.That(second.PortalFlags, Is.EqualTo(0u));
            Assert.That(second.RelockAtMs, Is.EqualTo(3_600_000));
            Assert.That(second.ArtId, Is.EqualTo(Closed));
            Assert.That(third.ArtId, Is.EqualTo(Closed));
        }

        [Test]
        public void ADoorAboutToShutIsWrittenDownAndKeepsItsOwnPicture()
        {
            const uint Shut = 0x31E80C00, Open = 0x31E8CC00;
            var store = new WorldDeltas();
            WorldObject door = CreateSectorDoor(7, 1, Open); // as its author left it: open
            store.OnMaterialized(door, Map);
            Assert.That(WorldDeltas.IsUntouched(door, door.SaveBaseline), Is.True);
            door.ClosesItself = true;
            store.Flush(door);
            WorldSaveData saved = Snapshot(store);
            Assert.That(JsonConvert.SerializeObject(saved.Maps[Map][door.Oid]), Is.EqualTo("{\"ClosesItself\":true}"));

            // An older save: the kind of the portal the other way round, and the number of another picture.
            saved.Maps[Map][door.Oid].ArtId = (Open ^ 0x400u) + (5u << 19);
            var restored = new WorldDeltas();
            restored.LoadFrom(saved);
            WorldObject again = CreateSectorDoor(7, 1, Shut);
            restored.OnMaterialized(again, Map);
            Assert.That(again.ClosesItself, Is.True);
            Assert.That(again.ArtId, Is.EqualTo(Open));
        }

        [Test]
        public void RetiringPinnedObjectsKeepsDeltasAndPersistentOrigins()
        {
            var store = new WorldDeltas();
            WorldObject door = CreateSectorDoor(321, 1, 200);
            WorldObject persistent = CreateSectorDoor(321, 2, 200);
            persistent.Oid = NpcOid;
            foreach (WorldObject obj in new[] { door, persistent })
            {
                store.OnMaterialized(obj, Map);
                obj.ArtId = 300;
                store.Flush(obj);
                store.Release(obj);
            }
            Assert.IsFalse(store.HasBaseline(door.Oid));
            Assert.IsTrue(store.HasBaseline(persistent.Oid));
            Assert.AreEqual(300u, Snapshot(store).Maps[Map][door.Oid].ArtId);
        }

        [Test]
        public void ARecordUnderTheNullIdIsDroppedOnLoad()
        {
            // Before sector keys every id-less object shared the key of the null id; such a record names
            // no object, and must not be handed to one.
            string nullKey = ObjectInstance.OidKey(new byte[24]);
            Assert.That(ObjectInstance.HasObjectId(new byte[24]), Is.False);
            Assert.That(ObjectInstance.HasObjectId(null), Is.False);
            var guid = new byte[24];
            guid[0] = 2;
            Assert.That(ObjectInstance.HasObjectId(guid), Is.True);

            var saved = new WorldSaveData
            {
                Maps = new Dictionary<string, Dictionary<string, ObjectDelta>>
                {
                    [Map] = new Dictionary<string, ObjectDelta> { [nullKey] = new ObjectDelta { ArtId = 7 } },
                },
            };
            var store = new WorldDeltas();
            store.LoadFrom(saved);
            Assert.That(Snapshot(store).Maps, Is.Empty);
        }

        [Test]
        public void TheBaselineOfASectorObjectGoesWithItsSector()
        {
            var store = new WorldDeltas();
            WorldObject door = CreateSectorDoor(0x1488000581, 1, 0x31E80800);
            WorldObject npc = CreateBody();
            store.OnMaterialized(door, Map);
            store.OnMaterialized(npc, Map);

            store.Release(door);
            store.Release(npc);
            Assert.That(store.HasBaseline(door.Oid), Is.False);
            Assert.That(store.HasBaseline(npc.Oid), Is.True, "an object with an id is still known to come from map data");
        }

        private WorldObject CreateBody()
        {
            var go = new GameObject("SaveStateTests");
            go.SetActive(false); // persistence tests never start world/AI updates
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Oid = NpcOid;
            body.Type = ObjectType.Npc;
            body.ExperienceWorth = 250;
            body.ExperiencePool = 100;
            return body;
        }

        private static WorldSaveData Snapshot(WorldDeltas store)
        {
            var saved = new WorldSaveData();
            store.WriteTo(saved);
            return RoundTrip(saved);
        }

        private static T RoundTrip<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));
    }
}
