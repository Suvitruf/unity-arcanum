using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class ObjectBreakageTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [TestCase(ObjectType.Portal, 0x80u)]
        [TestCase(ObjectType.Container, 0x80u)]
        [TestCase(ObjectType.Scenery, 0x02u)]
        [TestCase(ObjectType.Trap, 0x01u)]
        public void EachPhysicalTypeUsesItsOwnFlagAndIgnoresHitPoints(ObjectType type, uint flag)
        {
            WorldObject body = Body(type);
            body.ArtId = 0x60000400u;
            body.HpDamage = 32000;
            body.PortalFlags = body.ContainerFlags = body.SceneryFlags = body.TrapFlags = uint.MaxValue;
            SetFlags(body, 0);
            Assert.That(ObjectBreakage.IsBusted(body), Is.False, "Other fields and lethal HP damage do not imply busted.");
            SetFlags(body, flag);
            body.HpDamage = 0;
            body.Off = true;
            Assert.That(ObjectBreakage.IsBusted(body), Is.True, "Off objects still expose their physical state.");
            body.ObjectFlags = 1;
            Assert.That(ObjectBreakage.IsBusted(body), Is.False, "Destroyed takes precedence over every busted state.");
        }

        [TestCase(ObjectType.Weapon)]
        [TestCase(ObjectType.Ammo)]
        [TestCase(ObjectType.Armor)]
        [TestCase(ObjectType.Gold)]
        [TestCase(ObjectType.Food)]
        [TestCase(ObjectType.Scroll)]
        [TestCase(ObjectType.Key)]
        [TestCase(ObjectType.KeyRing)]
        [TestCase(ObjectType.Written)]
        [TestCase(ObjectType.Generic)]
        public void ItemTypesRequireCurrentItemArtDestroyedBit(ObjectType type)
        {
            WorldObject body = Body(type);
            body.HpDamage = 32000;
            body.ArtId = 0x60000000u;
            Assert.That(ObjectBreakage.IsBusted(body), Is.False);
            body.ArtId = 0x60000400u;
            Assert.That(ObjectBreakage.IsBusted(body), Is.True);
            body.ArtId = 0x40000400u;
            Assert.That(ObjectBreakage.IsBusted(body), Is.False, "The same bit in scenery art is not item breakage.");
            body.ArtId = 0x60000400u;
            body.ObjectFlags = 1;
            Assert.That(ObjectBreakage.IsBusted(body), Is.False);
        }

        [TestCase(ObjectType.Wall)]
        [TestCase(ObjectType.Projectile)]
        [TestCase(ObjectType.Pc)]
        [TestCase(ObjectType.Npc)]
        public void UnsupportedTypesAreNeverPhysicallyBusted(ObjectType type)
        {
            WorldObject body = Body(type);
            body.ArtId = 0x60000400u;
            body.PortalFlags = body.ContainerFlags = body.SceneryFlags = body.TrapFlags = uint.MaxValue;
            body.HpDamage = 32000;
            Assert.That(ObjectBreakage.IsBusted(body), Is.False);
        }

        [Test]
        public void HostRejectsNullAndForeignObjectsAndUsesNativeTrapBit()
        {
            ArcanumSectorDemo demo = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            WorldObject trap = Body(ObjectType.Trap);
            Assert.That(TestServices.PartOf<ScriptHost>(demo).IsBusted(null), Is.False);
            Assert.That(TestServices.PartOf<ScriptHost>(demo).IsBusted(new object()), Is.False);
            trap.TrapFlags = 2;
            Assert.That(TestServices.PartOf<ScriptHost>(demo).IsBusted(trap), Is.False, "object_is_busted tests OTF_BUSTED=1, not the separate trap bit 2.");
            trap.TrapFlags = 1;
            Assert.That(TestServices.PartOf<ScriptHost>(demo).IsBusted(trap), Is.True);
            Object.DestroyImmediate(trap.gameObject);
            Assert.That(TestServices.PartOf<ScriptHost>(demo).IsBusted(trap), Is.False);
        }

        [TestCase(false, 0)]
        [TestCase(false, -2147483647)]
        [TestCase(true, 0)]
        [TestCase(true, -2147483647)]
        public void TrapFlagsParseFromInstancesAndFullPrototypes(bool prototype, int flags)
        {
            byte[] bytes = TrapRecord(flags, prototype);
            int offset = 0;
            ObjectInstance parsed = ObjectInstanceReader.Read(bytes, ref offset, hasNumFields: !prototype);
            Assert.That(parsed.TrapFlags, Is.EqualTo(flags));
            Assert.That(offset, Is.EqualTo(bytes.Length), "A later trap field catches field-walk desynchronization.");
            if (prototype)
            {
                Assert.That(ObjectProtoReader.TryReadInfo(bytes, out ObjectProtoInfo info), Is.True);
                Assert.That(info.TrapFlags, Is.EqualTo(flags));
            }
        }

        [Test]
        public void AbsentTrapOverrideRemainsNullable()
        {
            byte[] bytes = TrapRecord(null, false);
            int offset = 0;
            Assert.That(ObjectInstanceReader.Read(bytes, ref offset).TrapFlags, Is.Null);
            Assert.That(offset, Is.EqualTo(bytes.Length));
        }

        [TestCase(1u, 0u)]
        [TestCase(0u, 0x80000001u)]
        public void TrapOnlyDeltaSurvivesRepeatedJsonRestore(uint authored, uint changed)
        {
            WorldObject source = Body(ObjectType.Trap);
            source.TrapFlags = authored;
            var deltas = new WorldDeltas();
            deltas.OnMaterialized(source, "map");
            source.TrapFlags = changed;
            for (int pass = 0; pass < 2; pass++)
            {
                deltas.Flush(source);
                var saved = new WorldSaveData();
                deltas.WriteTo(saved);
                saved = Json(saved);
                ObjectDelta delta = saved.Maps["map"][source.Oid];
                Assert.That(delta.IsEmpty, Is.False);
                Assert.That(delta.Clone().TrapFlags, Is.EqualTo(changed));
                var nextStore = new WorldDeltas();
                nextStore.LoadFrom(saved);
                WorldObject next = Body(ObjectType.Trap);
                next.TrapFlags = authored;
                nextStore.OnMaterialized(next, "map");
                Assert.That(next.TrapFlags, Is.EqualTo(changed));
                Assert.That(ObjectBreakage.IsBusted(next), Is.EqualTo((changed & 1) != 0));
                source = next;
                deltas = nextStore;
            }
        }

        [Test]
        public void LegacySpellObjectFlagsInheritButExplicitZeroSurvivesCaptureAndClone()
        {
            Assert.That(JsonConvert.DeserializeObject<SpellObjectRecord>("{}").TrapFlags, Is.Null);
            WorldObject trap = Body(ObjectType.Trap);
            SpellObjectRecord record = Json(SpellSaveMapper.CaptureObject(trap, "map", Vector2Int.zero, 100));
            Assert.That(record.TrapFlags, Is.EqualTo(0u));
            record.TrapFlags = 0x80000001u;
            Assert.That(record.Clone().TrapFlags, Is.EqualTo(0x80000001u));
        }

        [Test]
        public void MasterRepairClearsBustedQueryAndSavedArtWithoutChangingOtherArtBits()
        {
            WorldObject body = Body(ObjectType.Weapon);
            const uint original = 0x61234567u;
            body.ArtId = original;
            body.HpPoints = 100;
            Critter repairer = Body(ObjectType.Npc).EnsureCritter();
            repairer.Skills.SetTechTraining(TechSkill.Repair, SkillTraining.Master);
            Assert.That(ObjectBreakage.IsBusted(body), Is.True);
            SkillActionResult result = SkillActions.Invoke(repairer, body, null, 12, 0, null, new FailedRolls());
            Assert.That(result.Success, Is.True, "Native master repair of a broken item overrides the failed roll.");
            Assert.That(body.ArtId, Is.EqualTo(original & ~0x400u));
            Assert.That(body.HpAdjustment, Is.EqualTo(-5));
            WorldObject restored = Body(ObjectType.Weapon);
            restored.ArtId = original;
            ItemSaveMapper.Apply(Json(ItemSaveMapper.Capture(body)), restored);
            Assert.That(ObjectBreakage.IsBusted(restored), Is.False);
            Assert.That(ObjectBreakage.WithItemArtDestroyed(0x40000400u, false), Is.EqualTo(0x40000400u));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HiddenObjectsRemainQueryableButCannotMaskVisibleHoverTarget(bool inactiveParent)
        {
            WorldObject chest = Body(ObjectType.Container);
            WorldObject trap = Body(ObjectType.Trap);
            trap.Oid = "concealed-trap";
            trap.TrapFlags = 1;
            chest.gameObject.SetActive(true);
            trap.gameObject.SetActive(true);
            var texture = new Texture2D(2, 2);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 1);
            try
            {
                chest.View = chest.gameObject.AddComponent<SpriteRenderer>();
                trap.View = trap.gameObject.AddComponent<SpriteRenderer>();
                chest.View.sprite = trap.View.sprite = sprite;
                trap.View.sortingOrder = 10;
                var world = new WorldState();
                world.Register(chest);
                world.Register(trap);
                world.RegisterByOid(trap);
                Assert.That(world.ObjectUnder(Vector3.zero), Is.SameAs(trap));
                if (inactiveParent)
                {
                    WorldObject parent = Body(ObjectType.Scenery);
                    trap.transform.SetParent(parent.transform);
                }
                else
                {
                    ArcanumSectorDemo demo = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
                    trap.ObjectFlags = 0x100; // Authored OF_DONTDRAW, cleared by native trap discovery.
                    TestServices.PartOf<SpellLook>(demo).ShowFlags(trap);
                    Assert.That(trap.View.enabled, Is.False);
                }
                Assert.That(world.ByOid(trap.Oid), Is.SameAs(trap));
                Assert.That(ObjectBreakage.IsBusted(world.ByOid(trap.Oid)), Is.True);
                Assert.That(world.ObjectUnder(Vector3.zero), Is.SameAs(chest), "Concealed state must not leak through hover/click targeting.");
            }
            finally
            {
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        private sealed class FailedRolls : System.Random
        {
            public override int Next(int minValue, int maxValue) => maxValue - 1;
        }

        [Test]
        public void DamageThresholdBreaksWindowAndRestoresItsDamagedArtAfterReload()
        {
            WorldObject window = Body(ObjectType.Portal);
            var world = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            window.ArtId = 0x30000000u | (1u << 14);
            window.HpPoints = 7;
            window.Material = 6; // glass
            var store = new WorldDeltas();
            store.OnMaterialized(window, "map");
            TestServices.PartOf<ScriptHost>(world).Damage(window, 6, 0);
            Assert.IsFalse(ObjectBreakage.IsBusted(window));
            TestServices.PartOf<ScriptHost>(world).Damage(window, 1, 0);
            Assert.IsTrue(ObjectBreakage.IsBusted(window));
            Assert.AreEqual(0x30000200u, window.ArtId);
            TestServices.PartOf<ScriptHost>(world).Damage(window, 1, 0);
            Assert.AreEqual(0x30000200u, window.ArtId);
            var saved = new WorldSaveData();
            store.Flush(window);
            store.WriteTo(saved);
            var restored = Body(ObjectType.Portal);
            restored.ArtId = 0x30000000u;
            var loaded = new WorldDeltas();
            loaded.LoadFrom(Json(saved));
            Assert.IsTrue(loaded.OnMaterialized(restored, "map"));
            Assert.IsTrue(ObjectBreakage.IsBusted(restored));
            Assert.AreEqual(window.ArtId, restored.ArtId);
            Assert.AreEqual(8, restored.HpDamage);
        }

        [Test]
        public void ScriptedUnresistableDamageStillUsesTheDoorMaterial()
        {
            WorldObject door = Body(ObjectType.Portal);
            var game = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            door.HpPoints = 100;
            door.Material = 2; // wood absorbs five after resistance
            door.Resistances = new[] { 50 };
            TestServices.PartOf<ScriptHost>(game).Damage(door, 20, 0);
            Assert.AreEqual(5, door.HpDamage);
            TestServices.PartOf<ScriptHost>(game).DamageUnresistable(door, 20, 0);
            Assert.AreEqual(20, door.HpDamage);
        }

        [Test]
        public void SpilledItemDecayPersistsUntilPickupAndHonorsNoDecay()
        {
            var game = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            WorldObject item = Body(ObjectType.Generic);
            WorldObject holder = Body(ObjectType.Container);
            holder.Oid = "test-holder";
            var schedule = typeof(ArcanumSectorDemo).GetMethod("ScheduleSpilledItemDecay", BindingFlags.Instance | BindingFlags.NonPublic);
            var process = typeof(ArcanumSectorDemo).GetMethod("ProcessSpilledItemDecay", BindingFlags.Instance | BindingFlags.NonPublic);
            item.ItemFlags = 0x20000;
            schedule.Invoke(game, new object[] { item });
            Assert.IsNull(ItemSaveMapper.Capture(item).DecayAtMs);
            item.ItemFlags = 0;
            schedule.Invoke(game, new object[] { item });
            long due = 2 * GameCalendar.MsPerDay;
            Assert.AreEqual(due, item.ItemDecayAtMs);
            WorldObject restored = Body(ObjectType.Generic);
            var record = Json(ItemSaveMapper.Capture(item));
            ItemSaveMapper.Apply(record, restored);
            Assert.AreEqual(due, restored.ItemDecayAtMs);
            process.Invoke(game, new object[] { due - 1 });
            Assert.AreEqual(due, item.ItemDecayAtMs);
            item.ItemFlags = 0x20000; // acquired before the timer fired
            process.Invoke(game, new object[] { due });
            Assert.AreEqual(0, item.ItemDecayAtMs);
            Assert.AreEqual(0u, item.ObjectFlags & 1);
            game.NotifyItemMoved(restored, holder);
            Assert.AreEqual(0L, restored.ItemDecayAtMs);
            Assert.IsNull(ItemSaveMapper.Capture(restored).DecayAtMs);
        }

        [TestCase(0, 86400000L)]
        [TestCase(2, 16000L)]
        [TestCase(-2, 120000L)]
        public void RespawnableSceneryRetainsItsDeadlineAndReappearsOnce(int delay, long due)
        {
            WorldObject scenery = Body(ObjectType.Scenery);
            var game = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            scenery.HpPoints = 2;
            scenery.SceneryFlags = 0x20;
            scenery.SceneryRespawnDelay = delay;
            var deltas = new WorldDeltas();
            deltas.OnMaterialized(scenery, "map");
            TestServices.PartOf<ScriptHost>(game).Damage(scenery, 2, 0);
            Assert.IsTrue(scenery.Off);
            Assert.AreEqual(0, scenery.HpDamage);
            Assert.AreEqual(due, scenery.RespawnAtMs);
            var save = new WorldSaveData();
            deltas.Flush(scenery);
            deltas.WriteTo(save);
            var restored = Body(ObjectType.Scenery);
            var loader = new WorldDeltas();
            loader.LoadFrom(Json(save));
            Assert.IsTrue(loader.OnMaterialized(restored, "map"));
            typeof(ArcanumSectorDemo).GetMethod("TrackSceneryRespawn", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(game, new object[] { restored });
            game.ProcessSceneryRespawns(due - 1);
            Assert.IsTrue(restored.Off);
            game.ProcessSceneryRespawns(due);
            Assert.IsFalse(restored.Off);
            Assert.AreEqual(0x20u, restored.SceneryFlags);
            Assert.AreEqual(0, restored.RespawnAtMs);
            game.ProcessSceneryRespawns(due + 1);
            Assert.IsFalse(restored.Off);
        }

        [Test]
        public void BustedSceneryPreservesDestroyedArtAndBecomesInvulnerable()
        {
            WorldObject scenery = Body(ObjectType.Scenery);
            var world = Body(ObjectType.Scenery).gameObject.AddServed<ArcanumSectorDemo>();
            scenery.HpPoints = 5;
            scenery.DestroyedArtId = 0x60009000;
            TestServices.PartOf<ScriptHost>(world).Damage(scenery, 20, 0);
            Assert.AreEqual(scenery.DestroyedArtId, scenery.ArtId);
            Assert.IsTrue(scenery.Invulnerable);
            Assert.AreEqual(5, scenery.HpDamage);
            TestServices.PartOf<ScriptHost>(world).Damage(scenery, 20, 0);
            Assert.AreEqual(5, scenery.HpDamage);
            Assert.IsTrue(ObjectBreakage.IsBusted(scenery));
        }

        private WorldObject Body(ObjectType type)
        {
            var obj = new GameObject("breakage test");
            obj.SetActive(false);
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = "breakage-object";
            return body;
        }

        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

        private static void SetFlags(WorldObject body, uint flags)
        {
            switch (body.Type)
            {
                case ObjectType.Portal: body.PortalFlags = flags; break;
                case ObjectType.Container: body.ContainerFlags = flags; break;
                case ObjectType.Scenery: body.SceneryFlags = flags; break;
                case ObjectType.Trap: body.TrapFlags = flags; break;
            }
        }

        private static byte[] TrapRecord(int? flags, bool prototype)
        {
            const int flagsField = 307, laterField = 309;
            Assert.That(ObjectFieldData.OdType[flagsField], Is.EqualTo(3));
            var bits = new uint[ObjectFieldEngine.DwordCount[(int)ObjectType.Trap]];
            if (flags.HasValue) bits[ObjectFieldEngine.ChangeIdx[flagsField]] |= ObjectFieldEngine.Mask[flagsField];
            bits[ObjectFieldEngine.ChangeIdx[laterField]] |= ObjectFieldEngine.Mask[laterField];
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(119);
            writer.Write(new byte[48]);
            writer.Write((int)ObjectType.Trap);
            if (!prototype) writer.Write((short)0);
            foreach (uint word in bits) writer.Write(word);
            if (prototype)
            {
                WriteRange(1, 37);
                WriteRange(307, 312);
            }
            else
            {
                if (flags.HasValue) writer.Write(flags.Value);
                writer.Write(17);
            }
            return bytes.ToArray();

            void WriteRange(int start, int end)
            {
                for (int field = start; field < end; field++)
                {
                    OdType type = (OdType)ObjectFieldData.OdType[field];
                    if (type == OdType.Int32) writer.Write(field == flagsField ? flags ?? 0 : field == laterField ? 17 : 0);
                    else if (type != OdType.Ptr && type != OdType.PtrArray) writer.Write((byte)0);
                }
            }
        }
    }
}
