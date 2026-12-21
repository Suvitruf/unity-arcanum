using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The world map's sector path (<c>wmap_path_make</c>), the blocked-sector list
    /// (<c>map.sbf</c>), the terrain types and the runtime sort the engine orders its charts with.</summary>
    public class WmapPathTests
    {
        private static WmapPath Open(params (int x, int y)[] closed)
        {
            var set = new HashSet<(int, int)>(closed);
            return new WmapPath(100, 100, (x, y) => set.Contains((x, y)));
        }

        // Walks the directions from a sector; the test's own reading of sector_in_dir.
        private static (int x, int y) Walk(int x, int y, byte[] steps, int count)
        {
            for (int i = 0; i < count; i++)
            {
                WmapPath.Neighbour(x, y, steps[i], out int nx, out int ny);
                x = nx;
                y = ny;
            }
            return (x, y);
        }

        [Test]
        public void DirectionIsDiagonalUnlessOneAxisIsUnderHalfTheOther()
        {
            Assert.That(WmapPath.Rotation(10, 10, 9, 9), Is.EqualTo(0));
            Assert.That(WmapPath.Rotation(10, 10, 9, 10), Is.EqualTo(1));
            Assert.That(WmapPath.Rotation(10, 10, 9, 11), Is.EqualTo(2));
            Assert.That(WmapPath.Rotation(10, 10, 10, 11), Is.EqualTo(3));
            Assert.That(WmapPath.Rotation(10, 10, 11, 11), Is.EqualTo(4));
            Assert.That(WmapPath.Rotation(10, 10, 11, 10), Is.EqualTo(5));
            Assert.That(WmapPath.Rotation(10, 10, 11, 9), Is.EqualTo(6));
            Assert.That(WmapPath.Rotation(10, 10, 10, 9), Is.EqualTo(7));
            // 2·|dy| − |dx| < 0 drops the shorter axis: 10 across and 4 down is still straight across…
            Assert.That(WmapPath.Rotation(0, 0, 10, 4), Is.EqualTo(5));
            // …and 10 across, 5 down is diagonal.
            Assert.That(WmapPath.Rotation(0, 0, 10, 5), Is.EqualTo(4));
        }

        [Test]
        public void AnOpenLegTakesAsManyStepsAsTheLongerAxis()
        {
            var steps = new byte[WmapPath.MaxSteps];
            int count = Open().Make(10, 10, 30, 22, steps, 0, steps.Length);
            Assert.That(count, Is.EqualTo(20));
            Assert.That(Walk(10, 10, steps, count), Is.EqualTo((30, 22)));
        }

        [Test]
        public void TheSameSectorIsNoPath()
        {
            var steps = new byte[16];
            Assert.That(Open().Make(10, 10, 10, 10, steps, 0, steps.Length), Is.EqualTo(0));
        }

        [Test]
        public void AClosedSectorIsWalkedRound()
        {
            var steps = new byte[WmapPath.MaxSteps];
            int count = Open((15, 10)).Make(10, 10, 20, 10, steps, 0, steps.Length);
            Assert.That(count, Is.GreaterThan(0));
            (int x, int y) = (10, 10);
            for (int i = 0; i < count; i++)
            {
                WmapPath.Neighbour(x, y, steps[i], out x, out y);
                Assert.That((x, y), Is.Not.EqualTo((15, 10)));
            }
            Assert.That((x, y), Is.EqualTo((20, 10)));
            // Round one sector: the same ten steps, two of them diagonal.
            Assert.That(count, Is.EqualTo(10));
        }

        [Test]
        public void AWallAcrossTheWindowIsNoPath()
        {
            // A closed column from top to bottom of the map: nothing leads round it.
            var wall = new List<(int, int)>();
            for (int y = 0; y < 100; y++) wall.Add((15, y));
            var steps = new byte[WmapPath.MaxSteps];
            Assert.That(Open(wall.ToArray()).Make(10, 10, 20, 10, steps, 0, steps.Length), Is.EqualTo(0));
        }

        [Test]
        public void AClosedDestinationIsNoPath()
        {
            var steps = new byte[WmapPath.MaxSteps];
            Assert.That(Open((20, 10)).Make(10, 10, 20, 10, steps, 0, steps.Length), Is.EqualTo(0));
        }

        [Test]
        public void TheBudgetOfStepsIsKept()
        {
            var steps = new byte[WmapPath.MaxSteps];
            Assert.That(Open().Make(10, 10, 30, 10, steps, 0, 19), Is.EqualTo(0));
            Assert.That(Open().Make(10, 10, 30, 10, steps, 100, 20), Is.EqualTo(20));
            Assert.That(steps[100], Is.EqualTo(5));
            Assert.That(steps[99], Is.EqualTo(0)); // written from `start` on, nothing before it
        }

        [Test]
        public void BlockListRoundTrips()
        {
            long a = SectorBlockList.Id(1408, 1316), b = SectorBlockList.Id(3, 1999);
            Assert.That(SectorBlockList.X(a), Is.EqualTo(1408));
            Assert.That(SectorBlockList.Y(a), Is.EqualTo(1316));
            byte[] file = SectorBlockList.Write(new[] { a, b });
            Assert.That(file.Length, Is.EqualTo(4 + 2 * 8));
            Assert.That(SectorBlockList.Read(file), Is.EquivalentTo(new[] { a, b }));
            Assert.That(SectorBlockList.Read(null), Is.Empty);
        }

        private const string TerrainMes =
            "{0}{green grasslands}\n{1}{swamps}\n{2}{water /b}\n{3}{plains}\n{4}{forest}\n" +
            "{100}{ 32,128, 32}\n{200}{green grasslands to swamps}\n";

        private static ushort Terrain(int baseType, int second, int pattern, int variant)
            => (ushort)((baseType << 11) | (second << 6) | (pattern << 2) | variant);

        [Test]
        public void TerrainTypesReadNamesAndTheBlockingFlag()
        {
            TerrainTypes types = TerrainTypes.FromMes(MesReader.Read(TerrainMes));
            Assert.That(types.Count, Is.EqualTo(5)); // the run ends at the first missing number
            Assert.That(types.Name(2), Is.EqualTo("water"));
            Assert.That(types.IsBlocking(Terrain(4, 4, 0, 0)), Is.False);
            Assert.That(types.IsBlocking(Terrain(2, 2, 0, 0)), Is.True);
            Assert.That(types.IsBlocking(Terrain(0, 2, 5, 0)), Is.True); // the second type counts too
            Assert.That(types.IsBlocking(0xFFFF), Is.True);              // outside the map
        }

        [Test]
        public void TemplateSectorOfATerrain()
        {
            TerrainTypes types = TerrainTypes.FromMes(MesReader.Read(TerrainMes));
            // A plain terrain: four variants, sectors (0,0) (1,0) (0,1) (1,1) of the template map.
            Assert.That(types.SectorTemplatePath(Terrain(4, 4, 0, 0)), Is.EqualTo("terrain/forest/0.sec"));
            Assert.That(types.SectorTemplatePath(Terrain(4, 4, 0, 1)), Is.EqualTo("terrain/forest/1.sec"));
            Assert.That(types.SectorTemplatePath(Terrain(4, 4, 0, 2)), Is.EqualTo("terrain/forest/67108864.sec"));
            Assert.That(types.SectorTemplatePath(Terrain(4, 4, 0, 3)), Is.EqualTo("terrain/forest/67108865.sec"));
            // A border: the pattern picks the piece; a pattern stored the other way round swaps the names.
            Assert.That(types.SectorTemplatePath(Terrain(0, 1, 1, 0)), Is.EqualTo("terrain/green grasslands to swamps/1.sec"));
            Assert.That(types.SectorTemplatePath(Terrain(0, 1, 5, 0)), Is.EqualTo("terrain/green grasslands to swamps/0.sec"));
            Assert.That(types.SectorTemplatePath(Terrain(0, 1, 14, 0)), Is.EqualTo("terrain/swamps to green grasslands/1.sec"));
            Assert.That(types.SectorTemplatePath(0xFFFF), Is.Null);
            Assert.That(types.SectorTemplatePath(Terrain(9, 9, 0, 0)), Is.Null); // no such type in this file
        }

        // The radii of the two shipped charts, in file order, and the order retail's sort leaves them
        // in (index of each entry) — the frequency chart at keys 10000+, the power chart at 20000+.
        private static readonly int[] FrequencyRadii =
        {
            4800, 9600, 9600, 9600, 9600, 9600, 6400, 4800, 4800, 6400, 9600, 9600,
            6400, 4800, 4800, 9600, 9600, 6400, 9600, 9600, 6400, 128, 128,
        };

        private static readonly int[] PowerRadii =
        {
            9600, 9600, 6400, 9600, 6400, 9600, 6400, 4800, 4800, 4800, 9600, 9600,
            6400, 4800, 4800, 9600, 9600, 4800, 9600,
        };

        private static int[] SortedIndexes(int[] radii)
        {
            var items = new (int Index, int Radius)[radii.Length];
            for (int i = 0; i < radii.Length; i++) items[i] = (i, radii[i]);
            Vc6Sort.Sort(items, (a, b) => a.Radius.CompareTo(b.Radius));
            var order = new int[items.Length];
            for (int i = 0; i < items.Length; i++) order[i] = items[i].Index;
            return order;
        }

        [Test]
        public void EqualRadiiComeOutInTheRuntimeSortsOrder()
        {
            Assert.That(SortedIndexes(FrequencyRadii), Is.EqualTo(new[]
                { 21, 22, 0, 14, 13, 7, 8, 6, 12, 9, 20, 17, 5, 4, 3, 10, 2, 15, 18, 19, 16, 1, 11 }));
            Assert.That(SortedIndexes(PowerRadii), Is.EqualTo(new[]
                { 9, 7, 8, 14, 13, 17, 6, 4, 2, 12, 11, 1, 5, 3, 0, 15, 16, 10, 18 }));
        }
    }
}
