using System.IO;
using Arcanum.Runtime.Saves;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEditor;

namespace Arcanum.Formats.Tests
{
    /// <summary>The orders for the next Editor play session: a fixture
    /// profile to play from — read, never written, and used up by the session that takes it — and a
    /// session that writes nothing from its first frame.</summary>
    public sealed class SaveSystemFixtureTests
    {
        private string _folder;
        private SaveSystem _saves;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "arcanum-fixture-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            SaveSystem.WritesSuppressed = false; // a play session before the tests leaves it on
        }

        [TearDown]
        public void TearDown()
        {
            _saves?.Dispose();
            _saves = null;
            SessionState.EraseString(SaveSystem.FixtureProfileKey);
            SessionState.EraseBool(SaveSystem.ReadOnlySessionKey);
            SaveSystem.WritesSuppressed = false;
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private string SavePath => Path.Combine(_folder, "character.json");

        private void WriteFixture(int gold)
        {
            var data = new CharacterSaveData();
            data.Player.Gold = gold;
            File.WriteAllText(SavePath, JsonConvert.SerializeObject(data));
        }

        // The writer renames its file on a thread of its own and holds it for that moment.
        private int? WrittenGold()
        {
            try { return File.Exists(SavePath) ? JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(SavePath)).Player.Gold : (int?)null; }
            catch (IOException) { return null; }
        }

        private SaveSystem StartFrom(string folder)
        {
            SessionState.SetString(SaveSystem.FixtureProfileKey, folder);
            _saves = new SaveSystem();
            _saves.Init();
            return _saves;
        }

        [Test]
        public void TheGameIsPlayedFromTheFixtureAndNeverWritesIt()
        {
            WriteFixture(777);
            string before = File.ReadAllText(SavePath);

            SaveSystem saves = StartFrom(_folder);
            Assert.IsTrue(saves.IsFixtureProfile);
            Assert.IsFalse(saves.IsNewGame);
            Assert.AreEqual(777, saves.Data.Player.Gold);

            saves.Data.Player.Gold = 1;
            saves.RequestSave();
            saves.Shutdown(); // the flush on leaving play mode
            Assert.AreEqual(before, File.ReadAllText(SavePath));
            Assert.IsFalse(File.Exists(SavePath + ".tmp"));
        }

        [Test]
        public void TheOrderIsUsedUpByTheSessionThatTakesIt()
        {
            WriteFixture(5);
            StartFrom(_folder);
            Assert.AreEqual("", SessionState.GetString(SaveSystem.FixtureProfileKey, ""),
                "a play session started by hand afterwards is the player's own again");
        }

        [Test]
        public void AFolderWithoutASaveIsANewGameAndStaysEmpty()
        {
            SaveSystem saves = StartFrom(_folder);
            Assert.IsTrue(saves.IsFixtureProfile);
            Assert.IsTrue(saves.IsNewGame);
            int snapshots = 0;
            saves.OnBeforeSave = () => snapshots++;
            saves.Tick(3600f);
            saves.RequestSave();
            Assert.Throws<System.InvalidOperationException>(() => saves.ExportTo(_folder));
            saves.Shutdown();
            Assert.AreEqual(0, snapshots);
            Assert.IsEmpty(Directory.GetFiles(_folder));
        }

        [Test]
        public void ATimedSaveIsPreparedOverSeveralFramesAndTakenInOne()
        {
            WriteFixture(5);
            SaveSystem saves = StartFrom(_folder);
            var steps = new System.Collections.Generic.List<int>();
            int snapshots = 0, frames = 0;
            bool isHeld = false;
            saves.HoldAutoSave = () => isHeld;
            saves.OnPrepareAutoSave = (frame, count) => { steps.Add(frame); frames = count; };
            saves.OnBeforeSave = () => snapshots++;
            saves.Tick(59f);
            Assert.IsEmpty(steps);
            saves.Tick(1f);
            isHeld = true;
            saves.Tick(1f);
            Assert.AreEqual(1, steps.Count, "a hold stops the preparation as well");
            isHeld = false;
            for (int i = 1; i < frames; i++) saves.Tick(0.016f);
            Assert.AreEqual(0, snapshots);
            CollectionAssert.AreEqual(System.Linq.Enumerable.Range(0, frames), steps);
            saves.Tick(0.016f);
            Assert.AreEqual(1, snapshots);
            saves.Tick(0.016f);
            Assert.AreEqual(1, snapshots);
            Assert.AreEqual(frames, steps.Count, "the next one is a minute away");
            saves.RequestSave();
            Assert.AreEqual(2, snapshots, "a save by hand waits for nothing");
        }

        [Test]
        public void TitleAndCancelledCreationLeaveTheAutosaveAlone()
        {
            WriteFixture(11);
            string before = File.ReadAllText(SavePath);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath, showTitle: true);
            Assert.IsTrue(_saves.AtTitle);
            Assert.IsFalse(_saves.StartFromTitle(42));
            Assert.IsTrue(_saves.AtTitle);
            _saves.Data.Gameplay.PlayerMapNotes = true;
            _saves.RequestSave();
            _saves.Tick(120f);
            Assert.IsTrue(_saves.StartFromTitle());
            Assert.IsFalse(_saves.AtTitle);
            Assert.IsTrue(_saves.IsNewGame);
            Assert.IsTrue(_saves.Data.Gameplay.PlayerMapNotes);
            _saves.Shutdown();
            Assert.AreEqual(before, File.ReadAllText(SavePath));
        }

        [Test]
        public void TitleLoadsTheChosenProfileAndDoesNotSaveDuringStreaming()
        {
            WriteFixture(11);
            string before = File.ReadAllText(SavePath);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            _saves.Data.Player.Gold = 87;
            Assert.IsTrue(_saves.SaveSlot("Town"));
            _saves.AbandonSession();
            _saves.Dispose();
            _saves = new SaveSystem { LoadingWorld = true };
            _saves.StartWriter(SavePath, showTitle: true);
            _saves.Data.Gameplay.PlayerMapNotes = true;
            Assert.IsTrue(_saves.StartFromTitle(0));
            Assert.IsFalse(_saves.IsNewGame);
            Assert.IsFalse(_saves.AtTitle);
            Assert.AreEqual(87, _saves.Data.Player.Gold);
            Assert.IsFalse(_saves.Data.Gameplay.PlayerMapNotes);
            Assert.IsFalse(_saves.StartFromTitle());
            _saves.RequestSave();
            _saves.Shutdown();
            Assert.AreEqual(before, File.ReadAllText(SavePath));
        }

        [Test]
        public void NamedSlotsSurviveAutosavesAndKeepIndependentProfileSettings()
        {
            WriteFixture(11);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            _saves.Data.Player.Gold = 22;
            _saves.Data.Gameplay.PlayerMapNotes = true;
            Assert.IsTrue(_saves.SaveSlot("../Beginning"));
            _saves.Data.Gameplay.PlayerMapNotes = false;
            _saves.Data.Player.Gold = 33;
            Assert.IsTrue(_saves.SaveSlot("Town"));
            _saves.Data.Player.Gold = 44;
            _saves.RequestSave();
            var list = _saves.Slots();
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual(SaveSystem.AutoSlot, list[0].Id);
            Assert.AreEqual("../Beginning", list.Find(s => s.Id == 0).Name);
            Assert.AreEqual(44, _saves.ReadSlot(SaveSystem.AutoSlot).Player.Gold);
            Assert.AreEqual(22, _saves.ReadSlot(0).Player.Gold);
            Assert.IsTrue(_saves.ReadSlot(0).Gameplay.PlayerMapNotes);
            Assert.AreEqual(33, _saves.ReadSlot(1).Player.Gold);
            Assert.IsFalse(_saves.ReadSlot(1).Gameplay.PlayerMapNotes);
            File.SetLastWriteTimeUtc(SavePath, System.DateTime.UtcNow.AddDays(-1));
            Assert.AreEqual(1, _saves.LastSlot());
            Assert.IsTrue(_saves.SaveSlot("Now", 0));
            Assert.AreEqual(44, _saves.ReadSlot(0).Player.Gold);
            Assert.IsTrue(_saves.DeleteSlot(1));
            Assert.IsNull(_saves.ReadSlot(1));
            Assert.IsFalse(_saves.SaveSlot("Missing", 1));
            Assert.IsFalse(_saves.SaveSlot("  "));
            Assert.IsFalse(_saves.DeleteSlot(-2));
            Assert.IsFalse(_saves.DeleteSlot(9999));
            Assert.AreEqual(2, _saves.Slots().Count);
        }

        [Test]
        public void CorruptSlotsAndReadOnlyProfilesCannotReplaceTheActiveGame()
        {
            WriteFixture(11);
            File.WriteAllText(Path.Combine(_folder, "Slot0000.json"), "{");
            File.WriteAllText(Path.Combine(_folder, "Slot0001.json"), "{}");
            StartFrom(_folder);
            Assert.IsNull(_saves.ReadSlot(0));
            Assert.IsNull(_saves.ReadSlot(1));
            Assert.IsFalse(_saves.SaveSlot("Protected"));
            Assert.IsFalse(_saves.DeleteSlot(SaveSystem.AutoSlot));
            Assert.AreEqual(11, _saves.Data.Player.Gold);
            Assert.AreEqual(3, Directory.GetFiles(_folder).Length);
        }

        private static DataSet FilesOf(string name) => new DataSet { Parts = { new DataSet.Part { Name = name } } };

        [Test]
        public void AnAutoSaveWithOtherFilesIsKeptBeforeTheGameGoesOn()
        {
            var old = new CharacterSaveData { Files = FilesOf("arcanum5.dat") };
            old.Player.Gold = 11;
            File.WriteAllText(SavePath, JsonConvert.SerializeObject(old));
            _saves = new SaveSystem { Files = FilesOf("arcanum4.dat") };
            _saves.StartWriter(SavePath, showTitle: true);
            Assert.AreEqual("Missing now: arcanum5.dat. New: arcanum4.dat.", _saves.FileDifference(_saves.ReadSlot(SaveSystem.AutoSlot)));
            Assert.IsTrue(_saves.StartFromTitle(SaveSystem.AutoSlot));
            _saves.Data.Player.Gold = 99;
            _saves.RequestSave();
            CharacterSaveData kept = _saves.ReadSlot(0), now = _saves.ReadSlot(SaveSystem.AutoSlot);
            Assert.AreEqual(11, kept.Player.Gold);
            Assert.AreEqual("arcanum5.dat", kept.Files.Parts[0].Name);
            Assert.AreEqual(99, now.Player.Gold);
            Assert.IsNull(_saves.FileDifference(now), "it goes on with the files of now");
        }

        [Test]
        public void ASaveWithTheSameFilesIsNotKeptTwice()
        {
            var data = new CharacterSaveData { Files = FilesOf("arcanum4.dat") };
            data.Player.Gold = 5;
            File.WriteAllText(SavePath, JsonConvert.SerializeObject(data));
            _saves = new SaveSystem { Files = FilesOf("arcanum4.dat") };
            _saves.StartWriter(SavePath, showTitle: true);
            Assert.IsTrue(_saves.StartFromTitle(SaveSystem.AutoSlot));
            Assert.AreEqual(1, _saves.Slots().Count);
        }

        [Test]
        public void OnlyAnAcceptedCharacterReachesTheWriter()
        {
            SaveSystem.WritesSuppressed = false;
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            _saves.Tick(120f);
            _saves.RequestSave();
            _saves.Shutdown();
            Assert.IsEmpty(Directory.GetFiles(_folder));

            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            int snapshots = 0;
            _saves.OnBeforeSave = () => _saves.Data.Player.Gold = ++snapshots;
            _saves.AcceptCharacter();
            _saves.AcceptCharacter();
            Assert.AreEqual(1, snapshots);
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => WrittenGold() == 1, 5000));
            _saves.Shutdown();

            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            Assert.IsFalse(_saves.IsNewGame);
            Assert.AreEqual(2, _saves.Data.Player.Gold);
        }

        // A map being changed holds the folder of the new place with the tile of the old one.
        [Test]
        public void WhoLeavesInTheMiddleOfAChangeFindsTheSaveBefore()
        {
            WriteFixture(11);
            string before = File.ReadAllText(SavePath);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            int captures = 0;
            _saves.IsUnsettled = () => true;
            _saves.OnBeforeSave = () => captures++;
            _saves.Data.Player.Gold = 99;
            _saves.Shutdown();
            Assert.AreEqual(0, captures);
            Assert.AreEqual(before, File.ReadAllText(SavePath));

            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            _saves.IsUnsettled = () => false;
            _saves.Data.Player.Gold = 99;
            _saves.Shutdown();
            Assert.AreEqual(99, JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(SavePath)).Player.Gold);
        }

        [Test]
        public void WhatCouldNotBeWrittenDownOnLeavingDoesNotReplaceTheSave()
        {
            WriteFixture(11);
            string before = File.ReadAllText(SavePath);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            _saves.OnBeforeSave = () =>
            {
                _saves.Data.Player.Gold = 99; // half of it is done by then
                throw new System.InvalidOperationException("torn");
            };
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, new System.Text.RegularExpressions.Regex("torn"));
            _saves.Shutdown();
            Assert.AreEqual(before, File.ReadAllText(SavePath));
        }

        [Test]
        public void QueuedSnapshotsCannotReplaceTheFinalMapNotes()
        {
            SaveSystem.WritesSuppressed = false;
            WriteFixture(1);
            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            for (int i = 0; i < 128; i++)
            {
                _saves.Data.World.WorldMapNotes = "b2xk";
                _saves.Data.Player.Gold = i;
                _saves.RequestSave();
            }
            _saves.Data.World.WorldMapNotes = "bmV3";
            _saves.Data.Player.Gold = 4096;
            _saves.Shutdown();
            var saved = JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(SavePath));
            Assert.AreEqual("bmV3", saved.World.WorldMapNotes);
            Assert.AreEqual(4096, saved.Player.Gold);
            Assert.IsFalse(File.Exists(SavePath + ".tmp"));
        }

        [Test]
        public void AReadOnlySessionWritesNothingFromItsFirstFrame()
        {
            // With a fixture as well, so that the test never touches the player's own save.
            WriteFixture(5);
            SessionState.SetBool(SaveSystem.ReadOnlySessionKey, true);
            StartFrom(_folder);
            Assert.IsTrue(SaveSystem.WritesSuppressed);
            Assert.IsFalse(SessionState.GetBool(SaveSystem.ReadOnlySessionKey, false), "used up");
        }

        [Test]
        public void TheRunningGameCanBeWrittenOutAsAFixture()
        {
            WriteFixture(5);
            SaveSystem saves = StartFrom(_folder);
            saves.Data.Player.Gold = 42;
            string made = Path.Combine(_folder, "made");
            saves.ExportTo(made);

            var exported = JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(Path.Combine(made, "character.json")));
            Assert.AreEqual(42, exported.Player.Gold);
            Assert.AreEqual(5, JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(SavePath)).Player.Gold,
                "the profile being played is not the one written");
        }

        private SaveSystem Open(string path = null)
        {
            _saves = new SaveSystem();
            _saves.StartWriter(path ?? SavePath);
            return _saves;
        }

        private static bool? Outcome(SaveSystem saves)
        {
            bool? told = null;
            saves.OnSaved = isWritten => told = isWritten;
            for (int i = 0; i < 200 && told == null; i++)
            {
                saves.Tick(0f);
                if (told == null) System.Threading.Thread.Sleep(10);
            }
            return told;
        }

        private int GoldOnDisk(string path = null) => JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(path ?? SavePath)).Player.Gold;

        private static void ExpectError(string text)
            => UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error, new System.Text.RegularExpressions.Regex(text));

        [Test]
        public void ASaveIsToldWhenItIsOnTheDiskAndOnlyOnce()
        {
            WriteFixture(1);
            SaveSystem saves = Open();
            int told = 0;
            saves.OnSaved = _ => told++;
            saves.Tick(0f);
            Assert.AreEqual(0, told, "nothing was saved yet");
            saves.Data.Player.Gold = 5;
            saves.RequestSave();
            Assert.AreEqual(true, Outcome(saves));
            Assert.AreEqual(5, GoldOnDisk());
            saves.OnSaved = _ => told++;
            saves.Tick(0f);
            Assert.AreEqual(0, told);
        }

        [Test]
        public void ASaveThatCannotBeWrittenIsToldAsFailed()
        {
            WriteFixture(1);
            SaveSystem saves = Open();
            saves.Data.Player.Gold = 5;
            using (new FileStream(SavePath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                ExpectError("could not be written");
                saves.RequestSave();
                Assert.AreEqual(false, Outcome(saves));
            }
            Assert.AreEqual(1, GoldOnDisk());
            saves.RequestSave();
            Assert.AreEqual(true, Outcome(saves), "the next one goes through again");
            Assert.AreEqual(5, GoldOnDisk());
        }

        [Test]
        public void ASystemThatThrowsAtASaveIsToldAsAFailedOne()
        {
            WriteFixture(1);
            SaveSystem saves = Open();
            saves.OnBeforeSave = () => throw new System.InvalidOperationException("torn");
            ExpectError("torn");
            saves.RequestSave();
            Assert.AreEqual(false, Outcome(saves));
            ExpectError("torn");
            Assert.IsFalse(saves.SaveSlot("Town"));
            Assert.AreEqual(1, GoldOnDisk());
            saves.OnBeforeSave = null;
        }

        [Test]
        public void ADamagedSaveGivesWayToTheOneBeforeIt()
        {
            WriteFixture(1);
            SaveSystem saves = Open();
            Assert.IsFalse(saves.Data.IsBackup);
            foreach (int gold in new[] { 2, 3 })
            {
                saves.Data.Player.Gold = gold;
                saves.SaveNow();
                Assert.AreEqual(gold, GoldOnDisk(), "it is written when the call comes back");
            }

            saves.HoldAutoSave = () => true;
            saves.Data.Player.Gold = 4;
            saves.SaveNow();
            Assert.AreEqual(3, GoldOnDisk(), "not in the middle of a conversation");
            AbandonAndDispose();
            File.WriteAllText(SavePath, File.ReadAllText(SavePath).Substring(0, 40));

            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex("The save before it is taken"));
            saves = Open();
            Assert.IsFalse(saves.IsNewGame);
            Assert.AreEqual((2, true), (saves.Data.Player.Gold, saves.Data.IsBackup));
            saves.Data.Player.Gold = 5;
            saves.SaveNow();
            Assert.AreEqual(5, GoldOnDisk());
            AbandonAndDispose();
            Assert.AreEqual(2, GoldOnDisk(SavePath + ".bak"), "the damaged file has not taken the place of the good one");

            File.Delete(SavePath);
            saves = Open();
            Assert.IsTrue(saves.IsNewGame, "a save that was taken away is none, whatever lies beside it");
        }

        private void AbandonAndDispose()
        {
            _saves.AbandonSession();
            _saves.Dispose();
        }

        [Test]
        public void ADeletedSlotLeavesNoSaveBefore()
        {
            WriteFixture(1);
            SaveSystem saves = Open();
            Assert.IsTrue(saves.SaveSlot("Town"));
            Assert.IsTrue(saves.SaveSlot("Town", 0));
            string backup = Directory.GetFiles(_folder, "*.bak", SearchOption.AllDirectories)[0];
            Assert.IsTrue(saves.DeleteSlot(0));
            Assert.IsFalse(File.Exists(backup));
        }
    }
}
