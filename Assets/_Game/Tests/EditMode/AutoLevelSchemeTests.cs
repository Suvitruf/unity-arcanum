using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the auto-level rule parser against the engine's tokenizer
    /// (<c>auto_level_process_rule</c>, level.c 0x4A7340), quirks included.</summary>
    public class AutoLevelSchemeTests
    {
        // Shipped rules/gamelevel.mes lines (the scheme name between the two brace groups is free text).
        private const string GameLevel =
            "{70}-Standard NPC Scheme\t{melee 4, dodge 4, heal 4, maxhps 50, maxfatigue 50}\t// default level scheme\n" +
            "{91}Virgil\t\t\t{necro_good 1, Heal 4, MaxHPS 36, Dodge 4, Melee 4, Picklock 4}\n";

        [Test]
        public void SchemeNumbersSelectTheFile()
        {
            var schemes = new AutoLevelSchemes(MesReader.Read(GameLevel), MesReader.Read("{1}{in 20, st 20}"));
            Assert.AreEqual("in 20, st 20", schemes.RuleText(1));
            Assert.IsNotNull(schemes.Rule(AutoLevelSchemes.StandardNpcScheme));
            Assert.IsNull(schemes.Rule(0), "scheme 0 means no scheme");
            Assert.IsNull(schemes.Rule(49), "an unlisted user scheme");
            Assert.IsNull(schemes.Rule(200), "out of range");
            Assert.IsNull(schemes.Rule(-1));
        }

        [Test]
        public void TokensAreCaseInsensitiveAndKeepTheirOrder()
        {
            AutoLevelRule rule = new AutoLevelSchemes(MesReader.Read(GameLevel)).Rule(91);
            Assert.IsFalse(rule.StopsAtUnknownToken);
            Assert.AreEqual(6, rule.Entries.Count);
            AssertEntry(rule, 0, AutoLevelKind.College, 12, 1);  // necro_good
            AssertEntry(rule, 1, AutoLevelKind.BasicSkill, 10, 4); // heal
            AssertEntry(rule, 2, AutoLevelKind.Misc, 0, 36);     // maxhps
            AssertEntry(rule, 3, AutoLevelKind.BasicSkill, 1, 4);  // dodge
            AssertEntry(rule, 4, AutoLevelKind.BasicSkill, 2, 4);  // melee
            AssertEntry(rule, 5, AutoLevelKind.TechSkill, 2, 4);  // picklock
        }

        [Test]
        public void EveryTokenGroupIsRecognised()
        {
            AutoLevelRule rule = AutoLevelSchemes.Parse("st 9, ch 10, persuasion 8, armtrap 4, temporal 2, therapeutics 3, maxfatigue 60");
            Assert.IsFalse(rule.StopsAtUnknownToken);
            AssertEntry(rule, 0, AutoLevelKind.Stat, 0, 9);
            AssertEntry(rule, 1, AutoLevelKind.Stat, 7, 10);
            AssertEntry(rule, 2, AutoLevelKind.BasicSkill, 11, 8);
            AssertEntry(rule, 3, AutoLevelKind.TechSkill, 3, 4);
            AssertEntry(rule, 4, AutoLevelKind.College, 15, 2);
            AssertEntry(rule, 5, AutoLevelKind.Tech, 7, 3);
            AssertEntry(rule, 6, AutoLevelKind.Misc, 1, 60);
        }

        [Test]
        public void MissingCommaSwallowsTheNextEntry()
        {
            // Shipped scheme 76: the value runs to the next comma and atoi stops at the first non-digit.
            AutoLevelRule rule = AutoLevelSchemes.Parse("dx 20 pickpocket 20, melee 4");
            Assert.AreEqual(2, rule.Entries.Count);
            AssertEntry(rule, 0, AutoLevelKind.Stat, 1, 20);
            AssertEntry(rule, 1, AutoLevelKind.BasicSkill, 2, 4);
        }

        [Test]
        public void MissingSpaceAfterCommaAndTrailingCommaAreFine()
        {
            AutoLevelRule rule = AutoLevelSchemes.Parse("melee 4,force 2, st  14,");
            Assert.IsFalse(rule.StopsAtUnknownToken);
            Assert.AreEqual(3, rule.Entries.Count);
            AssertEntry(rule, 1, AutoLevelKind.College, 6, 2);
            AssertEntry(rule, 2, AutoLevelKind.Stat, 0, 14);
        }

        [Test]
        public void UnknownTokenStopsTheRule()
        {
            AutoLevelRule rule = AutoLevelSchemes.Parse("melee 4, swimming 3, dodge 4");
            Assert.IsTrue(rule.StopsAtUnknownToken);
            Assert.AreEqual(1, rule.Entries.Count, "entries before the unknown token are still processed");
        }

        private static void AssertEntry(AutoLevelRule rule, int at, AutoLevelKind kind, int index, int target)
        {
            Assert.AreEqual(kind, rule.Entries[at].Kind, $"entry {at} kind");
            Assert.AreEqual(index, rule.Entries[at].Index, $"entry {at} index");
            Assert.AreEqual(target, rule.Entries[at].Target, $"entry {at} target");
        }
    }
}
