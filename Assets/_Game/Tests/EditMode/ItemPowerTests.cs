using Arcanum.Runtime.Combat;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the item.c magick/tech effectiveness math (<c>item_effective_power</c> /
    /// <c>item_effective_power_ratio</c> / <c>sub_461620</c>) ported by <see cref="ItemPower"/>.</summary>
    public class ItemPowerTests
    {
        [Test]
        public void EffectivePower_AveragesAndClamps()
        {
            // Magick item (+80): aptitude averages against complexity, clamped to [0, 80].
            Assert.That(ItemPower.EffectivePower(80, 40), Is.EqualTo(60));   // (80+40)/2
            Assert.That(ItemPower.EffectivePower(80, 100), Is.EqualTo(80));  // capped at complexity
            Assert.That(ItemPower.EffectivePower(80, -100), Is.EqualTo(0));  // tech-y owner gets nothing
            // Tech item (−80): mirrored on the negative side.
            Assert.That(ItemPower.EffectivePower(-80, -40), Is.EqualTo(-60));
            Assert.That(ItemPower.EffectivePower(-80, -100), Is.EqualTo(-80));
            Assert.That(ItemPower.EffectivePower(-80, 100), Is.EqualTo(0));
            // Non-critter owner (null aptitude) uses the full complexity.
            Assert.That(ItemPower.EffectivePower(80, null), Is.EqualTo(80));
        }

        [Test]
        public void EffectivePowerRatio_IsPercentOfComplexity()
        {
            Assert.That(ItemPower.EffectivePowerRatio(0, 50), Is.EqualTo(100));   // neutral item
            Assert.That(ItemPower.EffectivePowerRatio(80, 40), Is.EqualTo(75));   // 100·60/80
            Assert.That(ItemPower.EffectivePowerRatio(-80, -40), Is.EqualTo(75)); // negatives cancel
            Assert.That(ItemPower.EffectivePowerRatio(80, null), Is.EqualTo(100));
        }

        [Test]
        public void AdjustmentRatio_OpposingTargetResists()
        {
            // Magick item vs tech-y target (−60): full when the source is tech-y too, softened by a
            // magickal source's aptitude — sub_461620.
            Assert.That(ItemPower.AdjustmentRatio(50, -10, -60), Is.EqualTo(60));
            Assert.That(ItemPower.AdjustmentRatio(50, 40, -60), Is.EqualTo(36));  // 60·(100−40)/100
            Assert.That(ItemPower.AdjustmentRatio(50, 40, 60), Is.EqualTo(0));    // aligned target: no resist
            // Tech item vs magickal target — the mirror case.
            Assert.That(ItemPower.AdjustmentRatio(-50, 10, 60), Is.EqualTo(60));
            Assert.That(ItemPower.AdjustmentRatio(-50, -40, 60), Is.EqualTo(36)); // 60·(100−40)/100
            // Non-critter on either side → 0.
            Assert.That(ItemPower.AdjustmentRatio(50, null, -60), Is.EqualTo(0));
            Assert.That(ItemPower.AdjustmentRatio(50, 40, null), Is.EqualTo(0));
        }
    }
}
