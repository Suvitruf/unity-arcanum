using System.Collections.Generic;
using System.IO;
using Arcanum.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The parts of the Android data access that are plain logic: which storage volumes the
    /// folder browser offers, what the manifest gets, and how a folder is judged before it is chosen.</summary>
    public sealed class AndroidStorageTests
    {
        private const string UnityManifest =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\" xmlns:tools=\"http://schemas.android.com/tools\">\n" +
            "  <uses-permission android:name=\"android.permission.INTERNET\" />\n" +
            "  <application android:extractNativeLibs=\"true\">\n" +
            "    <activity android:name=\"com.unity3d.player.UnityPlayerGameActivity\" />\n" +
            "  </application>\n" +
            "</manifest>\n";

        [Test]
        public void TheSharedStorageComesFirstThenEveryCard()
        {
            IReadOnlyList<string> volumes = AndroidStorage.Volumes("/storage/emulated/0", new[]
            {
                "/storage/emulated/0/Android/data/com.example.game/cache",
                "/storage/1A2B-3C4D/Android/data/com.example.game/cache",
                null, // a card that is not mounted now
                "/storage/0123-4567/Android/data/com.example.game/cache",
            });
            Assert.That(volumes, Is.EqualTo(new[] { "/storage/emulated/0", "/storage/1A2B-3C4D", "/storage/0123-4567" }));
        }

        [Test]
        public void ADeviceWithoutCardsOffersItsSharedStorage()
        {
            Assert.That(AndroidStorage.Volumes("/storage/emulated/0", new string[0]), Is.EqualTo(new[] { "/storage/emulated/0" }));
            Assert.That(AndroidStorage.Volumes("/storage/emulated/0", new[] { "/storage/emulated/0/Android/data/com.example.game/cache" }),
                Is.EqualTo(new[] { "/storage/emulated/0" }));
            Assert.That(AndroidStorage.Volumes(null, new[] { "somewhere/else" }), Is.Empty, "not an app folder of a volume");
        }

        [Test]
        public void TheManifestGetsBothPermissionsAndTheLegacyFlag()
        {
            string patched = AndroidManifestPatch.AddStorageAccess(UnityManifest);
            Assert.That(patched, Does.Contain("<uses-permission android:name=\"android.permission.MANAGE_EXTERNAL_STORAGE\" />"));
            Assert.That(patched, Does.Contain("android.permission.READ_EXTERNAL_STORAGE\" android:maxSdkVersion=\"32\""));
            Assert.That(patched, Does.Contain("<application android:requestLegacyExternalStorage=\"true\" android:extractNativeLibs=\"true\">"));
            Assert.That(patched.IndexOf("MANAGE_EXTERNAL_STORAGE"), Is.LessThan(patched.IndexOf("<application")), "permissions sit outside the application");
            Assert.That(patched, Does.Contain("android.permission.INTERNET"), "what was there stays");
            Assert.DoesNotThrow(() => System.Xml.Linq.XDocument.Parse(patched), "still well-formed");
        }

        [Test]
        public void PatchingTwiceChangesNothingMore()
        {
            string once = AndroidManifestPatch.AddStorageAccess(UnityManifest);
            Assert.That(AndroidManifestPatch.AddStorageAccess(once), Is.EqualTo(once));
            Assert.That(AndroidManifestPatch.AddStorageAccess("<manifest />"), Is.EqualTo("<manifest />"), "nothing to attach to");
        }

        [Test]
        public void AFolderIsJudgedByTheArchivesItHolds()
        {
            string root = Path.Combine(Path.GetTempPath(), "arcanum-folder-test-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                string install = Path.Combine(root, "Arcanum");
                Directory.CreateDirectory(Path.Combine(install, "modules"));
                File.WriteAllBytes(Path.Combine(install, "arcanum1.dat"), new byte[1]);
                File.WriteAllBytes(Path.Combine(install, "arcanum2.dat"), new byte[1]);
                File.WriteAllBytes(Path.Combine(install, "modules", "Arcanum.dat"), new byte[1]);
                Assert.That(GameDataManifest.CountIn(install), Is.EqualTo(3), "the install itself");
                Assert.That(GameDataManifest.CountIn(root), Is.EqualTo(3), "or the folder that holds it");
                Assert.That(GameDataManifest.CountIn(Path.Combine(install, "modules")), Is.EqualTo(1), "a flat Arcanum.dat is the module archive");
                Assert.That(GameDataManifest.CountIn(Path.Combine(root, "nowhere")), Is.EqualTo(0));
                Assert.That(GameDataManifest.CountIn(""), Is.EqualTo(0));
                File.WriteAllBytes(Path.Combine(install, "modules", "Arcanum.PATCH0"), new byte[1]);
                Assert.That(GameDataManifest.CountIn(root), Is.EqualTo(4), "the patch of the module counts");
                Assert.That(GameDataManifest.Count, Is.EqualTo(6));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
