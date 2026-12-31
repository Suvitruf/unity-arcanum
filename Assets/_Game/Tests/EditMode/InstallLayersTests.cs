using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>An installation and a mod laid out like one, as the original searches them.</summary>
    public class InstallLayersTests
    {
        private string _folder;
        private readonly List<string> _told = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "arcanum-layers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _told.Clear();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        private void Tell(string path, Exception error) => _told.Add(Path.GetFileName(path));

        private string Put(string place, byte[] bytes)
        {
            string path = Path.Combine(_folder, place);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private string PutText(string place, string text) => Put(place, Encoding.ASCII.GetBytes(text));

        private string PutArchive(string place, params string[] files)
            => Put(place, DatVirtualFileSystemTests.PlainArchive(files.Select(file => (file, Path.GetFileName(place))).ToArray()));

        private static string Text(DatVirtualFileSystem vfs, string path) => Encoding.ASCII.GetString(vfs.ReadAllBytes(path));

        [Test]
        public void AnInstallationIsSearchedAsTheOriginalDoes()
        {
            string[] files = { "a", "b", "c", "d", "e", "f", "g", "h" };
            PutText("game/Modules/Arcanum/A", "module folder");
            PutArchive("game/Modules/arcanum.patch1", files.Take(2).ToArray());
            PutArchive("game/Modules/Arcanum.PATCH0", files.Take(3).ToArray());
            PutArchive("game/Modules/Arcanum.dat", files.Take(4).ToArray());
            PutArchive("game/Modules/Vormantown.dat", "another module");
            foreach (string file in files.Take(5)) PutText("game/Data/" + file, "data");
            PutArchive("game/ArcanumXAmbient.dat", files.Take(6).ToArray());
            PutArchive("game/Arcanum4.dat", files.Take(7).ToArray());
            PutArchive("game/TIG.dat", files);
            PutArchive("game/another.dat", "not of the game");

            using var vfs = new DatVirtualFileSystem();
            InstallLayers.Mount(vfs, Path.Combine(_folder, "game"), "Arcanum", Tell);
            CollectionAssert.AreEqual(new[] { "module folder", "arcanum.patch1", "Arcanum.PATCH0", "Arcanum.dat", "data", "ArcanumXAmbient.dat", "Arcanum4.dat", "TIG.dat" },
                files.Select(file => Text(vfs, file)));
            CollectionAssert.AreEqual(new[] { "Arcanum", "arcanum.patch1", "Arcanum.PATCH0", "Arcanum.dat", "Data", "ArcanumXAmbient.dat", "Arcanum4.dat", "TIG.dat" },
                vfs.Parts.Select(part => part.Name));
            Assert.IsEmpty(_told);
        }

        [Test]
        public void AModCoversAllOfTheGameUnderIt()
        {
            PutArchive("mod/Arcanum8.dat", "rules", "art");
            PutArchive("mod/Modules/Arcanum.PATCH8", "rules");
            PutText("mod/data/sound/music/Song.MP3", "song of the mod");
            PutArchive("game/modules/Arcanum.dat", "rules", "art", "map");
            PutArchive("game/arcanum1.dat", "art", "text", "sound/music/song.mp3");

            using var vfs = new DatVirtualFileSystem();
            foreach (string root in new[] { "mod", "game" }) InstallLayers.Mount(vfs, Path.Combine(_folder, root), "Arcanum", Tell);
            CollectionAssert.AreEqual(new[] { "Arcanum.PATCH8", "Arcanum8.dat", "Arcanum.dat", "arcanum1.dat", "song of the mod" },
                new[] { "rules", "art", "map", "text", "sound/music/song.mp3" }.Select(file => Text(vfs, file)));
            StringAssert.EndsWith("Song.MP3", vfs.FileOnDisk(@"Sound\Music\SONG.mp3"));
            Assert.IsNull(vfs.FileOnDisk("text"), "it lies in an archive");
        }

        [Test]
        public void ADamagedArchiveIsToldAndLeftOut()
        {
            PutArchive("game/arcanum1.dat", "a");
            PutText("game/arcanum5.dat", "no archive");
            PutText("game/modules/Arcanum.PATCH3", "");
            PutArchive("game/modules/Arcanum.dat", "b");

            using var vfs = new DatVirtualFileSystem();
            InstallLayers.Mount(vfs, Path.Combine(_folder, "game"), "Arcanum", Tell);
            CollectionAssert.AreEquivalent(new[] { "arcanum5.dat", "Arcanum.PATCH3" }, _told);
            Assert.AreEqual(("arcanum1.dat", "Arcanum.dat"), (Text(vfs, "a"), Text(vfs, "b")));
        }

        [Test]
        public void AnUploadIsFoundByItsPlace()
        {
            string module = PutArchive("uploads/Arcanum.dat", "a"), rules = PutArchive("elsewhere/upload7", "a", "b");
            using var vfs = new DatVirtualFileSystem();
            InstallLayers.Mount(vfs, Path.Combine(_folder, "uploads"), "Arcanum", Tell,
                name => name == "modules/Arcanum.dat" ? module : name == "arcanum2.dat" ? rules : null, new[] { "arcanum2.dat", "arcanum3.dat" });
            Assert.AreEqual(("Arcanum.dat", "upload7", 2), (Text(vfs, "a"), Text(vfs, "b"), vfs.Mounts.Count), "the module lies beside the archives and is mounted once");
        }

        [Test]
        public void TheModulesAreListedAsTheOriginalDoes()
        {
            PutArchive("game/Modules/Arcanum.dat", "a");
            PutText("game/Modules/Arcanum/maps/a.mes", "");
            PutArchive("game/Modules/Arcanum.PATCH0", "a");
            PutArchive("game/Modules/Vormantown.dat", "a");
            PutText("game/Modules/Unpacked/maps/start/a.mob", "");
            PutText("game/Modules/Notes/readme.txt", "");
            PutArchive("alone/Tombeau.dat", "a");
            PutArchive("alone/arcanum5.dat", "a");
            PutText("alone/readme.txt", "");
            CollectionAssert.AreEqual(new[] { "Arcanum", "Unpacked", "Vormantown" }, InstallLayers.ModulesOf(Path.Combine(_folder, "game")));
            CollectionAssert.AreEqual(new[] { "Tombeau" }, InstallLayers.ModulesOf(Path.Combine(_folder, "alone")));
            Assert.IsEmpty(InstallLayers.ModulesOf(Path.Combine(_folder, "nowhere")));
        }

        [Test]
        public void AnotherModuleIsMountedWithoutTheFirst()
        {
            PutArchive("game/modules/Arcanum.dat", "a", "b");
            PutArchive("game/modules/Arcanum.PATCH0", "a");
            PutArchive("game/modules/Vormantown.dat", "a");
            PutArchive("game/arcanum1.dat", "a", "c");
            PutArchive("mod/Tombeau.dat", "a");
            string Mounted(string module)
            {
                using var vfs = new DatVirtualFileSystem();
                InstallLayers.MountMod(vfs, Path.Combine(_folder, "mod"), module, Tell);
                InstallLayers.Mount(vfs, Path.Combine(_folder, "game"), module, Tell);
                return string.Join(" ", vfs.Parts.Select(part => part.Name));
            }
            Assert.AreEqual("Vormantown.dat arcanum1.dat", Mounted("Vormantown"));
            Assert.AreEqual("Tombeau.dat arcanum1.dat", Mounted("Tombeau"));
            Assert.AreEqual("Arcanum.PATCH0 Arcanum.dat arcanum1.dat", Mounted("Arcanum"));
        }

        [Test]
        public void OneNumberIsOneThingWhateverItsNameSays()
        {
            PutText("game/data/proto/006103 - Weapon.pro", "");
            PutText("game/data/proto/readme.txt", "");
            PutArchive("mod/arcanum5.dat", "proto/006103 - Oruzhie.pro", "scr/01234zebra.scr", "scr/01234ant.scr");
            PutArchive("game/arcanum1.dat", "scr/01234zzz.scr", "scr/01235own.scr");

            using var vfs = new DatVirtualFileSystem();
            foreach (string root in new[] { "mod", "game" }) InstallLayers.Mount(vfs, Path.Combine(_folder, root), "Arcanum", Tell);
            Dictionary<int, string> scripts = vfs.FilesByNumber("scr/", ".scr", ScriptDatabase.NumberOf);
            Assert.AreEqual((2, "scr/01234zebra.scr", "scr/01235own.scr"), (scripts.Count, scripts[1234], scripts[1235]));
            var protos = new ProtoLibrary(vfs, Tell);
            Assert.IsNull(protos.Get(6103));
            CollectionAssert.AreEqual(new[] { "006103 - oruzhie.pro" }, _told, "that of the mod is read, and it is no prototype");
        }
    }
}
