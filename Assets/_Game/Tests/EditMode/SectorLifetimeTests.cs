using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SectorLifetimeTests
    {
        [TestCase(-2, -2, true)]
        [TestCase(0, 0, true)]
        [TestCase(1, -1, false)]
        [TestCase(-1, -3, false)]
        public void RetargetKeepsOnlyTheOverlappingForecastWindow(int x, int y, bool expected)
        {
            Assert.AreEqual(expected, SectorLoader.WithinWindow(new Vector2Int(x, y), new Vector2Int(-1, -1), 1));
        }

        [Test]
        public void StreamingPhasesCannotRenewAnExpiredBudgetInTheSameFrame()
        {
            var budget = new SectorLoader.StreamBudget();
            long slice = System.Diagnostics.Stopwatch.Frequency / 500;
            long deadline = budget.Deadline(0, 100);
            Assert.AreEqual(100 + slice, deadline);
            Assert.AreEqual(deadline, budget.Deadline(0, deadline + 1));
            Assert.AreEqual(deadline + 2 + slice, budget.Deadline(1, deadline + 2));
        }

        [Test]
        public void RetiringASectorStopsTogglingOnlyItsRemainingScenery()
        {
            var world = new GameObject("world");
            GameObject Child(string name, GameObject parent)
            {
                var obj = new GameObject(name);
                obj.transform.SetParent(parent.transform);
                return obj;
            }

            try
            {
                var clock = Child("time", world).AddComponent<TimeOfDay>();
                clock.Hour = 12f;
                var controller = world.AddComponent<NocturnalController>();
                controller.Init(clock, tile => tile.x >= 0, (body, off) =>
                {
                    body.Off = off;
                    body.gameObject.SetActive(!off);
                });
                var sector = Child("sector", world);
                var group = Child("scenery", sector);
                WorldObject Lamp(string name, GameObject parent, int x)
                {
                    var body = Child(name, parent).AddComponent<WorldObject>();
                    body.Tile = new Vector2Int(x, 0);
                    controller.Add(body);
                    return body;
                }

                WorldObject lamp = Lamp("lamp", group, 0), pinned = Lamp("pinned", group, 1), neighbour = Lamp("neighbour", world, 2);
                WorldObject indoors = Lamp("indoors", world, -1);
                Assert.IsTrue(lamp.Off);
                Assert.IsTrue(pinned.Off);
                Assert.IsTrue(neighbour.Off);
                Assert.IsFalse(indoors.Off);

                pinned.transform.SetParent(world.transform);
                controller.ReleaseSector(sector.transform);
                clock.Hour = 20f;
                controller.RefreshVisibility();
                Assert.IsTrue(lamp.Off);
                Assert.IsFalse(pinned.Off);
                Assert.IsFalse(neighbour.Off);
                Assert.IsTrue(neighbour.gameObject.activeSelf);

                clock.Hour = 6f;
                controller.RefreshVisibility();
                Assert.IsTrue(pinned.Off);
                Assert.IsTrue(neighbour.Off);
                Assert.IsFalse(indoors.Off);
            }
            finally
            {
                Object.DestroyImmediate(world);
            }
        }

        [Test]
        public void OpeningFocusUsesRoofBlockCentersAndKeepsTheFirstOnATie()
        {
            var sector = new SectorHandle();
            const float scale = 64f;
            void Add(int x) => sector.Roofs.Add(new Roof(new Vector2Int(x, 3), 0, null, null));
            Assert.IsNull(ArcanumSectorDemo.BuildingFocus(sector, scale));

            Add(6);
            Add(0);
            Assert.AreEqual(IsoProjection.TileToWorld(26, 14, scale), ArcanumSectorDemo.BuildingFocus(sector, scale));

            Add(2);
            Assert.AreEqual(IsoProjection.TileToWorld(10, 14, scale), ArcanumSectorDemo.BuildingFocus(sector, scale));
        }
    }
}
