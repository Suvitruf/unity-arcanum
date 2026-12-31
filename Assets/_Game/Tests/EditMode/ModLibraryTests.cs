using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Arcanum.Formats.Database;
using Arcanum.Runtime.Mods;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The player's list of mods, and what is found in a folder or a .zip (documentation_unity/mods.md).</summary>
    public sealed class ModLibraryTests
    {
        private static readonly string[] WholeGame = { "art/monster/monster.mes", "art/tile/tilename.mes", "rules/maplist.mes" };

        private string _folder;
        private string Mods => Path.Combine(_folder, "Mods");

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "arcanum-mods-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Mods);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        private string Put(string place, params string[] entries)
        {
            string path = Path.Combine(_folder, place);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, entries.Length == 0 ? new byte[3] : DatVirtualFileSystemTests.PlainArchive(entries.Select(entry => (entry, place)).ToArray()));
            return path;
        }

        private string Zip(string name, params string[] files)
        {
            string path = Path.Combine(_folder, name);
            using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (string file in files)
            {
                using Stream entry = zip.CreateEntry(file).Open();
                entry.WriteByte(7);
            }
            return path;
        }

        private static ModSource Look(string path) => ModSource.Look(path, ModCatalog.Empty, default);

        private ModLibrary Library() => ModLibrary.Load(Mods, (path, e) => Assert.Fail(path + ": " + e.Message));

        private Mod On(string folder, ModKind kind = ModKind.Addition)
        {
            Directory.CreateDirectory(Path.Combine(Mods, folder));
            return new Mod
            {
                Name = folder,
                Folder = folder,
                Kind = kind,
                IsOn = true,
            };
        }

        [Test]
        public void TheOrderIsKeptAndTheLastCoversAll()
        {
            ModLibrary library = Library();
            Mod[] mods = { On("one"), On("two"), On("three") };
            foreach (Mod mod in mods) library.Add(mod);
            library.Story = "Vormantown";
            Assert.IsTrue(library.Move(mods[2], -1));
            Assert.IsFalse(library.Move(mods[0], -1), "it is the first");
            mods[0].IsOn = false;
            library.Save();
            library.Save();
            ModLibrary read = Library();
            Assert.AreEqual("Vormantown", read.Story);
            CollectionAssert.AreEqual(new[] { "one", "three", "two" }, read.Mods.Select(mod => mod.Name));
            CollectionAssert.AreEqual(new[] { "two", "three" }, read.Active.Select(mod => mod.Name), "the one that covers the others in front");
        }

        [Test]
        public void NothingUnderAWholeGameIsUsed()
        {
            ModLibrary library = Library();
            foreach (Mod mod in new[] { On("under"), On("game", ModKind.WholeGame), On("module", ModKind.Module), On("over") }) library.Add(mod);
            CollectionAssert.AreEqual(new[] { "over", "module", "game" }, library.Active.Select(mod => mod.Name));
        }

        [Test]
        public void OnlyTheCopyOfTheGameIsDeleted()
        {
            ModLibrary library = Library();
            Mod own = On("own"), other = On("ignored");
            other.Folder = Path.Combine(_folder, "Downloads");
            Put("Downloads/arcanum5.dat");
            library.Add(own);
            library.Add(other);
            CollectionAssert.AreEqual(new[] { "ignored", "own" }, library.Active.Select(mod => mod.Name), "one may be read where it lies");
            library.Remove(own);
            library.Remove(other);
            Assert.IsFalse(Directory.Exists(Path.Combine(Mods, "own")));
            Assert.IsTrue(File.Exists(Path.Combine(_folder, "Downloads/arcanum5.dat")));
            foreach (string leading in new[] { "..", "../Downloads", ".", "" })
            {
                var wrong = new Mod { Name = "wrong", Folder = leading };
                library.Add(wrong);
                library.Remove(wrong);
            }
            Assert.IsTrue(Directory.Exists(Mods) && File.Exists(Path.Combine(_folder, "Downloads/arcanum5.dat")), "a list that was written by hand deletes nothing else");
        }

        [Test]
        public void ADamagedListIsPutAsideAndTheModsAreFoundAgain()
        {
            Put("Mods/UAP/arcanum5.dat", "a");
            Put("Mods/Music/data/sound/music/song.mp3");
            Put("Mods/.half/arcanum6.dat", "a");
            Put("Mods/Pictures/holiday.jpg");
            File.WriteAllText(Path.Combine(Mods, "mods.json"), "[{ broken");
            var told = new List<string>();
            ModLibrary library = ModLibrary.Load(Mods, (path, _) => told.Add(Path.GetFileName(path)));
            CollectionAssert.AreEqual(new[] { "mods.json" }, told);
            Assert.IsTrue(library.Discover(ModCatalog.Empty));
            Assert.IsFalse(library.Discover(ModCatalog.Empty), "each is found once");
            CollectionAssert.AreEqual(new[] { "Music", "UAP" }, library.Mods.Select(mod => mod.Name));
            Assert.IsEmpty(library.Active, "nobody chose them yet");
            Assert.AreEqual("[{ broken", File.ReadAllText(Path.Combine(Mods, "mods.json.damaged")));
        }

        [TestCase("Arcanum8.dat,modules/Arcanum.PATCH8,readme.txt", "", 3)]
        [TestCase("Nightmare/Arcanum/modules/Arcanum.PATCH1,Nightmare/Arcanum/data/mes/a.mes", "Nightmare/Arcanum", 2)]
        [TestCase("data/rules/a.mes,Setup.exe,Extras/b.mes", "", 1)]
        [TestCase("art/item/a.art,mes/b.mes", "", 2)]
        [TestCase("translated/dlg/00001a.dlg,translated/notes.doc", "translated", 1)]
        [TestCase("modules/Arcanum/mes/a.mes", "", 1)]
        [TestCase("ArcanumA_Art.dat,GPS/RusLang/ArcanumA_Language.dat", "", 1)]
        [TestCase("hellday/Hell Day.dat,hellday/readme.txt", "hellday", 2)]
        public void TheRootOfAModIsFound(string files, string place, int used)
        {
            ModSource source = Look(Zip("Some mod.zip", files.Split(',')));
            Assert.IsNull(source.Problem);
            Assert.AreEqual((1, place, "Some mod", used), (source.Parts.Count, source.Parts[0].Place, source.Parts[0].Name, source.Parts[0].Files.Count));
        }

        [Test]
        public void PartsThatLieSideBySideAreModsOfTheirOwn()
        {
            Put("UAP 2.0.2/02-UAP_Base/Arcanum5.dat");
            Put("UAP 2.0.2/02-UAP_Base/data/sound/music/a.mp3");
            Put("UAP 2.0.2/05-Race_Mod/ArcanumXRaces.dat");
            Put("UAP 2.0.2/Tools/patcher.txt");
            ModSource source = Look(Path.Combine(_folder, "UAP 2.0.2"));
            CollectionAssert.AreEqual(new[] { "02-UAP_Base", "05-Race_Mod" }, source.Parts.Select(part => part.Name));
            CollectionAssert.AreEqual(new[] { 2, 1 }, source.Parts.Select(part => part.Files.Count));
            CollectionAssert.AreEqual(new[] { "Tools" }, Look(Zip("one.zip", "arcanum5.dat", "Tools/a.txt")).LeftOut);
        }

        [Test]
        public void WhatIsNoModIsToldInWords()
        {
            StringAssert.StartsWith("No files of Arcanum were found here", Look(Zip("a.zip", "setup.exe", "photo.jpg")).Problem);
            Assert.AreEqual(("Cannot be read: %1", "only a folder or a .zip can be added"), (Look(Put("mod.rar")).Problem, Look(Put("mod.rar")).Reason));
            Assert.AreEqual("Cannot be read: %1", Look(Put("torn.zip")).Problem);
        }

        [Test]
        public void ACopyIsWholeOrIsNot()
        {
            ModSource source = Look(Zip("mod.zip", "Mod/arcanum5.dat", @"Mod\data\mes\a.mes", "Mod/run.exe"));
            var progress = new ModSource.Progress();
            string made = Path.Combine(Mods, "mod");
            source.Copy(source.Parts[0], made, progress, default);
            CollectionAssert.AreEquivalent(new[] { "arcanum5.dat", "data/mes/a.mes" },
                Directory.GetFiles(made, "*", SearchOption.AllDirectories).Select(file => file.Substring(made.Length + 1).Replace('\\', '/')));
            Assert.AreEqual((2, 2), ((int)progress.Done, (int)source.Parts[0].Size));

            using var cancel = new System.Threading.CancellationTokenSource();
            cancel.Cancel();
            Assert.Throws<OperationCanceledException>(() => source.Copy(source.Parts[0], Path.Combine(Mods, "half"), progress, cancel.Token));
            CollectionAssert.AreEqual(new[] { "mod" }, Directory.GetDirectories(Mods).Select(Path.GetFileName), "nothing is left of it");
        }

        [Test]
        public void AZipCannotWriteOutsideItsFolder()
        {
            ModSource source = Look(Zip("evil.zip", "data/mes/../../../../outside.txt", "data/mes/a.mes"));
            Assert.Throws<InvalidDataException>(() => source.Copy(source.Parts[0], Path.Combine(Mods, "evil"), new ModSource.Progress(), default));
            Assert.IsEmpty(Directory.GetDirectories(Mods));
            Assert.IsFalse(File.Exists(Path.Combine(_folder, "outside.txt")));
        }

        [Test]
        public void TheKindIsToldByTheFiles()
        {
            Put("whole/ArcanumA_Art.dat", WholeGame);
            Put("patch/arcanum5.dat", "mes/a.mes", "scr/01234old.scr", "rules/b.mes");
            Put("patch/arcanum6.dat"); // damaged
            Put("module/Tombeau.dat", "maps/a.mes");
            Put("loose/dlg/00007x.dlg");
            Put("loose/Mes/A.mes");
            Put("loose/scr/01234new.scr");
            ModContents Read(string name) => ModContents.Read(new[] { Path.Combine(_folder, name) }, ModCatalog.Empty);
            Assert.AreEqual((ModKind.WholeGame, ModKind.Addition, ModKind.Module, ModKind.Addition),
                (Read("whole").Kind, Read("patch").Kind, Read("module").Kind, Read("loose").Kind));
            ModContents patch = Read("patch"), loose = Read("loose");
            CollectionAssert.AreEqual(new[] { "arcanum6.dat" }, patch.Unreadable);
            CollectionAssert.AreEquivalent(new[] { "mes/a.mes", "scr/01234.scr" }, patch.SharedWith(loose), "a script is known by its number");
        }

        private const string Catalog = @"[
            { ""Id"": ""big"", ""Files"": [""arcanum4.dat"", ""modules/Arcanum.PATCH1""], ""Without"": [""arcanum6.dat""], ""Holds"": ""scr/30317guide.scr"", ""Kind"": ""WholeGame"",
              ""Variants"": [{ ""Name"": ""English"", ""Folders"": [""Lang/Eng"", ""Lang/Gone""] }, { ""Name"": ""Russian"", ""Folders"": [""Lang/Rus""] }] },
            { ""Id"": ""other"", ""Files"": [""arcanum4.dat""], ""Without"": [""arcanum6.dat"", ""modules/arcanum.patch1""] }]";

        [Test]
        public void AKnownModIsToldByItsFilesAndWhatLiesInThem()
        {
            ModCatalog catalog = ModCatalog.Parse(Catalog);
            Put("mod/Arcanum4.dat", "scr/30317guide.scr");
            Put("mod/Modules/Arcanum.Patch1", "a");
            Put("like/arcanum4.dat", "b");
            Put("like/modules/Arcanum.PATCH1", "a");
            Put("next/arcanum4.dat", "scr/30317guide.scr");
            ModContents Read(string name) => ModContents.Read(new[] { Path.Combine(_folder, name) }, catalog);
            Assert.AreEqual(("big", ModKind.WholeGame, (ModDescription)null, "other"), (Read("mod").Known.Id, Read("mod").Kind, Read("like").Known, Read("next").Known.Id));
            Put("mod/arcanum6.dat", "a");
            Assert.IsNull(Read("mod").Known, "a mod that has more is another one");
        }

        [Test]
        public void OnePartOfAKnownModLiesOverTheRest()
        {
            ModCatalog catalog = ModCatalog.Parse(Catalog);
            string source = Zip("Big.zip", "arcanum4.dat", "modules/Arcanum.PATCH1", "Lang/Eng/arcanum_language.dat", "Lang/Rus/data/mes/a.mes", "Lang/Rus/setup.exe", "Lang/notes.txt");
            ModSource look = ModSource.Look(source, catalog, default);
            CollectionAssert.AreEquivalent(new[] { "arcanum4.dat", "modules/Arcanum.PATCH1", "Lang/Eng/arcanum_language.dat", "Lang/Rus/data/mes/a.mes" },
                look.Parts.Single().Files.Select(file => file.Path), "nothing but the description shows what the folders are for");
            look.Copy(look.Parts[0], Path.Combine(Mods, "Big"), new ModSource.Progress(), default);

            Mod mod = On("Big");
            mod.Known = "big";
            string root = Library().RootOf(mod);
            string[] Folders() => catalog.FoldersOf(mod, root).Select(folder => Path.GetFileName(folder)).ToArray();
            CollectionAssert.AreEqual(new[] { "Eng", "Big" }, Folders(), "the first part without a choice, and only folders that are there");
            mod.Variant = "Russian";
            CollectionAssert.AreEqual(new[] { "Rus", "Big" }, Folders());
            mod.Known = null;
            CollectionAssert.AreEqual(new[] { "Big" }, Folders());
        }

        [Test]
        public void TheDescriptionsOfTheGameAreWhole()
        {
            string path = Path.Combine(UnityEngine.Application.dataPath, "_Game/Configs/Resources/known-mods.json");
            ModCatalog catalog = ModCatalog.Parse(File.ReadAllText(path));
            CollectionAssert.IsSubsetOf(new[] { "uap", "uap-hotfixes", "grand-fix", "multiverse" }, catalog.Known.Select(one => one.Id));
            CollectionAssert.AllItemsAreUnique(catalog.Known.Select(one => one.Id));
            foreach (ModDescription one in catalog.Known)
            {
                Assert.IsNotEmpty(one.Name);
                Assert.IsNotEmpty(one.Files, one.Id);
                foreach (string id in one.Needs.Concat(one.Excludes)) Assert.IsNotNull(catalog.Find(id), $"{one.Id} speaks of {id}");
            }
        }

        [Test]
        public void AFlatModIsMountedOverTheGame()
        {
            Put("mod/Arcanum.PATCH1", "a");
            Put("mod/mes/b");
            Put("mod/notes/c");
            Put("game/arcanum1.dat", "a", "mes/b", "notes/c");
            using var files = new DatVirtualFileSystem();
            files.Owner = "mod";
            InstallLayers.MountMod(files, Path.Combine(_folder, "mod"), "Arcanum", (path, e) => Assert.Fail(path));
            files.Owner = null;
            InstallLayers.Mount(files, Path.Combine(_folder, "game"), "Arcanum", (path, e) => Assert.Fail(path));
            CollectionAssert.AreEqual(new[] { ("mod", "mod"), ("Arcanum.PATCH1", "mod"), ("arcanum1.dat", null) }, files.Parts.Select(part => (part.Name, part.Owner)));
            Assert.AreEqual((3, true, false), (files.ReadAllBytes("mes/b").Length, files.Mounts[0].TryGetEntry("a", out _), files.FileOnDisk("notes/c") != null));
        }
    }
}
