using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The retail runtime's <c>qsort</c> (0x58A548). The journal sorts by time alone, so what
    /// matters is where it leaves elements that compare as equal.</summary>
    public sealed class RetailSortTests
    {
        // Each element is a time and a letter in input order; the comparison sees the time only.
        private static string Sorted(params int[] times)
        {
            var items = new List<(int Time, char Name)>();
            for (int i = 0; i < times.Length; i++) items.Add((times[i], (char)('A' + i)));
            RetailSort.Sort(items, (a, b) => a.Time.CompareTo(b.Time));
            return string.Concat(items.ConvertAll(item => item.Name));
        }

        [TestCase("BA", 5, 5)]
        [TestCase("BCA", 5, 5, 5)]
        [TestCase("BCDA", 5, 5, 5, 5)]
        [TestCase("CAB", 3, 7, 3)]
        [TestCase("ACB", 1, 5, 5)]
        [TestCase("BAC", 5, 5, 9)]
        [TestCase("EBCDAFGHI", 5, 5, 5, 5, 5, 5, 5, 5, 5)] // above eight: only the middle goes to the front
        public void EqualElementsEndWhereTheRetailRoutineLeavesThem(string expected, params int[] times)
        {
            Assert.That(Sorted(times), Is.EqualTo(expected));
        }

        [Test]
        public void TheResultIsAlwaysInOrder()
        {
            var random = new Random(1074);
            for (int round = 0; round < 500; round++)
            {
                var items = new List<int>();
                int count = random.Next(0, 60);
                for (int i = 0; i < count; i++) items.Add(random.Next(0, 9));
                var expected = new List<int>(items);
                expected.Sort();
                RetailSort.Sort(items, (a, b) => a.CompareTo(b));
                Assert.That(items, Is.EqualTo(expected));
            }
        }

        [Test]
        public void NothingAndOneElementAreLeftAlone()
        {
            RetailSort.Sort<int>(null, (a, b) => 0);
            var one = new List<int> { 4 };
            RetailSort.Sort(one, (a, b) => throw new InvalidOperationException("nothing to compare"));
            Assert.That(one, Is.EqualTo(new[] { 4 }));
        }
    }
}
