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
        private static (string Path, bool Fixture, CharacterSaveData Snapshot, bool SinglePlayer)? _reload;

        public bool AtTitle { get; private set; }
        internal bool ResumeSinglePlayer { get; private set; }

        // The title owns only a draft. Loading replaces it, New Game keeps its gameplay choices.
        internal bool StartFromTitle(int? slot = null)
        {
            if (!AtTitle || _isShutdown || _isAbandoned) return false;
            if (slot.HasValue)
            {
                var snapshot = ReadSlot(slot.Value);
                if (snapshot == null) return false;
                Data = snapshot;
                IsNewGame = false;
            }
            AtTitle = false;
            _sinceSave = 0f;
            return true;
        }

        internal void PrepareTitle(bool save, bool singlePlayer)
        {
            _reload = (_savePath, IsFixtureProfile, null, singlePlayer);
            if (!save) AbandonSession();
            Shutdown();
        }

        internal bool PrepareLoad(int id)
        {
            if (_isShutdown || _isAbandoned) return false;
            var data = ReadSlot(id);
            if (data == null) return false;
            _reload = (_savePath, IsFixtureProfile, data, false);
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

        /// <summary>While this answers true the timed save waits — the world is between two places (a
        /// journey over the world map, a map being changed) and what it would write is neither.</summary>
        public Func<bool> HoldAutoSave;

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
                StartWriter(next.Path, next.Snapshot, showTitle: next.Snapshot == null);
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
            StartWriter(path, showTitle: !IsFixtureProfile && !readOnly);
        }

        internal void StartWriter(string path, CharacterSaveData resumed = null, bool showTitle = false)
        {
            _savePath = Path.GetFullPath(path);
            AtTitle = showTitle;
            Data = showTitle ? null : resumed ?? Load(_savePath);
            IsNewGame = Data == null;
            Data ??= new CharacterSaveData();
#if !UNITY_WEBGL || UNITY_EDITOR
            _worker = new Thread(WriteLoop) { IsBackground = true, Name = "ArcanumSaveWriter" };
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
            if (IsNewGame || LoadingWorld) return;
            _sinceSave += deltaTime;
            if (_sinceSave < AutoSaveSeconds) return;
            if (HoldAutoSave != null && HoldAutoSave()) return; // written as soon as the hold is over
            _sinceSave = 0f;
            using (AutoSaveMarker.Auto()) RequestSave();
        }

        /// <summary>Queues an async snapshot write (cheap; the disk work happens on the background thread).
        /// On WebGL the write happens right here — there is no thread to hand it to.</summary>
        public void RequestSave()
        {
            if (Data == null || IsNewGame || LoadingWorld || _isAbandoned || _isShutdown) return;
            using (SaveCaptureMarker.Auto()) OnBeforeSave?.Invoke();
            CharacterSaveData snapshot;
            using (SaveCloneMarker.Auto()) snapshot = Data.Clone();
#if UNITY_WEBGL && !UNITY_EDITOR
            Write(snapshot);
#else
            Interlocked.Exchange(ref _pending, snapshot);
            _signal.Set();
#endif
        }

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
                try { OnBeforeSave?.Invoke(); }
                catch (Exception e) { Debug.LogError($"[SaveSystem] pre-save sync failed on shutdown: {e.Message}"); }
                Interlocked.Exchange(ref _pending, null);
                Write(Data.Clone(), final: true);
            }
#if !UNITY_WEBGL || UNITY_EDITOR
            _cancel.Cancel();
            _signal.Set();
            _worker?.Join(500);
#endif
        }

        public void Dispose() => Shutdown();

        private static CharacterSaveData Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string json = File.ReadAllText(path);
                if (string.IsNullOrEmpty(json)) return null;
                var data = JsonConvert.DeserializeObject<CharacterSaveData>(json);
                return data?.HasPlayer == true ? data : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SaveSystem] load failed: {e.Message}");
                return null;
            }
        }

        private void WriteLoop()
        {
            while (!_cancel.IsCancellationRequested)
            {
                _signal.WaitOne();
                // A request between a separate read and clear would lose the newer snapshot.
                lock (_writeLock) FlushPending();
            }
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
        private void Write(CharacterSaveData snapshot, bool final = false)
        {
            if (WritesSuppressed || IsFixtureProfile) return;
            lock (_writeLock)
            {
                // A shutdown snapshot always wins over a queued autosave.
                if (_isAbandoned || (_isShutdown && !final)) return;
                WriteFile(_savePath, snapshot);
            }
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
            int id = 0;
            if (overwrite.HasValue) id = overwrite.Value;
            else
            {
                foreach (Slot slot in Slots()) id = Math.Max(id, slot.Id + 1);
            }
            string path = SlotPath(id);
            if (path == null || File.Exists(path) != overwrite.HasValue) return false;
            OnBeforeSave?.Invoke();
            var snapshot = Data.Clone();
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
                else File.Replace(temp, path, path + ".bak", true);
#endif
                WebGlFileSync.Sync();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] write failed: {e.Message}");
                return false;
            }
        }
    }
}
