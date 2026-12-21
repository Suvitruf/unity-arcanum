using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class ScriptAttachmentTests
    {
        private const string Map = "maps/script-attachment-test";
        private readonly List<GameObject> _objects = new List<GameObject>();
        private static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects)
                if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SparseScriptsReadAcrossBitsetWordsWithZeroNumberAndFullLocalState(bool prototype)
        {
            var slots = new[]
            {
                Slot(Sap.Use, 100, 1, 2), Slot(Sap.DialogOverride, 131, 3, 4),
                Slot(Sap.Transfer, 0, 0x80000000, 0xFFFFFFFF),
                Slot(Sap.CaughtThief, 133, 5, 6), Slot(Sap.CriticalHit, 134, 7, 8),
                Slot(Sap.CriticalMiss, 135, 0xFFFFFFFF, 0x80000000),
            };
            byte[] bytes = Record(slots, prototype);
            int offset = 0;
            ObjectInstance parsed = ObjectInstanceReader.Read(bytes, ref offset, hasNumFields: !prototype);
            Assert.That(offset, Is.EqualTo(bytes.Length));
            Assert.That(parsed.GoldQuantity, Is.EqualTo(123), "A later field detects script-array cursor desynchronization.");
            AssertSlots(parsed.ScriptAttachments, slots);
            if (prototype)
            {
                Assert.That(ObjectProtoReader.TryReadInfo(bytes, out ObjectProtoInfo info), Is.True);
                AssertSlots(info.ScriptAttachments, slots);
            }
        }

        [Test]
        public void AbsentArrayInheritsPrototypeButPresentEmptyArrayClearsEveryAttachment()
        {
            var proto = new ObjectProtoInfo(100, ObjectType.Gold, 0)
            {
                ScriptAttachments = new List<ObjectScriptAttachment>
                {
                    Slot(Sap.Use, 100, 0x80000000, 0x010203FF), Slot(Sap.CriticalMiss, 135, 9, 10),
                },
            };
            ObjectInstance absent = Parse(Record(null));
            Assert.That(absent.ScriptAttachments, Is.Null);
            WorldObject inherited = Body();
            Initialize(inherited, absent, proto);
            Assert.That(inherited.ScriptNumber(Sap.Use), Is.EqualTo(100));
            Assert.That(inherited.ScriptNumber(Sap.CriticalMiss), Is.EqualTo(135));
            Assert.That(inherited.ScriptSlot((int)Sap.Use).Flags, Is.EqualTo(0x80000000u));

            ObjectInstance empty = Parse(Record(Array.Empty<ObjectScriptAttachment>()));
            Assert.That(empty.ScriptAttachments, Is.Empty);
            WorldObject cleared = Body();
            foreach (Sap sap in AttachmentPoints) cleared.SetScriptNumber(sap, 900 + (int)sap);
            Initialize(cleared, empty, proto);
            foreach (Sap sap in AttachmentPoints) Assert.That(cleared.ScriptNumber(sap), Is.Zero, sap.ToString());
            Assert.That(cleared.ScriptSlotsView, Is.Null, "An empty instance array must not inherit prototype local state.");
        }

        [Test]
        public void ClearingEmptyAttachmentsKeepsSparseStorageAndPreservesLocalState()
        {
            WorldObject body = Body();
            foreach (Sap sap in AttachmentPoints) body.SetScriptNumber(sap, 0);
            var storage = typeof(WorldObject).GetField("_additionalScripts", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNull(storage.GetValue(body));
            body.SetScriptNumber(Sap.Transfer, 45);
            body.ScriptSlot((int)Sap.Transfer).Counters = 3;
            body.SetScriptNumber(Sap.Transfer, 0);
            Assert.AreEqual(0, body.ScriptNumber(Sap.Transfer));
            Assert.AreEqual(3u, body.ScriptSlot((int)Sap.Transfer).Counters);
        }

        [Test]
        public void InstanceScriptArrayReplacesWholePrototypeArrayInsteadOfMergingSlots()
        {
            var proto = new ObjectProtoInfo(100, ObjectType.Gold, 0)
            {
                ScriptAttachments = new List<ObjectScriptAttachment>
                {
                    Slot(Sap.Use, 100, 1, 2), Slot(Sap.Get, 104, 3, 4), Slot(Sap.Transfer, 132, 5, 6),
                },
            };
            ObjectInstance instance = Parse(Record(new[] { Slot(Sap.Transfer, 0, 0xA0000000, 0xFFEEDDCC) }));
            WorldObject body = Body();
            body.UseScriptNum = 100; // the materializer's former per-field prototype fallback
            Initialize(body, instance, proto);
            Assert.That(body.ScriptNumber(Sap.Use), Is.Zero);
            Assert.That(body.ScriptNumber(Sap.Get), Is.Zero);
            Assert.That(body.ScriptNumber(Sap.Transfer), Is.Zero);
            Assert.That(body.ScriptSlotsView.Count, Is.EqualTo(1));
            Assert.That(body.ScriptSlot((int)Sap.Transfer).Flags, Is.EqualTo(0xA0000000u));
            Assert.That(body.ScriptSlot((int)Sap.Transfer).Counters, Is.EqualTo(0xFFEEDDCCu));
        }

        [Test]
        public void AllAttachmentNumbersAndLocalStateSurviveItemJsonIncludingExplicitRemovals()
        {
            Assert.That(AttachmentPoints.Length, Is.EqualTo(36));
            WorldObject source = Body();
            WorldObject restored = Body();
            foreach (Sap sap in AttachmentPoints)
            {
                int key = (int)sap;
                source.SetScriptNumber(sap, key % 2 == 0 ? 0 : 2000 + key);
                source.ScriptSlot(key).Flags = 0x80000000u | (uint)key;
                source.ScriptSlot(key).Counters = 0xFF030200u | (uint)key;
                restored.SetScriptNumber(sap, 1000 + key);
            }
            ItemRecord saved = Json(ItemSaveMapper.Capture(source));
            Assert.That(saved.ScriptNumbers.Count, Is.EqualTo(36));
            ItemSaveMapper.Apply(saved, restored);
            foreach (Sap sap in AttachmentPoints)
            {
                Assert.That(restored.ScriptNumber(sap), Is.EqualTo(source.ScriptNumber(sap)), sap.ToString());
                Assert.That(restored.ScriptSlot((int)sap).Flags, Is.EqualTo(source.ScriptSlot((int)sap).Flags));
                Assert.That(restored.ScriptSlot((int)sap).Counters, Is.EqualTo(source.ScriptSlot((int)sap).Counters));
            }
        }

        [Test]
        public void EmptyItemSnapshotsAreIndependentExplicitOverrides()
        {
            WorldObject body = Body();
            ItemRecord saved = ItemSaveMapper.Capture(body);
            ItemRecord copy = saved.Clone();
            saved.ScriptNumbers[(int)Sap.Dialog] = 123;
            ItemRecord restored = Json(copy);
            Assert.AreEqual(AttachmentPoints.Length, restored.ScriptNumbers.Count);
            body.DialogNum = 456;
            ItemSaveMapper.Apply(restored, body);
            Assert.Zero(body.DialogNum);
            Assert.IsNull(Json(new ItemRecord()).ScriptNumbers);
            copy.ScriptNumbers = null;
            Assert.IsNull(copy.Clone().ScriptNumbers);
            foreach (Sap sap in AttachmentPoints)
            {
                body.SetScriptNumber(sap, 42);
                Assert.AreEqual(42, ItemSaveMapper.Capture(body).ScriptNumbers[(int)sap], sap.ToString());
                body.SetScriptNumber(sap, 0);
            }
        }

        [Test]
        public void RemovingLastDirectAttachmentStillSavesSlotCounters()
        {
            WorldObject body = Body();
            body.DialogNum = 12;
            var store = new WorldDeltas();
            store.OnMaterialized(body, Map);
            body.DialogNum = 0;
            body.ScriptSlot((int)Sap.Dialog).Counters = 3;
            store.Flush(body);
            var saved = new WorldSaveData();
            store.WriteTo(saved);
            ObjectDelta delta = saved.Maps[Map][body.Oid];
            Assert.Zero(delta.ScriptNumbers[(int)Sap.Dialog]);
            Assert.AreEqual(3L << 32, delta.ScriptSlots[(int)Sap.Dialog]);
        }

        [Test]
        public void AllAttachmentReplacementsAndRemovalsSurviveWorldDeltaRematerialization()
        {
            WorldObject source = Body();
            foreach (Sap sap in AttachmentPoints) source.SetScriptNumber(sap, 1000 + (int)sap);
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            foreach (Sap sap in AttachmentPoints)
            {
                int key = (int)sap;
                source.SetScriptNumber(sap, key % 2 == 0 ? 0 : 2000 + key);
                source.ScriptSlot(key).Flags = 0x80000000u | (uint)key;
                source.ScriptSlot(key).Counters = 0xFFFFFFFFu - (uint)key;
            }
            store.Flush(source);
            var saved = new WorldSaveData();
            store.WriteTo(saved);
            saved = Json(saved);
            Assert.That(saved.Maps[Map][source.Oid].ScriptNumbers.Count, Is.EqualTo(36));

            var restore = new WorldDeltas();
            restore.LoadFrom(saved);
            WorldObject target = Body();
            foreach (Sap sap in AttachmentPoints) target.SetScriptNumber(sap, 1000 + (int)sap);
            Assert.That(restore.OnMaterialized(target, Map), Is.True);
            foreach (Sap sap in AttachmentPoints)
            {
                Assert.That(target.ScriptNumber(sap), Is.EqualTo(source.ScriptNumber(sap)), sap.ToString());
                Assert.That(target.ScriptSlot((int)sap).Flags, Is.EqualTo(source.ScriptSlot((int)sap).Flags));
                Assert.That(target.ScriptSlot((int)sap).Counters, Is.EqualTo(source.ScriptSlot((int)sap).Counters));
            }
        }

        [Test]
        public void ClearingAuthoredLocalStateToZeroSurvivesRepeatedWorldSaves()
        {
            WorldObject source = Body();
            SeedAuthoredSlot(source);
            var store = new WorldDeltas();
            store.OnMaterialized(source, Map);
            source.ScriptSlot((int)Sap.CriticalMiss).Flags = 0;
            source.ScriptSlot((int)Sap.CriticalMiss).Counters = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                store.Flush(source);
                var saved = new WorldSaveData();
                store.WriteTo(saved);
                var nextStore = new WorldDeltas();
                nextStore.LoadFrom(Json(saved));
                WorldObject next = Body();
                SeedAuthoredSlot(next);
                nextStore.OnMaterialized(next, Map);
                Assert.That(next.ScriptSlot((int)Sap.CriticalMiss).Flags, Is.Zero, $"save pass {pass}");
                Assert.That(next.ScriptSlot((int)Sap.CriticalMiss).Counters, Is.Zero, $"save pass {pass}");
                source = next;
                store = nextStore;
            }
        }

        private static void SeedAuthoredSlot(WorldObject body)
        {
            body.SetScriptNumber(Sap.CriticalMiss, 135);
            body.ScriptSlot((int)Sap.CriticalMiss).Flags = 0x80000001;
            body.ScriptSlot((int)Sap.CriticalMiss).Counters = 0xFF030201;
        }

        private WorldObject Body()
        {
            var obj = new GameObject("attachment test");
            obj.SetActive(false);
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Oid = "script-object";
            body.Type = ObjectType.Gold;
            return body;
        }

        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));
        private static ObjectScriptAttachment Slot(Sap sap, int number, uint flags, uint counters)
            => new ObjectScriptAttachment { AttachmentPoint = (int)sap, Number = number, Flags = flags, Counters = counters };
        private static void Initialize(WorldObject body, ObjectInstance instance, ObjectProtoInfo prototype)
            => typeof(ArcanumSectorDemo).GetMethod("InitializeScriptAttachments", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { body, instance, prototype });
        private static ObjectInstance Parse(byte[] record)
        {
            int offset = 0;
            return ObjectInstanceReader.Read(record, ref offset);
        }

        private static void AssertSlots(List<ObjectScriptAttachment> actual, ObjectScriptAttachment[] expected)
        {
            Assert.That(actual.Count, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[i].AttachmentPoint, Is.EqualTo(expected[i].AttachmentPoint));
                Assert.That(actual[i].Number, Is.EqualTo(expected[i].Number));
                Assert.That(actual[i].Flags, Is.EqualTo(expected[i].Flags));
                Assert.That(actual[i].Counters, Is.EqualTo(expected[i].Counters));
            }
        }

        // Native object serialization: common field32 holds a sparse SizeableArray<Script>, whose
        // compact entries (flags/counters/number) are indexed by the trailing logical-SAP bitset.
        private static byte[] Record(ObjectScriptAttachment[] scripts, bool prototype = false)
        {
            const int scriptField = 32, quantityField = 165;
            var fields = new uint[ObjectFieldEngine.DwordCount[(int)ObjectType.Gold]];
            if (scripts != null) fields[ObjectFieldEngine.ChangeIdx[scriptField]] |= ObjectFieldEngine.Mask[scriptField];
            fields[ObjectFieldEngine.ChangeIdx[quantityField]] |= ObjectFieldEngine.Mask[quantityField];
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(119);
            writer.Write(new byte[48]);
            writer.Write((int)ObjectType.Gold);
            if (!prototype) writer.Write((short)0);
            foreach (uint field in fields) writer.Write(field);
            if (prototype)
            {
                // Unlike an instance, a native .pro writes every field, irrespective of its bitmap.
                // Gold consists of the common fields, item parent fields, then its gold-specific fields.
                WritePrototypeRange(1, 37);
                WritePrototypeRange(87, 110);
                WritePrototypeRange(164, 170);
            }
            else
            {
                if (scripts != null) WriteScripts();
                writer.Write(123);
            }
            return bytes.ToArray();

            void WritePrototypeRange(int first, int end)
            {
                for (int field = first; field < end; field++)
                {
                    if (field == scriptField) WriteScripts();
                    else if ((OdType)ObjectFieldData.OdType[field] == OdType.Int32)
                        writer.Write(field == quantityField ? 123 : 0);
                    else
                    {
                        // All other serialized gold fields are presence-tagged values/arrays. Null
                        // requires one byte even though the .pro does not mark an instance override.
                        OdType type = (OdType)ObjectFieldData.OdType[field];
                        if (type != OdType.Ptr && type != OdType.PtrArray) writer.Write((byte)0);
                    }
                }
            }

            void WriteScripts()
            {
                writer.Write((byte)(scripts == null || scripts.Length == 0 ? 0 : 1));
                if (scripts == null || scripts.Length == 0) return;
                writer.Write(12); // sizeof(Script)
                writer.Write(scripts.Length);
                writer.Write(0); // in-memory array index table identifier is unused by the file reader
                uint[] bits = new uint[2];
                foreach (ObjectScriptAttachment script in scripts)
                {
                    writer.Write(script.Flags);
                    writer.Write(script.Counters);
                    writer.Write(script.Number);
                    bits[script.AttachmentPoint / 32] |= 1u << (script.AttachmentPoint % 32);
                }
                writer.Write(bits.Length);
                foreach (uint word in bits) writer.Write(word);
            }
        }
    }
}
