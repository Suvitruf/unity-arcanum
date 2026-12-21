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
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => File.Exists(SavePath), 5000));
            Assert.AreEqual(1, JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(SavePath)).Player.Gold);
            _saves.Shutdown();

            _saves = new SaveSystem();
            _saves.StartWriter(SavePath);
            Assert.IsFalse(_saves.IsNewGame);
            Assert.AreEqual(2, _saves.Data.Player.Gold);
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
    }
}
