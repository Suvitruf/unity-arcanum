using System;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The <c>qsort</c> of the C runtime the original game was built with (Visual C++ 6; retail
    /// 0x58A548). It is not stable, so the order it leaves equal elements in is part of the game's
    /// behaviour wherever the engine sorts and then takes the first match — the random-encounter charts
    /// (<c>wmap_rnd_encounter_chart_sort</c>) do exactly that with circles of equal radius.
    /// <para>The routine: eight elements or fewer are sorted by repeatedly swapping the largest to the
    /// end; a longer run swaps its middle element to the front as the pivot, partitions round it, and
    /// goes on with the smaller part first, keeping the larger one on a stack.</para>
    /// </summary>
    public static class Vc6Sort
    {
        private const int Cutoff = 8;

        public static void Sort<T>(T[] items, Comparison<T> compare)
        {
            if (items == null || items.Length < 2) return;
            var loStack = new int[30];
            var hiStack = new int[30];
            int depth = 0;
            int lo = 0, hi = items.Length - 1;

            while (true)
            {
                int size = hi - lo + 1;
                if (size <= Cutoff)
                {
                    ShortSort(items, lo, hi, compare);
                }
                else
                {
                    Swap(items, lo + size / 2, lo);
                    int loGuy = lo, hiGuy = hi + 1;
                    while (true)
                    {
                        do loGuy++;
                        while (loGuy <= hi && compare(items[loGuy], items[lo]) <= 0);
                        do hiGuy--;
                        while (hiGuy > lo && compare(items[hiGuy], items[lo]) >= 0);
                        if (hiGuy < loGuy) break;
                        Swap(items, loGuy, hiGuy);
                    }
                    Swap(items, lo, hiGuy);

                    // The runtime compares byte distances, `higuy - 1 - lo >= hi - loguy`: with elements
                    // wider than a byte that is "the left part is strictly the longer one".
                    if (hiGuy - lo > hi - loGuy)
                    {
                        if (lo + 1 < hiGuy)
                        {
                            loStack[depth] = lo;
                            hiStack[depth] = hiGuy - 1;
                            depth++;
                        }
                        if (loGuy < hi)
                        {
                            lo = loGuy;
                            continue;
                        }
                    }
                    else
                    {
                        if (loGuy < hi)
                        {
                            loStack[depth] = loGuy;
                            hiStack[depth] = hi;
                            depth++;
                        }
                        if (lo + 1 < hiGuy)
                        {
                            hi = hiGuy - 1;
                            continue;
                        }
                    }
                }

                if (--depth < 0) return;
                lo = loStack[depth];
                hi = hiStack[depth];
            }
        }

        private static void ShortSort<T>(T[] items, int lo, int hi, Comparison<T> compare)
        {
            while (hi > lo)
            {
                int max = lo;
                for (int p = lo + 1; p <= hi; p++)
                    if (compare(items[p], items[max]) > 0)
                        max = p;
                Swap(items, max, hi);
                hi--;
            }
        }

        private static void Swap<T>(T[] items, int a, int b)
        {
            if (a == b) return;
            (items[a], items[b]) = (items[b], items[a]);
        }
    }
}
