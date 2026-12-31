using System;
using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Database;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>A save that was played in one language and is loaded in another (<see cref="SavedNames"/>).</summary>
    public sealed class SavedNamesTests
    {
        private string _folder;
        private DatVirtualFileSystem _vfs;
        private GameTexts _english, _other;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "arcnames_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_folder, "mes"));
            File.WriteAllText(Path.Combine(_folder, "mes", "description.mes"), "{5}{Sword}{6}{Seal}{7}{Seal}{8}{Guard}");
            _vfs = new DatVirtualFileSystem();
            _vfs.MountDirectory(_folder);
            _english = new GameTexts(_vfs);
            _other = new GameTexts(_vfs, TranslationTests.Language(
                TranslationTests.Originals(("mes/description", new[] { (5, "Sword"), (6, "Seal"), (7, "Seal"), (8, "Guard") })),
                ("mes/description", "{5}{Mech}{6}{Pechat}{7}{Tyulen}{8}{Strazh}")));
        }

        [TearDown]
        public void TearDown()
        {
            _vfs.Dispose();
            Directory.Delete(_folder, true);
        }

        private static CharacterSaveData Save()
        {
            var data = new CharacterSaveData();
            data.World.PlayerItems = new List<ItemRecord>
            {
                new ItemRecord { DisplayName = "Sword" },
                new ItemRecord { DisplayName = "Seal", DescriptionIndex = 7 },
                new ItemRecord { DisplayName = "Father's Sword" },
                new ItemRecord(),
            };
            data.World.Followers = new List<FollowerRecord>
            {
                new FollowerRecord { DisplayName = "Guard", Items = new List<ItemRecord> { new ItemRecord { DisplayName = "Sword" } } },
            };
            return data;
        }

        [Test]
        public void EveryNameOfTheGame_IsSaidInTheOtherLanguage()
        {
            CharacterSaveData data = Save();
            new SavedNames(_english, _other, null).Translate(data);
            List<ItemRecord> items = data.World.PlayerItems;
            Assert.AreEqual("Mech", items[0].DisplayName);
            Assert.AreEqual("Tyulen", items[1].DisplayName, "the thing's own line, not the first one with the same words");
            Assert.AreEqual("Father's Sword", items[2].DisplayName, "what is no line of the game stays");
            Assert.IsNull(items[3].DisplayName);
            Assert.AreEqual("Strazh", data.World.Followers[0].DisplayName);
            Assert.AreEqual("Mech", data.World.Followers[0].Items[0].DisplayName);
        }

        [Test]
        public void AndBack()
        {
            CharacterSaveData data = Save();
            new SavedNames(_english, _other, null).Translate(data);
            new SavedNames(_other, _english, null).Translate(data);
            Assert.AreEqual("Sword", data.World.PlayerItems[0].DisplayName);
            Assert.AreEqual("Seal", data.World.PlayerItems[1].DisplayName);
        }

        [Test]
        public void TheLogbook_Too()
        {
            CharacterSaveData data = Save();
            data.Player.Logbook = new Logbook();
            data.Player.Logbook.AddKill("Guard", 3, 0, 0);
            new SavedNames(_english, _other, null).Translate(data);
            Assert.AreEqual("Strazh", data.Player.Logbook.Strongest.Name);
        }

        [Test]
        public void TheLanguageOfASave_IsWrittenWithIt()
        {
            var data = new CharacterSaveData { Language = "ru" };
            Assert.AreEqual("ru", data.Clone().Language);
            StringAssert.Contains("\"language\":\"ru\"", Newtonsoft.Json.JsonConvert.SerializeObject(data).Replace(" ", ""));
        }
    }
}
