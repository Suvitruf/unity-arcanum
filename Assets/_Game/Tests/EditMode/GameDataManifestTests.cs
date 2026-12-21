using System.IO;
using Arcanum.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The data gate asks more of an archive than being there (documentation_unity/test-scenes.md): a file the
    /// system shows but will not hand over — Android without the file-access permission — must not
    /// let the player into the game.</summary>
    public sealed class GameDataManifestTests
    {
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _path = Path.Combine(Path.GetTempPath(), "arcanum-manifest-test-" + Path.GetRandomFileName());
            File.WriteAllBytes(_path, new byte[] { 1, 2, 3 });
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_path)) File.Delete(_path);
        }

        [Test]
        public void AFileThatOpensCanBeRead() => Assert.That(GameDataManifest.CanRead(_path), Is.True);

        [Test]
        public void NoPathAndNoFileCannot()
        {
            Assert.That(GameDataManifest.CanRead(null), Is.False);
            Assert.That(GameDataManifest.CanRead(""), Is.False);
            Assert.That(GameDataManifest.CanRead(_path + ".missing"), Is.False);
        }

        [Test]
        public void AFileThatIsThereButWillNotOpenCannot()
        {
            // Held by someone who shares it with nobody: it exists, and opening it is refused.
            using (new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(File.Exists(_path), Is.True);
                Assert.That(GameDataManifest.CanRead(_path), Is.False);
            }
            Assert.That(GameDataManifest.CanRead(_path), Is.True, "and can again once it is let go");
        }

        [Test]
        public void ReadingDoesNotKeepTheFile()
        {
            Assert.That(GameDataManifest.CanRead(_path), Is.True);
            Assert.DoesNotThrow(() => File.Delete(_path));
        }
    }
}
