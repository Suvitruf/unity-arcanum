using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WeaponFlightTransportTests
    {
        [Test]
        public void InterceptionEndsOnceAndTheNextLeaseHasItsOwnCallbacks()
        {
            SpellVfx missile = SpellVfx.Create();
            int progressCalls = 0, arrivals = 0;
            try
            {
                missile.PlayProjectile(Vector3.zero, Vector3.right * 10, Color.white, null, 0,
                    () => arrivals++, 10, fraction => { progressCalls++; return fraction >= 0.3f; });
                missile.Advance(0.2f);
                Assert.AreEqual(0, arrivals);
                missile.Advance(0.2f);
                missile.Advance(1f);
                Assert.AreEqual(2, progressCalls);
                Assert.AreEqual(1, arrivals);
                missile.Recycle();
                missile.PlayProjectile(Vector3.zero, Vector3.right * 10, Color.white, null, 0, () => arrivals++, 10);
                missile.Advance(1f);
                Assert.AreEqual(2, arrivals);
                Assert.AreEqual(2, progressCalls);
            }
            finally { Object.DestroyImmediate(missile.gameObject); }
        }
    }
}
