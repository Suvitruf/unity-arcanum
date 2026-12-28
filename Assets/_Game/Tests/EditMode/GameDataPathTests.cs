using Arcanum.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class GameDataPathTests
    {
        private const string Home = "/Users/player";

        [TestCase("/Games/Arcanum", "/Games/Arcanum")]
        [TestCase("  /Games/Arcanum ", "/Games/Arcanum")]
        [TestCase("~/Games/Arcanum", "/Users/player/Games/Arcanum")]
        [TestCase("~", "/Users/player")]
        [TestCase("~other/Arcanum", "~other/Arcanum")]
        [TestCase(@"~/Library/Application\ Support/Arcanum\ \(GOG\)", "/Users/player/Library/Application Support/Arcanum (GOG)")]
        [TestCase("'/Games/My Arcanum'", "/Games/My Arcanum")]
        [TestCase("\"/Games/My Arcanum\"", "/Games/My Arcanum")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void APathIsTakenAsAMacWritesIt(string typed, string meant)
            => Assert.AreEqual(meant, GameDataProviders.CleanPath(typed, Home, true));

        [TestCase(@"C:\Games\Arcanum", @"C:\Games\Arcanum")]
        [TestCase("\"C:\\Program Files (x86)\\Arcanum\"", @"C:\Program Files (x86)\Arcanum")]
        [TestCase("\"C:\\Games", @"C:\Games")]
        [TestCase("~/Games", "~/Games")]
        public void AWindowsPathKeepsItsBackslashes(string typed, string meant)
            => Assert.AreEqual(meant, GameDataProviders.CleanPath(typed, Home, false));
    }
}
