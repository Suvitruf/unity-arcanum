using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// The <c>qsort</c> the retail executable is linked with (0x58A548, the Visual C++ 6 runtime). It is
    /// not a stable sort, and the journal sorts by time alone, so the order of entries with one and the
    /// same time is whatever this routine leaves — it can only be reproduced by running the same steps
    /// on the same input order: no extra key in a comparison gives it.
    /// Up to eight elements it is a selection sort that moves the greatest to the end (0x58A69C); above
    /// that, a quicksort around the middle element with an explicit stack.
    /// </summary>
    public static class RetailSort
    {
        private const int Cutoff = 8;

        public static void Sort<T>(IList<T> items, Comparison<T> compare)
        {
            if (items == null || items.Count < 2) return;
            var pending = new Stack<(int Lo, int Hi)>();
            int lo = 0, hi = items.Count - 1;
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
                    // The larger part waits on the stack, the smaller one is sorted next.
                    if (hiGuy - 1 - lo >= hi - loGuy)
                    {
                        if (lo + 1 < hiGuy) pending.Push((lo, hiGuy - 1));
                        if (loGuy < hi)
                        {
                            lo = loGuy;
                            continue;
                        }
                    }
                    else
                    {
                        if (loGuy < hi) pending.Push((loGuy, hi));
                        if (lo + 1 < hiGuy)
                        {
                            hi = hiGuy - 1;
                            continue;
                        }
                    }
                }

                if (pending.Count == 0) return;
                (lo, hi) = pending.Pop();
            }
        }

        // The greatest moves only on a strictly greater element (0x58A6C7), so of equal ones the first
        // is the one sent to the end.
        private static void ShortSort<T>(IList<T> items, int lo, int hi, Comparison<T> compare)
        {
            while (hi > lo)
            {
                int max = lo;
                for (int p = lo + 1; p <= hi; p++)
                {
                    if (compare(items[p], items[max]) > 0) max = p;
                }

                Swap(items, max, hi);
                hi--;
            }
        }

        private static void Swap<T>(IList<T> items, int a, int b)
        {
            if (a == b) return;
            T held = items[a];
            items[a] = items[b];
            items[b] = held;
        }
    }
}
