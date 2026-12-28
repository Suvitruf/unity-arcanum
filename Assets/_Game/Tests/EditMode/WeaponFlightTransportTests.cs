using System.Collections.Generic;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WeaponFlightTransportTests
    {
        [Test]
        public void TheFlightEndsOnceAndTheNextLeaseHasItsOwn()
        {
            SpellVfx missile = SpellVfx.Create();
            var samples = new List<int>();
            int arrivals = 0;
            try
            {
                missile.PlayMissile(null, null, 2, (_, reached) => { samples.Add(reached); return reached >= 6; }, () => arrivals++);
                foreach (float seconds in new[] { 0.01f, 0.02f, 0.01f }) missile.Advance(seconds); // 35 ms from group to group
                CollectionAssert.AreEqual(new[] { 0, 2, 2, 4 }, samples);
                Assert.AreEqual(0, arrivals);
                missile.Advance(0.04f);
                missile.Advance(1f);
                CollectionAssert.AreEqual(new[] { 0, 2, 2, 4, 6 }, samples);
                Assert.AreEqual(1, arrivals);
                missile.Recycle();

                int next = 0;
                missile.PlayMissile(null, null, 0, (_, reached) => { next = reached; return true; }, () => arrivals++);
                missile.Advance(0.01f);
                Assert.AreEqual(4, next);
                Assert.AreEqual(2, arrivals);
                Assert.AreEqual(5, samples.Count);
            }
            finally { Object.DestroyImmediate(missile.gameObject); }
        }
    }
}
