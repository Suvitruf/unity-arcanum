using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Monster generators (monstergen.c 0x4BA500-0x4BAB30): the packed orders of a generator,
    /// the state its id shares, and when it makes how many.</summary>
    public sealed class MonsterGeneratorTests
    {
        [Test]
        public void TheOrdersAreUnpackedAsTheShippedGeneratorsHaveThem()
        {
            // The bunnies of the shipped game: day, night, unseen, no total; four at once; id 1.
            GeneratorInfo bunnies = GeneratorInfo.Unpack(unchecked((int)0xB8090080));
            Assert.AreEqual((0, 1, 4, 1, 0x17), (bunnies.Made, bunnies.MaxTotal, bunnies.MaxConcurrent, bunnies.Id, bunnies.Flags));

            // The void lizards: day and night, four at once, forty in all, id 9.
            GeneratorInfo lizards = GeneratorInfo.Unpack(0x18491400);
            Assert.AreEqual((0, 40, 4, 9, 0x03), (lizards.Made, lizards.MaxTotal, lizards.MaxConcurrent, lizards.Id, lizards.Flags));

            lizards.Made = 7;
            Assert.AreEqual(0x18491407, lizards.Pack());
            Assert.AreEqual(unchecked((int)0xB8090080), bunnies.Pack());
        }

        [Test]
        public void TheIntervalComesFromTheNpcFlags()
        {
            Assert.AreEqual(60000, MonsterGenerators.IntervalMs(0x00483000));      // rate 2: a minute
            Assert.AreEqual(86400000, MonsterGenerators.IntervalMs(0x00880146));   // rate 4: a day
            Assert.AreEqual(1000, MonsterGenerators.IntervalMs(0x00081102));       // rate 0: a second
            Assert.AreEqual(7 * 86400000L, MonsterGenerators.IntervalMs(0x00AA0000)); // rate 5: a week
            Assert.IsTrue(MonsterGenerators.IsGenerator(0x00483000));
            Assert.IsFalse(MonsterGenerators.IsGenerator(0x00103000));
        }

        [Test]
        public void AGeneratorMakesOneAtATimeUpToItsCountAndItsTotal()
        {
            var state = new MonsterGenerators();
            GeneratorInfo lizards = GeneratorInfo.Unpack(0x18491400);
            Assert.AreEqual(1, state.HowMany(lizards, isDay: true, isOnScreen: true), "seen or not: it has no such rule");

            state.SetAlive(9, 4);
            Assert.AreEqual(0, state.HowMany(lizards, true, false), "all four are alive");
            state.SetAlive(9, 3);
            lizards.Made = 40;
            Assert.AreEqual(0, state.HowMany(lizards, true, false), "it has made all it ever may");
            lizards.Made = 39;
            Assert.AreEqual(1, state.HowMany(lizards, true, false));
        }

        [Test]
        public void TheHourTheViewAndTheSwitchHoldItBack()
        {
            var state = new MonsterGenerators();
            GeneratorInfo thieves = GeneratorInfo.Unpack(unchecked((int)0xB0208080)); // night, unseen, no total; two at once; id 4
            Assert.AreEqual(0, state.HowMany(thieves, isDay: true, isOnScreen: false), "they come by night");
            Assert.AreEqual(0, state.HowMany(thieves, isDay: false, isOnScreen: true), "and not while watched");
            Assert.AreEqual(1, state.HowMany(thieves, isDay: false, isOnScreen: false));

            state.Toggle(4);
            Assert.IsTrue(state.IsDisabled(4));
            Assert.AreEqual(0, state.HowMany(thieves, false, false), "a script switched the id off");
            state.Toggle(4);
            Assert.AreEqual(1, state.HowMany(thieves, false, false));
        }

        [Test]
        public void OnlyOneGeneratorFillsUpAtOnce()
        {
            var state = new MonsterGenerators();
            GeneratorInfo guards = GeneratorInfo.Unpack(unchecked((int)0xF8688080)); // all flags; two at once; id 13
            Assert.AreEqual(2, state.HowMany(guards, true, false));
            state.SetAlive(13, 1);
            Assert.AreEqual(1, state.HowMany(guards, true, false));
        }

        [Test]
        public void TheCountIsSharedByIdSavedAndNeverWraps()
        {
            var state = new MonsterGenerators();
            state.SetAlive(1, 3);
            state.Toggle(1);
            state.SetAlive(1, state.Alive(1) - 1);
            Assert.AreEqual(2, state.Alive(1));
            Assert.IsTrue(state.IsDisabled(1), "the count and the switch live in one byte and do not disturb each other");

            state.SetAlive(2, state.Alive(2) - 1); // a death too many
            Assert.AreEqual(0, state.Alive(2));
            state.SetAlive(2, 32);                 // more than five bits hold
            Assert.AreEqual(0, state.Alive(2));

            var loaded = new MonsterGenerators();
            loaded.Load(state.Save());
            Assert.AreEqual(2, loaded.Alive(1));
            Assert.IsTrue(loaded.IsDisabled(1));
            loaded.Load(null);
            Assert.AreEqual(0, loaded.Alive(1));
        }
    }
}
