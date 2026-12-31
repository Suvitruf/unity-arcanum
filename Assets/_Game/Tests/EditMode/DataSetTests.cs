using System.Linq;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>What a save tells about the files it was made with (documentation_unity/saves.md).</summary>
    public sealed class DataSetTests
    {
        private static DataSet Set(params string[] parts) => new DataSet
        {
            Parts = parts.Select(part => part.Split(':')).Select(part => new DataSet.Part { Name = part[0], Print = part.Length > 1 ? part[1] : null }).ToList(),
        };

        private static string Difference(DataSet saved, DataSet now) => DataSet.Difference(saved, now, new GameTexts(null));

        [Test]
        public void TheSameFilesAreNoDifference()
        {
            Assert.IsNull(Difference(Set("Arcanum", "arcanum4.dat:a"), Set("arcanum", "Arcanum4.dat:a")));
            Assert.IsNull(Difference(null, Set("arcanum4.dat:a")), "a save from before they were kept");
        }

        [Test]
        public void WhatIsMissingNewAndChangedIsNamed()
        {
            Assert.AreEqual("Missing now: arcanum5.dat.", Difference(Set("arcanum5.dat:u", "arcanum4.dat:a"), Set("arcanum4.dat:a")));
            Assert.AreEqual("New: arcanum5.dat.", Difference(Set("arcanum4.dat:a"), Set("arcanum5.dat:u", "arcanum4.dat:a")));
            Assert.AreEqual("Changed: arcanum4.dat.", Difference(Set("arcanum4.dat:a"), Set("arcanum4.dat:b")));
            Assert.AreEqual("Missing now: a, b and 2 more. New: e.", Difference(Set("a", "b", "c", "d"), Set("e")));
        }

        [Test]
        public void AnotherOrderIsADifference()
            => Assert.AreEqual("They lie in another order.", Difference(Set("one:1", "two:2"), Set("two:2", "one:1")));

        [Test]
        public void AModIsNamedOnceAndNotItsArchives()
        {
            DataSet game = Set("data", "arcanum4.dat:a"), modded = Set("data", "arcanum5.dat:u", "arcanum6.dat:v", "data", "arcanum4.dat:a");
            foreach (DataSet.Part part in modded.Parts.Take(3)) part.Mod = "UAP";
            Assert.AreEqual("Missing now: UAP.", Difference(modded, game));
            Assert.AreEqual("New: UAP.", Difference(game, modded));
            Assert.IsNull(Difference(modded, modded));
        }

        [Test]
        public void EveryStoryHasSavesOfItsOwn()
        {
            string home = System.IO.Path.Combine("saves", "character.json"), vormantown = System.IO.Path.Combine("saves", "Stories", "Vormantown", "character.json");
            Assert.AreEqual(home, SaveSystem.PathFor(home, null, null));
            Assert.AreEqual(vormantown, SaveSystem.PathFor(home, null, "Vormantown"));
            Assert.AreEqual(vormantown, SaveSystem.PathFor(vormantown, "Vormantown", "Vormantown"));
            Assert.AreEqual(home, SaveSystem.PathFor(vormantown, "Vormantown", null));
            Assert.AreEqual(vormantown.Replace("Vormantown", "Tombeau"), SaveSystem.PathFor(vormantown, "Vormantown", "Tombeau"));
        }

        [Test]
        public void TheSaveKeepsThem()
        {
            var data = new CharacterSaveData { Files = Set("Arcanum", "arcanum4.dat:a") };
            var read = JsonConvert.DeserializeObject<CharacterSaveData>(JsonConvert.SerializeObject(data.Clone()));
            Assert.IsNull(Difference(data.Files, read.Files));
            Assert.AreEqual(2, read.Files.Parts.Count);
            Assert.IsFalse(JsonConvert.SerializeObject(new CharacterSaveData()).Contains("files"));
        }
    }
}
