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
            Assert.AreEqual(expected, ArcanumSectorDemo.WithinWindow(new Vector2Int(x, y), new Vector2Int(-1, -1), 1));
        }

        [Test]
        public void StreamingPhasesCannotRenewAnExpiredBudgetInTheSameFrame()
        {
            var budget = new ArcanumSectorDemo.StreamBudget();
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
                controller.Init(clock);
                var sector = Child("sector", world);
                var group = Child("scenery", sector);
                var lamp = Child("lamp", group);
                var pinned = Child("pinned", group);
                var neighbour = Child("neighbour", world);
                controller.Add(lamp);
                controller.Add(pinned);
                controller.Add(neighbour);
                Assert.IsFalse(lamp.activeSelf);
                Assert.IsFalse(pinned.activeSelf);
                Assert.IsFalse(neighbour.activeSelf);

                pinned.transform.SetParent(world.transform);
                controller.ReleaseSector(sector.transform);
                clock.Hour = 20f;
                controller.RefreshVisibility();
                Assert.IsFalse(lamp.activeSelf);
                Assert.IsTrue(pinned.activeSelf);
                Assert.IsTrue(neighbour.activeSelf);

                clock.Hour = 6f;
                controller.RefreshVisibility();
                Assert.IsFalse(pinned.activeSelf);
                Assert.IsFalse(neighbour.activeSelf);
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
            Assert.IsNull(ArcanumSectorDemo.BuildingFocus(sector, scale));

            sector.RoofCells.Add((null, new Vector2Int(6, 3)));
            sector.RoofCells.Add((null, new Vector2Int(0, 3)));
            Assert.AreEqual(IsoProjection.TileToWorld(26, 14, scale), ArcanumSectorDemo.BuildingFocus(sector, scale));

            sector.RoofCells.Add((null, new Vector2Int(2, 3)));
            Assert.AreEqual(IsoProjection.TileToWorld(10, 14, scale), ArcanumSectorDemo.BuildingFocus(sector, scale));
        }
    }
}
