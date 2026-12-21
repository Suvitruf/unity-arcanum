using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class GroundItemLabelTests
    {
        [Test]
        public void OldProfilesEnableLabelsAndAnExplicitChoiceSurvivesSaving()
        {
            var settings = JsonConvert.DeserializeObject<GameplaySettings>("{}");
            Assert.IsTrue(settings.GroundItemLabels);
            settings.GroundItemLabels = false;
            string json = JsonConvert.SerializeObject(settings.Clone());
            Assert.IsFalse(JsonConvert.DeserializeObject<GameplaySettings>(json).GroundItemLabels);
        }

        [Test]
        public void OnlyGroundItemsAndJunkPilesFollowTheWorldThroughRetirement()
        {
            var root = new GameObject("Ground item test");
            try
            {
                var world = new WorldState();
                var item = root.AddComponent<WorldObject>();
                item.Type = ObjectType.Generic;
                var pile = root.AddComponent<WorldObject>();
                pile.Type = ObjectType.Container;
                pile.PrototypeNumber = ArcanumSectorDemo.JunkPilePrototype;
                var chest = root.AddComponent<WorldObject>();
                chest.Type = ObjectType.Container;
                var corpse = root.AddComponent<WorldObject>();
                corpse.Type = ObjectType.Npc;
                corpse.IsDead = true;
                world.Register(chest);
                world.Register(corpse);
                world.Register(item);
                world.Register(pile);
                world.Register(item);
                CollectionAssert.AreEqual(new[] { item, pile }, world.GroundItems);
                Assert.IsFalse(GroundItemLabels.CanShow(chest));
                Assert.IsFalse(GroundItemLabels.CanShow(corpse));
                Assert.IsTrue(GroundItemLabels.CanShow(pile));
                Assert.IsTrue(GroundItemLabels.CanShow(item));
                item.Off = true;
                Assert.IsFalse(GroundItemLabels.CanShow(item));
                item.Off = false;
                foreach (uint flag in new uint[] { 1, 2, 0x100, 0x1000 })
                {
                    item.ObjectFlags = flag;
                    Assert.IsFalse(GroundItemLabels.CanShow(item));
                }
                item.ObjectFlags = 0;
                item.ParentOid = "holder";
                Assert.IsFalse(GroundItemLabels.CanShow(item));
                using (new WorldState.RemovalBatch(world))
                {
                    world.Deregister(item);
                    world.Deregister(pile);
                    Assert.IsEmpty(world.GroundItems);
                }
                item.ParentOid = null;
                world.Register(item);
                var next = new WorldState();
                next.Register(item);
                Assert.IsEmpty(world.GroundItems);
                CollectionAssert.AreEqual(new[] { item }, next.GroundItems);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(0f, 0f)]
        [TestCase(800f, 720f)]
        [TestCase(400.3f, 365.12f)]
        public void OverlappingNamesStayInView(float x, float y)
        {
            var placed = new List<Rect>();
            for (int i = 0; i < 40; i++)
            {
                Assert.IsTrue(GroundItemLabels.TryPlace(placed, new Vector2(x, y), 800f, i == 0 ? 1200f : 100f, out Rect box));
                Assert.That(box.xMin, Is.GreaterThanOrEqualTo(0f));
                Assert.That(box.yMin, Is.GreaterThanOrEqualTo(0f));
                Assert.That(box.xMax, Is.LessThanOrEqualTo(800f));
                Assert.That(box.yMax, Is.LessThanOrEqualTo(720f));
                foreach (Rect other in placed) Assert.IsFalse(box.Overlaps(other));
                placed.Add(box);
            }
        }
    }
}
