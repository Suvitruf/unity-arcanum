using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// Loads/persists <see cref="CharacterSaveData"/> as JSON (Newtonsoft). Adapted from the Screen-pet
    /// Saves system: a background thread writes snapshots atomically (temp file + replace) so the main
    /// thread never blocks on disk, and a flush is forced on shutdown. POCO — no MonoBehaviour; a host
    /// (GameInitializer) calls <see cref="Init"/> once, <see cref="Tick"/> each frame, <see cref="Shutdown"/> on quit.
    /// </summary>
    public sealed class SaveSystem : IDisposable
    {
        private const float AutoSaveSeconds = 60f;
        private static readonly ProfilerMarker PrepareSaveMarker = new ProfilerMarker("Arcanum.Sector.PrepareSave");
        private static readonly ProfilerMarker AutoSaveMarker = new ProfilerMarker("Arcanum.Sector.AutoSave");
        private static readonly ProfilerMarker SaveCaptureMarker = new ProfilerMarker("Arcanum.Sector.SaveCapture");
        private static readonly ProfilerMarker SaveCloneMarker = new ProfilerMarker("Arcanum.Sector.SaveClone");

        /// <summary>Block writes for the current play session.</summary>
        public static bool WritesSuppressed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            WritesSuppressed = false;
            _reload = null;
        }

        // Scene reload carries the validated snapshot and the same profile isolation to its new owner.
        private static (string Path, string Story, bool Fixture, CharacterSaveData Snapshot, bool SinglePlayer, bool Unsaved)? _reload;

        private const string StoriesFolder = "Stories";

        /// <summary>The module that is played, null for the game's own story. Each has a folder of saves of its own.</summary>
        internal string Story { get; set; }

        // <folder>/character.json, or <folder>/Stories/<story>/character.json.
        internal static string PathFor(string path, string from, string to)
        {
            if (from == to) return path;
            string folder = Path.GetDirectoryName(path);
            if (from != null) folder = Path.GetDirectoryName(Path.GetDirectoryName(folder));
            if (to != null) folder = Path.Combine(folder, StoriesFolder, to);
            return Path.Combine(folder, Path.GetFileName(path));
        }

        /// <summary>Told of every save, read or new, before anything of it is played.</summary>
        internal Action<CharacterSaveData> Opened { get; set; }

        public bool AtTitle { get; private set; }
        internal bool ResumeSinglePlayer { get; private set; }

        /// <summary>The game left for the title could not be saved.</summary>
        internal bool LeftUnsaved { get; private set; }

        /// <summary>The files the game is played with now. Every save is written with them.</summary>
        internal DataSet Files { get; set; }

        /// <summary>The words for what the player is told of a save.</summary>
        internal World.GameTexts Texts { get; set; } = new World.GameTexts(null);

        /// <summary>How the files of a save differ from those of now, in words for the player; null when they do not.</summary>
        internal string FileDifference(CharacterSaveData data) => DataSet.Difference(data?.Files, Files, Texts);

        // A game goes on with other files than it was saved with. A slot stays as it is until the player saves over it, but
        // the Auto-Save is written again in a minute: it is kept in a slot of its own first.
        private void KeepOtherFiles(int id, CharacterSaveData data)
        {
            if (id != AutoSlot || WritesSuppressed || IsFixtureProfile || FileDifference(data) == null) return;
            data.SaveName = Texts.Own("Auto-Save with other files");
            lock (_writeLock) WriteFile(SlotPath(FreeSlot()), data);
            data.SaveName = null;
        }

        private int FreeSlot()
        {
            int id = 0;
            foreach (Slot slot in Slots()) id = Math.Max(id, slot.Id + 1);
            return id;
        }

        // The title owns only a draft. Loading replaces it, New Game keeps its gameplay choices.
        internal bool StartFromTitle(int? slot = null)
        {
            if (!AtTitle || _isShutdown || _isAbandoned) return false;
            if (slot.HasValue)
            {
                var snapshot = ReadSlot(slot.Value);
                if (snapshot == null) return false;
                KeepOtherFiles(slot.Value, snapshot);
                Data = snapshot;
                Opened?.Invoke(Data);
                IsNewGame = false;
            }
            AtTitle = false;
            _sinceSave = 0f;
            return true;
        }

        internal void PrepareTitle(bool save, bool singlePlayer)
        {
            if (!save) AbandonSession();
            Shutdown();
            _reload = (_savePath, Story, IsFixtureProfile, null, singlePlayer, _leftUnsaved);
        }

        internal bool PrepareLoad(int id)
        {
            if (_isShutdown || _isAbandoned) return false;
            var data = ReadSlot(id);
            if (data == null) return false;
            KeepOtherFiles(id, data);
            _reload = (_savePath, Story, IsFixtureProfile, data, false, false);
            AbandonSession();
            return true;
        }

        /// <summary>Optional read-only profile directory for one Editor session.</summary>
        public const string FixtureProfileKey = "Arcanum.FixtureProfileFolder";

        /// <summary>Suppress writes from startup for one Editor session.</summary>
        public const string ReadOnlySessionKey = "Arcanum.ReadOnlySaves";

        /// <summary>The game is running from a fixture profile: it is read, never written.</summary>
        public bool IsFixtureProfile { get; private set; }

        // Reads what the tooling left for this session and takes it away, so that it cannot leak into the
        // next one.
        private static void TakeSessionOrders(out string fixtureFolder, out bool readOnly)
        {
#if UNITY_EDITOR
            fixtureFolder = UnityEditor.SessionState.GetString(FixtureProfileKey, "");
            readOnly = UnityEditor.SessionState.GetBool(ReadOnlySessionKey, false);
            UnityEditor.SessionState.EraseString(FixtureProfileKey);
            UnityEditor.SessionState.EraseBool(ReadOnlySessionKey);
#else
            fixtureFolder = "";
            readOnly = false;
#endif
        }

        // Resolved once on the main thread in Init — Application.persistentDataPath is main-thread-only,
        // and the writer runs on a background thread.
        private string _savePath;

        public CharacterSaveData Data { get; private set; }

        /// <summary>Invoked at the start of every save request (incl. the autosave and the shutdown flush)
        /// so live systems can sync their state into <see cref="Data"/> first — the analog of the engine's
        /// per-subsystem save functions running before the file is written.</summary>
        public Action OnBeforeSave;

        /// <summary>A save is through: true when it is on the disk, false when it could not be captured or written.
        /// Called on the main thread by <see cref="Tick"/>, so a little later than the save was asked for.</summary>
        public Action<bool> OnSaved;
        private const int SavedOutcome = 1, FailedOutcome = 2;
        private int _outcome; // of the last save, set by the writer; 0 once it has been told

        /// <summary>Called in each of the frames before a timed save with the number of the frame and how many
        /// there are: records nobody has made yet can be made a few at a time. The save still compares
        /// the whole world with them in its own frame, so nothing of these frames is taken on trust.</summary>
        public Action<int, int> OnPrepareAutoSave;
        private const int PreparationFrames = 16;
        private int _preparedFrames;

        /// <summary>While this answers true the timed save waits — the world is between two places (a
        /// journey over the world map, a map being changed) and what it would write is neither.</summary>
        public Func<bool> HoldAutoSave;

        /// <summary>Whether the world is in the middle of something that cannot be written down: a map being changed,
        /// a fade or a film with what its script does after it. Who quits then finds the last save again.</summary>
        public Func<bool> IsUnsettled;

        private float _sinceSave;
        private Thread _worker;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private CharacterSaveData _pending;

        /// <summary>Loads the save (or creates a fresh one) and starts the background writer.
        /// WebGL has no threads — writes run synchronously there (the save is small) and each one is
        /// flushed to IndexedDB (<see cref="WebGlFileSync"/>) so it survives a page reload.</summary>
        public void Init()
        {
            if (_reload.HasValue)
            {
                var next = _reload.Value;
                _reload = null;
                IsFixtureProfile = next.Fixture;
                ResumeSinglePlayer = next.SinglePlayer;
                LeftUnsaved = next.Unsaved;
                StartWriter(PathFor(next.Path, next.Story, Story), next.Snapshot, showTitle: next.Snapshot == null);
                return;
            }
            string path = Path.Combine(Application.persistentDataPath, "character.json"); // main thread
            TakeSessionOrders(out string fixture, out bool readOnly);
            if (readOnly) WritesSuppressed = true;
            if (!string.IsNullOrEmpty(fixture))
            {
                path = Path.Combine(fixture, "character.json");
                IsFixtureProfile = true;
                Debug.Log($"[SaveSystem] playing from the fixture profile '{fixture}' (read only); the player's own save is not touched.");
            }

            // Automated runs start at the world or picker selected by the harness.
            StartWriter(PathFor(path, null, Story), showTitle: !IsFixtureProfile && !readOnly);
        }

        internal void StartWriter(string path, CharacterSaveData resumed = null, bool showTitle = false)
        {
            _savePath = Path.GetFullPath(path);
            AtTitle = showTitle;
            Data = showTitle ? null : resumed ?? Load(_savePath);
            IsNewGame = Data == null;
            Data ??= new CharacterSaveData();
            Opened?.Invoke(Data);
#if !UNITY_WEBGL || UNITY_EDITOR
            _worker = new Thread(WriteLoop) { IsBackground = true, Name = "ArcanumSaveWriter", Priority = System.Threading.ThreadPriority.BelowNormal };
            _worker.Start();
#endif
        }

        /// <summary>True until a new character has entered the world and can be saved.</summary>
        public bool IsNewGame { get; private set; }

        // A selected snapshot must survive a quit during streaming without partial world capture.
        internal bool LoadingWorld { get; set; }

        internal void AcceptCharacter()
        {
            if (!IsNewGame || _isShutdown || _isAbandoned) return;
            IsNewGame = false;
            _sinceSave = 0f;
            RequestSave();
        }

        public void Tick(float deltaTime)
        {
            int outcome = Interlocked.Exchange(ref _outcome, 0);
            if (outcome != 0) OnSaved?.Invoke(outcome == SavedOutcome);
            if (IsNewGame || LoadingWorld) return;
            _sinceSave += deltaTime;
            if (_sinceSave < AutoSaveSeconds) return;
            if (HoldAutoSave != null && HoldAutoSave()) return; // written as soon as the hold is over
            if (OnPrepareAutoSave != null && _preparedFrames < PreparationFrames)
            {
                using (PrepareSaveMarker.Auto()) OnPrepareAutoSave(_preparedFrames++, PreparationFrames);
                return;
            }

            _preparedFrames = 0;
            _sinceSave = 0f;
            using (AutoSaveMarker.Auto()) RequestSave();
        }

        /// <summary>Queues an async snapshot write (cheap; the disk work happens on the background thread).
        /// On WebGL the write happens right here — there is no thread to hand it to.</summary>
        public void RequestSave()
        {
            if (!CanSave) return;
            CharacterSaveData snapshot = Capture();
            if (snapshot == null) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            Write(snapshot);
#else
            Interlocked.Exchange(ref _pending, snapshot);
            _signal.Set();
#endif
        }

        private bool CanSave => Data != null && !IsNewGame && !LoadingWorld && !_isAbandoned && !_isShutdown;

        // The game as it stands, or null when a system could not write itself down: the save before it stays.
        private CharacterSaveData Capture()
        {
            try
            {
                using (SaveCaptureMarker.Auto()) OnBeforeSave?.Invoke();
                Data.Files = Files ?? Data.Files;
                using (SaveCloneMarker.Auto()) return Data.Snapshot();
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] the game could not be written down, the save before it stays: {e}");
                Interlocked.Exchange(ref _outcome, FailedOutcome);
                return null;
            }
        }

        /// <summary>Saves and comes back when the file is written. For a system that may end a program in the background
        /// without another word (Android). It waits for the same things as the timed save, a conversation for one.</summary>
        public void SaveNow()
        {
            if (!CanSave || HoldAutoSave?.Invoke() == true) return;
            CharacterSaveData now = CaptureLast();
            _sinceSave = 0f;
            lock (_writeLock)
            {
                if (now != null) Interlocked.Exchange(ref _pending, now);
                FlushPending();
            }
        }

        /// <summary>Goes through a save once behind the loading screen and throws the result away. The first
        /// one compiles its methods and fills the tables, which would otherwise cost a frame of play a minute
        /// later. The save model is put back: what a resumed fight still has to read from it stays.</summary>
        public void Rehearse()
        {
            if (!CanSave) return;
            CharacterSaveData loaded = Data;
            Data = loaded.Clone();
            try
            {
                OnBeforeSave?.Invoke();
                Interlocked.Exchange(ref _rehearsal, Data.Snapshot());
                _signal.Set();
            }
            catch (Exception e) { Debug.LogException(e); } // the world is loaded: a failed rehearsal must not stop it
            finally { Data = loaded; }
        }

        private CharacterSaveData _rehearsal; // for the writer to serialize once and forget

        private bool _leftUnsaved;
        private volatile bool _isShutdown;
        private volatile bool _isAbandoned;

        /// <summary>The session is being thrown away to go back to the last save (Load Game, quick load):
        /// nothing more is written — not the snapshot waiting in the queue, not the flush on shutdown,
        /// which would otherwise save the very state the player is loading away from.</summary>
        public void AbandonSession()
        {
            _isAbandoned = true;
            Interlocked.Exchange(ref _pending, null);
        }

        public void Shutdown()
        {
            // Idempotent: Unity fires OnApplicationQuit AND OnDestroy on stop — the second call would
            // re-capture from an already-destroyed world and clobber the just-written save.
            if (_isShutdown) return;
            _isShutdown = true;

            if (Data != null && !IsNewGame && !LoadingWorld && !_isAbandoned)
            {
                CharacterSaveData waiting = Interlocked.Exchange(ref _pending, null);
                CharacterSaveData last = CaptureLast() ?? waiting;
                _leftUnsaved = last == null ? _outcome == FailedOutcome : !Write(last, final: true);
            }
#if !UNITY_WEBGL || UNITY_EDITOR
            _cancel.Cancel();
            _signal.Set();
            _worker?.Join(500);
#endif
        }

        // The game as it is left, or null when that would be half of a state: then the one before it stays.
        private CharacterSaveData CaptureLast()
        {
            if (IsUnsettled?.Invoke() != true) return Capture();
            Debug.Log("[SaveSystem] left while the world was changing: the save before it stays.");
            return null;
        }

        public void Dispose() => Shutdown();

        private const string BackupSuffix = ".bak";

        // A save that is there and cannot be read gives way to the one before it. One that is not there is no save,
        // whatever lies beside it: who takes the file away wants to begin anew.
        private static CharacterSaveData Load(string path)
        {
            if (!File.Exists(path)) return null;
            CharacterSaveData data = Read(path, out string error);
            if (data != null) return data;
            data = File.Exists(path + BackupSuffix) ? Read(path + BackupSuffix, out _) : null;
            Debug.LogWarning($"[SaveSystem] '{path}' cannot be read: {error}. {(data != null ? "The save before it is taken." : "There is none before it.")}");
            if (data != null) data.IsBackup = true;
            return data;
        }

        private static CharacterSaveData Read(string path, out string error)
        {
            error = null;
            try
            {
                var data = JsonConvert.DeserializeObject<CharacterSaveData>(File.ReadAllText(path));
                if (data?.HasPlayer == true) return data;
                error = "there is no character in it";
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            return null;
        }

        private void WriteLoop()
        {
            while (!_cancel.IsCancellationRequested)
            {
                _signal.WaitOne();
                CharacterSaveData rehearsal = Interlocked.Exchange(ref _rehearsal, null);
                if (rehearsal != null) Rehearse(rehearsal);
                // A request between a separate read and clear would lose the newer snapshot.
                lock (_writeLock) FlushPending();
            }
        }

        private static void Rehearse(CharacterSaveData snapshot)
        {
            try { JsonConvert.SerializeObject(snapshot, Formatting.Indented); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private readonly object _writeLock = new object();

        /// <summary>Write a snapshot to a separate directory without changing the active save slot.</summary>
        public void ExportTo(string folder)
        {
            if (IsNewGame || Data == null || string.IsNullOrEmpty(folder)) throw new InvalidOperationException("nothing to export");
            OnBeforeSave?.Invoke();
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "character.json"), JsonConvert.SerializeObject(Data.Clone(), Formatting.Indented));
        }

        // Atomic write: serialize to a temp file, then replace the real file so a crash mid-write can't
        // corrupt the save (keeps a .bak on Windows). Locked — the shutdown flush (main thread) must not
        // race the background writer on the same temp/target files.
        private bool Write(CharacterSaveData snapshot, bool final = false)
        {
            bool isWritten = WritesSuppressed || IsFixtureProfile; // as good as written: a session of the tooling
            if (!isWritten)
            {
                lock (_writeLock)
                {
                    // A shutdown snapshot always wins over a queued autosave.
                    if (_isAbandoned || (_isShutdown && !final)) return false;
                    isWritten = WriteFile(_savePath, snapshot);
                }
            }
            Interlocked.Exchange(ref _outcome, isWritten ? SavedOutcome : FailedOutcome);
            return isWritten;
        }

        public const int AutoSlot = -1;
        private const int SlotLimit = 9999;

        public readonly struct Slot
        {
            public readonly int Id;
            public readonly string Name;
            public readonly DateTime ModifiedUtc;

            internal Slot(int id, string name, DateTime modifiedUtc)
            {
                Id = id;
                Name = name;
                ModifiedUtc = modifiedUtc;
            }
        }

        // Slot names are display data. Only a bounded numeric ID can select a file.
        private string SlotPath(int id) => id == AutoSlot ? _savePath
            : id >= 0 && id < SlotLimit ? Path.Combine(Path.GetDirectoryName(_savePath), $"Slot{id:D4}.json") : null;

        private static string ReadName(string path)
        {
            // SaveName precedes the large world graph. Listing slots only reads the header.
            try
            {
                using var file = File.OpenText(path);
                using var reader = new JsonTextReader(file) { DateParseHandling = DateParseHandling.None };
                if (reader.Read() && reader.TokenType == JsonToken.StartObject && reader.Read()
                    && (string)reader.Value == "saveName" && reader.Read() && reader.Value is string name) return name;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"Cannot read save header: {e.Message}");
            }
            return Path.GetFileNameWithoutExtension(path);
        }

        // gamelib_savelist_sort pins Auto-Save above the manual list. Last Save compares dates only.
        public List<Slot> Slots()
        {
            var slots = new List<Slot>();
            string folder = Path.GetDirectoryName(_savePath);
            lock (_writeLock)
            {
                FlushPending();
                if (!Directory.Exists(folder)) return slots;
                foreach (string path in Directory.EnumerateFiles(folder, "Slot????.json"))
                {
                    string stem = Path.GetFileNameWithoutExtension(path);
                    if (stem.Length != 8 || !int.TryParse(stem.Substring(4), out int id) || id < 0 || id >= SlotLimit
                        || stem != $"Slot{id:D4}") continue;
                    slots.Add(new Slot(id, ReadName(path), File.GetLastWriteTimeUtc(path)));
                }
                slots.Sort((a, b) => a.ModifiedUtc != b.ModifiedUtc
                    ? b.ModifiedUtc.CompareTo(a.ModifiedUtc) : b.Id.CompareTo(a.Id));
                if (File.Exists(_savePath)) slots.Insert(0, new Slot(AutoSlot, "Auto-Save", File.GetLastWriteTimeUtc(_savePath)));
            }
            return slots;
        }

        public int? LastSlot()
        {
            Slot? latest = null;
            foreach (Slot slot in Slots())
                if (!latest.HasValue || slot.ModifiedUtc > latest.Value.ModifiedUtc) latest = slot;
            return latest?.Id;
        }

        public bool SaveSlot(string name, int? overwrite = null)
        {
            if (IsNewGame || LoadingWorld || _isShutdown || _isAbandoned || WritesSuppressed || IsFixtureProfile
                || string.IsNullOrWhiteSpace(name) || HoldAutoSave?.Invoke() == true) return false;
            int id = overwrite ?? FreeSlot();
            string path = SlotPath(id);
            if (path == null || File.Exists(path) != overwrite.HasValue) return false;
            CharacterSaveData snapshot = Capture();
            Interlocked.Exchange(ref _outcome, 0); // the caller tells how it went
            if (snapshot == null) return false;
            snapshot.SaveName = id == AutoSlot ? null : name.Trim();
            lock (_writeLock)
            {
                FlushPending();
                return WriteFile(path, snapshot);
            }
        }

        public bool DeleteSlot(int id)
        {
            if (WritesSuppressed || IsFixtureProfile || _isShutdown || _isAbandoned) return false;
            string path = SlotPath(id);
            if (path == null) return false;
            lock (_writeLock)
            {
                FlushPending();
                if (!File.Exists(path)) return false;
                try
                {
                    File.Delete(path);
                    File.Delete(path + BackupSuffix); // the next save under this number is another game
                    WebGlFileSync.Sync();
                    return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"Cannot delete save: {e.Message}");
                    return false;
                }
            }
        }

        // Validate the selected file before abandoning a running world. Keep the old session intact
        // on a bad slot, including JSON that deserializes as an empty root.
        internal CharacterSaveData ReadSlot(int id)
        {
            string path = SlotPath(id);
            if (path == null) return null;
            lock (_writeLock)
            {
                FlushPending();
                return Load(path);
            }
        }

        private void FlushPending()
        {
            var snapshot = Interlocked.Exchange(ref _pending, null);
            if (snapshot != null) Write(snapshot);
        }

        private static bool WriteFile(string path, CharacterSaveData snapshot)
        {
            string temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp, JsonConvert.SerializeObject(snapshot, Formatting.Indented));
                if (!File.Exists(path)) File.Move(temp, path);
#if UNITY_WEBGL && !UNITY_EDITOR
                else
                {
                    File.Move(path, path + ".previous");
                    try { File.Move(temp, path); }
                    catch
                    {
                        File.Move(path + ".previous", path);
                        throw;
                    }
                    File.Delete(path + ".previous");
                }
#else
                else File.Replace(temp, path, IsWhole(path) ? path + BackupSuffix : null, true);
#endif
                WebGlFileSync.Sync();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] '{path}' could not be written: {e.Message}");
                PutBack(path);
                return false;
            }
        }

        // A save that was cut off or blanked must not take the place of the good one before it. Its two ends tell.
        private static bool IsWhole(string path)
        {
            using FileStream file = File.OpenRead(path);
            if (file.Length < 2 || file.ReadByte() != '{') return false;
            file.Seek(-1, SeekOrigin.End);
            return file.ReadByte() == '}';
        }

        // File.Replace may stop half way, with the old save already under the name of the backup.
        private static void PutBack(string path)
        {
            try
            {
                if (!File.Exists(path) && File.Exists(path + BackupSuffix)) File.Copy(path + BackupSuffix, path);
            }
            catch (Exception e) { Debug.LogError($"[SaveSystem] '{path}' could not be put back: {e.Message}"); }
        }
    }
}
