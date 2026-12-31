using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arcanum.Formats.Database;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Mount precedence + the loose-file overlay of <see cref="DatVirtualFileSystem"/>: among archives the
    /// first-mounted wins; loose-file directories override the archives (the modding/patch overlay).
    /// </summary>
    public sealed class DatVirtualFileSystemTests
    {
        private string _tmp;

        [SetUp]
        public void SetUp()
        {
            _tmp = Path.Combine(Path.GetTempPath(), "arcvfs_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmp);
        }

        [TearDown]
        public void TearDown()
        {
            if (_tmp != null && Directory.Exists(_tmp)) Directory.Delete(_tmp, recursive: true);
        }

        [Test]
        public void FirstMountedArchiveWins()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("data/x.txt", "from-A")))));
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("data/x.txt", "from-B")))));
            Assert.That(Text(vfs.ReadAllBytes("data/x.txt")), Is.EqualTo("from-A"));
        }

        [Test]
        public void GameArchivesUseRetailPriorityEvenWhenRemapped()
        {
            using var vfs = new DatVirtualFileSystem();
            string[] names = { "arcanum2.dat", "tig.dat", "arcanum1.dat", "arcanum3.dat", "modules/Arcanum.dat", "Arcanum4.dat" };
            var paths = new Dictionary<string, string>();
            for (int i = 0; i < names.Length; i++)
            {
                string path = Path.Combine(_tmp, $"upload{i}.dat");
                paths.Add(names[i], path);
                File.WriteAllBytes(path, PlainArchive(("rules/spelllist.mes", names[i])));
            }

            Assert.AreEqual(6, vfs.MountGameArchives(names, name => paths[name]));
            CollectionAssert.AreEqual(new[] { 4, 5, 3, 0, 2, 1 }.Select(i => paths[names[i]]), vfs.Mounts.Select(a => a.FilePath));
            Assert.AreEqual(names[4], Text(vfs.ReadAllBytes("rules/spelllist.mes")));
            WriteLoose("rules/spelllist.mes", "mod");
            vfs.MountDirectory(_tmp);
            Assert.AreEqual("mod", Text(vfs.ReadAllBytes("rules/spelllist.mes")));

            using var baseGame = new DatVirtualFileSystem();
            baseGame.MountGameArchives(names, name => name == names[4] ? null : paths[name]);
            Assert.AreEqual(names[5], Text(baseGame.ReadAllBytes("rules/spelllist.mes")));
        }

        [Test]
        public void AModuleIsMountedUnderItsPatches()
        {
            string At(string name, params (string, string)[] files)
            {
                string path = Path.Combine(_tmp, name);
                File.WriteAllBytes(path, PlainArchive(files));
                return path;
            }
            string module = At("Arcanum.dat", ("a", "module"), ("b", "module"), ("c", "module"));
            At("arcanum.Patch0", ("a", "patch0"), ("b", "patch0"));
            At("Arcanum.PATCH10", ("c", "patch10")); // the engine looks for ten, 0 to 9
            At("Vormantown.PATCH1", ("c", "another module"));
            string elsewhere = At("upload", ("b", "patch3"));

            using var vfs = new DatVirtualFileSystem();
            vfs.MountModule(module, name => name == "modules/Arcanum.PATCH3" ? elsewhere : null);
            CollectionAssert.AreEqual(new[] { "patch0", "patch3", "module" }, new[] { "a", "b", "c" }.Select(file => Text(vfs.ReadAllBytes(file))));
        }

        [Test]
        public void LooseFileOverridesArchive()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("data/x.txt", "from-archive")))));
            WriteLoose("data/x.txt", "from-loose");
            vfs.MountDirectory(_tmp);

            Assert.That(vfs.Exists("data/x.txt"), Is.True);
            Assert.That(Text(vfs.ReadAllBytes("data/x.txt")), Is.EqualTo("from-loose"));
        }

        [Test]
        public void ArchivePresenceDoesNotHideLooseArtOrCacheMissingVariants()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.MountDirectory(_tmp);
            int version = vfs.MountVersion;
            const string tile = "art/tile/day.art";
            const string variant = "art/tile/dusk.art";
            Assert.IsFalse(vfs.Exists(tile));
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive((tile, "original")))));
            Assert.Greater(vfs.MountVersion, version);
            Assert.IsTrue(vfs.Exists(@"ART\Tile\DAY.ART"));
            WriteLoose(tile, "override");
            Assert.AreEqual("override", Text(vfs.ReadAllBytes(tile)));
            Assert.IsFalse(vfs.Exists(variant));
            File.Move(Path.Combine(_tmp, tile), Path.Combine(_tmp, variant));
            Assert.IsTrue(vfs.Exists(variant));
            Assert.AreEqual("original", Text(vfs.ReadAllBytes(tile)));
            File.Delete(Path.Combine(_tmp, variant));
            Assert.IsFalse(vfs.Exists(variant));
        }

        [Test]
        public void ReadsLooseOnlyFileNotInAnyArchive()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("data/x.txt", "x")))));
            WriteLoose("mods/new.txt", "loose-only");
            vfs.MountDirectory(_tmp);
            Assert.That(Text(vfs.ReadAllBytes("mods/new.txt")), Is.EqualTo("loose-only"));
        }

        [Test]
        public void LaterLooseRootWins()
        {
            using var vfs = new DatVirtualFileSystem();
            string a = Path.Combine(_tmp, "a"), b = Path.Combine(_tmp, "b");
            Directory.CreateDirectory(a);
            Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a, "f.txt"), "root-a");
            File.WriteAllText(Path.Combine(b, "f.txt"), "root-b");
            vfs.MountDirectory(a);
            vfs.MountDirectory(b);
            Assert.That(Text(vfs.ReadAllBytes("f.txt")), Is.EqualTo("root-b"));
        }

        [Test]
        public void EnumerateUnionsLooseAndArchiveDeduped()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(
                ("data/x.txt", "x"), ("data/y.txt", "y"), ("other/z.txt", "z")))));
            WriteLoose("data/x.txt", "override"); // same path as an archive entry
            WriteLoose("data/new.txt", "new");
            vfs.MountDirectory(_tmp);

            var under = new List<string>(vfs.EnumerateFiles("data"));
            Assert.That(under, Does.Contain("data/x.txt"));
            Assert.That(under, Does.Contain("data/y.txt"));
            Assert.That(under, Does.Contain("data/new.txt"));
            Assert.That(under, Does.Not.Contain("other/z.txt"));
            Assert.That(under.FindAll(p => p == "data/x.txt").Count, Is.EqualTo(1), "deduped across loose + archive");
        }

        [Test]
        public void PreloadIsBoundedAndKeepsOverlayAndCallerBuffersIndependent()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.MountDirectory(_tmp);
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("a.sec", "one"), ("b.sec", "two")))));
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("a.sec", "other")))));
            vfs.Preload(path => true, 3);
            Assert.AreEqual(3, vfs.ResidentBytes);
            Assert.AreEqual(1, vfs.ResidentFileCount);
            vfs.ReadAllBytes("a.sec")[0] = 0;
            Assert.AreEqual("one", Text(vfs.ReadAllBytes("a.sec")));
            Assert.AreEqual("two", Text(vfs.ReadAllBytes("b.sec")));
            WriteLoose("a.sec", "loose");
            Assert.AreEqual("loose", Text(vfs.ReadAllBytes("a.sec")));
            Assert.AreEqual(2, vfs.ResidentHits);
            File.Delete(Path.Combine(_tmp, "a.sec"));
            Assert.AreEqual("one", Text(vfs.ReadAllBytes("a.sec")));
            vfs.Preload(path => path == "a.sec", 128);
            Assert.AreEqual(3, vfs.ResidentBytes);
        }

        [Test]
        public void MissingPathThrows()
        {
            using var vfs = new DatVirtualFileSystem();
            vfs.Mount(DatArchive.Open(new MemoryStream(PlainArchive(("a.txt", "a")))));
            Assert.That(vfs.Exists("nope.txt"), Is.False);
            Assert.Throws<FileNotFoundException>(() => vfs.ReadAllBytes("nope.txt"));
        }

        // --- helpers ---

        private void WriteLoose(string virtualPath, string content)
        {
            string full = Path.Combine(_tmp, virtualPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, content);
        }

        private static string Text(byte[] bytes) => Encoding.ASCII.GetString(bytes);

        // Minimal stored-payload .dat archive (no compression) — enough to exercise the VFS layering.
        [Test]
        public void ThePartsAreToldFromTheTopWithWhatTellsThemApart()
        {
            byte[] plain = PlainArchive(("x.txt", "A"));
            string first = Path.Combine(_tmp, "one.dat"), second = Path.Combine(_tmp, "two.dat"), folder = Path.Combine(_tmp, "loose");
            File.WriteAllBytes(first, plain);
            File.WriteAllBytes(second, WithGuid(plain, 0xAB));
            Directory.CreateDirectory(folder);
            using var vfs = new DatVirtualFileSystem();
            vfs.MountFile(first);
            vfs.MountFile(second);
            vfs.MountDirectory(folder);
            Assert.That(vfs.Parts, Is.EqualTo(new[] { ("loose", null, null), ("one.dat", $"{plain.Length}", null), ("two.dat", string.Concat(Enumerable.Repeat("ab", 16)), (string)null) }));
            Assert.That(Text(vfs.Mounts[1].ReadAllBytes("x.txt")), Is.EqualTo("A"));
        }

        // The "1TAD" kind: sixteen bytes more before the trailer, whose offsets count from the end of the file.
        private static byte[] WithGuid(byte[] plain, byte guid)
        {
            const int Trailer = 12, Guid = 16;
            byte[] tagged = plain.Take(plain.Length - Trailer).Concat(Enumerable.Repeat(guid, Guid)).Concat(plain.Skip(plain.Length - Trailer)).ToArray();
            BitConverter.GetBytes(DatArchive.MagicDat1).CopyTo(tagged, tagged.Length - Trailer);
            BitConverter.GetBytes(BitConverter.ToInt32(tagged, tagged.Length - 4) + Guid).CopyTo(tagged, tagged.Length - 4);
            return tagged;
        }

        internal static byte[] PlainArchive(params (string path, string content)[] entries)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

            var payloads = new byte[entries.Length][];
            var offsets = new long[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                payloads[i] = Encoding.ASCII.GetBytes(entries[i].content);
                offsets[i] = ms.Position;
                w.Write(payloads[i]);
            }

            long recordBlockStart = ms.Position + 4;
            w.Write((int)recordBlockStart);
            w.Write(entries.Length);
            int nameTableSize = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                byte[] name = Encoding.ASCII.GetBytes(entries[i].path);
                nameTableSize += name.Length;
                w.Write(name.Length);
                w.Write(name);
                w.Write(0);                              // padding
                w.Write((int)DatEntryFlags.Plain);
                w.Write(payloads[i].Length);             // uncompressed
                w.Write(payloads[i].Length);             // compressed (== uncompressed for plain)
                w.Write((uint)offsets[i]);               // absolute offset (baseOffset == 0)
            }

            long fileSize = ms.Position + 12;
            w.Write(DatArchive.MagicDat);
            w.Write(nameTableSize);
            w.Write((int)(fileSize - recordBlockStart)); // entryTableOffset
            w.Flush();
            return ms.ToArray();
        }
    }
}
