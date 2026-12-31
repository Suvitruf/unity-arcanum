using System;
using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>A damaged file of the data, or of a module, is left out. Which one, and why, has to be told.</summary>
    public sealed class UnreadableDataTests
    {
        private string _folder;
        private readonly List<string> _told = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _told.Clear();
            _folder = Path.Combine(Path.GetTempPath(), "arcanum-unreadable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_folder, "scr"));
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        private void Tell(string path, Exception error) => _told.Add(Path.GetFileName(path) + ": " + error.Message);

        [Test]
        public void ADamagedPrototypeIsToldOnce()
        {
            string protos = Directory.CreateDirectory(Path.Combine(_folder, "proto")).FullName;
            File.WriteAllBytes(Path.Combine(protos, "001000 - Short.pro"), new byte[8]);
            File.WriteAllBytes(Path.Combine(protos, "001001 - Old.pro"), new byte[100]);
            byte[] torn = new byte[100];
            torn[0] = 119;
            for (int i = 4; i < torn.Length; i++) torn[i] = 0xFF;
            File.WriteAllBytes(Path.Combine(protos, "001002 - Torn.pro"), torn);
            using var vfs = new DatVirtualFileSystem();
            vfs.MountFolder(_folder);
            var library = new ProtoLibrary(vfs, Tell);
            for (int i = 0; i < 2; i++)
                foreach (int number in new[] { 1000, 1001, 1002, 1003 })
                    Assert.IsNull(library.Get(number));
            Assert.AreEqual(3, _told.Count, "each of them once, and nothing of a number that has no file: " + string.Join("; ", _told));
            StringAssert.StartsWith("001000 - short.pro: a prototype has at least 64 bytes, not 8", _told[0]);
            StringAssert.StartsWith("001001 - old.pro: version 0 instead of 119", _told[1]);
            StringAssert.StartsWith("001002 - torn.pro: ", _told[2]);
        }

        [Test]
        public void ADamagedScriptIsTold()
        {
            File.WriteAllBytes(Path.Combine(_folder, "scr", "01234Torn.scr"), new byte[3]);
            using var vfs = new DatVirtualFileSystem();
            vfs.MountDirectory(_folder);
            ScriptDatabase scripts = ScriptDatabase.Load(vfs, Tell);
            Assert.AreEqual((0, 1, 1), (scripts.Count, scripts.FailedCount, _told.Count));
            StringAssert.StartsWith("01234torn.scr: ", _told[0].ToLowerInvariant());
        }
    }
}
