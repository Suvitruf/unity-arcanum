using Arcanum.Runtime.Combat;
using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The lights of the turn-based bar (ui/combat_ui.c <c>sub_56F430</c>,
    /// <c>combat_ui_refresh</c>) and the art the pointer wears (ui/intgame.c
    /// <c>intgame_refresh_cursor</c>).</summary>
    public class PointerAndActionPointBarTests
    {
        private static string Lights(int available, int required)
        {
            ActionPointLights.Split(available, required, out int green, out int orange, out int red);
            return $"{green}/{orange}/{red}";
        }

        [Test]
        public void TheBarSplitsThePoolIntoWhatIsLeftWhatIsAskedAndWhatIsMissing()
        {
            Assert.AreEqual("8/0/0", Lights(8, 0), "nothing asked: the pool in green");
            Assert.AreEqual("5/3/0", Lights(8, 3), "green for what would be left, orange for the cost");
            Assert.AreEqual("0/8/0", Lights(8, 8));
            Assert.AreEqual("0/8/4", Lights(8, 12), "a cost over the pool: the pool in orange, the shortfall in red");
            Assert.AreEqual("0/0/0", Lights(0, 6), "an empty pool leaves the bar dark, whatever was asked");
        }

        [Test]
        public void TheBarHoldsTwentyLights()
        {
            Assert.AreEqual("0/8/12", Lights(8, 40), "the red stops at the end of the bar");
            Assert.AreEqual("20/0/0", Lights(26, 4), "twenty points to spare show no cost at all");
            Assert.AreEqual("19/1/0", Lights(23, 4), "the orange is cut to what room the green leaves");
            Assert.AreEqual("0/20/0", Lights(22, 22));
            Assert.AreEqual("0/20/0", Lights(22, 30), "no room is left for the red");
        }

        [Test]
        public void ThreeLightsRunAlongTheBarOnAnotherTurn()
        {
            ActionPointLights.Sweep(0, out int a, out int b, out int c);
            Assert.AreEqual((0, 13, 7), (a, b, c));
            ActionPointLights.Sweep(7, out a, out b, out c);
            Assert.AreEqual((7, 0, 14), (a, b, c));
            ActionPointLights.Sweep(19, out a, out b, out c);
            Assert.AreEqual((19, 12, 6), (a, b, c));
        }

        [TestCase(HitLocation.Head, 818)]
        [TestCase(HitLocation.Arm, 820)]
        [TestCase(HitLocation.Leg, 819)]
        public void ACalledShotShowsItsBodyPartOnlyInCombat(HitLocation location, int art)
        {
            var state = new CursorArt.State { CalledShot = location };
            Assert.AreEqual(CursorArt.Arrow, CursorArt.Shown(state));
            state.IsCombatMode = true;
            state.MessageHalf = 1;
            Assert.AreEqual(art, CursorArt.Shown(state));
            state.IsAimingSpell = true;
            Assert.AreEqual(CursorArt.Spell, CursorArt.Shown(state));
        }

        [TestCase(800, 600, 1f, 1)]
        [TestCase(1920, 1080, 1f, 2)]
        [TestCase(3840, 2160, 1f, 4)]
        [TestCase(640, 400, 1f, 1)]
        [TestCase(3456, 2168, 2f, 2)] // a MacBook's screen, full, scaled and at half
        [TestCase(2624, 1640, 2624f / 1728f, 2)]
        [TestCase(1728, 1084, 1f, 2)]
        [TestCase(1600, 900, 2f, 1)] // a window there
        public void ThePointerIsAsLargeAsTheInterface(int width, int height, float pixelsPerUnit, int times)
            => Assert.AreEqual(times, CursorArt.Enlargement(width, height, pixelsPerUnit));

        [Test]
        public void ABlockedScrollIsHeldByTheSideOnTheEdge()
        {
            (int, int)[] held = { (12, 0), (24, 0), (24, 13), (24, 25), (12, 25), (0, 25), (0, 13), (0, 0) };
            for (int i = 0; i < 8; i++) Assert.AreEqual(held[i], CursorArt.BlockedHotSpot(i, 25, 26));
        }

        [Test]
        public void ThePointerTellsTheModeOfTheInterface()
        {
            Assert.AreEqual(CursorArt.Arrow, CursorArt.Shown(new CursorArt.State()));
            Assert.AreEqual(CursorArt.Combat, CursorArt.Shown(new CursorArt.State { IsCombatMode = true }));
            Assert.AreEqual(CursorArt.Arrow, CursorArt.Shown(new CursorArt.State { IsCombatMode = true, IsWindowMode = true }),
                "a window, a conversation, the map: the arrow");
            Assert.AreEqual(CursorArt.Spell, CursorArt.Shown(new CursorArt.State { IsCombatMode = true, IsAimingSpell = true }));
            Assert.AreEqual(CursorArt.Skill, CursorArt.Shown(new CursorArt.State { IsAimingSkill = true }));
            Assert.AreEqual(CursorArt.Spell, CursorArt.Shown(new CursorArt.State { IsAimingItem = true }),
                "an item is aimed with the spell pointer");
            Assert.AreEqual(CursorArt.TechItem, CursorArt.Shown(new CursorArt.State { IsAimingItem = true, IsAimedItemTech = true }));
            Assert.AreEqual(CursorArt.Skill, CursorArt.Shown(new CursorArt.State { IsAimingSkill = true, IsWindowMode = true }),
                "an aim begun over the inventory stays on top of it: Repair");
            Assert.AreEqual(CursorArt.Spell, CursorArt.Shown(new CursorArt.State { IsAimingSpell = true, IsWindowMode = true }));
        }

        [Test]
        public void TheMessageWindowsArrowsShowOverThePlainAndTheCombatPointerOnly()
        {
            Assert.AreEqual(CursorArt.MessageOlder, CursorArt.Shown(new CursorArt.State { MessageHalf = 1 }));
            Assert.AreEqual(CursorArt.MessageNewer, CursorArt.Shown(new CursorArt.State { MessageHalf = 2, IsCombatMode = true }));
            Assert.AreEqual(CursorArt.Spell, CursorArt.Shown(new CursorArt.State { MessageHalf = 1, IsAimingSpell = true }));
            Assert.AreEqual(CursorArt.Skill, CursorArt.Shown(new CursorArt.State { MessageHalf = 2, IsAimingSkill = true }));
            Assert.AreEqual(CursorArt.Combat, CursorArt.Shown(new CursorArt.State { MessageHalf = 1, IsCombatMode = true, IsCarryingItem = true }),
                "not while an item is carried");
        }
    }
}
