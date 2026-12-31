using System.Collections;
using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Formats.Tiles;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Combat;
using Arcanum.Script;
using Arcanum.World;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Milestone-2 demo: loads one or more adjacent Arcanum sectors and renders their
    /// terrain + objects (walls, doors, scenery) + roofs, stitched at their true map
    /// positions, with a pan/zoom camera (<see cref="IsoCameraController"/>) to roam.
    /// Sectors come from the game module archive (<c>modules/Arcanum.dat</c>); art and
    /// <c>.mes</c> tables from <c>arcanum2.dat</c>. Both auto-located via <see cref="GameDataLocator"/>.
    /// </summary>
    public sealed partial class ArcanumSectorDemo : MonoBehaviour, Character.IDialogHost
    {
        [Header("Source archives (auto-located if left at defaults)")]
        public string AssetsArchive = "arcanum2.dat";
        public string ModuleArchive = "modules/Arcanum.dat";

        [Header("Map")]
        [Tooltip("How many sectors out from the centre to also load (0 = single sector, 1 = up to 3×3).")]
        [Min(0)] public int SectorRadius = 1;

        [Tooltip("Batch each sector's 4096 terrain tiles into ONE mesh (atlas-packed) instead of " +
                 "4096 GameObjects — makes multi-sector smooth. Turn off to fall back to per-tile sprites.")]
        public bool BatchTerrain = true;

        [Header("Layers")]
        public bool ShowObjects = true;
        public bool ShowRoofs = true;

        [Header("Day / night")]
        [Tooltip("Multiplier on the original's game clock (8 game seconds a real second: a game hour is 7.5 real " +
                 "minutes). 1 = the original; raise it only to watch a day go by.")]
        public float ClockSpeed = 1f;

        [Tooltip("Animate multi-frame object sprites (lantern/torch flames, fires, fountains, flags).")]
        public bool AnimateScenery = true;
        [Tooltip("Hide projectile scenery (Tesla bolts, fireballs, bullets, thrown weapons) — combat " +
                 "effects that were saved into this sector mid-flight and aren't real scenery.")]
        public bool HideProjectiles = true;

        [Header("View")]
        public Color BackgroundColor = new Color(0.04f, 0.04f, 0.06f, 1f);

        [Tooltip("Log every portal's art id / type / frame / hotspot on load — for diagnosing door rendering.")]
        public bool LogPortals = false;

        [Tooltip("World-units above an object where script FLOAT_LINE/PRINT_LINE text appears.")]
        public float FloatTextHeight = 1.5f;

        [Tooltip("Log each object heartbeat that runs (with distance) + scripted off/kill — for debugging self-gating NPCs.")]
        public bool LogHeartbeats = false;
        public bool LogTileScripts = false; // diagnose tile-script registration + firing (player + followers)

        internal const float PixelsPerUnit = 100f;
        private const int SectorTiles = SectorTerrain.Size; // 64
        private const int OF_NoBlock = 0x400;               // OBJ_F_FLAGS bit: object doesn't block movement
        private const int OF_Off = 0x2;                     // OBJ_F_FLAGS bit: object is switched off (hidden)
        private const int OF_Invulnerable = 0x400000;       // OBJ_F_FLAGS bit: damage-immune (obj_flags.h:33)
        private const int OF_ClickThrough = 0x800;          // OBJ_F_FLAGS bit: cursor ignores it (trees, ground clutter)
        private const int DeadHpDamage = 1000;              // OBJ_F_HP_DAMAGE ≥ this ⇒ placed dead (real max HP never near it; kill sentinel = 32000)
        private const int ArtFrameShift = 14;               // ART_ID_FRAME_SHIFT (generic art-id frame, 5 bits)

        // Shared rendering state, set up once and reused across every loaded sector.
        private DatVirtualFileSystem _vfs;
        internal Mods.GameFiles Files { get; private set; }
        private TimeOfDay _timeOfDay;
        private NocturnalController _nocturnal;

        [Tooltip("Pack object/critter sprites into a shared texture atlas. MEASURED to give ~0 draw-call " +
                 "reduction on its own (the scene is depth-interleaved with terrain meshes/shadows/lights, so " +
                 "the 2D renderer can't form contiguous same-atlas runs). Kept off; it's a building block for " +
                 "the depth-buffer mesh approach (documentation_unity/terrain-rendering.md). Leave off unless experimenting.")]
        public bool UseSpriteAtlas = false;

        // Decoded art + the sprites built from it. Art is map-independent, so this cache deliberately
        // OUTLIVES sector unloads and map transitions — it used to be six dictionaries and an atlas field
        // right here, which made a global resource look like world state and left it with no owner to
        // measure or free it. See Scripts/World/ArtCache.cs (namespace Arcanum.Runtime.Art).
        private ArtCache _art;

        /// <summary>The session-wide art cache (decoded <c>.art</c> + built sprites), shared with the UI.</summary>
        public ArtCache Art => _art;

        private Vector3? _playerFocus; // where the player spawned, so the camera opens on them
        private WorldObject _playerObject; // the player's inventory holder
        private Character.Party _party;    // the travelling party (local player + recruited followers)
        private WorldSimulation _sim;      // central per-frame/heartbeat driver (effect ticks, fatigue regen)
        private bool _worldReady;
        private QuestDebugPanel _questDebug;  // F2 debug panel to seed/inspect quest state
        [ApanasikDI.Inject] private UI.WindowsManager _windows;  // UGUI window manager for popup windows (inventory, etc.)
        [ApanasikDI.Inject] private ClientSettings _settings;
        [ApanasikDI.Inject] private Controls.GameInput _input;
        [ApanasikDI.Inject] private Controls.InputMap _keys;
        [ApanasikDI.Inject] private UI.ScreenFader _fader;
        [ApanasikDI.Inject] private UI.InterfaceHud _hud;          // main interface HUD; dialog renders into its rotwin area
        [ApanasikDI.Inject] private Character.LocalPlayer _localPlayer;  // controlled PC's character data
        [ApanasikDI.Inject] private SpellVfxPlayer _vfx;                 // pooled spell projectile/impact visuals
        [ApanasikDI.Inject] private Character.GameState _gameState;     // global flags/vars/story state (persisted)
        [ApanasikDI.Inject] private GameEvents _events;                  // semantic gameplay moments (audio et al. subscribe)
        [ApanasikDI.Inject] private Audio.AudioService _audio;           // fed the listener position each frame
        [ApanasikDI.Inject] private Saves.SaveSystem _saves;            // character persistence
        [ApanasikDI.Inject] private Cutscenes _cutscenes;                // fades, films and slides
        [ApanasikDI.Inject] private TownMapBook _townMaps;
        [ApanasikDI.Inject] private Hotkeys _hotkeys;
        [ApanasikDI.Inject] private Targeting _targeting;                 // what waits for a click
        [ApanasikDI.Inject] private GameTexts _texts;                     // the message files
        [ApanasikDI.Inject] private GameTables _tables;                   // rules, spells, maps, quests
        [ApanasikDI.Inject] private ObjectArt _pictures;                  // the picture of a thing by its art number
        [ApanasikDI.Inject] private Character.HeroIdentity _hero;         // race, gender, background, portrait
        [ApanasikDI.Inject] private CharacterCreation _creation;
        [ApanasikDI.Inject] private RandomEncounters _encounters;         // the meetings on the way
        [ApanasikDI.Inject] private Crafting _crafting;
        [ApanasikDI.Inject] private ScriptEffects _scriptEffects;         // visual effects that scripts hang on things
        [ApanasikDI.Inject] private ScriptHost _scripts;                  // what a script can ask and order
        [ApanasikDI.Inject] private ItemRules _itemRules;                 // where a thing may go
        [ApanasikDI.Inject] private ItemPictures _itemPictures;           // things in a pack and on a figure
        [ApanasikDI.Inject] private Packs _packs;                         // the moving of things
        [ApanasikDI.Inject] private ProtoLibrary _protos;                 // the prototypes
        [ApanasikDI.Inject] private UI.HudMessages _messages;             // what the message window is given to say
        [ApanasikDI.Inject] private SectorFiles _sectorFiles;
        [ApanasikDI.Inject] private ObjectBuilder _objects;               // makes the things of the scene
        [ApanasikDI.Inject] private SectorLoader _sectors;                // brings the sectors in
        [ApanasikDI.Inject] private SpellTargets _spellTargets;           // whom a spell reaches
        [ApanasikDI.Inject] private SpellCasts _casts;                    // spells on their way
        [ApanasikDI.Inject] private SpellPictures _spellPictures;
        [ApanasikDI.Inject] private SpellEffects _spellEffects;           // what a spell does to the world
        [ApanasikDI.Inject] private SpellLook _look;                      // shape and visibility under spells
        [ApanasikDI.Inject] private Hazards _hazards;                     // fire and ice on the ground
        [ApanasikDI.Inject] private WorldAreas _areas;                    // the places of the world map
        [ApanasikDI.Inject] private WorldTravel _travel;
        [ApanasikDI.Inject] private FollowerOrders _followerOrders;
        [ApanasikDI.Inject] private WorldMaterials _materials;
        [ApanasikDI.Inject] private WorldLight _light;
        [ApanasikDI.Inject] private SunShadows _sunShadows;
        [ApanasikDI.Inject] private ApanasikDI.ComponentFactory _components; // for what is added to the scene while it runs

        /// <summary>The save system (for tooling: which profile is being played, exporting one).</summary>
        public Saves.SaveSystem SaveProfile => _saves;

        // ── streaming ──
        private LoadedMap _map = new LoadedMap();
        private PlayerController _playerCtrl;
        private PlayerPointer _playerPointer;
        private IsoCameraController _camController;

        // ── map transitions ── (see documentation_unity/saves.md)
        private bool _quickSavePending;                                     // a quick save asked for while the party was being put down
        private bool _keepUnconsciousOnJump;
        private JumpPoint? _pendingJump;                                    // a triggered transition, handled by StreamLoop (serialized with streaming)
        private bool _transitioning;                                        // true while a map is being torn down + reloaded
        private Vector2Int _prevPlayerTile;                                 // last tile the player occupied (fire jumps on tile entry)
        private HoverController _hoverCtrl;
        private WalkabilityOverlay _walkOverlay;
        private ScriptVm _scriptVm;                                        // runs object SAP_USE scripts (e.g. door teleporters)
        private ScriptDatabase _scriptDb;                                  // all .scr preloaded + parsed at startup (cached by num)

        // Diagnostics (logged once after loading).

        // The built-in default sprite material (captured warm); batched-terrain meshes copy it so
        // they reuse an already-compiled shader variant instead of a cold runtime one.
        private Material _spriteDefaultMaterial;

        private string _assetsPath;

        /// <summary>The mounted game-data VFS — shared with the UI (registered in the DI container).</summary>
        public DatVirtualFileSystem Vfs => _vfs;

        // Mount in Awake (not Start) so the DI initializer, which runs first, can register the VFS for
        // the UI before any Start() runs.
        private void Awake()
        {
            Arcanum.World.GameDataProviders.ApplySavedRoot(); // a folder chosen in the data-boot scene applies here too
            _assetsPath = GameDataLocator.Find(AssetsArchive);
            string modulePath = GameDataLocator.Find(ModuleArchive);
            // Found is not readable: Android shows a file to a game that has no file access and then
            // refuses to open it (GameDataManifest).
            if (_assetsPath != null && modulePath != null
                && !(Arcanum.World.GameDataManifest.CanRead(_assetsPath) && Arcanum.World.GameDataManifest.CanRead(modulePath)))
            {
                _assetsPath = null;
            }
            if (_assetsPath == null || modulePath == null)
            {
                enabled = false; // there is nothing to run, and nobody injects anything here
                // A player build boots through the data-gate scene; if this scene was entered without the
                // data (WebGL cold start, direct scene load), send them there instead of dying.
                if (UnityEngine.SceneManagement.SceneUtility.GetBuildIndexByScenePath("DataBoot") >= 0 ||
                    Application.CanStreamedLevelBeLoaded("DataBoot"))
                {
                    UnityEngine.SceneManagement.SceneManager.LoadScene("DataBoot");
                    return;
                }
                Debug.LogError($"{nameof(ArcanumSectorDemo)}: could not locate '{AssetsArchive}' and/or " +
                               $"'{ModuleArchive}'. Set the paths or copy the .dat files into <project>/GameData/.", this);
                return;
            }

            Files = new Mods.GameFiles(Path.GetDirectoryName(_assetsPath));
            _vfs = Files.Vfs;

            // Built here, right after the mounts, so it is available to everything that boots later
            // (GameInitializer registers it for injection) — not in SetupResolvers, which runs mid-boot.
            _art = new ArtCache(_vfs, PixelsPerUnit, UseSpriteAtlas);
        }

        private void Start()
        {
            _components.Add<Combat.CombatHud>(gameObject); // over-head bars + AP/turn UI
            _components.Add<UI.GameCursor>(gameObject); // the engine's pointer art
            if (_sim == null) _sim = gameObject.AddComponent<WorldSimulation>(); // central effect-tick / heartbeat driver
            // Phase zero may already have built the spell catalogue before this component starts.
            _sim.Maintenance = Character.Casting.Maintenance;
            // Freeze real-time regen / effect ticks during turn-based combat — game time advances per turn there,
            // so fatigue shouldn't recover (and buffs shouldn't expire) while the player deliberates.
            // A saved NPC may register several frames before the player or another follower.
            // Resume all deadlines together once the initial sector rings and party are ready.
            _sim.IsPaused = () => !_worldReady || IsCreatingCharacter || Combat.TurnBasedActive;
            _sim.OnPoisonDeath = target => FinalizeSpellDeath(target, null);
            _sim.OnStrengthChanged = OnCarrierStrengthChanged;
            // The world is loaded by the async boot systems below, driven by GameBoot (set up in GameInitializer).
        }

        /// <summary>The world's boot systems for <see cref="Boot.GameBoot"/>: resolvers + scripts init in
        /// parallel (phase 0), then the world streams in (phase 1). The game is shown when all are ready.</summary>
        public System.Collections.Generic.IEnumerable<Boot.IGameSystem> CreateBootSystems()
        {
            return new Boot.IGameSystem[]
            {
                new Boot.DelegateGameSystem("Art & data", 0, InitResolversSystem),
                new Boot.DelegateGameSystem("Scripts", 0, InitScriptsSystem),
                new Boot.DelegateGameSystem("World", 1, InitWorldSystem),
            };
        }

        // Phase 0 — parse the .mes art resolvers + map list, set up day/night. Pure-data parse on the main
        // thread (it's quick); CreateDayNight makes Unity objects so it must stay here too.
        private IEnumerator InitResolversSystem(System.Action<float> progress)
        {
            Files.Require();
            SetupResolvers();
            CreateDayNight();
            if (_timeOfDay) _timeOfDay.Calendar.StartYear = _tables.StartYear;
            progress(1f);
            yield break;
        }

        // Phase 0 — parse all ~2,400 .scr off the main thread (no startup hitch), then publish on the main
        // thread. WebGL has no threads (a Task.Run work item would never execute and the boot would hang
        // waiting on it) — parse synchronously there; it's a one-time hitch behind the loading screen.
        private System.Threading.Tasks.Task<ScriptDatabase> _bootData;
        public long PreloadMilliseconds { get; private set; }

        private IEnumerator InitScriptsSystem(System.Action<float> progress)
        {
            DatVirtualFileSystem vfs = _vfs;
#if UNITY_WEBGL && !UNITY_EDITOR
            _scriptDb = ScriptDatabase.Load(vfs, ReportUnreadable);
#else
            var task = _bootData = System.Threading.Tasks.Task.Run(() =>
            {
                ScriptDatabase scripts = ScriptDatabase.Load(vfs, ReportUnreadable);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    vfs.Preload(path => path.EndsWith(".sec", System.StringComparison.Ordinal)
                        || path.StartsWith("art/tile/", System.StringComparison.Ordinal), 16 * 1024 * 1024);
                }
                catch (IOException) { /* Unavailable records still use the ordinary on-demand reader. */ }
                PreloadMilliseconds = timer.ElapsedMilliseconds;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR)
                WarmSaveMethods();
#endif
                return scripts;
            });
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw task.Exception; // surfaced by GameBoot as a failed system
            _scriptDb = task.Result;
            _bootData = null;
#endif
            WireCombat();
            Debug.Log($"Scripts: cached {_scriptDb.Count}" + (_scriptDb.FailedCount > 0 ? $" ({_scriptDb.FailedCount} failed to parse)" : "") + ".");
            progress(1f);
            yield break; // keeps the method an iterator in the WebGL variant too (no awaited task there)
        }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR)
        // The first minute save otherwise compiles the snapshot path on the game thread.
        // On Windows Mono resolving a managed entry point triggers JIT compilation. Never
        // call or keep the pointer. The boot worker must not touch the live save or world.
        private static void WarmSaveMethods()
        {
            Warm(typeof(ArcanumSectorDemo), nameof(CaptureWorldToSave), nameof(CaptureWorldToSaveNow),
                nameof(CaptureMagickState), nameof(CapturePlayerScripts), nameof(CaptureSpellGraph),
                                nameof(CaptureActor), nameof(FlushTree), nameof(FlushAlone), nameof(FlushHeldItems));
            Warm(typeof(TownMapBook), nameof(TownMapBook.Capture));
            Warm(typeof(SectorFiles), nameof(SectorFiles.Capture));
            Warm(typeof(Hotkeys), nameof(Hotkeys.Save));
            Warm(typeof(Saves.WorldDeltas), nameof(Saves.WorldDeltas.Flush), nameof(Saves.WorldDeltas.WriteTo));
            Warm(typeof(Saves.SaveSystem), nameof(Saves.SaveSystem.RequestSave));
            Warm(typeof(Saves.PlayerSaveMapper), nameof(Saves.PlayerSaveMapper.Capture));
            Warm(typeof(Saves.CharacterSaveData), nameof(Saves.CharacterSaveData.Clone));
            Warm(typeof(Saves.WorldSaveData), nameof(Saves.WorldSaveData.Clone));
            Warm(typeof(Saves.PlayerSaveData), nameof(Saves.PlayerSaveData.Clone));
            Warm(typeof(Saves.ItemRecord), nameof(Saves.ItemRecord.Clone));
            Warm(typeof(Saves.WorldItemRecord), nameof(Saves.WorldItemRecord.Clone));
            Warm(typeof(Saves.ObjectDelta), nameof(Saves.ObjectDelta.Clone));
            Warm(typeof(Saves.WorldItemStore), nameof(Saves.WorldItemStore.WriteTo));
            Warm(typeof(Saves.SpellSaveMapper), nameof(Saves.SpellSaveMapper.CaptureRuns),
                nameof(Saves.SpellSaveMapper.CaptureStatus), nameof(Saves.SpellSaveMapper.CaptureEffects));

            static void Warm(System.Type type, params string[] methods)
            {
                const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.DeclaredOnly
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
                foreach (string name in methods)
                {
                    try
                    {
                        var method = type.GetMethod(name, Flags);
                        if (method != null && !method.ContainsGenericParameters) method.MethodHandle.GetFunctionPointer();
                    }
                    catch (System.Reflection.AmbiguousMatchException) { /* Leave overloads to normal dispatch. */ }
                    catch (System.NotSupportedException) { return; }
                }
            }
        }
#endif

        // Phase 1 — stream the initial sector window, spawn the player, frame the camera, start streaming.
        // Runs after phase 0, so the resolvers it renders with are ready.
        private IEnumerator InitWorldSystem(System.Action<float> progress)
        {
            yield return null; // let Camera.main/Screen settle before FrameCamera
            if (_saves != null) _saves.Files = Saves.DataSet.Of(_vfs);
            if (AtTitle)
            {
                if (_timeOfDay) _timeOfDay.Paused = true;
                // The fade canvas outlives the ending scene and blocks clicks above the title.
                _fader.SetClear();
                Files.Started();
                yield return _cutscenes.ShowStartupMovies();
                BootMenuChanged?.Invoke(true);
                UI.MainMenuWindow menu = _windows.OpenWindow<UI.MainMenuWindow>();
                while (AtTitle) yield return null;
                menu.Close();
                BootMenuChanged?.Invoke(false);
            }
            if (_saves != null) _saves.OnPrepareAutoSave = PrepareWorldForSave;
            if (_saves != null) _saves.OnBeforeSave = CaptureWorldToSave; // sync world state into every save
            if (_saves != null) _saves.HoldAutoSave = () => _travel.IsActive || IsInConversation || _saves.IsUnsettled();
            if (_saves != null) _saves.IsUnsettled = () => IsChangingMap || _cutscenes.IsAhead;
            if (_saves != null) _saves.OnSaved = ReportSave;
            _worldDeltas.PixelsPerUnit = PixelsPerUnit; // for transform→tile conversion at flush

            // Resume from the save session (map + global tile + clock) when one exists — the analog of the
            // engine loading Save\Current over the module; else parse the inspector's start sector.
            Vector2Int? resumeTile = null;
            var startTile = new Vector2Int(SectorTiles / 2, SectorTiles / 2);
            Saves.WorldSaveData session = _saves != null && !_saves.IsNewGame ? _saves.Data.World : null;
            _worldItems.LoadFrom(session);
            _locationScripts.Clear();
            if (session?.LocationScripts != null)
                foreach (Saves.LocationScriptRecord record in session.LocationScripts)
                    if (!string.IsNullOrEmpty(record?.Map)) _locationScripts[(record.Map, record.Tile, record.Key)] = record;
            _worldProps.Clear();
            if (session?.Props != null)
                foreach (Saves.WorldPropRecord record in session.Props)
                    if (!string.IsNullOrEmpty(record?.Oid)) _worldProps[record.Oid] = record;
            _worldActors.Clear();
            if (session?.Actors != null)
                foreach (Saves.WorldActorRecord record in session.Actors)
                    if (!string.IsNullOrEmpty(record?.Oid)) _worldActors[record.Oid] = record;
            if (session != null && !string.IsNullOrEmpty(session.Map))
            {
                _map = MakeMap(session.Map, new Vector2Int(session.GlobalX / SectorTiles, session.GlobalY / SectorTiles));
                _worldDeltas.LoadFrom(session);
                RestoreScriptCalls(session);
                if (session.ClockSectors != null)
                    foreach (var pair in session.ClockSectors) _clockSectors[pair.Key] = new HashSet<long>(pair.Value);
                RestoreBlasts(session);
                _hotkeys.Restore(session);
                _generators.Load(session.MonsterGenerators);
                _encounters.Restore(session);
                _townMaps.Restore(session);
                _sectorFiles.Restore(session);
                RestoreMapArrival(session);
                resumeTile = new Vector2Int(session.GlobalX - _map.Centre.x * SectorTiles,
                                            session.GlobalY - _map.Centre.y * SectorTiles);
                Debug.Log($"[Save] Resuming in '{_map.Folder}' at global ({session.GlobalX},{session.GlobalY}).", this);
            }
            else
            {
                _mapEnteredAtMs = 0; // a new game: on this map since the clock began
                MapListEntry first = StartMap ?? throw new InvalidDataException("no map of the story is the one it begins on");
                _map = MakeMap(("maps/" + first.Name).ToLowerInvariant(), new Vector2Int((int)(first.X / SectorTiles), (int)(first.Y / SectorTiles)));
                startTile = new Vector2Int((int)(first.X % SectorTiles), (int)(first.Y % SectorTiles)); // mainmenu_ui.c:1651
            }

            if (_saves == null || _saves.IsNewGame)
            {
                IsCreatingCharacter = true;
                if (_timeOfDay) _timeOfDay.Paused = true;
                CreatePlayerData();
                BootMenuChanged?.Invoke(true);
                yield return _creation.Run();
                if (_returningToTitle) yield break;
                if (_cutscenes.BeginsWithIntro) yield return _cutscenes.RunIntro();
                BootMenuChanged?.Invoke(false);
                _fader.SetClear();
            }

            yield return _sectors.IndexMobiles(opensMap: true);

            LoadJumpPoints();

            // Stream the initial window in, nearest ring first; spawn the player once the centre is up.
            for (int ring = 0; ring <= SectorRadius; ring++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring) continue; // this ring only
                        yield return _sectors.Load(dx, dy);
                    }

                if (ring == 0)
                {
                    if (!_map.Sectors.ContainsKey(Vector2Int.zero))
                    {
                        // It is there and cannot be read. To begin somewhere else would put the save there as well.
                        if (_map.FailedSectors.Contains(Vector2Int.zero))
                            throw new InvalidDataException($"the place where the party stands cannot be read ({_map.Folder}, sector {_map.Centre.x},{_map.Centre.y})");
                        // Nor when it is not there at all: a save of a mod that is switched off now.
                        if (!string.IsNullOrEmpty(session?.Map))
                            throw new InvalidDataException($"the place where the party stands is not in the files of the game ({_map.Folder}). {_saves.FileDifference(_saves.Data)}".TrimEnd());
                        throw new InvalidDataException($"the place where the story begins is not in the files of the game ({_map.Folder})");
                    }
                    SpawnPlayer(startTile);
                    RecruitLoadedFollowers(); // ring-0 followers streamed in before _party existed (see method)
                    if (resumeTile != null) WarpPlayer(resumeTile.Value);      // resume where the save left off
                    if (session != null && _timeOfDay != null)
                    {
                        if (session.CalendarDays >= 0) _timeOfDay.Calendar.Set(session.CalendarDays, session.CalendarMs);
                        else if (session.Hour >= 0f) _timeOfDay.Hour = session.Hour; // legacy hour-only session
                    }
                    else if (_timeOfDay != null) _timeOfDay.Hour = _tables.StartHour; // a new game: gameinit.c:113
                    var (mn, mx) = WorldBounds();
                    FrameCamera(mn, mx);
                }
                progress((ring + 1f) / (SectorRadius + 1f));
            }

            RestoreFollowers(); // whose sector broke off after they had joined
            // The next save writes the companions down as they stand: half restored they would replace what it holds.
            if (_companionFault != null) throw new InvalidDataException($"a companion cannot be brought back ({_companionFault.Message})", _companionFault);
            RefreshWalkabilityOverlay();
            RespawnMissingFollowers(); // followers whose home map isn't loaded rejoin beside the PC
            if (session != null && LocalCritter is Character.PlayerCharacter restoredPlayer)
            {
                RestoreMagickState(_saves.Data.Player, restoredPlayer);
                if (_saves.Data.Player.ArtId.HasValue) SetSpellArt(_playerObject, _saves.Data.Player.ArtId.Value);
                QueueSpellGraph(session, () =>
                {
                    restoredPlayer.Stats.HpDamage = _saves.Data.Player.HpDamage;
                    restoredPlayer.Stats.FatigueDamage = _saves.Data.Player.FatigueDamage;
                    _look.ShowFlags(_playerObject);
                });
            }
            RestoreLoadedWorldItems();
            PatchParty();
            RebindFollowerControllers();
            if (session?.CombatTurn != null && Combat.Mode == CombatMode.TurnBased && LocalCritter != null)
            {
                Character.Critter current = session.CombatTurn == "PLAYER" ? LocalCritter : _map.State.ByOid(session.CombatTurn)?.EnsureCritter();
                if (current != null)
                {
                    CombatEngaged = true;
                    _playerObject.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
                    Combat.RestorePlayerMode(LocalCritter, current, session.CombatAp, session.CombatTurnSequence);
                }
            }
            Debug.Log($"{nameof(ArcanumSectorDemo)}: streamed {_map.Sectors.Count} sector(s) (radius {SectorRadius}). " +
                      $"Objects placed — {_map.Counts.Walls} walls, {_map.Counts.Scenery} scenery, {_map.Counts.Portals} portals, " +
                      $"{_map.Counts.Critters} critters; {_map.Counts.Unresolved} unresolved. " +
                      $"{_map.State.BlockedCount} blocked tiles, {_map.State.Objects.Count} world objects, " +
                      $"{_map.Counts.Lights} lights.", this);
            string blends = _sectors.DescribeMissingBlends();
            if (blends != null) Debug.Log($"[Tiles] {blends}", this);

            _worldReady = true;
            RestoreThrownItems();
            RestoreClockSectors();
            StartCoroutine(StreamLoop()); // keep the window loaded around the player as it moves
            _sim?.Every(AiSweepSeconds, TickStandpoints); // forced pass before FIRST_HEARTBEAT
            _sim?.Every(AiSweepSeconds, TickObjectHeartbeats); // object/AI heartbeats, on the central sim driver
            _sim?.Every(AiSweepSeconds, TickKosPerception); // NPCs spot the player and decide kill-on-sight (ai_check_kos), each on its AI tick
            _sim?.Every(AiSweepSeconds, PumpScriptTimeEvents); // delayed CALL_SCRIPT_IN/_AT on the game clock (timeevent_ping fires them the frame they fall due)
            _sim?.Every(0.25f, _encounters.Tick); // TIMEEVENT_TYPE_RANDOM_ENCOUNTER on the game clock (wmap_rnd.c)
            _sim?.Every(0.5f, RestorePendingSpellGraph);
            _sim?.Every(0.5f, RestoreLoadedWorldItems);
            _sim?.Every(0.5f, TickWaitingFollowers);
            _sim?.Every(0.125f, ProcessSceneryRespawns);
            _sim?.Every(0.125f, ProcessLockTimers);
            _sim?.Every(0.5f, ProcessRestocks);       // TIMEEVENT_TYPE_NPC_RESPAWN: shop and container restock
            _sim?.Every(0.5f, ProcessDecay);          // TIMEEVENT_TYPE_DECAY_DEAD_BODIE: bodies and pools of blood
            _sim?.Every(0.125f, ProcessBlasts);       // TIMEEVENT_TYPE_TRAPS: a laid charge goes off
            _sim?.Every(0.5f, TickNewspapers);
            _sim?.Every(0.5f, RetryPendingFollowerBindings);
            _sim?.Every(0.5f, RegenWildNpcs);          // TIMEEVENT_TYPE_RESTING: wild NPCs heal per game hour
            IsCreatingCharacter = false;
            WarmSpeech();
            if (_saves != null) _saves.LoadingWorld = false;
            if (_saves?.Data?.IsBackup == true)
                _messages.Warn(_texts.Own("The last save is damaged. The one before it has been loaded."));
            if (_saves != null && _saves.IsNewGame)
            {
                _saves.Data.Player.Portrait = _hero.Portrait;
                _saves.Data.Player.PlayerName = _hero.Name;
                _saves.AcceptCharacter();
            }
            else _saves?.Rehearse();
            progress(1f);
        }

        // Shutdown, NOT a map change: the pictures serve all maps of a session, and go here.
        private void OnDestroy()
        {
            // Each for itself: a static hook that stays set would keep this whole world alive.
            if (_transitioning) // Unity does not run the finally of a coroutine it drops
            {
                _keys.PopContext(Controls.InputContext.Cutscene);
                _fader.Release();
            }
            if (_menuHoldsTime) Time.timeScale = 1f; // a load or a quit from the menu takes the world away under it
            Step(() => _sectors?.Dispose());
            Step(ClearMagickRuntime);
            Step(() => Combat.TurnStarted -= OnTurnStarted);
            Step(LeaveRules);
            Step(DisposePictures);
            if (_speechLetters) Destroy(_speechLetters);
            Step(() => Files?.Leave());
            DatVirtualFileSystem mounted = _vfs;
            if (_bootData != null && !_bootData.IsCompleted)
                _bootData.ContinueWith(_ => mounted.Dispose(), System.Threading.Tasks.TaskScheduler.Default);
            else mounted?.Dispose();
        }

        private void DisposePictures()
        {
            foreach (SectorHandle handle in _map.Sectors.Values) handle.Terrain?.Dispose();
            _art?.Dispose();
            _art = null;
        }

        // Fires a map transition when the player steps onto a jump-point tile. Detection only — the actual
        // teardown/reload runs in StreamLoop (TransitionTo), so it never races an in-flight sector load.
        // Upload any sprite-atlas pages written this frame (cheap when nothing changed), before rendering,
        // and the light once everything has moved.
        private void LateUpdate()
        {
            _art?.ApplyDirty();
            ShowHousesAndWater();
            _light?.Lay();
            _sunShadows?.Lay();
        }

        // The main menu stops the game: mainmenu_ui_start raises the time events' pause counter
        // (mainmenu_ui.c:1561, retail 0x5411A9) and timeevent_ping then advances neither the game clock
        // nor the animation clock (sub_45B300, timeevent.c:827-840) — the hour, every timed event and
        // every animation stand still until the menu closes (0x54157D). No other window does this: the
        // clock runs on under a dialog, the inventory, the sheet, the logbook, the maps and barter.
        private bool _menuHoldsTime;

        private void HoldTimeUnderTheMainMenu()
        {
            bool held = _playerObject && (_cutscenes.IsAhead || _gameEnds || _cutscenes.IsSlideShowOn || (_windows != null && _windows.IsWindowOpen<UI.MainMenuWindow>()));
            if (held) Time.timeScale = 0f; // every frame: whatever else restores the scale must not lift it
            else if (_menuHoldsTime) Time.timeScale = 1f;
            _menuHoldsTime = held;
        }

        /// <summary>Whether the main menu is holding the game still (probes).</summary>
        public bool IsTimeHeldByMenu => _menuHoldsTime;

        private void Update()
        {
            if (AtTitle || IsCreatingCharacter) return;
            _look.Advance();
            _hazards.Advance(Time.deltaTime);
            if (_playerObject && _map.State != null) _map.State.TrackPlayerSector(_playerObject, PlayerTile);
            if (_hero.BackgroundNumber is >= 66 and <= 68 && _playerObject)
            {
                int adjustment = EnvironmentStatAdjustment(_playerObject, 6);
                if (adjustment != _lastWillpowerAdjustment)
                {
                    _lastWillpowerAdjustment = adjustment;
                    LocalCritter?.RecomputeDerived();
                }
            }
            UpdateAmbientTurn();
            if (_audio != null && _playerCtrl != null) _audio.SetListener(_playerCtrl.transform.position);

            // Game time freezes during a turn-based fight (engine timeevent_ping skips game-time advance
            // while combat_turn_based_is_active) — the clock, date and light hold until the fight ends.
            if (_timeOfDay)
                _timeOfDay.Paused = !_worldReady || Combat.TurnBasedActive;
            HoldTimeUnderTheMainMenu();
            TickFidgets();
            TickFalls(Time.deltaTime);

            // Combat-music state: fighting = any enabled non-panicked combat brain near the player.
            if (Time.time >= _nextCombatMusicCheck)
            {
                _nextCombatMusicCheck = Time.time + 1f;
                bool fighting = false;
                foreach (Combat.NpcCombatant brain in _controllers.Fighters)
                    if (brain && !brain.Panicked) { fighting = true; break; }
                if (fighting != _combatMusicActive)
                {
                    _combatMusicActive = fighting;
                    _events?.Combat.RaiseCombatChanged(fighting);
                }
            }

            // Re-arm NPCs that were saved mid-fight: their delta flags them hostile, but the brain can
            // only attach after the load settles (their weapon/inventory must be materialized first) AND
            // the player must exist — re-arming earlier built a turn order without the player in it
            // (Join(null) is silently ignored), locking the player out of turn-based fights.
            if (_worldReady && !_transitioning && _map.Arriving == null && _worldDeltas != null
                && _worldDeltas.PendingHostile.Count > 0 && LocalCritter != null)
            {
                int count = _worldDeltas.PendingHostile.Count;
                for (int i = 0; i < count; i++)
                {
                    WorldObject pending = _worldDeltas.PendingHostile[i];
                    if (pending && !pending.IsDead && !pending.Off) RestoreNpcCombatFocus(pending);
                }
                _worldDeltas.PendingHostile.RemoveRange(0, count);

            }

            if (_keys.DownGlobal(Controls.GameAction.SceneryDiagnostics)) DumpSceneryDiagnostics();
            if (_keys.DownGlobal(Controls.GameAction.QuickSave)) QuickSave();
            if (_quickSavePending && !IsChangingMap)
            {
                _quickSavePending = false;
                QuickSave();
            }
            if (_keys.DownGlobal(Controls.GameAction.QuickLoad)) QuickLoad();

            RefreshViewLock();
            TickRest();
            TickTownMapFog();
            PumpTileTriggers();
            TickSectorSound();
        }

        // What the party steps on. The order is the engine's (sub_444270, retail 0x444270): the script of the
        // tile, the sounds of the sector, the script of the sector.
        private void PumpTileTriggers()
        {
            if (_transitioning || _pendingJump.HasValue || _playerCtrl == null) return;
            bool anyTileTriggers = _map.JumpPoints.Count > 0 || _map.Scripts.Tiles.Count > 0 || _map.Scripts.Sectors.Count > 0;
            if (!anyTileTriggers) return;

            FireArrivalTileScript(); // deferred arrival-tile script (boot spawns the PC after sectors register)

            // Party followers can trigger tile scripts independently of the PC (engine fires them for ANY
            // critter) — this is how a follower-gated scene (e.g. Virgil reacting at the crash site) runs.
            if (_map.Scripts.Tiles.Count > 0) CheckFollowerTileScripts();

            Vector2Int t = _playerCtrl.Tile;
            if (t == _prevPlayerTile) return;
            _prevPlayerTile = t;
            long loc = PackGlobalLoc(t);

            // Tile scripts fire on the tile the PC steps onto (a scripted teleport queues _pendingJump).
            if (LogTileScripts && _map.Scripts.Tiles.Count > 0)
                Debug.Log($"[TileScript] player → tile {t} loc={loc:X}, registered={_map.Scripts.Tiles.ContainsKey(loc)} (of {_map.Scripts.Tiles.Count} tiles).", this);
            if (_map.Scripts.Tiles.Count > 0) { RunTileScript(loc, _playerObject); if (_pendingJump.HasValue) return; }
            // A jump point on that tile takes precedence over a sector-enter this same step.
            if (_map.JumpPoints.Count > 0 && _map.JumpPoints.TryGetValue(loc, out JumpPoint jp)) { _pendingJump = jp; return; }
            // Sector script fires when the PC crosses into a new sector.
            if (_map.Scripts.Sectors.Count > 0) PumpSectorScript();
        }

        // Party movement includes catch-up warps. Other NPCs report completed steps through ActorTraversal.
        private void CheckFollowerTileScripts()
        {
            if (_party == null) return;
            var members = _party.Members;
            for (int i = 0; i < members.Count; i++)
            {
                WorldObject body = members[i]?.Body;
                if (!body || body == _playerObject) continue;
                if (!_map.FollowerTiles.TryGetValue(body, out Vector2Int prev)) { _map.FollowerTiles[body] = body.Tile; continue; }
                if (prev == body.Tile) continue;
                _map.FollowerTiles[body] = body.Tile;
                long floc = PackGlobalLoc(body.Tile);
                if (LogTileScripts)
                    Debug.Log($"[TileScript] follower '{body.DisplayName}' (name {body.NameIndex}) → tile {body.Tile} loc={floc:X}, registered={_map.Scripts.Tiles.ContainsKey(floc)}.", this);
                RunTileScript(floc, body);
                if (_pendingJump.HasValue) return; // a follower-triggered teleport
            }
        }

        // F9 — log a before/after snapshot of the per-GameObject scenery/wall/door/roof layers (counts + build
        // cost + draw stats), so the load they put on the system can be compared (e.g. against a RenderSprite path).
        private void DumpSceneryDiagnostics()
        {
            var roots = new List<Transform>(_map.Sectors.Count);
            foreach (SectorHandle h in _map.Sectors.Values)
                if (h.Root != null) roots.Add(h.Root.transform);

            string perType = $"{_map.Counts.Walls} walls, {_map.Counts.Scenery} scenery, {_map.Counts.Portals} portals, " +
                             $"{_map.Counts.Critters} critters, {_map.Counts.Containers} containers, {_map.Counts.GroundItems} items; " +
                             $"{_map.Counts.Unresolved} unresolved";
            Debug.Log(SceneryDiagnostics.Snapshot(roots, perType));
            // The art cache is session-wide and never evicts, so its size is the thing to watch over a long
            // play-through — it belongs in the same snapshot as the scenery counts.
            if (_art != null) Debug.Log($"{_art.Stats()}; {_map.Ground.Count} terrain grid(s), " +
                                        $"{(_sim != null ? _sim.Active.Count : 0)} ticked critter(s)");
        }

        // Render-space tile → the engine's packed global location (x = low 32 bits, y = high 32 bits),
        // the key space jump points are stored in. Render tile is relative to the centre sector's origin.
        private long PackGlobalLoc(Vector2Int renderTile)
        {
            long gx = (long)_map.Centre.x * SectorTiles + renderTile.x;
            long gy = (long)_map.Centre.y * SectorTiles + renderTile.y;
            return (gx & 0xFFFFFFFFL) | (gy << 32);
        }

        // ── sector & tile scripts (engine sector_object_list.c + tile_script.c) ──
        // A sector carries one script that runs when the PC enters it (SAP_USE, triggerer = PC); a sector can
        // also carry per-tile scripts that fire when a critter steps onto the tile. Both keep persistent local
        // flags/counters (so a story beat runs once). Keyed by absolute sector id / packed global tile loc, so
        // they survive streaming; cleared on a map change (like jump points).

        // A zero script number overrides an authored slot. The file coordinates are global within a map.
        private readonly Dictionary<(string map, bool tile, long key), Saves.LocationScriptRecord> _locationScripts
            = new Dictionary<(string, bool, long), Saves.LocationScriptRecord>();

        private void RegisterLocationScript(bool tile, long key, int number, uint flags, uint counters)
        {
            var numbers = tile ? _map.Scripts.Tiles : _map.Scripts.Sectors;
            var slots = tile ? _map.Scripts.TileSlots : _map.Scripts.SectorSlots;
            if (slots.ContainsKey(key)) return;
            if (_locationScripts.TryGetValue((_map.Folder, tile, key), out var record))
            {
                number = record.Number;
                flags = record.Flags;
                counters = record.Counters;
            }
            if (number <= 0) return;
            numbers[key] = number;
            slots[key] = new WorldObject.ScriptSlotState { Flags = flags, Counters = counters };
        }

        private void RunLocationScript(bool tile, long key, int number, ScriptFile file, WorldObject triggerer)
        {
            var slots = tile ? _map.Scripts.TileSlots : _map.Scripts.SectorSlots;
            WorldObject.ScriptSlotState slot = slots[key];
            uint flags = slot.Flags, counters = slot.Counters;
            string map = _map.Folder;
            RunScriptWithSlot(file, triggerer, null, Sap.Use, number, 0, slot, out bool remove, out int replacement);
            int next = remove ? 0 : replacement > 0 ? replacement : number;
            if (next == number && flags == slot.Flags && counters == slot.Counters) return;
            RememberLocationScript(map, tile, key, next, slot);
        }

        private void RememberLocationScript(string map, bool tile, long key, int number, WorldObject.ScriptSlotState slot)
        {
            _locationScripts[(map, tile, key)] = new Saves.LocationScriptRecord
            {
                Map = map,
                Tile = tile,
                Key = key,
                Number = number,
                Flags = slot.Flags,
                Counters = slot.Counters,
            };
            if (_map.Folder != map) return;
            var numbers = tile ? _map.Scripts.Tiles : _map.Scripts.Sectors;
            if (number > 0) numbers[key] = number;
            else
            {
                numbers.Remove(key);
                (tile ? _map.Scripts.TileSlots : _map.Scripts.SectorSlots).Remove(key);
            }
        }

        // Parse a loaded sector's sector-script + tile-scripts and register them (called by SectorLoader).
        private void RegisterSectorScripts(SectorReader.PreparedSector data, long sectorId, int dx, int dy)
        {
            using var sample = SectorMarkers.Scripts.Auto();
            SectorReader.SectorSections s = data.Sections;

            if (s.SectorScriptNum > 0)
                RegisterLocationScript(false, sectorId, s.SectorScriptNum, s.SectorScriptFlags, s.SectorScriptCounters);

            try
            {
                int registered = 0; long sampleLoc = 0; int sampleScr = 0; long sgx = 0, sgy = 0;
                foreach (SectorReader.TileScriptEntry ts in data.TileScripts)
                {
                    long gx = (long)(_map.Centre.x + dx) * SectorTiles + ts.TileX;
                    long gy = (long)(_map.Centre.y + dy) * SectorTiles + ts.TileY;
                    long loc = (gx & 0xFFFFFFFFL) | (gy << 32);           // same space as PackGlobalLoc
                    RegisterLocationScript(true, loc, ts.ScriptNum, ts.Flags, ts.Counters);
                    registered++;
                    if (sampleLoc == 0) { sampleLoc = loc; sampleScr = ts.ScriptNum; sgx = gx; sgy = gy; }
                }
                if (LogTileScripts && registered > 0)
                    Debug.Log($"[TileScript] sector ({_map.Centre.x + dx},{_map.Centre.y + dy}) registered {registered} tile(s); e.g. scr {sampleScr} @ global ({sgx},{sgy}) loc={sampleLoc:X}.", this);
            }
            catch (System.Exception ex) { Debug.LogWarning($"tile-script read failed: {ex.Message}", this); }

            _map.Scripts.Known.Add(new Vector2Int(_map.Centre.x + dx, _map.Centre.y + dy));
            PumpSectorScript(); // the just-loaded sector may be the one the PC is standing in
            FireArrivalTileScript();
        }

        // Fires the tile script under the PC's ARRIVAL tile once its sector's script list registers
        // (engine sub_444270 → tile_script_exec runs on teleport arrival too; jump points stay
        // suppressed — our transitions land ON the reciprocal jump tile, which would insta-bounce).
        // Called from the registration hook AND the per-frame pump, so it works whichever of
        // spawn/registration happens first (boot loads sectors before the player exists).

        private void FireArrivalTileScript()
        {
            if (!_map.Scripts.IsArrivalPending || _playerCtrl == null || _playerObject == null) return;
            Vector2Int t = _playerCtrl.Tile;
            long loc = PackGlobalLoc(t);
            var sector = new Vector2Int((int)((loc & 0xFFFFFFFFL) >> 6), (int)((loc >> 32) >> 6));
            // Resolve only once the PC's OWN sector registered — its tiles are either known now or never.
            if (!_map.Scripts.Known.Contains(sector)) return;
            _map.Scripts.IsArrivalPending = false;
            if (_map.Scripts.Tiles.ContainsKey(loc))
            {
                if (LogTileScripts) Debug.Log($"[TileScript] arrival tile {t} fires (deferred to registration).", this);
                RunTileScript(loc, _playerObject);
            }
        }

        // Absolute sector id for a render tile (matches the names of the .sec files).
        private long SectorIdOf(Vector2Int renderTile)
        {
            long sx = _map.Centre.x + (renderTile.x >= 0 ? renderTile.x / SectorTiles : (renderTile.x - SectorTiles + 1) / SectorTiles);
            long sy = _map.Centre.y + (renderTile.y >= 0 ? renderTile.y / SectorTiles : (renderTile.y - SectorTiles + 1) / SectorTiles);
            return (sx & 0x3FFFFFFL) | (sy << 26);
        }

        // Run the current sector's script once per entry — the engine fires it on the PC entering a sector
        // (SAP_USE, triggerer = PC). Handles late registration: fires as soon as the sector the PC stands in
        // has its script loaded. Re-entering a sector re-arms it (once-only is the script's own local flag).
        private void PumpSectorScript()
        {
            if (_playerCtrl == null || _playerObject == null) return;
            TickSectorSound();
            long sectorId = SectorIdOf(_playerCtrl.Tile);
            if (sectorId != _map.Scripts.Occupied) { _map.Scripts.Occupied = sectorId; _map.Scripts.HasRun = false; }
            if (_map.Scripts.HasRun || !_map.Scripts.Sectors.TryGetValue(sectorId, out int num) || num <= 0) return;

            _map.Scripts.HasRun = true;
            ScriptFile file = _scriptDb?.Get(num);
            if (file == null) return;
            Debug.Log($"[SectorScript] enter sector → run script {num}.", this);
            RunLocationScript(false, sectorId, num, file, _playerObject);
        }

        // Run the tile script at a stepped-on tile (SAP_USE, triggerer = the stepper). Engine object.c:5250.
        private void RunTileScript(long loc, WorldObject triggerer)
        {
            if (!_map.Scripts.Tiles.TryGetValue(loc, out int num) || num <= 0) return;
            ScriptFile file = _scriptDb?.Get(num);
            if (file == null) return;
            if (LogTileScripts)
                Debug.Log($"[TileScript] FIRE script {num} — triggerer '{(triggerer ? triggerer.DisplayName : "?")}' (name {(triggerer ? triggerer.NameIndex : 0)}).", this);
            RunLocationScript(true, loc, num, file, triggerer);
        }

        internal bool RunNpcStepScript(WorldObject actor, Vector2Int tile)
        {
            if (actor.Type != ObjectType.Npc || actor.IsFollower || _map.Scripts.Tiles.Count == 0
                || _transitioning || _pendingJump.HasValue) return false;
            RunTileScript(PackGlobalLoc(tile), actor);
            return _pendingJump.HasValue || _pendingNpcTeleport.Actor == actor;
        }

        // Loads the current map's jump points (map.jmp) into a loc-keyed lookup. Most maps have none.
        private void LoadJumpPoints()
        {
            _pendingNpcTeleport = default;
            string path = _map.Folder + "/map.jmp";
            if (!_vfs.Exists(path)) return;
            try
            {
                foreach (JumpPoint jp in JumpPointReader.Read(_vfs.ReadAllBytes(path)))
                    _map.JumpPoints[jp.SrcLoc] = jp;
            }
            catch (System.Exception ex) { Debug.LogWarning($"jump-point read failed '{path}': {ex.Message}", this); return; }
            if (_map.JumpPoints.Count > 0)
                Debug.Log($"{nameof(ArcanumSectorDemo)}: {_map.JumpPoints.Count} jump point(s) in {_map.Folder}.", this);
        }

        // The game clock, and the lamps that follow it.
        private void CreateDayNight()
        {
            _timeOfDay = gameObject.AddComponent<TimeOfDay>();
            _timeOfDay.Paused = !_worldReady;
            _timeOfDay.ClockSpeed = ClockSpeed;

            _nocturnal = gameObject.AddComponent<NocturnalController>();
            _nocturnal.Init(_timeOfDay, IsOutdoors, SetObjectOff);
        }

        // The effects an NPC is made with (WorldObject.LayAuthoredEffects), by number and cause.
        private Character.Effect BuildAuthoredEffect(int number, int cause)
        {
            return _tables.BuildEffect(number, number == Encumbrance.EffectId ? "Encumbrance" : $"Effect {number}", (Character.EffectCause)cause);
        }

        /// <summary>The prototypes lie in the folder data of the game, a file each, or in an archive of a mod.</summary>
        internal ProtoLibrary OpenPrototypes() => new ProtoLibrary(_vfs, ReportUnreadable);

        private void SetupResolvers()
        {
            // The shared sprite atlas (object/critter sprites pack into common pages and batch, sorting
            // unchanged) belongs to the ArtCache built in Awake — nothing to set up here any more.

            _materials.Create();
            _light.Prepare();

            // The default sprite material, for the walkability overlay.
            var probe = new GameObject("~spriteMatProbe") { hideFlags = HideFlags.HideAndDontSave };
            _spriteDefaultMaterial = probe.AddComponent<SpriteRenderer>().sharedMaterial;
            Destroy(probe);

            _pictures.Read();
            _sectors.Open();
            _tables.Read();
            EnterRules();
            _encounters.Read();
            ScriptVm.Log = s => Debug.LogWarning(s); // the VM assembly is engine-free; route its warnings here
            // Maintained spells (53 of the 80): the upkeep tracker, ticked by the sim so it pauses with game time.
            if (_sim != null) _sim.Maintenance = _magickMemory.Maintenance;
        }

        // Capture full item records before their holder/sector disappears, alongside authored object deltas.
        private void FlushWithInventory(WorldObject holder) => FlushTree(holder, null);

        private void FlushTree(WorldObject holder, WorldObject owner)
        {
            if (!holder) return;
            FlushAlone(holder, owner);
            if (holder.Inventory != null) FlushHeldItems(holder);
        }

        private void FlushAlone(WorldObject holder, WorldObject owner)
        {
            if (holder.Type == ObjectType.Npc && !holder.IsFollower && !string.IsNullOrEmpty(holder.Oid)
                && NeedsActorRecord(holder))
                _worldActors[holder.Oid] = CaptureWorldActor(holder);
            else
            {
                _worldDeltas.Flush(holder);
                if (_worldProps.Count > 0 && !string.IsNullOrEmpty(holder.Oid) && _worldProps.TryGetValue(holder.Oid, out var prop))
                    PlaceProp(prop, holder);
            }
            if (Interaction.IsItemType(holder.Type)) CaptureItemLocation(holder, owner ? owner : FindSpellObject(holder.ParentOid));
        }

        private void PlaceProp(Saves.WorldPropRecord prop, WorldObject body)
        {
            Vector2Int tile = GlobalTileOf(body);
            prop.X = tile.x;
            prop.Y = tile.y;
        }

        private void FlushHeldItems(WorldObject holder)
        {
            foreach (WorldObject item in holder.Inventory)
                if (item)
                {
                    item.ParentOid = holder.Oid;
                    FlushTree(item, string.IsNullOrEmpty(holder.Oid) ? null : holder);
                }
        }

        /// <summary>Syncs live state into the save model — the analog of the engine's per-subsystem save
        /// functions (documentation_unity/saves.md). Wired to <see cref="Saves.SaveSystem.OnBeforeSave"/>, so every
        /// autosave, explicit save and the shutdown flush carries the world too.</summary>
        private void CaptureWorldToSave()
        {
            // The engine never saves the PC in a bed (its save paths close the sleep interface first):
            // out of the bed for the snapshot, and back.
            WorldObject bed = _restBed;
            if (bed) LeaveBed(_playerObject, bed);
            try
            {
                CaptureWorldToSaveNow();
            }
            finally
            {
                if (bed) EnterBed(_playerObject, bed);
            }
        }

        private void CaptureWorldToSaveNow()
        {
            if (_saves == null || _saves.Data == null) return;

            if (_localPlayer != null && _localPlayer.Character is Character.PlayerCharacter pc)
            {
                using var capture = SectorMarkers.SavePlayer.Auto();
                Saves.PlayerSaveMapper.Capture(pc, _saves.Data.Player, _gameState);
                _saves.Data.Player.Background = _hero.Background?.Index ?? -1;
                CaptureMagickState(_saves.Data.Player, pc);
            }

            // The world section is only valid while the world actually EXISTS. A save fired mid-load
            // (autosave before the spawn) or during teardown (editor Stop destroys the player before a
            // second shutdown flush) must keep the previous snapshot instead of writing an empty one.
            if (_playerObject == null || _playerCtrl == null || _map.State == null) return;

            // A turn-based fight in progress saves whose turn it is and the REMAINING pool — otherwise
            // a mid-fight reload hands back full points (save-scum around a bad round).
            if (Combat.TurnBasedActive)
            {
                Character.Critter cur = Combat.Current;
                _saves.Data.World.CombatTurn = cur == LocalCritter ? "PLAYER" : cur?.Body?.Oid;
                _saves.Data.World.CombatAp = Combat.ActionPoints;
                _saves.Data.World.CombatTurnSequence = Combat.TurnSequence;
            }
            else _saves.Data.World.CombatTurn = null;

            // Flush every live object (loaded sectors) — unloaded ones were flushed at sector unload.
            if (_map.State != null)
            {
                using var sample = SectorMarkers.SaveFlush.Auto();
                FlushWorld(_map.State.Objects);
            }
            // Map-origin items now in the player's pack must not respawn from map data (the tombstone).
            if (_playerObject != null && _playerObject.Inventory != null)
                foreach (WorldObject it in _playerObject.Inventory)
                    if (it != null && _worldDeltas.HasBaseline(it.Oid)) _worldDeltas.MarkCarriedByPlayer(it);

            FlushWithInventory(_playerObject);
            if (_party != null)
                foreach (Character.Critter member in _party.Members)
                    if (member?.Body && member.Body != _playerObject) FlushWithInventory(member.Body);
            Saves.WorldSaveData w = _saves.Data.World;
            CapturePlayerScripts(_playerObject, w);
            _worldDeltas.WriteTo(w);
            w.LocationScripts = _locationScripts.Count > 0 ? new List<Saves.LocationScriptRecord>(_locationScripts.Values) : null;
            w.Props = _worldProps.Count > 0 ? new List<Saves.WorldPropRecord>(_worldProps.Values) : null;
            w.Actors = _worldActors.Count > 0 ? new List<Saves.WorldActorRecord>(_worldActors.Values) : null;
            CaptureSpellGraph(w);
            using (SectorMarkers.SaveItems.Auto()) _worldItems.WriteTo(w);

            // The session: where we are and when (player tile in global coords, like jump-point dst_loc).
            if (_playerCtrl != null)
            {
                Vector2Int t = _playerCtrl.Tile;
                w.Map = _map.Folder;
                w.GlobalX = _map.Centre.x * SectorTiles + t.x;
                w.GlobalY = _map.Centre.y * SectorTiles + t.y;
                w.Hour = _timeOfDay != null ? _timeOfDay.Hour : -1f;
                w.CalendarDays = _timeOfDay != null ? _timeOfDay.Calendar.Days : -1;
                w.CalendarMs = _timeOfDay != null ? _timeOfDay.Calendar.MsOfDay : 0.0;
            }
            w.MusicScheme = _musicScheme;
            w.AmbientScheme = _ambientScheme;

            RememberClockSectors(scanned: true);
            w.ClockSectors = null;
            foreach (var pair in _clockSectors)
                if (pair.Value.Count > 0) (w.ClockSectors ??= new Dictionary<string, List<long>>())[pair.Key] = new List<long>(pair.Value);

            // Pending delayed script calls (the engine's saveable TIMEEVENT_TYPE_SCRIPT nodes).
            w.ScriptCalls = null;
            if (_scriptTimeEvents.Pending.Count > 0)
            {
                w.ScriptCalls = new List<Saves.ScriptCallRecord>();
                foreach (ScriptTimeEvents.Entry e in _scriptTimeEvents.Pending)
                    w.ScriptCalls.Add(new Saves.ScriptCallRecord
                    {
                        ParkedMap = e.ParkedMap,
                        TriggerSector = e.TriggerSector,
                        AttacheeSector = e.AttacheeSector,
                        FireAtMs = e.FireAtMs,
                        Script = e.ScriptNum,
                        Line = e.Line,
                        TriggererOid = e.TriggererOid,
                        AttacheeOid = e.AttacheeOid,
                    });
            }

            // The monster generators' shared state (the engine's monstergen_save: 256 bytes).
            w.MonsterGenerators = _generators.Save();

            w.Hotkeys = _hotkeys.Save();

            // Laid charges waiting to go off (the engine's saveable TIMEEVENT_TYPE_TRAPS nodes).
            w.Blasts = null;
            if (_blasts.Count > 0)
            {
                w.Blasts = new List<Saves.BlastRecord>();
                foreach (PendingBlast b in _blasts)
                    w.Blasts.Add(new Saves.BlastRecord { FireAtMs = b.FireAtMs, Spell = b.Spell, Map = b.Map, X = b.GlobalX, Y = b.GlobalY, ObjectOid = b.ObjectOid });
            }

            _townMaps.Capture(w);
            _sectorFiles.Capture(w);
            _encounters.Capture(w);
            w.MapEnteredAtMs = MapArrivalForSave();

            // The player's items as full records (the "mobile" overlay — they belong to the character).
            w.PlayerItems = new List<Saves.ItemRecord>();
            if (_playerObject != null && _playerObject.Inventory != null)
                foreach (WorldObject it in _playerObject.Inventory)
                    if (it != null)
                        w.PlayerItems.Add(ItemRecordOf(it));

            // Each follower's inventory as its own overlay (map-independent, like the player's) — keyed by the
            // follower's OID so it re-attaches on load. Per-map deltas can't carry follower gear (player-given
            // items have no map baseline; the follower's home map may not be loaded).
            w.Followers = new List<Saves.FollowerRecord>();
            if (_party != null)
                foreach (Character.Critter m in _party.Members)
                {
                    WorldObject body = m?.Body;
                    if (!body || body == _playerObject || !body.IsFollower) continue;
                    if (body.IsSummoned) continue; // spell-created objects are stored in the invocation graph
                    Saves.FollowerRecord rec = CaptureActor(body, m);
                    if (body.Inventory != null)
                        foreach (WorldObject it in body.Inventory)
                            if (it != null) rec.Items.Add(ItemRecordOf(it));
                    w.Followers.Add(rec);
                }
        }

        private static Saves.ItemRecord ItemRecordOf(WorldObject item) => Saves.ItemSaveMapper.Capture(item);

        /// <summary>Back to the last save (the quick-load key / the main menu's Load Game): the scene is
        /// reloaded and the save applies as the world streams in. What happened since that save is
        /// dropped — the session is abandoned first, so the shutdown of the old scene does not write it.
        /// False when there is no save to go back to.</summary>
        public bool QuickLoad()
        {
            if (_saves == null || _saves.IsNewGame || IsInConversation || IsChangingMap || _cutscenes.IsAhead) return false;
            int? latest = _saves.LastSlot();
            return latest.HasValue && LoadSlot(latest.Value);
        }

        public bool AtTitle => _saves?.AtTitle == true;
        private bool _returningToTitle;

        internal bool CanReturnToTitle => _saves != null && !AtTitle;

        /// <summary>The world could not be built. Nothing of it is saved: the save stays as it was.</summary>
        internal void LeaveFailedStart()
        {
            if (CanReturnToTitle) ReturnToTitle(save: false);
            else if (Files.IsModded)
            {
                Files.Suspend();
                ReloadTitle();
            }
            else Application.Quit();
        }

        /// <summary>What a key does after a failed start, for the loading screen.</summary>
        internal string FailedStartHint()
            => CanReturnToTitle ? _texts.Own("Press any key to go back to the title.")
                : Files.IsModded ? _texts.Own("Press any key to start without mods.") : _texts.Own("Press any key to leave.");

        /// <summary>Begins anew at the title: the files of the game are read again.</summary>
        internal void ReloadTitle()
        {
            _saves?.PrepareTitle(save: false, singlePlayer: false);
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        internal void ReturnToTitle(bool save)
        {
            if (_returningToTitle || AtTitle) return;
            _returningToTitle = true;
            _saves.PrepareTitle(save, singlePlayer: IsCreatingCharacter);
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        internal bool LoadSlot(int id)
        {
            if (AtTitle) return _saves.StartFromTitle(id);
            if (_saves == null || _saves.IsNewGame || IsInConversation || IsChangingMap || !_saves.PrepareLoad(id)) return false;
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
            return true;
        }

        /// <summary>Save now (the quick-save key / the main menu's Save Game): the world syncs via OnBeforeSave first.
        /// False when there's nothing to save yet (no live player).</summary>
        public bool QuickSave()
        {
            // No game is saved in the middle of a conversation: the engine's dialog takes the quick-save
            // key (retail 0x54B5D0) and its menu there has no Save Game — a conversation is never on disk.
            if (_saves == null || _saves.IsNewGame || !_playerCtrl || IsInConversation || _cutscenes.IsAhead) return false;
            if (IsOthersTurn)
            {
                _messages.Warn(_texts.Menu(5065));
                return false;
            }
            // main.c:462-469 (retail 0x4017DC): a world map that is up is closed first, which puts a
            // travelling party down where its cross is; the game is saved once it stands there.
            if (_windows != null && _windows.TryGetOpenWindow(out UI.WorldMapWindow map)) map.Close();
            if (IsChangingMap)
            {
                _quickSavePending = true;
                return true;
            }
            ReturnToMainMode(); // main.c:473-474: whatever window is up closes before the game is saved
            _isSaveAwaited = true;
            _saves.RequestSave(); // OnBeforeSave syncs the world first
            return true;
        }

        private bool _isSaveAwaited; // the player has asked for a save and is told when it is on the disk

        // Of the saves the player did not ask for only those are told that failed: they would think their game is safe.
        private void ReportSave(bool isSaved)
        {
            if (!isSaved) _messages.Warn(_texts.Own("The game could not be saved."));
            else if (_isSaveAwaited && _playerObject)
                UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight, _texts.Own("Game saved."), new Color(0.7f, 1f, 0.7f));
            _isSaveAwaited = false;
        }

        /// <summary>Whether a sector can be loaded at a GLOBAL tile of a map — it has a file of its own, or
        /// its terrain grid supplies a template or a generated sector. False outside the map.</summary>
        public bool MapTileExists(int mapId, Vector2Int globalTile)
        {
            string name = _tables.Maps?.GetName(mapId);
            if (string.IsNullOrEmpty(name) || _vfs == null || globalTile.x < 0 || globalTile.y < 0) return false;
            long nid = (long)(globalTile.x / SectorTiles) | ((long)(globalTile.y / SectorTiles) << 26);
            return _sectorFiles.TryFind(("maps/" + name).ToLowerInvariant(), nid, out _);
        }

        /// <summary>The player's tile in GLOBAL (engine) coordinates — render tile + this session's origin.</summary>
        public Vector2Int PlayerGlobalTile => PlayerTile + (_worldDeltas != null ? _worldDeltas.RenderOrigin : Vector2Int.zero);

        /// <summary>Walk the plotted local-map route (the map's travel button) — leg-by-leg pathing.</summary>
        public void PlayerWalkRoute(System.Collections.Generic.IEnumerable<Vector2Int> waypoints)
            => _playerCtrl?.SetRoute(waypoints);

        /// <summary>A prototype's parsed info (the crafting UI reads component disciplines/complexity).</summary>
        public ObjectProtoInfo ProtoInfo(int protoNum) => _protos.Get(protoNum);

        /// <summary>Executes a craft (schematic_ui.c <c>schematic_ui_process</c>): finds one unworn match
        /// per component slot among the alternatives, consumes both (ammo stacks decrement, everything else
        /// is destroyed), and creates <c>Qty</c> products — the matched alternative index picks the product
        /// variant. Deterministic: no roll, no XP. False when a component is missing.</summary>

        /// <summary>An object consumed out of existence mid-play (e.g. a gold pile absorbed into a purse
        /// during barter) — recorded so it never rematerializes from map data.</summary>
        public void NotifyObjectConsumed(WorldObject wo) => ConsumePersistedObject(wo);

        /// <summary>Reads a written item (engine <c>ui_written_start_obj</c>, the dispatcher's step for
        /// <c>OBJ_TYPE_WRITTEN</c>, item.c:1473): a SCHEMATIC teaches its schematic
        /// (<c>tech_learn_schematic</c> — added to the crafting book's Found pages, paper consumed;
        /// re-reading says so); every other written type opens the <see cref="UI.WrittenWindow"/>
        /// reading screen. Returns whether the item was consumed.</summary>
        private bool ReadWrittenItem(WorldObject item)
        {
            const int WrittenTypeSchematic = 5; // written.h WRITTEN_TYPE_SCHEMATIC
            if (!item || _localPlayer == null || !(_localPlayer.Character is Character.PlayerCharacter pc)) return false;
            if (item.Type != ObjectType.Written) return false;
            // written_ui_start_obj (written_ui.c:436-438, retail 0x56BB71-0x56BB85): a dead PC reads nothing.
            if (pc.Stats.Hp <= 0 || (pc.Body && pc.Body.IsDead)) return false;
            if (item.WrittenSubtype != WrittenTypeSchematic)
            {
                // Books/notes/newspapers/telegrams/plaques → the reading window; reading never consumes.
                // The Vendigroth Times masthead rides the newspaper's basic prototype (written_ui.c:452).
                OpenWrittenWindow((Formats.Text.WrittenType)item.WrittenSubtype, item.WrittenStartLine,
                    vendigroth: item.PrototypeNumber == VendigrothNewspaperProto);
                return false;
            }

            int schematic = item.WrittenStartLine; // OBJ_F_WRITTEN_TEXT_START_LINE IS the schematic key
            bool known = pc.SchematicsFound.Contains(schematic);
            if (!known)
            {
                pc.SchematicsFound.Add(schematic);
                NotifyObjectConsumed(item); // object_destroy removes it and runs inventory callbacks
            }
            // tech_learn_schematic (tech.c:392-408): a UI_MSG_TYPE_SCHEMATIC message — the schematic's
            // name over tech.mes 89 (learned) / 88 (already known; the paper is kept). The message window
            // keeps it; there is no other notice.
            _messages.Show(_messages.Schematic(schematic, known));
            return !known;
        }

        // BP_VENDIGROTH_NEWSPAPER (descriptions.h:716) as a prototype id.
        private const int VendigrothNewspaperProto = 14072 + BasicPrototypeOffset;

        // Open the reading window on a written text (engine written_ui_start_type).
        private void OpenWrittenWindow(Formats.Text.WrittenType type, int start, bool vendigroth = false)
        {
            // written_ui.c:509 — the reading screen opens through the interface's main mode: the
            // inventory the book was read from closes, and an aim is dropped.
            ReturnToMainMode();
            UI.WrittenWindow win = _windows != null ? _windows.OpenWindow<UI.WrittenWindow>() : null;
            if (win != null) win.Open(type, start, vendigroth);
            else Debug.LogWarning($"[Written] no WrittenWindow prefab under WindowsManager (type {type}, start {start}).", this);
        }

        /// <summary><see cref="IScriptHost"/>: the script-driven written-UI starts
        /// (<c>SAT_WRITTEN_UI_START_BOOK/_IMAGE</c>, <c>SAT_START_WRITTEN_UI</c> = plaque) — shown only
        /// when the target is the local PC (engine <c>mp_ui_written_start_type</c>).</summary>
        public void ShowWritten(object pc, int writtenType, int num)
        {
            if (!(pc is WorldObject wo) || wo != _playerObject) return;
            OpenWrittenWindow((Formats.Text.WrittenType)writtenType, num);
        }

        // The cast executed (landed or was resisted) — spend the item's charge and consume single-use
        // forms: engine item.c destroys SCROLL and FOOD (potions) after their cast; wands persist, staying
        // inert at 0 charges. Negative stores never decrement (infinite — magictech.c only lowers > 0).
        private void ConsumeItemCastCharge(WorldObject item)
        {
            if (!item) return;
            if (item.Type == ObjectType.Scroll || item.Type == ObjectType.Food)
            {
                Character.Casting.DetachSourceItem(item);
                NotifyObjectConsumed(item);
            }
        }

        // ── blessings & curses (engine bless.c / curse.c) ────────────────────────────────────────────────
        // PC-only like the engine (bless_add bails on non-PCs). Adding records the id + game time (for the
        // logbook's chronological merge), applies the entry's effect.mes modifiers as a permanent
        // Bless/Curse-cause effect, and floats the activation message (the entry's own, else the generic
        // key-1000 line). Removing drops the mark and ONE matching effect (engine effect_remove_one_typed).

        // World-space AABB of the currently loaded tile region (for the camera clamp/zoom fit).
        private (Vector3 min, Vector3 max) WorldBounds()
        {
            if (!_map.State.HasBounds) return (Vector3.zero, Vector3.zero);
            Vector3[] corners =
            {
                IsoProjection.TileToWorld(_map.State.MinX, _map.State.MinY, PixelsPerUnit),
                IsoProjection.TileToWorld(_map.State.MaxX, _map.State.MinY, PixelsPerUnit),
                IsoProjection.TileToWorld(_map.State.MinX, _map.State.MaxY, PixelsPerUnit),
                IsoProjection.TileToWorld(_map.State.MaxX, _map.State.MaxY, PixelsPerUnit),
            };
            Vector3 mn = corners[0], mx = corners[0];
            foreach (Vector3 c in corners) { mn = Vector3.Min(mn, c); mx = Vector3.Max(mx, c); }
            return (mn, mx);
        }

        // ── continuous streaming around the player ──

        private void RefreshCameraBounds()
        {
            if (_camController == null) return;
            var (mn, mx) = WorldBounds();
            _camController.SetBounds(new Vector2(mn.x, mn.y), new Vector2(mx.x, mx.y));
        }

        // ── map transitions ──

        // Tears down the current map and streams the destination in around the jump point's target tile,
        // KEEPING the player avatar, its character/inventory/XP, and the persistent day-night + culler
        // components. Runs inside StreamLoop so it never races a sector load. (documentation_unity/saves.md.)
        /// <summary>How long the last change of map held the world under its cover — real seconds and
        /// frames, from the tear-down to the party standing — for the probes (a landing from the world
        /// map is such a change).</summary>
        public float LastMapChangeSeconds { get; private set; }

        public int LastMapChangeFrames { get; private set; }

        // A place that cannot be read is refused while the old map still stands. From the tear-down on the change is
        // brought to its end whatever fails on the way: the party stands on the new map, and the cover is lifted.
        private IEnumerator TransitionTo(JumpPoint jp, bool keepUnconscious)
        {
            if (jp.DstMap == JumpPoint.SameMap) jp = new JumpPoint(jp.Flags, jp.SrcLoc, CurrentMapId, jp.DstLoc);
            string destName = _tables.Maps?.GetName(jp.DstMap);
            if (string.IsNullOrEmpty(destName))
            {
                Debug.LogWarning($"{nameof(ArcanumSectorDemo)}: jump point targets unknown map id {jp.DstMap}; ignoring.", this);
                yield break;
            }

            int destCx = jp.DstX / SectorTiles, destCy = jp.DstY / SectorTiles;
            var destTile = new Vector2Int(jp.DstX - destCx * SectorTiles, jp.DstY - destCy * SectorTiles);
            string destFolder = ("maps/" + destName).ToLowerInvariant();
            _transitioning = true;
            // Hold a black, input-blocking loading cover over the whole transition (engine's map-load
            // window): the world tears down and the destination streams in over many frames, and the
            // player is only placed at the end — so without this the half-loaded map and the player-pop
            // show. The Cutscene context mutes gameplay hotkeys/ESC so it's unclosable while loading.
            _fader.SetBlack();
            _keys.PushContext(Controls.InputContext.Cutscene);
            float began = Time.realtimeSinceStartup;
            int beganFrame = Time.frameCount;
            try
            {
                yield return _sectors.ReadArrival(destFolder, (long)destCx | ((long)destCy << 26));
                if (_sectors.ArrivalFault != null)
                {
                    Debug.LogError($"The way to '{destName}' (id {jp.DstMap}) @ global ({jp.DstX},{jp.DstY}) is refused: {_sectors.ArrivalFault}", this);
                    _messages.Warn(_texts.Own("The place cannot be loaded."));
                    yield break;
                }

                yield return ChangeMap(jp, destName, destFolder, new Vector2Int(destCx, destCy), destTile, keepUnconscious);
                LastMapChangeSeconds = Time.realtimeSinceStartup - began;
                LastMapChangeFrames = Time.frameCount - beganFrame;
                Debug.Log($"{nameof(ArcanumSectorDemo)}: now in '{destName}' — {_map.Sectors.Count} sector(s), " +
                          $"{_map.State.Objects.Count} objects, {_map.JumpPoints.Count} jump point(s), " +
                          $"{LastMapChangeSeconds:0.00} s over {LastMapChangeFrames} frame(s).", this);
            }
            finally
            {
                _transitioning = false;
                _sectors.ForgetArrival();
                // Snap the camera onto the warped player before revealing, so the fade-in doesn't show it
                // sliding into place; then lift the loading cover.
                if (_camController) _camController.SnapToTarget();
                _keys.PopContext(Controls.InputContext.Cutscene);
                _fader.FadeIn(0.35f);
            }
        }

        // One of the steps of a change of map. They do not depend on each other, so a fault in one is reported and the
        // others are still done.
        private void Step(System.Action step) => GuardedRoutine.Try(step, this);

        private IEnumerator ChangeMap(JumpPoint jp, string destName, string destFolder, Vector2Int destCentre, Vector2Int destTile, bool keepUnconscious)
        {
            Step(CloseConversation);
            Step(ClearSpeech);
            UI.FloatingLines.RemoveAll(); // tf_map_close
            // teleport.c sub_4D3E20: whoever is taken to another map leaves combat mode.
            bool sameMap = string.Equals(destFolder, MapFolder, System.StringComparison.OrdinalIgnoreCase);
            bool keepMode = sameMap && CombatEngaged;
            Character.Critter previousTurn = keepMode ? Combat.Current : null;
            int previousPoints = Combat.ActionPoints;
            long previousSequence = Combat.TurnSequence;
            if (_playerCtrl) _playerCtrl.DropCombatTarget();
            if (!sameMap)
            {
                Step(DropCombatMode);
                Step(() => _events?.World.RaiseMapLeft());
            }
            else
            {
                // A same-map jump also rebuilds the sector ring. No old turn entry may point
                // to a non-traveller whose GameObject is about to be destroyed.
                Step(Combat.LeavePlayerMode);
                Step(Combat.EndCombat);
            }
            // map_open_in_game → tb_ui sub_57CE10 (map.c:840, tb_ui.c:313-317): the interface is back in
            // its main mode on the new map — the book, the sheet, the inventory do not come along, and a
            // follower who stays behind is no longer anybody's crafter.
            Step(() => ReturnToMainMode(keepWorldMap: true));
            Debug.Log($"{nameof(ArcanumSectorDemo)}: map transition → '{destName}' (id {jp.DstMap}) @ global ({jp.DstX},{jp.DstY}).", this);

            // teleport.c:196-208. Waiting removes a direct follower from both lists.
            if (!keepUnconscious) Step(LeaveUnconsciousFollowers);

            // Full teardown + re-stream around the destination tile. A same-folder jump (rare) is handled the
            // same way — it just reloads the map re-centred on the target — so there's no special case.
            if (_party != null)
                foreach (Character.Critter traveller in new List<Character.Critter>(_party.Members))
                    Step(() => ResetTravellingNpc(traveller.Body));
            HashSet<string> pendingEncounters = jp.DstMap == CurrentMapId ? ActiveEncounterIds() : null;
            Step(() => RememberClockSectors());
            Step(PrepareSpellsForMapTransition);
            Step(() => _scriptTimeEvents.ChangeMap(_map.Folder, destFolder, TravelsWithScriptCall));
            TeardownWorld();
            EnterMap(destFolder, destCentre);
            if (!sameMap) Step(PublishMapScheme); // map_open_in_game reads mapinfo.txt, a jump within the map does not

            yield return GuardedRoutine.Run(_sectors.IndexMobiles(opensMap: !sameMap), error => Debug.LogException(error, this));

            Step(LoadJumpPoints);

            // Stream the initial window around the destination, nearest ring first (mirrors InitWorldSystem).
            for (int ring = 0; ring <= SectorRadius; ring++)
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring) continue;
                        yield return _sectors.Load(dx, dy);
                    }

            if (!_map.Sectors.ContainsKey(Vector2Int.zero))
                Debug.LogWarning($"{nameof(ArcanumSectorDemo)}: destination '{destName}' centre sector missing; player may be off-map.", this);

            Step(() => WarpPlayer(destTile));
            Step(() => CarryFollowersTo(destTile)); // followers travel with the party — re-place + re-register on the new map
            Step(ReindexTravelingSpellObjects);
            if (pendingEncounters != null) Step(() => RestoreSectorActors(null, pendingEncounters));
            Step(RestorePendingSpellGraph);
            Step(RestoreLoadedWorldItems);
            if (!sameMap) Step(PatchParty);
            Step(RebindFollowerControllers);
            Step(RestoreClockSectors);
            RefreshCameraBounds();
            Step(RefreshWalkabilityOverlay);

            // An ambush that ended a journey stands there before the party is seen to land: the engine
            // makes its monsters at the roll (wmap_rnd_encounter_spawn), before the map is closed.
            _transitioning = false;
            if (keepMode && CombatEngaged)
            {
                if (previousTurn != null && previousTurn.Body && _party != null && _party.Contains(previousTurn))
                    Step(() => Combat.RestorePlayerMode(LocalCritter, previousTurn, previousPoints, previousSequence));
                else Step(() => Combat.EnterPlayerMode(LocalCritter));
            }
            Step(_encounters.SpawnPending);
        }

        private void LeaveUnconsciousFollowers()
        {
            foreach (WorldObject follower in new List<WorldObject>(DirectFollowersOf(_playerObject)))
                if (follower && follower.EnsureCritter() is Character.NpcCharacter npc && CombatStats.IsUnconscious(npc))
                    WaitFollower(npc);
        }

        // Takes what stands on the map out of the scene and writes it down. The player, the party and the components
        // of the world itself stay, and so do the pictures: they serve every map. What is known of the map needs no
        // clearing, it goes with its LoadedMap.
        private void TeardownWorld()
        {
            _targeting.Cancel();
            foreach (Vector2Int sec in new List<Vector2Int>(_map.Sectors.Keys)) GuardedRoutine.Try(() => UnloadSector(sec), this);
            // Safety net: destroy any world critter still parented to the demo root (a live combatant that
            // MakeHostile/MakeFlee reparented and that outlived its sector) — everything except the player
            // and the party bodies, which cross the map on purpose. Without this a hostile you never killed
            // leaks to the next map.
            GuardedRoutine.Try(SweepStrayCombatants, this);
            _sectors.ClearForecast();
            _nocturnal?.Clear();
            _controllers.Prune();
        }

        // Places the player at a teleport/resume destination and resets the tile-entry tracker so the tile
        // doesn't immediately re-trigger a jump. Matches the engine's teleport_do (teleport.c:114) — it drops
        // the PC at the EXACT authored tile via sub_43E770, with no nearest-walkable search. Walls don't stop
        // an object occupying a tile (they block movement across edges during pathing, not standing), so a
        // wall-tile arrival like the crash-site cave's Wall_39_34 is valid and the PC can still path out via
        // its walkable neighbours. Only relocate when the tile is a true dead-end (no walkable neighbour to
        // step to) — which authored teleport targets never are — so bad data can't strand the PC in solid void.
        private void WarpPlayer(Vector2Int renderTile)
        {
            if (!_map.State.IsWalkable(renderTile.x, renderTile.y) && !HasWalkableNeighbor(renderTile))
                renderTile = FindNearestWalkable(renderTile);
            _playerCtrl.WarpTo(renderTile);
            _prevPlayerTile = renderTile;
            // The engine runs the tile SCRIPT under a teleport arrival (sub_444270 → tile_script_exec) —
            // map TRANSITIONS keep the player, so SpawnPlayer's pending flag never re-arms without this
            // (the Brehgo cave entrance scr 2884 fires here). Jump points stay seed-suppressed above.
            _map.Scripts.IsArrivalPending = true;
        }

        /// <summary>Put the player on a render tile of the current map.</summary>
        public void WarpPlayerTo(Vector2Int renderTile)
        {
            RemoveSpeech(_playerObject);
            if (_playerObject) UI.FloatingLines.Remove(_playerObject.transform);
            WarpPlayer(renderTile);
        }

        // Whether any of the 8 neighbours of a tile is walkable (so a critter placed here can step off it).
        private bool HasWalkableNeighbor(Vector2Int t)
        {
            foreach (Vector2Int d in IsoProjection.DirDelta)
                if (_map.State.IsWalkable(t.x + d.x, t.y + d.y)) return true;
            return false;
        }

        /// <summary>Runs an object's <c>SAP_USE</c> script (door teleporters, levers) when it's clicked/used.
        /// Returns whether the caller's default behaviour should still run (engine <c>run_default</c>) — e.g. a
        /// door whose script didn't teleport should still toggle. No-op (returns true) if the object has no
        /// use-script. The script's teleport queues a transition via <see cref="Teleport"/>, like a jump point.</summary>
        public bool RunUseScript(WorldObject obj, WorldObject triggerer)
        {
            if (obj == null || obj.UseScriptNum <= 0) return true;

            ScriptFile file = _scriptDb?.Get(obj.UseScriptNum);
            if (file == null) { Debug.LogWarning($"use-script {obj.UseScriptNum} not in script cache.", this); return true; }

            return RunScriptCore(file, triggerer, obj, Sap.Use, obj.UseScriptNum, 0);
        }

        /// <summary>Runs an object's <c>SAP_EXAMINE</c> script (signs, examinable scenery — usually floats a line
        /// of text) when it's examined — when the pointer comes to rest on it. Returns the engine's
        /// <c>run_default</c>: false when the script asks for no description to follow; true when it does
        /// not, and when there is no script.</summary>
        public bool RunExamineScript(WorldObject obj, WorldObject triggerer)
        {
            if (obj == null || obj.ExamineScriptNum <= 0) return true;

            ScriptFile file = _scriptDb?.Get(obj.ExamineScriptNum);
            if (file == null) { Debug.LogWarning($"examine-script {obj.ExamineScriptNum} not in script cache.", this); return true; }

            return RunScriptCore(file, triggerer, obj, Sap.Examine, obj.ExamineScriptNum, 0);
        }

        /// <summary>The pointer has come to rest on a thing (ui/intgame.c <c>sub_551910</c> →
        /// tb_ui.c <c>sub_57CD60</c>): its examine script runs, with the player as the one who looks, and
        /// unless the script says otherwise the message window describes the thing. No distance and no
        /// line of sight are asked for; nothing happens while it is somebody else's turn.</summary>
        public void ExamineUnderPointer(WorldObject obj)
        {
            if (!obj || !_playerObject) return;
            if (Combat.TurnBasedActive && !Combat.IsTurn(LocalCritter)) return;
            if (!RunExamineScript(obj, _playerObject)) return;
            if (_hud != null) _hud.SetRolloverObject(obj);
            PreviewActionPointsOn(obj); // tb_ui.c sub_57CCF0: the description, then what a click would cost
        }

        /// <summary>The pointer is on nothing any more: the message window is wiped (ui/intgame.c <c>sub_553A70</c>).</summary>
        public void ClearExamined()
        {
            if (_hud != null) _hud.SetRolloverObject(null);
        }

        /// <summary>The one place a script actually executes — engine <c>object_script_execute</c>: builds the
        /// invocation, loads the object's persistent per-SAP local flags/counters into the context (the engine
        /// keeps them in the <c>OBJ_F_SCRIPTS</c> slot header), runs, and writes them back. Returns the
        /// engine's <c>run_default</c>.</summary>
        private bool RunScriptCore(ScriptFile file, WorldObject triggerer, WorldObject attachee, Sap sap,
            int scriptNum, int startLine, WorldObject extra = null)
        {
            // script_execute (script.c:315, retail 0x444A68): a generator's scripts are there for its
            // copies to take over — on the generator itself none runs, and the default goes ahead.
            if (IsGenerator(attachee)) return true;
            WorldObject.ScriptSlotState slot = attachee ? attachee.ScriptSlot((int)sap) : null;
            if (sap == Sap.Dialog && attachee && attachee.Type == ObjectType.Npc)
            {
                ScriptFile run = file;
                int runNum = scriptNum;
                if (DialogScriptStandsAside(file, attachee, ref run, ref runNum)) return true;
                if (run != file)
                {
                    // The slot keeps its own number: the engine puts it back after the run (script.c:383).
                    return run == null || RunScriptWithSlot(run, triggerer, attachee, sap, runNum, startLine, slot, out _, out _, extra);
                }
            }

            if (sap == Sap.Use && (file.Flags & TrapScriptFlags) != 0 && TrySpotAttachedTrap(triggerer, attachee)) return false;
            bool runDefault = RunScriptWithSlot(file, triggerer, attachee, sap, scriptNum, startLine, slot,
                out bool remove, out int newScriptNum, extra);
            if (attachee)
            {
                if (remove && attachee.Type == ObjectType.Trap) DestroyObject(attachee);
                else if (remove) ClearScriptSlot(attachee, sap);
                // SAT_CHANGE_THIS_SCRIPT_TO_SCRIPT: the script rewrote its own slot number (Virgil's crash-site
                // dialog slot flips 1324↔1715 so later CallScriptEx handoffs run the scene script, not his everyday one).
                else if (newScriptNum != scriptNum && newScriptNum > 0) SetScriptSlot(attachee, sap, newScriptNum);
            }
            return runDefault;
        }

        // The shared execution body — used by object scripts (slot on the attachee) AND the "loose" sector/tile
        // scripts (no attachee; the persistent slot is keyed by sector id / tile loc). Loads the local
        // flags/counters into the invocation and writes them back; `remove` = the script asked to detach itself.
        private bool RunScriptWithSlot(ScriptFile file, WorldObject triggerer, WorldObject attachee, Sap sap,
            int scriptNum, int startLine, WorldObject.ScriptSlotState slot, out bool remove, out int newScriptNum,
            WorldObject extra = null)
        {
            if (TryExecuteBuiltinTrap(file, scriptNum, slot, triggerer, attachee, out remove))
            {
                newScriptNum = remove ? 0 : scriptNum;
                return false;
            }
            _scriptVm ??= new ScriptVm(_scripts, new RuntimeScriptGlobals(_gameState, _localPlayer));
            var ctx = new ScriptContext
            {
                Triggerer = triggerer,
                Attachee = attachee,
                Extra = extra,
                AttachmentPoint = (int)sap,
                ScriptNum = scriptNum, // locates the script's .dlg for FLOAT_LINE/PRINT_LINE
            };
            uint loadedFlags = 0, loadedCounters = 0;
            if (slot != null)
            {
                ctx.LocalFlags = loadedFlags = slot.Flags;
                ctx.LocalCounters = loadedCounters = slot.Counters;
                // SAT_DIALOG (retail 0x4472AC): what the script has set so far goes into the slot before
                // the conversation opens, when it differs from what is there.
                ctx.FlushLocals = () =>
                {
                    if (slot.Flags == ctx.LocalFlags && slot.Counters == ctx.LocalCounters) return;
                    slot.Flags = ctx.LocalFlags;
                    slot.Counters = ctx.LocalCounters;
                };
            }

            bool runDefault;
            try
            {
                runDefault = _scriptVm.Execute(file, ctx, startLine);
            }
            catch (System.Exception e)
            {
                // As if it had ended there: what it has set stays, and the default goes ahead. Whoever ran it (a blow,
                // a door, a timer) still finishes what it is about.
                _faults.Report($"Script {scriptNum} ({sap}) of {(attachee ? $"'{attachee.DisplayName}'" : "the ground")} failed", e, attachee);
                runDefault = true;
            }

            // object_script_execute (retail 0x441A92): the slot is written only when the script's own
            // copy — number, flags or counters — changed during the run. So an `lf` / `lc` that the
            // opening line of a conversation wrote into the slot, inside the SAT_DIALOG call, stays;
            // it is lost only when the script changed its own header in that same run, as in the engine.
            if (slot != null && (ctx.LocalFlags != loadedFlags || ctx.LocalCounters != loadedCounters
                || ctx.ScriptNum != scriptNum || ctx.RemoveScript))
            {
                slot.Flags = ctx.LocalFlags;
                slot.Counters = ctx.LocalCounters;
            }

            remove = ctx.RemoveScript;
            newScriptNum = ctx.ScriptNum; // SAT_CHANGE_THIS_SCRIPT_TO_SCRIPT may have rewritten it
            return runDefault;
        }

        // SAT_REMOVE_THIS_SCRIPT: detach the script number from the object so it won't fire again.
        private static void ClearScriptSlot(WorldObject wo, Sap sap) => SetScriptSlot(wo, sap, 0);

        // SAT_CHANGE_THIS_SCRIPT_TO_SCRIPT / SAT_CHANGE_SCRIPT / SAT_REMOVE_THIS_SCRIPT: write an object's
        // script slot (the engine's obj_arrayfield_script_set over OBJ_F_SCRIPTS_IDX) — every SAP we store a
        // field for. Virgil's crash-site duel flips his SAP_DIALOG slot 1324↔1715 this way, so the agent's
        // follow-up CallScriptEx handoffs run the scene script rather than his everyday dialog.
        internal static void SetScriptSlot(WorldObject wo, Sap sap, int num)
        {
            if (sap == Sap.Use && wo.UseScriptNum != num && wo.StopSpottedTrapEffect != null)
            {
                wo.StopSpottedTrapEffect();
                wo.StopSpottedTrapEffect = null;
            }
            wo.SetScriptNumber(sap, num);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CHANGE_SCRIPT</c> — write another object's script
        /// slot (the VM handles the running-slot case itself). Changes/removals persist in world deltas.</summary>
        public void SetSapScript(object obj, int sap, int num)
        {
            if (!(obj is WorldObject wo)) return;
            SetScriptSlot(wo, (Sap)sap, num);
            if (LogHeartbeats) Debug.Log($"[Script] CHANGE_SCRIPT: '{wo.DisplayName}' slot {(Sap)sap} → scr {num}.", this);
        }

        /// <summary>Queues a player map transition
        /// (handled by <see cref="StreamLoop"/>, like a jump point) so the world reload doesn't run mid-script.</summary>
        public void Teleport(int mapId, int x, int y) => QueuePlayerTeleport(mapId, x, y, false);

        private void QueuePlayerTeleport(int mapId, int x, int y, bool keepUnconscious)
        {
            if (_transitioning || _pendingJump.HasValue) return;
            _keepUnconsciousOnJump = keepUnconscious;
            long loc = ((long)x & 0xFFFFFFFFL) | ((long)y << 32);
            _pendingJump = new JumpPoint(0, 0, mapId, loc); // src unused; carries the destination only
            Debug.Log($"{nameof(ArcanumSectorDemo)}: scripted teleport → map {mapId} @ ({x},{y}).", this);
        }

        // ---- IScriptHost: focus resolution + object operations (script VM Phase 2) -------------

        // A profile of an older version kept the marks without what they change.
        private void LayMark(Character.PlayerCharacter pc, int number, bool isBlessing)
        {
            if (_tables.BuildMarkEffect(number, isBlessing) is Character.Effect effect) pc.Effects.Add(effect);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_AREA</c> → <c>area_of_object</c>. The nearest
        /// gamearea.mes area whose origin is within its radius of the object's GLOBAL tile (get_nearest_area
        /// + the radius membership the engine's townmap gate stands in for); 0 = AREA_UNKNOWN. Critters carry
        /// their live position on the transform, so use that.</summary>
        // An object's LIVE local tile — a critter walks away from its authored spawn tile, so its stored
        // .Tile goes stale; read the transform instead. Static objects keep their authored tile. Vicinity
        // and distance checks MUST use this: a follower (Virgil) standing next to the PC still has his spawn
        // tile in .Tile, so a stale check drops him from the crash-site agent's "find Virgil" vicinity loop.
        internal Vector2Int LiveTileOf(WorldObject o)
            => o.Type == ObjectType.Npc || o.Type == ObjectType.Pc
                ? IsoProjection.WorldToTile(o.transform.position, PixelsPerUnit) : o.Tile;

        // An object's GLOBAL tile — its live local tile plus the loaded ring's sector origin.
        public Vector2Int GlobalTileOf(WorldObject wo)
        {
            Vector2Int render = LiveTileOf(wo);
            return new Vector2Int(_map.Centre.x * SectorTiles + render.x, _map.Centre.y * SectorTiles + render.y);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ACTION_WALK_TO</c> / <c>SAT_ACTION_RUN_TO</c> — give a
        /// critter a scripted move goal to a global tile (the crash-site agent flees once talked down). The
        /// script's (x, y) are global tiles; convert to the loaded ring's local space and drive a
        /// <see cref="ScriptedMoveController"/>.</summary>
        public void ActionMoveTo(object obj, int gx, int gy, bool run)
        {
            // sub_4339A0 (0x4339A0): the order is lost on one that lies senseless or is switched off, that waits for its
            // turn or that is being talked to.
            if (!(obj is WorldObject wo) || wo.Type != ObjectType.Npc || wo == _dialogWith) return;
            Character.Critter walker = wo.EnsureCritter();
            if (!CombatStats.IsActive(walker) || !Combat.IsTurn(walker)) return;
            if (_controllers.FighterOf(wo)) return; // nor is a walk begun in a fight (sub_44D3B0, 0x44D3B0)
            var local = new Vector2Int(gx - _map.Centre.x * SectorTiles, gy - _map.Centre.y * SectorTiles);

            // Only the very tile ends the walk (sub_424D90, 0x424D90); the range of three that the script action passes
            // on is never read. The crash-site Molochean agent's script (1717) tells him to run to his own spawn tile on
            // every heartbeat once he has been talked to; in the original he runs there and stays, to be followed or not.
            if (local == wo.Tile) return;

            // Go dedups a same-target re-issue (the heartbeat stutter guard) but a NEW destination PREEMPTS
            // the in-flight goal, like engine anim goals — the agent's post-dialog RUN south must replace
            // his interrupted walk north, not be swallowed by it.
            ScriptedMover(wo).Go(this, wo, PixelsPerUnit, local, run);
        }

        internal ScriptedMoveController ScriptedMover(WorldObject wo)
        {
            ScriptedMoveController mover = _controllers.WalkerOf(wo);
            if (!mover)
            {
                if (!wo.TryGetComponent(out mover)) mover = wo.gameObject.AddComponent<ScriptedMoveController>();
                _controllers.SetWalker(wo, mover);
            }
            return mover;
        }

        private const int OcfUndead = 0x4, OcfAnimal = 0x8; // OBJ_F_CRITTER_FLAGS bits (obj_flags.h)

        // The three backgrounds critter_is_dumb (0x45FC00) counts as dumb whatever the intelligence;
        // only the player has a background.
        private const int BackgroundIdiotSavant = 55, BackgroundFrankensteinMonster = 74,
            BackgroundBrideOfFrankenstein = 75;

        /// <summary>Whether a world-map area is known to the PC (engine <c>area_is_known</c>) — the world-map
        /// snap only pulls travel toward areas the player has discovered.</summary>
        public bool IsAreaKnown(int area)
            => _localPlayer?.Character?.Story?.AreaKnown(area) ?? false;

        /// <summary>Reveal a world-map area (engine <c>area_set_known</c>) — used by travel auto-discovery when
        /// the party passes within an area's radius.</summary>
        public void MarkAreaKnown(int area)
            => _localPlayer?.Character?.Story?.MarkAreaKnown(area);

        /// <summary><see cref="IScriptHost"/>: run another object's attachment-point script
        /// (<c>SAT_CALL_SCRIPT_EX</c>). A <c>SAP_DIALOG</c> call opens the attachee's conversation at the line
        /// (the tile/cutscene dispatcher); other points run the object's corresponding slot script.</summary>
        public void RunObjectScript(object triggerer, object attachee, int sap, int line)
        {
            if (!(attachee is WorldObject npc)) return;
            var point = (Sap)sap;
            int num = point == Sap.Dialog ? npc.DialogNum : ScriptNumFor(npc, point);
            ScriptFile file = num > 0 ? _scriptDb?.Get(num) : null;
            if (file == null) return;
            if (_objectScriptDepth >= MaxObjectScriptDepth)
            {
                Debug.LogWarning($"Script {num} line {line} on '{npc.DisplayName}' calls itself without end; stopped.", this);
                return;
            }
            _objectScriptDepth++;
            try { RunScriptCore(file, triggerer as WorldObject, npc, point, num, line); }
            finally { _objectScriptDepth--; }
        }

        private const int MaxObjectScriptDepth = 32;
        private int _objectScriptDepth; // SAT_CALL_SCRIPT_EX nesting

        // Share the write-side slot map: CALL_SCRIPT_EX must reach every stored attachment point.
        private static int ScriptNumFor(WorldObject wo, Sap sap) => wo.ScriptNumber(sap);

        /// <summary><see cref="IScriptHost"/>: load a parsed script by number for <c>SAT_CALL_SCRIPT</c>.</summary>
        public ScriptFile GetScript(int num) => _scriptDb?.Get(num);

        // ── the July 2026 script-action tail: object/critter state, clock getters, world toggles ──

        /// <summary><see cref="IScriptHost"/>: <c>SAT_DESTROY</c> → <c>object_destroy</c>. Items leave
        /// their holder's inventory; world objects tombstone in the save delta like a consumed object.</summary>
        public void DestroyObject(object obj)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            if (wo == _playerObject) return; // the engine never destroys the local PC from a script
            NotifyObjectConsumed(wo);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_TRANSFORM_ATTACHEE_INTO_BASIC_PROTOTYPE</c> (script.c:1804): something
        /// new takes the place of the old, on its tile or in the pack it lay in (the full Stillwater trap for the empty
        /// one), with the same share of health and fatigue and the same facing, and is the attachee from here on. The
        /// operand is a BASIC prototype number: the engine creates through <c>mp_object_create</c> → <c>sub_4685A0</c>,
        /// which adds 20 (proto.c:481).</summary>
        public object TransformToProto(object obj, int basicPrototype)
        {
            if (!(obj is WorldObject old) || !old) return obj;
            WorldObject holder = Interaction.IsItemType(old.Type) ? FindSpellObject(old.ParentOid) : null;
            int facing = ArtId.Type(old.ArtId) == ArtId.TypeItem ? 0 : old.Facing;
            Character.CritterStats before = old.EnsureCritter()?.Stats;
            int health = before != null ? PercentOf(before.Hp, before.MaxHp)
                : PercentOf(old.HpPoints + old.HpAdjustment - old.HpDamage, old.HpPoints + old.HpAdjustment);
            int fatigue = before != null ? PercentOf(before.Fatigue, before.MaxFatigue) : 100;

            int proto = basicPrototype + BasicPrototypeOffset;
            WorldObject spawned = CreateWorldObject(proto, LiveTileOf(holder ? holder : old), encounter: false);
            if (!spawned)
            {
                Debug.LogWarning($"[Script] TRANSFORM_ATTACHEE: proto {proto} did not materialize — attachee kept.", this);
                return obj;
            }

            DestroyObject(old);
            Character.CritterStats after = spawned.EnsureCritter()?.Stats;
            if (after != null)
            {
                after.HpDamage = DamageAt(health, after.MaxHp);
                after.FatigueDamage = after.MaxFatigue * (100 - fatigue) / 100;
            }
            else
            {
                spawned.HpDamage = DamageAt(health, spawned.HpPoints + spawned.HpAdjustment);
            }

            SetRotation(spawned, facing);
            if (holder && Interaction.IsItemType(spawned.Type) && _packs.Transfer(spawned, holder))
                _events?.Items.RaiseMoved(spawned, holder, ItemMove.PickUp);
            return spawned;

            static int PercentOf(int value, int max) => max > 0 ? 100 * value / max : 100;
            static int DamageAt(int percent, int max) => Mathf.Max(0, Mathf.Min(max - 1, max * (100 - percent) / 100));
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_CURRENT_HOUR</c> (timeevent.c:241).</summary>
        private int HourNow => _timeOfDay ? _timeOfDay.Calendar.Hour : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_SET_ROTATION</c> — swap the current art's rotation
        /// (<c>tig_art_id_rotation_set</c>, tig art.c:797) and re-render. The rotation sits in bits 11–13
        /// of an art id (9–11 for lights and eye candy); tiles, items, interface, roof and facade art
        /// have none. (Bits 4–5 are the PALETTE: writing the rotation there, as this did until
        /// 2026-12-04, recoloured the critter and left it facing as before.)</summary>
        public void SetRotation(object obj, int rotation)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            int type = ArtId.Type(wo.ArtId);
            if (type == ArtId.TypeTile || type == ArtId.TypeInterface || type == ArtId.TypeItem || type == ArtId.TypeMisc
                || type == ArtId.TypeRoof || type == ArtId.TypeFacade) return;
            int shift = type == ArtId.TypeLight || type == ArtId.TypeEyeCandy ? 9 : 11;
            uint art = (wo.ArtId & ~(7u << shift)) | ((uint)(rotation & 7) << shift);
            if (art == wo.ArtId) return;
            wo.SetArt(art);
            // A creature is drawn by its animator: the clip it stands in is the one of the new facing.
            if ((type == ArtId.TypeCritter || type == ArtId.TypeMonster || type == ArtId.TypeUniqueNpc)
                && wo.TryGetComponent(out SpriteFrameAnimator animator) && !animator.IsPlayingOnce
                && TryLoadCombatAnim(art, out Sprite[] frames, out float fps))
                animator.SetClip(frames, fps, artId: art);
        }

        /// <summary>The engine scrolls the view at the edges of the screen now: in its main mode, while a target is
        /// picked, in a conversation (<c>intgame_mode_scrolling</c>, intgame.c:724).</summary>
        internal bool CanScrollAtEdge => !IsUiOpenApartFromDialog && !_travel.IsActive && !AtTitle && !_cutscenes.IsScreenTaken;

        /// <summary>The direction the pointer pushes the view in at the edge of the screen, -1 for none.</summary>
        internal int EdgeScrollDirection => _camController ? _camController.EdgeDirection : -1;

        /// <summary>The view was last moved by the edge of the screen and has not returned to the character.</summary>
        internal bool IsViewAtEdgeScroll => _camController && _camController.IsMovedByEdge;

        internal bool IsEdgeScrollBlocked => _camController && _camController.IsEdgeBlocked;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_SCROLL_DISTANCE</c> → the local PC's
        /// <c>PERCEPTION/2 + 3</c> tiles (scroll.c:555).</summary>
        public int GetScrollDistance()
        {
            Character.Critter pc = LocalCritter;
            return pc != null ? pc.Stats.Effective(Character.Stat.Perception) / 2 + 3 : 0;
        }

        // Monster generators: ArcanumSectorDemo.Generators.cs.

        /// <summary><see cref="IScriptHost"/>: <c>SAT_FLOAT_NEWSPAPER_HEADLINE</c> — float today's
        /// headline over the NPC, followed by the newsboy's cry (script.c 0x4494DF). Retail appends '.'
        /// unless the headline already ends in .?! (the CE transcription has an off-by-one here), then a
        /// space and a generated NPC line from 4100–4199 (<c>dialog_copy_npc_newspaper_msg</c> — empty
        /// when the NPC cannot speak). The cry floats even when there is no headline.</summary>
        public void FloatNewspaperHeadline(object npc)
        {
            if (!(npc is WorldObject wo) || !wo || _gameState == null || _vfs == null) return;
            string text = NewspaperHeadline(_gameState.Newspapers.Current);
            if (text.Length > 0)
            {
                char last = text[text.Length - 1];
                if (last != '.' && last != '?' && last != '!') text += ".";
                text += " ";
            }

            Formats.Dialog.SpokenLine cry = AiCanSpeak(wo, true) == SpeakOk && wo.Type == ObjectType.Npc
                ? BarkLine(wo, _playerObject, 4100, 4199) : null;
            text += cry?.Text;
            if (text.Length == 0) return;
            TurnToPlayer(wo);
            SayOverHead(wo, text, Color.white);
            Speak(cry, _playerObject);
        }

        /// <summary>Engine <c>written_ui_newspaper_headline</c>: the paper number is its own headline key in
        /// <c>mes/gamenewspaper.mes</c>; "" when there is no such paper.</summary>
        public string NewspaperHeadline(int newspaper) => _texts.Headline(newspaper);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ACTION_STOP_ATTACKING</c> → <c>ai_stop_attacking</c>:
        /// the critter drops out of the fight.</summary>
        public void StopAttacking(object obj)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            if (wo.Type == ObjectType.Pc)
            {
                foreach (WorldObject follower in new List<WorldObject>(AllFollowersOf(wo))) StopAttacking(follower);
                return;
            }
            if (wo.Type != ObjectType.Npc) return;
            WorldObject focus = FindSpellObject(wo.CombatMemory?.Focus);
            if (focus) EndNpcHostility(wo, focus);
            if (!wo) return;
            if (CombatPcLeader(wo)) wo.NpcFlags |= 0x20000000;
            wo.CritterFlags2 &= ~TargetLock;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ACTION_PERFORM_ANIMATION</c> → <c>anim_goal_animate</c>:
        /// play the given art-anim index once at the current facing, then fall back to the idle loop.</summary>
        public void PerformAnimation(object obj, int anim)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            uint clip = CritterArtResolver.WithAnimRotation(wo.ArtId, anim, CritterArtResolver.RotationOf(wo.ArtId));
            if (!TryLoadCombatAnim(clip, out Sprite[] frames, out float fps)) return;
            var animator = wo.GetComponent<SpriteFrameAnimator>();
            if (!animator) animator = wo.gameObject.AddComponent<SpriteFrameAnimator>();
            BeginNpcAction(wo, animator);
            animator.PlayOnce(frames, fps, null, artId: clip);
        }

        // A line of the script's own .dlg (dialog number == script number), said without a conversation:
        // script_float_line / script_print_line (retail 0x44B1F0, 0x44B390) build it through sub_413A30 →
        // sub_416840 — the line's EFFECT field runs (24 shipped floated lines set quests, flags, rumors
        // and reactions this way), `g:` / `i:` give their generated lines, a female PC gets the female
        // text and @name@ codes are replaced. ai_can_speak is not asked.
        private void ShowDialogLine(WorldObject obj, int scriptNum, int lineNum, string tag, bool toHud = false,
            int messageKind = (int)UI.UiMessageKind.Exclamation)
        {
            Formats.Dialog.DialogScript dlg = _texts.Dialog(scriptNum);
            if (dlg == null)
            {
                if (LogPortals) Debug.Log($"[Script] {tag} {scriptNum}:{lineNum} — no .dlg", this);
                return;
            }

            Formats.Dialog.SpokenLine line = ScriptLine(dlg, lineNum, obj);
            string text = line.Text;
            Debug.Log($"[Script] {tag} '{(obj != null ? obj.DisplayName : "?")}': {text}", this);
            if (toHud)
            {
                // A printed line belongs to the message window and never takes a spoken line's place:
                // an empty one shows nothing.
                if (string.IsNullOrWhiteSpace(text)) return;
                if (_hud)
                {
                    _messages.Show(_messages.Printed(messageKind, text));
                    return; // the message window has it — drawn now, or held back as a hint
                }
            }

            if (!obj) return;
            // dialog_ui_float_line → dialog_ui_npc_say (retail 0x568430, 0x568540): the speaker turns to
            // the player, the line replaces the one over its head — an empty one too — and is green when
            // a player character says it.
            if (!toHud && obj.Type == ObjectType.Npc) TurnToPlayer(obj);
            SayOverHead(obj, text, obj == _playerObject ? Color.green : Color.white);
            if (!toHud) Speak(line, _playerObject);
        }

        private Formats.Dialog.SpokenLine ScriptLine(Formats.Dialog.DialogScript dlg, int lineNum, WorldObject speaker)
        {
            if (!speaker || !(_localPlayer?.Character is Character.PlayerCharacter pc)) return "";
            var npc = speaker.Type == ObjectType.Npc ? speaker.EnsureCritter() as Character.NpcCharacter : null;
            // A PC, sign or container supplies a speaker name without acquiring NPC state.
            var context = new Character.DialogContextAdapter(pc, npc, _gameState, this, speaker: speaker);
            return Formats.Dialog.DialogConversation.SayLine(dlg, lineNum, context);
        }

        // Set/clear an object's OF_OFF (hidden/inactive) state and show/hide its view.
        private void SetObjectOff(WorldObject wo, bool off)
        {
            if (wo == null) return;
            wo.Off = off;
            if (off && wo == _dialogWith) CloseConversation();
            if (off) RemoveSpeech(wo);
            if (wo.LightArtId != 0) _light.Switch(wo);
            wo.ObjectFlags = off ? wo.ObjectFlags | (uint)OF_Off : wo.ObjectFlags & ~(uint)OF_Off;
            // The view too: an object that was created switched off has its view disabled, and switching
            // the object on must show it — unless it is not to be drawn (a sleeper in its bed).
            _look.ShowVisibility(wo);
            if (wo.gameObject != null) wo.gameObject.SetActive(!off);
        }

        // ---- day/night standpoints (engine ai_standpoints_process, ai.c:2685) ------------------

        /// <summary>Engine <c>ai_is_day</c>: 6:00–20:59.</summary>
        private bool IsAiDay => _timeOfDay && _timeOfDay.Hour >= 6f && _timeOfDay.Hour < 21f;

        // The current map's MapList id (0 = unknown) — cached per map folder.
        private string _mapIdFor; private int _mapIdCache;
        internal int CurrentMapId
        {
            get
            {
                if (_map.Folder == _mapIdFor) return _mapIdCache;
                _mapIdFor = _map.Folder;
                _mapIdCache = 0;
                string name = _map.Folder != null && _map.Folder.StartsWith("maps/") ? _map.Folder.Substring(5) : _map.Folder;
                if (_tables.Maps != null && !string.IsNullOrEmpty(name))
                    foreach (Formats.World.MapListEntry e in _tables.Maps.Entries)
                        if (string.Equals(e.Name, name, System.StringComparison.OrdinalIgnoreCase))
                        { _mapIdCache = e.MapId; break; }
                return _mapIdCache;
            }
        }

        // Idle NPCs head to their active (day/night) standpoint. Ported gates: followers and combatants
        // are exempt; during the transition hours (6 and 21) only 1-in-1000 ticks process, staggering the
        // town-wide rush; a cross-map standpoint does nothing outside the forced pass. Each NPC also gets
        // a one-time FORCED pass when it materializes (the engine's map-load snap, ai.c:2888): out of
        // place → teleported straight to the standpoint, so night maps start in their night arrangement.
        // The patrol route comes first (ai_waypoints_process) and pre-empts the standpoint. Arrived at a
        // standpoint with a bed on its tile, the NPC gets in (ArcanumSectorDemo.NpcSleep.cs).
        // How often the two sweeps below look for a critter whose AI tick is due: the shortest tick there
        // is (250 game ms next to the player = 31 real ms).
        private const float AiSweepSeconds = 1f / 32f;

        /// <summary>The wait until a critter's next AI tick — <c>ai_timeevent_delay</c> (ai.c:3001):
        /// 250 ms next to the player, 5000 ms at 30 tiles or more. The event is on the GAME clock
        /// (<c>TIMEEVENT_TYPE_AI</c> is <c>TIME_TYPE_GAME_TIME</c>, timeevent.c:103), which runs 8 times
        /// as fast as real time: 31 to 625 real milliseconds.</summary>
        internal float AiTickSeconds(int tilesFromPlayer)
        {
            float gameMs = 250f + 4750f * Mathf.Clamp(tilesFromPlayer, 0, 30) / 30f;
            return _timeOfDay ? _timeOfDay.RealSeconds(gameMs) : gameMs / 1000f / TimeOfDay.GameSecondsPerRealSecond;
        }

        // anim_goal_wander and its dark variant (0x425930, 0x425D60). The walk must
        // fit the radius even when a detour around an obstacle is necessary.
        private void Wander(WorldObject npc, Vector2Int tether, int radius)
        {
            if (Combat.TurnBasedActive || (_controllers.WalkerOf(npc) && _controllers.WalkerOf(npc).IsMoving)) return;
            var target = new Vector2Int(tether.x - _map.Centre.x * SectorTiles + RandomBetween(-radius, radius),
                tether.y - _map.Centre.y * SectorTiles + RandomBetween(-radius, radius));
            RouteLighting lighting = (npc.NpcFlags & WorldObject.OnfWanders) == 0 ? _light.Capture() : null;
            List<Vector2Int> path = WanderPath(npc, target, radius, lighting);
            if (path == null)
            {
                npc.NextStandpointTick = Mathf.Max(npc.NextStandpointTick, Time.time + ScriptedMoveController.WanderDelay);
                return;
            }
            ScriptedMover(npc).Go(this, npc, PixelsPerUnit, path[path.Count - 1], run: false, wanderPath: path);
        }

        internal List<Vector2Int> WanderPath(WorldObject npc, Vector2Int target, int radius, RouteLighting lighting)
        {
            int distance = CombatGeometry.TileDistance(npc.Tile, target);
            if (distance == 0 || distance > radius + 1) return null;
            if (lighting != null && lighting.Luminance(target) > lighting.Luminance(npc.Tile)) return null;
            // The retry (PATH_FLAG_0x0001) omits the final step. A destination five
            // tiles away can still produce a four-step wander.
            int width = (radius + 1) * 2 + 1;
            ActorTraversal movement = MovementFor(npc);
            if (distance <= radius)
            {
                List<Vector2Int> exact = Pathfinding.FindPath(npc.Tile, target, movement, width * width);
                if (exact.Count > 0 && exact.Count <= radius) return exact;
            }
            List<Vector2Int> path = Pathfinding.FindPathAdjacent(npc.Tile, target, movement, width * width);
            return path.Count > 0 && path.Count <= radius ? path : null;
        }

        private void TickStandpoints()
        {
            using var sample = SectorMarkers.Standpoints.Auto();
            if (_map.State == null || !_timeOfDay) return;
            float now = Time.time;
            Vector2Int playerTile = _playerCtrl ? _playerCtrl.Tile : Vector2Int.zero;
            bool day = IsAiDay;
            int hour = (int)_timeOfDay.Hour;
            bool staggered = hour == 6 || hour == 21;
            using var batch = new WorldState.RemovalBatch(_map.State);
            System.Collections.Generic.IReadOnlyList<WorldObject> objs = _map.State.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject wo = objs[i];
                if (!wo || wo.Type != ObjectType.Npc || wo.IsDead || now < wo.NextStandpointTick) continue;
                try
                {
                    TickStandpoint(wo, now, playerTile, day, staggered);
                }
                catch (System.Exception e)
                {
                    ReportFault("The standpoint", wo, e);
                }
            }
        }

        // Of what is done for many things at a time. The others still have their turn.
        private readonly FaultLog _faults = new FaultLog();

        private void ReportFault(string what, WorldObject of, System.Exception error)
            => _faults.Report($"{what} of {(of ? $"'{of.DisplayName}' ({of.Oid})" : "a thing that is gone")} failed", error, of);

        private void TickStandpoint(WorldObject wo, float now, Vector2Int playerTile, bool day, bool staggered)
        {
            if (wo.IsFollower || IsNpcPickupPending(wo) || !string.IsNullOrEmpty(wo.LeaderOid)
                || (wo.NpcFlags & WorldObject.OnfAiWaitHere) != 0 || wo.IsInCombat || IsGenerator(wo))
            {
                // The forced pass belongs to the first heartbeat, with a leader or without (ai.c:2880). One who
                // leaves the party later walks to the post, over the script tiles on the way.
                wo.StandpointSnapDone = true;
                return;
            }

            if (wo == _dialogWith) return; // sub_4A8570: not while it is being talked to
            // ai_action_perform (ai.c:2320, retail 0x4AC180): only an NPC without a danger keeps its rounds.
            // One that flees or has surrendered stays where it ran to until UpdateIdleFlight calms it.
            if (wo.StandpointSnapDone && (wo.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0) return;
            // The engine looks at the standpoint on the NPC's own AI tick (ai.c:2448) — which is also
            // what the one-in-a-thousand of the staggered hours below is counted in.
            int distance = CombatGeometry.TileDistance(playerTile, LiveTileOf(wo));
            wo.NextStandpointTick = now + AiTickSeconds(distance);
            if (wo.StandpointSnapDone && (distance > 30 || Combat.TurnBasedActive
                || (!Interaction.IsAsleep(wo) && !CombatStats.CanAct(wo.Critter)))) return;

            long sp = day ? wo.StandpointDay : wo.StandpointNight;
            // The forced pass is LOAD-time only (the engine's map-open sweep) — consume it even for
            // OFF critters, so an NPC revealed LATER (the Molochean agent: heartbeat toggles him on
            // and re-homes him 27 tiles north) WALKS to its new standpoint like the engine's normal
            // pass, instead of teleporting. Off critters don't move; their snap window still closes.
            bool force = !wo.StandpointSnapDone;
            wo.StandpointSnapDone = true;
            if (ProcessWaypoints(wo, force, day)) return;
            bool asleep = Interaction.IsAsleep(wo);
            if (!asleep && (wo.Off || (wo.ObjectFlags & OfDontDraw) != 0)) return; // ai.c:2699
            if (sp == 0) return; // unset field — no schedule

            bool elsewhere = wo.TeleportMap != 0 && wo.TeleportMap != CurrentMapId;
            if (elsewhere && !force) return;
            if (!force && staggered && RandomBetween(1, 1000) != 1) return;

            var target = new Vector2Int((int)(sp & 0xFFFFFFFFL), (int)(sp >> 32)); // LOCATION_GET_X/Y
            Vector2Int global = GlobalTileOf(wo);
            int dist = Mathf.Max(Mathf.Abs(target.x - global.x), Mathf.Abs(target.y - global.y));
            int wanderRange = (wo.NpcFlags & (WorldObject.OnfWanders | WorldObject.OnfWandersInDark)) != 0 ? 4 : 1;
            if (dist <= wanderRange)
            {
                ArrivedAtStandpoint(wo, target); // its bed, once
                // A change of sleep state consumes this tick.
                if (wanderRange > 1 && !asleep && !Interaction.IsAsleep(wo)) Wander(wo, target, wanderRange);
                return;
            }

            // Away from the standpoint: a sleeper wakes and walks from the next tick; the "looked for
            // the bed" latch is dropped (ai.c:2757-2766).
            if (asleep)
            {
                WakeUp(wo);
                return;
            }

            wo.NpcFlags &= ~WorldObject.OnfWaypointsBed;
            if (force && elsewhere) MoveScheduledActor(wo, target);
            else if (force)
            {
                // Load-time snap: place the NPC AT the standpoint instantly (engine sub_43E770).
                PlaceOnGlobalTile(wo, target);
                if (LogHeartbeats)
                    Debug.Log($"[Standpoint] snapped '{wo.DisplayName}' to its {(day ? "day" : "night")} spot {target}.", this);
            }
            else
            {
                ActionMoveTo(wo, target.x, target.y, run: false); // walk (no-op while already moving)
            }
        }

        // ---- heartbeats (engine ai_timeevent_process) ------------------------------------------

        // Periodic per-object tick. SAP_FIRST_HEARTBEAT runs once; SAP_HEARTBEAT runs only within 30 tiles of the
        // player (engine sub_4AD420). Driven by WorldSimulation's sweep (registered in InitWorldSystem); the
        // PER-OBJECT interval is the engine's ai_timeevent schedule — see AiTickSeconds: 250 game ms next to
        // the player, 5000 at 30 tiles and beyond, so distant NPCs tick less often.
        private void TickObjectHeartbeats()
        {
            using var sample = SectorMarkers.Heartbeats.Auto();
            // A map comes in over many frames. In the engine it is there as a whole before the first of these events, and a
            // script that runs once would find nobody who comes in after its owner.
            if (_map.State == null || _playerCtrl == null || IsChangingMap) return;
            float now = Time.time;
            Vector2Int playerTile = _playerCtrl.Tile; // live tile (NOT _playerObject.Tile — the stale spawn marker)
            using var batch = new WorldState.RemovalBatch(_map.State);
            System.Collections.Generic.IReadOnlyList<WorldObject> objs = _map.State.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject wo = objs[i];
                if (!wo) continue;
                try
                {
                    TickHeartbeat(wo, now, playerTile);
                }
                catch (System.Exception e)
                {
                    ReportFault("The heartbeat", wo, e);
                }
            }
        }

        private void TickHeartbeat(WorldObject wo, float now, Vector2Int playerTile)
        {
            // NOTE: OFF objects still tick — the engine's ai_timeevent_process gates only on
            // dead/combat/distance, and that's exactly how authored-off NPCs REVEAL themselves
            // (the crash-site Molochean agent scr 1717, Arbalah scr 2787: IF self switched off →
            // TOGGLE_STATE). Skipping them left the 336 authored-off NPCs hidden forever.
            if (now >= wo.NextHeartbeat && ShouldExpireEncounter(wo, playerTile))
            {
                ConsumePersistedObject(wo);
                // A veto ends this event too. Allow normal streaming until the next activation.
                if (wo && (wo.ObjectFlags & 1u) == 0) wo.EncounterDestroyVetoed = true;
                return;
            }
            if (wo.IsDead)
            {
                if (wo.CombatMemory?.WipeAtMs > 0 && _timeOfDay) CheckCorpseFocus(wo, _timeOfDay.Calendar.TotalMs);
                return;
            }
            if (IsGenerator(wo))
            {
                TickGenerator(wo, playerTile);
                return;
            }

            bool wantsFirst = !wo.FirstHeartbeatDone && (wo.FirstHeartbeatScriptNum != 0
                || (wo.Type == ObjectType.Npc && wo.Inventory != null && wo.Inventory.Count != 0));
            // NEW_SECTOR keeps a critter on the sweep even with no heartbeat left (Virgil's greeter
            // removes itself, but his sector-arrival script must keep watching his position).
            if (now < wo.NextHeartbeat) return;
            bool pickupOnly = !wo.IsFollower && wo.HeartbeatScriptNum == 0 && !wantsFirst && wo.NewSectorScriptNum == 0
                && (wo.NpcFlags & (WorldObject.OnfDemaintainSpells | CheckWield | CheckWeapon)) == 0 && !CanOfferHealing(wo)
                && (wo.CritterFlags & (CombatScriptCallbacks.CombatModeFlag | WorldObject.OcfSurrendered | WorldObject.OcfFleeing)) == 0;
            if (pickupOnly && (wo.Type != ObjectType.Npc || wo.Off || Interaction.IsAsleep(wo)) || IsArriving(wo)) return;

            int dist = CombatGeometry.TileDistance(playerTile, LiveTileOf(wo));
            try
            {
                if (!pickupOnly)
                {
                    RunHeartbeat(wo, dist);
                    TickNewSector(wo);
                }
                else if (dist <= 30 && _playerObject && !_playerObject.Off) TryIdlePickup(wo, RandomBetween(1, 100));
            }
            finally
            {
                wo.NextHeartbeat = now + AiTickSeconds(dist); // also of one that throws: it has had its turn
            }
        }

        // SAP_NEW_SECTOR (engine critter sector-change event): fires when a scripted critter's live
        // position crosses into a different 64×64 sector — Virgil's arrival remarks work this way.
        private void TickNewSector(WorldObject wo)
        {
            if (wo.NewSectorScriptNum == 0) return;
            Vector2Int tile = IsoProjection.WorldToTile(wo.transform.position, PixelsPerUnit);
            var sector = new Vector2Int(
                Mathf.FloorToInt((float)tile.x / SectorTiles), Mathf.FloorToInt((float)tile.y / SectorTiles));
            if (wo.NewSectorLast == null) { wo.NewSectorLast = sector; return; } // seed silently at spawn
            if (wo.NewSectorLast.Value == sector) return;
            wo.NewSectorLast = sector;
            RunObjectScript(wo, wo.NewSectorScriptNum, Sap.NewSector);
        }

        private void RunHeartbeat(WorldObject wo, int dist)
        {
            bool runAi = true;
            if (!wo.FirstHeartbeatDone)
            {
                wo.FirstHeartbeatDone = true;
                if (wo.Type == ObjectType.Npc) wo.NpcFlags |= CheckWield;
                bool wasOff = wo.Off;
                runAi = RunAttachedScript(wo, wo, Sap.FirstHeartbeat);
                if (!wasOff && wo.Off) // a self-gating FIRST_HEARTBEAT just hid this object — pin the culprit
                    Debug.Log($"[SelfHide] SAP_FIRST_HEARTBEAT scr {wo.FirstHeartbeatScriptNum} hid '{wo.DisplayName}' " +
                              $"(name {wo.NameIndex}, proto {wo.PrototypeNumber}) @ {wo.Tile}", this);
            }
            if (!runAi || !wo || Combat.TurnBasedActive) return; // ai.c sub_4AD420: ordinary AI heartbeats yield to the subturn.
            // ai.c 0x4AD420 / 0x4AD4D0. Both distances use location_dist (maximum axis).
            WorldObject leader = dist > 30 ? CatchUpLeader(wo) : null;
            if (leader)
            {
                _controllers.FollowerOf(wo).WarpTo(LiveTileOf(leader));
                return;
            }
            if (dist <= 30 && !wo.IsDead && wo.HeartbeatScriptNum != 0) // ticks OFF objects too (reveal gates)
            {
                int hbScr = wo.HeartbeatScriptNum; // capture BEFORE the script can REMOVE_THIS_SCRIPT (→ 0)
                if (LogHeartbeats) Debug.Log($"[Heartbeat] '{wo.DisplayName}' @ {wo.Tile} scr {hbScr} dist={dist}", this);
                bool wasOff = wo.Off;
                runAi = RunAttachedScript(wo, wo, Sap.Heartbeat);
                if (!wasOff && wo.Off)
                    Debug.Log($"[SelfHide] SAP_HEARTBEAT scr {hbScr} hid '{wo.DisplayName}' " +
                              $"(name {wo.NameIndex}, proto {wo.PrototypeNumber}) @ {wo.Tile}", this);
                else if (wasOff && !wo.Off)
                    Debug.Log($"[Reveal] SAP_HEARTBEAT scr {hbScr} revealed '{wo.DisplayName}' " +
                              $"(name {wo.NameIndex}, proto {wo.PrototypeNumber}) @ {wo.Tile}", this);
            }
            else if (LogHeartbeats && wo.HeartbeatScriptNum != 0 && dist > 30)
                WarnOncePerObj(wo); // too far to tick yet
            if (runAi && dist <= 30 && wo && !wo.IsDead)
            {
                if ((wo.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) != 0
                    && !NpcCombatant.TryGet(wo, out NpcCombatant _)) UpdateIdleFlight(wo);
                ProcessCombatAiCycle(wo, allowHealing: true);
            }
        }

        private readonly System.Collections.Generic.HashSet<int> _farLogged = new System.Collections.Generic.HashSet<int>();
        private void WarnOncePerObj(WorldObject wo)
        {
            if (_farLogged.Add(wo.GetInstanceID()))
                Debug.Log($"[Heartbeat] '{wo.DisplayName}' @ {wo.Tile} has scr {wo.HeartbeatScriptNum} but is >30 tiles away — won't tick until you approach.", this);
        }

        // Runs a script attached to an object (triggerer == attachee == the object), honouring RemoveThisScript.
        private void RunObjectScript(WorldObject wo, int scriptNum, Sap sap)
        {
            ScriptFile file = _scriptDb?.Get(scriptNum);
            if (file == null) return;
            RunScriptCore(file, wo, wo, sap, scriptNum, 0);
        }

        internal static int TileDistance(Vector2Int a, Vector2Int b)
        {
            int dx = a.x - b.x, dy = a.y - b.y;
            return Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dy * dy));
        }

        // ---- terrain ---------------------------------------------------------------------------

        // ---- objects ---------------------------------------------------------------------------

        // Of the game's data, or of a module's. The rest is played without it.
        internal static void ReportUnreadable(string path, System.Exception error)
            => Debug.LogWarning($"'{path}' cannot be read and is left out: {error.GetType().Name}, {error.Message}");

        private void RestoreFollowers()
        {
            foreach (WorldObject body in _followersToRestore)
            {
                try
                {
                    RestoreFollowerInventory(body);
                }
                catch (System.Exception e)
                {
                    Debug.LogException(e, body);
                    _companionFault ??= e;
                }
            }

            _followersToRestore.Clear();
        }

        private readonly List<WorldObject> _followersToRestore = new List<WorldObject>(); // recruited this sector-load
        private System.Exception _companionFault; // the first of the start, which it ends

        // ── Hover rollover — the rotwin info block (engine intgame_examine_object, ui/intgame.c). Each object
        // type shows a different set of fields; this is the text-only port (the engine also draws a portrait +
        // HP/fatigue bars). WALL/PROJECTILE show nothing (the engine skips them). Labels/strings come from
        // mes/intgame.mes; reaction names from mes/reaction.mes (order Love(0)…Hatred(6)).
        private const uint SceneryMarksTownMap = 0x8; // OSCF_MARKS_TOWNMAP
        private const int LevelLine = 0, ReactionLine = 1, DeadLine = 16; // intgame.mes

        /// <summary>The hover-rollover text for the object under the cursor (engine intgame_examine_object
        /// dispatch). Null = show nothing (walls, projectiles, or an unnamed scenery).</summary>
        public string BuildRollover(WorldObject obj)
        {
            if (!obj) return null;
            switch (obj.Type)
            {
                case ObjectType.Wall:
                case ObjectType.Projectile:
                    return null;
                case ObjectType.Pc:
                case ObjectType.Npc:
                    return RolloverCritter(obj);
                case ObjectType.Scenery: // the name IS the description (OBJ_F_DESCRIPTION); empty → silent scenery
                    // intgame_examine_scenery (intgame.c:7505): looking at a sign marks it on the town map.
                    if ((obj.SceneryFlags & SceneryMarksTownMap) != 0) MarkTownMap(obj);
                    return string.IsNullOrEmpty(obj.DisplayName) ? null : obj.DisplayName;
                case ObjectType.Portal:
                case ObjectType.Container: // name + the state of its lock
                {
                    string state = LockStateText(obj);
                    return string.IsNullOrEmpty(obj.DisplayName) ? state : $"{obj.DisplayName}\n{state}";
                }
                default: // items
                    return string.Join("\n", DescribeItem(obj).Rows());
            }
        }

        // Critter panel: name, then either "Dead", or reaction (NPC) + level + HP. HP is cur/max for your own
        // critter and followers, a percentage for everyone else (engine intgame_examine_critter).
        private string RolloverCritter(WorldObject obj)
        {
            var sb = new System.Text.StringBuilder(obj.EffectiveName ?? "");
            if (obj.IsDead) { sb.Append($"\n{_texts.Interface(DeadLine)}"); return sb.ToString(); }

            Character.Critter cr = obj.EnsureCritter();
            if (obj.Type == ObjectType.Npc && cr is Character.NpcCharacter npc)
            {
                // While the player prowls, the line tells how safe it is from this NPC (intgame.c:6448).
                string prowling = ProwlingStateLine(obj);
                int raw = Character.ReputationRules.EffectiveReaction(npc, _localPlayer?.Character);
                sb.Append(prowling != null ? "\n" + prowling : $"\n{_texts.Interface(ReactionLine)}: {raw} ({ReactionName(raw)})");
            }
            if (cr != null)
            {
                sb.Append($"\n{_texts.Interface(LevelLine)}: {Mathf.Max(1, cr.Level)}");
                int cur = cr.Stats.Hp, max = cr.Stats.MaxHp;
                bool own = obj == _playerObject || obj.IsFollower;
                sb.Append("\n" + _texts.Own("HP: %1", own ? $"{cur}/{max}" : $"{(max > 0 ? Mathf.RoundToInt(100f * cur / max) : 0)}%"));
            }
            return sb.ToString();
        }

        // reaction_translate thresholds (game/reaction.c): ≤0 Hatred … >100 Love.
        private string ReactionName(int r)
        {
            int i = r <= 0 ? 6 : r <= 20 ? 5 : r <= 40 ? 4 : r <= 60 ? 3 : r <= 80 ? 2 : r <= 100 ? 1 : 0;
            return _texts.Reaction(i);
        }

        // Rebuilds the player's inventory from its save records (each item re-derives art/stats from its
        // prototype; the original OID is kept so the map-side tombstone for a picked-up item still matches).
        private void RestorePlayerItems()
        {
            int restored = RestoreInventoryItems(_playerObject, _saves.Data.World.PlayerItems);
            Debug.Log($"[Save] Restored {restored} carried item(s).", this);
        }

        private int RestoreInventoryItems(WorldObject holder, List<Saves.ItemRecord> records)
        {
            if (records == null) return 0;
            int restored = 0;
            foreach (Saves.ItemRecord saved in records)
            {
                // Multiple snapshots can refer to an item. Never replace a live OID binding.
                if (saved == null || FindSpellObject(saved.Oid)) continue;
                Saves.ItemRecord r = _worldItems.ResolveInventoryRecord(saved, holder.Oid);
                if (r == null) continue;
                WorldObject item = CreateItemFromProto(r.Proto, r.InvLocation, r.Oid, holder.transform);
                if (!item) { Debug.LogWarning($"[Save] couldn't restore item proto {r.Proto} — retained for retry.", this); continue; }
                ApplySavedItem(item, r);
                NotifyItemMoved(item, holder);
                restored++;
            }
            return restored;
        }

        /// <summary>The engine names stock objects by BASIC prototype number (the <c>BP_*</c> constants in
        /// descriptions.h); the prototype object's id — the number in its <c>.pro</c> file name and what
        /// <see cref="CreateItemFromProto"/> takes — is that plus 20 (proto.c <c>sub_468860</c>).</summary>
        internal const int BasicPrototypeOffset = 20;

        /// <summary>Creates an item from a <c>BP_*</c> basic prototype number (engine
        /// <c>object_create(sub_4685A0(bp), …)</c>).</summary>
        private WorldObject CreateItemFromBasicPrototype(int basicPrototype, string oid = null)
            => CreateItemFromProto(basicPrototype + BasicPrototypeOffset, -1, oid);

        // Starting gear, created items and restored records share this path. A restored record keeps its OID.
        private WorldObject CreateItemFromProto(int protoNum, int invLocation, string oid = null, Transform parent = null)
        {
            WorldObject item = _objects.Item(protoNum, invLocation, oid, parent ? parent : _playerObject ? _playerObject.transform : transform);
            if (item) _map.State?.RegisterByOid(item);
            return item;
        }

        // Gives the freshly-spawned player a few items so equipping and inventory drag/drop can be tested: a worn
        // weapon + torso armour + helmet (if found), plus a handful of loose items (rings/shields/extra gear land
        // loose, ready to drag onto their slots). Scans the prototype set for the first usable item of each kind
        // — install-agnostic, no hard-coded proto numbers. Runs once at spawn, behind the loading screen.
        private void GiveStartingItems()
        {
            if (_playerObject == null || _protos == null) return;
            List<WorldObject> inv = _playerObject.EnsureInventory();

            bool haveWeapon = false, haveArmor = false, haveHelmet = false;
            int loose = 0; const int maxLoose = 6;
            int scanned = 0; const int scanCap = 4000; // bound the spawn-time parse; items appear well within this

            var numbers = new List<int>(_protos.Numbers);
            numbers.Sort();
            foreach (int num in numbers)
            {
                if (haveWeapon && haveArmor && haveHelmet && loose >= maxLoose) break;
                if (scanned++ >= scanCap) break;

                ObjectProtoInfo p = _protos.Get(num);
                if (p == null || !Interaction.IsItemType(p.Type)) continue;

                if (!haveWeapon && p.Type == ObjectType.Weapon)
                {
                    WorldObject w = CreateItemFromProto(num, EquipmentSlots.LocOf(EquipmentSlots.Weapon));
                    if (w != null) { inv.Add(w); haveWeapon = true; continue; }
                }
                if (p.Type == ObjectType.Armor)
                {
                    int cov = (int)((p.CurrentArtId >> 14) & 0x7); // armour coverage: TORSO=0, HELMET=2
                    if (!haveArmor && cov == 0)
                    {
                        WorldObject a = CreateItemFromProto(num, EquipmentSlots.LocOf(EquipmentSlots.Armor));
                        if (a != null) { inv.Add(a); haveArmor = true; continue; }
                    }
                    if (!haveHelmet && cov == 2)
                    {
                        WorldObject h = CreateItemFromProto(num, EquipmentSlots.LocOf(EquipmentSlots.Helmet));
                        if (h != null) { inv.Add(h); haveHelmet = true; continue; }
                    }
                }
                if (loose < maxLoose)
                {
                    WorldObject l = CreateItemFromProto(num, loose);
                    if (l != null) { inv.Add(l); loose++; }
                }
            }

            foreach (WorldObject item in inv) NotifyItemMoved(item, _playerObject);
            Debug.Log($"Starting items: weapon={haveWeapon} armor={haveArmor} helmet={haveHelmet} loose={loose}");
        }

        // Does this body duplicate a follower already in the party (same OID, or same unique OBJ_F_NAME)? A
        // recruited follower is detached from its home sector and carried with the party, so its authored mob
        // re-materializes as a twin whenever we return to that map.
        private bool IsCarriedFollowerDuplicate(WorldObject body)
        {
            if (_party == null || !body) return false;
            foreach (Character.Critter m in _party.Members)
            {
                WorldObject b = m?.Body;
                if (!b || b == body || !b.IsFollower) continue;
                if ((!string.IsNullOrEmpty(body.Oid) && b.Oid == body.Oid)
                    || (body.NameIndex != 0 && b.NameIndex == body.NameIndex)) return true;
            }
            return false;
        }

        // Remove a just-materialized duplicate from the world and destroy its GameObject.
        private void DespawnDuplicate(WorldObject body)
        {
            if (!body) return;
            _map.State?.Deregister(body);
            foreach (SectorHandle h in _map.Sectors.Values) h.Objects.Remove(body);
            _map.Arriving?.Objects.Remove(body);
            Destroy(body.gameObject);
        }

        // A reloaded follower re-materializes with his AUTHORED mob inventory; replace it with the saved overlay
        // (which also carries player-given items that never had a map baseline). Consumes the record so it isn't
        // re-applied. No record (fresh recruit / legacy save) → keep the authored gear.
        private void RestoreFollowerInventory(WorldObject body)
        {
            List<Saves.FollowerRecord> recs = _saves?.Data?.World?.Followers;
            if (recs == null || !body || string.IsNullOrEmpty(body.Oid)) return;
            for (int i = 0; i < recs.Count; i++)
            {
                if (recs[i]?.Oid != body.Oid) continue;
                Character.Critter restored = RestoreActor(body, recs[i]);
                ClearInventory(body);
                RestoreInventoryItems(body, recs[i].Items);
                if (restored != null)
                {
                    restored.Gold = recs[i].Gold;
                    restored.Stats.HpDamage = recs[i].HpDamage;
                    if (recs[i].FatigueDamage.HasValue) restored.Stats.FatigueDamage = recs[i].FatigueDamage.Value;
                }
                body.HpDamage = recs[i].HpDamage;
                recs.RemoveAt(i);
                return;
            }
        }

        // After the initial world load, any follower whose home-map mob never streamed in (we reloaded on a
        // DIFFERENT map — e.g. saved inside the cave, where Virgil isn't authored) still has an unconsumed
        // overlay record. Rebuild those followers beside the player from the record so the party survives a
        // cross-map reload; RestoreFollowerInventory (via RecruitFollower's caller) re-gives their gear.
        private void RespawnMissingFollowers()
        {
            List<Saves.FollowerRecord> recs = _saves?.Data?.World?.Followers;
            if (recs == null || recs.Count == 0 || _party == null || _map.State == null) return;
            foreach (Saves.FollowerRecord rec in new List<Saves.FollowerRecord>(recs))
            {
                if (string.IsNullOrEmpty(rec?.Oid) || _map.State.ByOid(rec.Oid)) continue;
                Vector2Int tile = _map.State.FindNearestWalkable(PlayerTile + new Vector2Int(1, 0));
                WorldObject body = SpawnSummon(rec.Proto, tile, stock: false);
                if (!body) { Debug.LogWarning($"[Save] couldn't respawn follower proto {rec.Proto}.", this); continue; }
                body.Oid = rec.Oid;
                body.NameIndex = rec.NameIndex;
                if (!string.IsNullOrEmpty(rec.DisplayName)) body.DisplayName = rec.DisplayName;
                body.Portrait = rec.Portrait;
                body.DialogNum = rec.DialogNum;
                body.HpDamage = rec.HpDamage;
                body.ExperienceWorth = rec.ExperienceWorth ?? _protos.Get(rec.Proto)?.ExperienceWorth ?? 0;
                body.ExperiencePool = rec.ExperiencePool ?? _protos.Get(rec.Proto)?.ExperiencePool ?? 0;
                body.ReactionBase = rec.Reaction;
                if (rec.Growth == null) ApplyAuthoredMobStats(body); // a save from before followers stored their stats
                else if (rec.Growth.Effects == null) ApplyAuthoredMobEffects(body); // … or their effect list
                if (rec.ArtId != 0 && rec.ArtId != body.ArtId)
                {
                    body.ArtId = rec.ArtId;
                    Sprite s = _objects.PictureOf(body);
                    if (s != null && body.View != null) body.View.sprite = s;
                }
                _map.State.RegisterByOid(body);
                if (body.EnsureCritter() is Character.NpcCharacter npc)
                {
                    npc.Gold = rec.Gold;
                    RestoreFollowerInventory(body); // rebuild gear from the record (and consume it)
                    RecruitFollower(npc, restoring: true);
                }
            }
        }

        // Destroy a holder's inventory item objects and empty the list (deregisters them from the world too).
        private void ClearInventory(WorldObject holder)
        {
            if (!holder) return;
            // Destruction is deferred. Unbind the old purse now so a restored purse can claim the
            // holder before the old Unity object disappears, without losing its persisted marker.
            if (holder.GoldPurse) Character.GoldPurses.Detach(holder.GoldPurse, holder);
            if (holder.Inventory == null) return;
            foreach (WorldObject it in holder.Inventory)
                if (it)
                {
                    DetachItemFromSectors(it);
                    DeregisterInventoryItems(it);
                    _map.State?.Deregister(it);
                    Destroy(it.gameObject);
                }
            holder.Inventory.Clear();
        }

        public bool IsCreatingCharacter { get; private set; }
        public event System.Action<bool> BootMenuChanged;
        private void CreatePlayerData()
        {
            // Who the hero is comes first, for the picture of the body follows from it. In leather and unarmed, so both
            // standing and walking have a clip.
            Saves.PlayerSaveData savedPlayer = _saves != null && !_saves.IsNewGame ? _saves.Data.Player : null;
            if (savedPlayer != null) _hero.Restore(savedPlayer);
            const int armor = 2, weapon = 1;
            uint baseArtId = _hero.BodyOf(((uint)ArtId.TypeCritter << 28) | ((uint)armor << 20) | (uint)weapon);

            var go = new GameObject("Player");
            go.transform.SetParent(transform, false);
            // Inventory holder for the player (the "you" side of the loot window).
            _playerObject = go.AddComponent<WorldObject>();
            _playerObject.Type = ObjectType.Pc;
            _playerObject.ObjectFlags = WorldObject.CreatureFlags;
            _playerObject.DisplayName = savedPlayer == null ? "" : _texts.Own("You");
            if (!string.IsNullOrEmpty(savedPlayer?.PlayerName)) _playerObject.DisplayName = savedPlayer.PlayerName;
            _playerObject.ArtId = baseArtId; // carries the PC's critter bits (gender → dialog text variant)
            _playerObject.Oid = "PLAYER";
            _playerObject.EnsureInventory();
            if (_saves != null && !_saves.IsNewGame) RestorePlayerScripts(_playerObject, _saves.Data.World);

            // The character-data layer for the controlled PC. Start from the engine default stats, then either
            // load a saved character or prepare the draft for the creation screens.
            if (_localPlayer != null)
            {
                var pc = new Character.PlayerCharacter(_playerObject, Character.CritterStats.Default());
                pc.DifficultySource = () => Gameplay.Difficulty; // the profile's option, read when it is needed
                pc.ExperienceAwarded += OnExperienceAwarded;
                pc.TrainingAccepted += EducateFollowers;
                _localPlayer.Character = pc;
                _playerObject.Critter = pc; // link the body → the real PC, so EnsureCritter() on the player
                                            // object (e.g. casting a spell on yourself) can't build a duplicate
                _hero.LayRaceOn(pc);
                // A new PC buys spells with creation points; a returning PC restores only saved spells.
                // Race/background aptitude is carried by their effects, including magicpts/techpts.
                _party = new Character.Party();
                // The simulation tracks party members automatically: subscribe BEFORE adding the player so the
                // player (and every future follower) registers for effect ticks + regen via MemberJoined.
                if (_sim != null) { _party.MemberJoined += _sim.Register; _party.MemberLeft += _sim.Unregister; }
                _party.Add(pc); // the local player leads the party; followers are added on recruit
                // Quest changes are checked against the game's global quest states and stamped with the
                // game time (quest.c: quest_gstate, PcQuestState.datetime). Before the save is applied, so
                // the saved global states land in the game's store.
                pc.Story.BindQuestWorld(_gameState?.Quests, () => _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L);
                if (savedPlayer == null)
                {
                    pc.UnspentPoints = 5;
                    _hero.SetBackground(_tables.Backgrounds?.Find(0));
                }
                else
                {
                    // Restore the effect independently of the saved purse and inventory.
                    if (savedPlayer.Background >= 0) _hero.SetBackground(_tables.Backgrounds?.Find(savedPlayer.Background));

                    Saves.PlayerSaveMapper.Apply(savedPlayer, pc, _gameState, _tables.FindSpell);

                    // Older profiles kept the marks alone, so their effects are laid on from the journal here.
                    // A profile that saved the effects replaces them (RestoreMagickState): a script may have
                    // taken the effect off and left the mark.
                    // A load, not a blessing received: the damage is not moved (CritterEffects.Rebuilding).
                    using (pc.Effects.Rebuilding())
                    {
                        foreach (Character.BlessCurseMark m in pc.Story.Blessings)
                            LayMark(pc, m.Id, isBlessing: true);
                        foreach (Character.BlessCurseMark m in pc.Story.Curses)
                            LayMark(pc, m.Id, isBlessing: false);
                    }
                }
                // Subscribe AFTER loading: restoring the saved quests must not fire the "quest updated"
                // notifications or pay the completion rewards a second time.
                pc.Story.QuestChanged += OnQuestChanged;
                pc.Story.AlignmentChanged += OnPlayerAlignmentChanged; // followers look at their leader again
                // Quests come from the world (Virgil's crash-site greeting sets the first one via its
                // dialog `qu` effects) — no seeded quest. F2's ReinitQuests keeps the debug seeder.
            }
        }

        private void SpawnPlayer(Vector2Int tile)
        {
            if (!_playerObject) CreatePlayerData();
            GameObject go = _playerObject.gameObject;
            Vector2Int start = FindNearestWalkable(tile); // nudged off any wall
            _playerObject.View = go.AddComponent<SpriteRenderer>();
            _playerObject.View.sharedMaterial = _materials.AtFeet;
            _playerCtrl = _components.Add<PlayerController>(go);
            _playerCtrl.Init(this, PixelsPerUnit, _playerObject.ArtId, start);
            _playerPointer = _components.Add<PlayerPointer>(go);
            _playerPointer.Init(this, _playerCtrl, Camera.main);
            _prevPlayerTile = start; // seed tile-entry tracking so a jump point under the spawn doesn't insta-fire
            // …but the engine DOES run the tile SCRIPT under a teleport arrival (sub_444270 →
            // tile_script_exec is called from object_teleported_timeevent_process too). The sector's
            // script list registers async, so remember to fire it when it does — the Brehgo cave's
            // entrance tile (scr 2884) arms the ghost-conjure flag this way.
            _map.Scripts.IsArrivalPending = true;
            go.AddComponent<CritterShadow>().Init(_light, _sunShadows, _materials);
            _map.State.TrackPlayerSector(_playerObject, start);
            if (_saves != null && !_saves.IsNewGame)
            {
                // Older profiles lack the world record that would supply their equipment.
                if (string.IsNullOrEmpty(_saves.Data.World.Map)) GiveStartingItems();
                else RestorePlayerItems();
            }
            _playerCtrl.Body.Wear(_playerObject); // reflect the armour/weapon on the avatar sprite

            _playerFocus = IsoProjection.TileToWorld(start.x, start.y, PixelsPerUnit);
            RestoreSchemes();
        }

        /// <summary>Loads an animation clip for any critter-like art (critter paper-doll, monster, or unique
        /// NPC) honouring the anim bits — so all hostile types can play walk/attack, not just paper-doll critters.</summary>
        public bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps)
            => TryLoadCombatAnim(artId, out frames, out fps, out _);

        internal bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion)
            => TryLoadCombatAnim(artId, out frames, out fps, out motion, out _);

        internal bool TryLoadCombatAnim(uint artId, out Sprite[] frames, out float fps, out ArtFrame[] motion, out int actionFrame)
        {
            actionFrame = 0;
            motion = null;
            frames = null; fps = 0f;
            string path = _pictures.FindClip(artId);
            if (path == null) return false;
            if (_art?.File(path) is ArtFile art && art.RotationCount > 0)
            {
                motion = art.Rotations[Mathf.Clamp(CritterArtResolver.RotationOf(artId), 0, art.RotationCount - 1)].Frames;
                actionFrame = art.ActionFrame;
            }
            (frames, fps) = _objects.Animation(path, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId));
            return frames != null && frames.Length > 0;
        }

        /// <summary>Nearest render-space tile under a world point (for click-to-move).</summary>
        public Vector2Int WorldToTileRender(Vector3 world) => IsoProjection.WorldToTile(world, PixelsPerUnit);

        // The runtime world — every object + the per-tile walkability grid. Single source of truth.

        // World-state deltas vs the map data — our in-memory Save\Current (documentation_unity/saves.md).
        private readonly Saves.WorldDeltas _worldDeltas = new Saves.WorldDeltas();

        /// <summary>The runtime world state (objects + walkability). Public for the player/AI/interaction.</summary>
        public WorldState World => _map.State;

        /// <summary>The map the party stands on. A test puts its own here.</summary>
        internal LoadedMap Map
        {
            get => _map;
            set => _map = value;
        }

        /// <summary>The player's object (its <see cref="WorldObject.Inventory"/> holds carried items).</summary>
        public WorldObject Player => _playerObject;
        public Character.GameState GameState => _gameState;
        /// <summary>The loaded map's folder (e.g. <c>maps/arcanum1-024-fixed</c>).</summary>
        public string MapFolder => _map.Folder;

        /// <summary>The local player's combat model (stats/HP), or null before the PC spawns.</summary>
        public Character.Critter LocalCritter => _localPlayer != null ? _localPlayer.Character : null;

        /// <summary>Combat scheduler (real-time vs turn-based mode + turn order).</summary>
        public Combat.CombatManager Combat { get; } = new Combat.CombatManager();
        internal Pathfinding.NpcSearchBudget NpcPathBudget { get; } = new Pathfinding.NpcSearchBudget();

        /// <summary>The player's current render-space tile.</summary>
        public Vector2Int PlayerTile => _playerCtrl != null ? _playerCtrl.Tile : Vector2Int.zero;

        /// <summary>The AI tuning row for an NPC's <c>OBJ_F_NPC_AI_DATA</c> packet (zeros when the table
        /// isn't loaded — the KOS thresholds then never fire by reaction/alignment).</summary>
        public Formats.World.AiParams AiParamsFor(WorldObject npc)
            => _tables.AiRow(npc != null ? npc.AiPacket : 0);

        /// <summary>Runs an NPC's <c>SAP_WILL_KOS</c> veto script over a would-be kill-on-sight target
        /// (engine <c>ai_check_kos</c>: <c>object_script_execute(target, npc, 0, SAP_WILL_KOS, 0)</c>).
        /// Returns <c>run_default</c> — false means "never attack this one on sight". No-op (true) when
        /// the NPC has no such script.</summary>
        public bool RunWillKosScript(WorldObject npc, WorldObject target)
        {
            if (npc == null || npc.WillKosScriptNum <= 0) return true;

            ScriptFile file = _scriptDb?.Get(npc.WillKosScriptNum);
            if (file == null) { Debug.LogWarning($"will-kos script {npc.WillKosScriptNum} not in script cache.", this); return true; }

            return RunScriptCore(file, target, npc, Sap.WillKos, npc.WillKosScriptNum, 0);
        }

        // The idle NPC's search for an enemy (ai_find_target): of all in reach the nearest first, the player among them.
        private void TickKosPerception()
        {
            using var sample = SectorMarkers.Perception.Auto();
            if (Combat.TurnBasedActive || _map.State == null || !_playerCtrl || !_playerObject || _playerObject.IsDead || IsChangingMap) return;
            Vector2Int playerTile = PlayerTile;
            IReadOnlyList<WorldObject> objects = _map.State.Objects;
            float now = Time.time;
            for (int i = 0; i < objects.Count; i++)
            {
                // The engine looks for a target on the NPC's own AI tick (ai_timeevent_process → ai_process,
                // ai.c:288 → ai_find_target, ai.c:1906 → ai_check_kos), not on one sweep of everybody: the
                // nearer the NPC, the sooner it notices.
                WorldObject npc = objects[i];
                if (!npc || npc.Type != ObjectType.Npc || now < npc.NextKosTick || IsArriving(npc)) continue;
                npc.NextKosTick = now + AiTickSeconds(TileDistance(playerTile, LiveTileOf(npc)));
                try
                {
                    ConsiderKos(npc, playerTile);
                }
                catch (System.Exception e)
                {
                    ReportFault("The watch", npc, e);
                }
            }
        }

        private void ConsiderKos(WorldObject npc, Vector2Int playerTile)
        {
            if (npc && npc == _dialogWith) return;
            if (!npc || npc.Type != ObjectType.Npc || npc.IsDead || npc.Off || !_playerObject || _playerObject.IsDead || _playerObject.Off) return;
            int distance = TileDistance(npc.Tile, playerTile);
            if (distance > 30 || npc.HasSurrendered || NpcCombatant.TryGet(npc, out NpcCombatant _)) return;
            // Neither a sleeper nor one that flees looks for an enemy (sub_4A92D0, 0x4A92D0).
            if (Interaction.IsAsleep(npc) || (npc.CritterFlags & WorldObject.OcfFleeing) != 0) return;
            // What stops the whole AI of a creature (sub_4A8570, 0x4A8570).
            if (IsGenerator(npc) || IsNpcPickupPending(npc) || !CombatStats.CanAct(npc.EnsureCritter())) return;
            WorldObject enemy = FindNearbyEnemy(npc);
            if (!enemy || (npc.NpcFlags & WorldObject.OnfNoAttack) != 0) return; // told to back off (sub_4AABE0, ai.c:1658)
            Debug.Log($"[KOS] {npc.DisplayName} goes for {enemy.DisplayName}.", npc);
            FollowerController follower = npc.IsFollower ? _controllers.FollowerOf(npc) : null;
            if (follower) follower.ConsiderCombatTarget(enemy, isNoticed: true);
            else MakeHostile(npc, enemy);
        }

        private float _nextCombatMusicCheck;
        private bool _combatMusicActive;
        private bool _notifyingWitnesses;
        private readonly List<Character.Critter> _attackWitnesses = new List<Character.Critter>();

        /// <summary>ai.c 0x4A9E10 checks two squares around the participants, then tests
        /// whether each witness can perceive the victim. Silent, ordinary and loud weapons use 2, 8 and 15.</summary>
        public void NotifyAttack(WorldObject attacker, WorldObject victim, int soundRadius = 8)
        {
            if (_map.State == null || !attacker || !victim || _notifyingWitnesses) return;
            _notifyingWitnesses = true;
            try
            {
                NotifyFollowerCombatFocus(attacker, victim);
                Vector2Int source = attacker == Player ? PlayerTile : attacker.Tile;
                Vector2Int target = victim == Player ? PlayerTile : victim.Tile;
                int distance = CombatGeometry.TileDistance(source, target);
                _attackWitnesses.Clear();
                if (distance < 30) _map.State.CollectTurnActors(source, soundRadius, _attackWitnesses);
                if (distance > 1) _map.State.CollectTurnActors(target, soundRadius, _attackWitnesses);
                foreach (Character.Critter witness in _attackWitnesses)
                {
                    WorldObject other = witness?.Body;
                    if (!other || other == victim || other == attacker || other.Type != ObjectType.Npc || other.IsDead || other.Off) continue;
                    if ((other.NpcFlags & 8) == 0 && !string.IsNullOrEmpty(other.LeaderOid)
                        && (other.LeaderOid == attacker.Oid || other.LeaderOid == victim.Oid)) continue;
                    if (Interaction.IsAsleep(other)) WakeUp(other); // sub_4A9F10 (0x4A9F10): woken before it sees or hears
                    if (!AiKos.Perceives(other, victim, this, soundRadius)) continue;
                    if (Protects(other, victim)) EngageNpc(other, attacker);
                    else if (Protects(other, attacker)) EngageNpc(other, victim);
                    else if (!other.IsFollower && !other.HasSurrendered && other.SocialClass != AiKos.SocialClassGuard
                        && ((uint)other.CritterFlags & AiKos.OcfNoFlee) == 0)
                        MakeFlee(other, attacker);
                }
            }
            finally { _attackWitnesses.Clear(); _notifyingWitnesses = false; }
        }

        // ai_check_protect: faction mates, and guards protecting their own town's people
        // (critter_origin_same) — never monsters.
        private bool Protects(WorldObject npc, WorldObject who)
            => AiKos.FactionSame(npc, who, this)
               || (npc.SocialClass == AiKos.SocialClassGuard && !AiKos.IsMonstrous(who)
                   && AiKos.OriginSame(npc, who));

        /// <summary>A witness panics and runs from the fight (engine flee danger-source): it gets the
        /// combat brain in <see cref="Combat.NpcCombatant.Panicked"/> mode — pure flight, no fighting —
        /// and joins the turn order so it keeps running in turn-based too.</summary>
        // Combat reparents a critter to the demo root so the sector streamer won't cull it mid-fight
        // (MakeHostile/MakeFlee). That must be undone when the fight is over for it, or its GameObject —
        // no longer under any sector root — outlives every UnloadSector/TeardownWorld and leaks across
        // maps (the "rat corpse follows me everywhere" bug). Put it back under the sector its tile is in,
        // so the normal unload path destroys it and the save delta re-materializes it on return.
        private void ReturnToSector(WorldObject wo)
        {
            if (!wo || wo.transform.parent != transform) return; // only the combat-reparented ones
            Vector2Int tile = LiveTileOf(wo);
            Vector2Int sector = WorldState.SectorOf(tile.x, tile.y);
            if (_map.Sectors.TryGetValue(sector, out SectorHandle handle) && handle.Root && handle.Objects.Contains(wo))
                wo.transform.SetParent(handle.Root.transform, true);
            else ReturnNpcToSector(wo);
        }

        // Map-change safety net: destroy every WorldObject still parented directly to the demo root — the
        // combat-reparented critters (MakeHostile/MakeFlee) — except the player and party bodies, which
        // cross maps deliberately. Their sector deltas already flushed at UnloadSector, so the dead ones
        // re-materialize as corpses on return; live hostiles simply don't follow across a transition.
        private void SweepStrayCombatants()
        {
            var keep = new HashSet<Transform>();
            if (_playerObject) keep.Add(_playerObject.transform);
            if (_playerObject) keep.Add(_playerObject.transform);
            if (_party != null)
                foreach (Character.Critter m in _party.Members)
                    if (m?.Body) keep.Add(m.Body.transform);

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (keep.Contains(child)) continue;
                // Only the combat-reparented set — a critter with a combat brain or a corpse. NOT every
                // WorldObject under the root (summons, hazards, merchant stores have their own lifetimes),
                // so this can't collaterally destroy a legitimately transform-parented object.
                if (child.TryGetComponent(out WorldObject wo) && (wo.IsDead || child.TryGetComponent(out NpcCombatant _)))
                {
                    FlushWithInventory(wo);
                    DeregisterInventoryItems(wo);
                    _map.State?.Deregister(wo);
                    Destroy(child.gameObject);
                }
            }
        }

        private void MakeFlee(WorldObject npc, WorldObject danger)
        {
            if (!npc || npc.IsDead || NpcCombatant.TryGet(npc, out NpcCombatant _)) return;
            npc.transform.SetParent(transform, true);
            var brain = npc.gameObject.AddComponent<Combat.NpcCombatant>();
            brain.Init(this, PixelsPerUnit, danger, panic: true);
            Character.Critter c = npc.EnsureCritter();
            Combat.Join(c);
            _sim?.Register(c);
            Debug.Log($"[KOS] {npc.DisplayName} panics and flees.", npc);
        }

        // A surrendered critter keeps its danger source after the movement goal ends (ai.c:2467).
        // This runs on the AI heartbeat, including after a sector or save is reloaded.
        private void UpdateIdleFlight(WorldObject npc)
        {
            WorldObject danger = FindSpellObject(npc.FleeingFromOid);
            if (danger && !danger.IsDead && !CombatStats.IsUnconscious(danger.EnsureCritter()))
            {
                if ((npc.CritterFlags & WorldObject.OcfFleeing) != 0) { MakeFlee(npc, danger); return; }
                Character.CritterStats stats = npc.EnsureCritter().Stats;
                if (100 * stats.Hp < 80 * stats.MaxHp || Random.Range(0, 500) != 0) return;
            }
            npc.CritterFlags &= ~(WorldObject.OcfFleeing | WorldObject.OcfSurrendered);
            npc.FleeingFromOid = null;
        }

        internal void ReleaseCombatant(WorldObject npc)
        {
            Combat.Leave(npc.Critter);
            if (!npc.IsFollower) ReturnToSector(npc);
            EndCombatIfNoEnemies();
        }

        /// <summary>An NPC goes for somebody of its own accord (<c>sub_4A92D0</c>, 0x4A92D0): it gets a combat brain.
        /// Reparented to the demo so the sector streamer won't destroy it mid-fight. Idempotent. Until its first blow
        /// (<see cref="RespondToAttack"/>, the engine's <c>ai_attack</c>) nobody is attacked yet: a conversation goes on,
        /// nobody comes to help and no bystander takes fright.</summary>
        private void MakeHostile(WorldObject npc, WorldObject enemy)
        {
            if (!npc || npc.IsDead || !enemy || NpcCombatant.TryGet(npc, out NpcCombatant _)) return;
            if (LocalCritter == null) return; // no player yet — a fight can't form without them in the order
            npc.transform.SetParent(transform, true);
            npc.gameObject.AddComponent<Combat.NpcCombatant>().Init(this, PixelsPerUnit, enemy, considerFlight: false);
            if (!npc || npc.IsDead) return;
            bool isAgainstParty = enemy == _playerObject || CombatPcLeader(enemy) == _playerObject;
            if (isAgainstParty)
            {
                Combat.Join(LocalCritter);
                if (_party != null)                 // recruited followers fight alongside you (combat assist)
                    foreach (Character.Critter member in _party.Members)
                        if (member != LocalCritter) Combat.Join(member);
            }
            else Combat.Join(enemy.EnsureCritter());
            Character.Critter foe = npc.EnsureCritter();
            Combat.Join(foe);
            _sim?.Register(foe);                // tick the foe's effects/regen too (e.g. a debuff cast on it)
        }

        /// <summary>The player has been killed: the engine's game-over flow — module script 998 queues
        /// story-state death slides, the show plays (default slide 0 otherwise), then the main menu.</summary>
        public void OnPlayerDeath() => OnPlayerDeath(null, AnimFallDown);

        private void OnPlayerDeath(WorldObject killer, int clip)
        {
            if (_playerObject == null || _playerObject.IsDead) return;
            _playerObject.IsDead = true;
            _saves?.AbandonSession(); // the fall takes a moment: nothing may save the dead
            NotifyWornItems(_playerObject, killer, CombatScriptCallbacks.ParentDying);
            DropCombatMode();
            Combat.Leave(LocalCritter);
            Debug.Log("You have died.");
            _playerCtrl.enabled = false; // its idle clip would stand the body up again
            // The slides wait for the end of the fall (ui_end_death, called by the dying goal's last step, 0x42FF40).
            FallDead(_playerObject, clip, PlayDeathSlides);
        }

        // Per-profile gameplay toggles (deliberate divergences from retail, default OFF — see
        // documentation_unity/gameplay-options.md). Fallback keeps everything retail before the save loads.
        private static readonly Saves.GameplaySettings RetailGameplay = new Saves.GameplaySettings();
        public Saves.GameplaySettings Gameplay => _saves?.Data?.Gameplay ?? RetailGameplay;

        // Those whose death script is running. Their health is gone already, so scripts count them as dead (combat.c:1867).
        private readonly HashSet<WorldObject> _dying = new HashSet<WorldObject>();

        /// <summary>Kill a critter (the combat path): full death pipeline + kill credited to the player.</summary>
        public void KillCritter(WorldObject critter) => KillCritter(critter, _playerObject, animate: true);

        /// <summary>The engine <c>critter_kill</c> pipeline: SAP_DYING, the death event, the corpse, combat
        /// wrap-up — and XP/logbook credit when <paramref name="killer"/> is the player or a follower
        /// (a scripted hit on the PC's behalf counts; a story self-kill or an NPC-attributed script
        /// doesn't — the crash-site corpse placement must not be an XP faucet).</summary>
        public void KillCritter(WorldObject critter, WorldObject killer, bool animate)
        {
            // SAP_DYING (engine critter_kill): the death script runs as the critter dies — quest updates,
            // guard broadcasts, story lines — before the corpse drops.
            if (!critter || critter.IsDead) return;
            UI.FloatingLines.Silence(critter.transform); // critter.c:668
            int clip = TakeDeathClip(critter);
            if (critter.DyingScriptNum != 0)
            {
                ScriptFile dying = _scriptDb?.Get(critter.DyingScriptNum);
                bool isOuter = _dying.Add(critter);
                try
                {
                    if (dying != null && !RunScriptCore(dying, killer, critter, Sap.Dying, critter.DyingScriptNum, 0))
                        return; // the engine lets SAP_DYING skip default death processing
                }
                finally
                {
                    if (isOuter) _dying.Remove(critter);
                }
            }
            if (!critter || critter.IsDead || (critter.ObjectFlags & 1u) != 0) return;
            OnCritterLifeChange(critter, _magickMemory.CurrentRun);
            NotifyGeneratedKilled(critter);
            if (critter.TryGetComponent(out SpriteFrameAnimator pose) && pose.IsLying) clip = AnimFallDown;
            _events?.Combat.RaiseCritterDied(critter, pose && pose.IsLying ? DeathCry.None
                : CombatAnim.IsBloodyDeath(clip) ? DeathCry.Gruesome : DeathCry.Plain);
            // Off the sim's tick list: the corpse's GameObject survives (loot), so the destroyed-body sweep
            // in WorldSimulation.Step would never catch it. Heartbeat already skips the dead; this stops the
            // list growing by one per kill for the rest of the session.
            _sim?.Unregister(critter.Critter);
            if (critter == _playerObject) { OnPlayerDeath(killer, clip); return; }

            // Retail critter_notify_killed credits a follower's PC leader as well as a direct PC kill.
            // Damage XP is separate and already drained from the victim's pool by CombatStats.
            Character.Critter pc = LocalCritter;
            bool credit = killer && _playerObject && (killer == _playerObject || CombatPcLeader(killer) == _playerObject);
            if (pc != null && credit && critter.Type == ObjectType.Npc)
            {
                Character.Critter victim = critter.EnsureCritter();
                int xp = Arcanum.Runtime.Combat.CombatExperience.KillAward(critter.ExperienceWorth);
                critter.ExperienceWorth = 0; // persisted: resurrection/reload must not restore the kill award
                Debug.Log($"{critter.DisplayName} dies. +{xp} XP.");
                AwardXp(xp);
                Character.SkillActions.AdjustAlignment(pc, victim, kill: true);
                _localPlayer?.Character?.Story?.Logbook.AddKill(critter.EffectiveName, victim.Level,
                    Character.SkillActions.EffectiveAlignment(victim), victim.MagickAptitude);
                NotifyLeaderKilling(critter, pc.Body);
            }
            else Debug.Log($"{critter.DisplayName} dies.");

            SetCorpseFocus(critter, killer);
            DropDead(critter, animate, clip);
            NotifyWornItems(critter, killer, CombatScriptCallbacks.ParentDying);
            StartBodyDecay(critter);
            EndCombatIfNoEnemies();
            if (!Combat.CombatActive) Debug.Log("Combat over.");
        }

        // End the encounter after the last hostile leaves. The armed PC may continue taking turns.
        private void EndCombatIfNoEnemies()
        {
            if (!Combat.CombatActive) return;
            IReadOnlyList<Character.Critter> order = Combat.Fighters;
            for (int i = 0; i < order.Count; i++)
            {
                WorldObject body = order[i]?.Body;
                if (!body || body.IsDead) continue;
                // ai.c:795. Losing a target leaves one decision to find another opponent.
                // Ending combat here would clear the fighting flag and drop the companion's turn.
                if (body.IsFollower && _controllers.FollowerOf(body) && _controllers.FollowerOf(body).enabled)
                {
                    WorldObject target = _controllers.FollowerOf(body).CurrentTarget;
                    if (target && !target.IsDead && !target.Off && (target.ObjectFlags & 1u) == 0) return;
                    if (_controllers.FollowerOf(body).OwnsCombatGoal && (body.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0
                        && CombatStats.CanAct(body.Critter)) return;
                }
                else if (_controllers.FighterOf(body) && _controllers.FighterOf(body).CurrentTarget) return;
            }
            Combat.EndCombat();
        }

        // Turn a critter into a lootable corpse in place (engine critter_kill): mark it dead, drop it from combat,
        // stop its brain, pose it as a corpse. The GameObject + inventory stay (loot the body). <paramref
        // name="animate"/>: combat death plays the collapse (you watch them fall); a script SAT_KILL sets the
        // static corpse pose instantly (the crash-site bodies are already dead — you don't watch them die).
        private void DropDead(WorldObject critter, bool animate, int clip)
        {
            if (!critter) return;
            DetachDeadFollower(critter);
            critter.IsDead = true;
            Combat.Leave(critter.Critter);
            ReturnToSector(critter); // combat reparented it to the demo root — put the corpse back under its
                                     // sector so unload/teardown destroys it (else it leaks across maps)

            GameObject go = critter.View != null ? critter.View.gameObject : critter.gameObject;
            if (go != null)
            {
                if (NpcCombatant.TryGet(critter, out NpcCombatant brain)) brain.enabled = false;
                if (animate) FallDead(critter, clip, null);
                else
                {
                    SpriteFrameAnimator anim = LayOutDead(critter, clip, out int facing);
                    if (!Arcanum.Runtime.Combat.CombatAnim.SetCorpse(anim, this, critter.ArtId, facing) && LogHeartbeats)
                        Debug.Log($"[Heartbeat] '{critter.DisplayName}' (art 0x{critter.ArtId:X8}) has no resolvable FALL_DOWN art — corpse keeps its standing sprite.", this);
                    LieFlat(critter);
                    LayPoolOfBlood(critter);
                }
            }
        }

        /// <summary>The container a merchant NPC trades from (engine <c>critter_substitute_inventory_get</c>):
        /// its <c>OBJ_F_NPC_SUBSTITUTE_INVENTORY</c> store chest when that's loaded and within 20 tiles —
        /// party followers never use one. Null when the NPC trades from its own pack.</summary>
        public WorldObject SubstituteInventoryOf(WorldObject npc)
        {
            if (npc == null || npc.IsFollower || npc.SubstituteInventoryOid == null) return null;
            WorldObject store = _map.State?.ByOid(npc.SubstituteInventoryOid);
            if (store == null || TileDistance(npc.Tile, store.Tile) > 20) return null;
            return store;
        }

        /// <summary>The barter chatter source for an NPC (engine <c>dialog_copy_npc_generic_msg</c>): the
        /// gd_npc table for its gender × the PC's gender, plus its <c>SAP_DIALOG_OVERRIDE</c> dialog whose
        /// 11999+ lines override individual ranges. Null only when no table loaded at all.</summary>
        public Formats.Dialog.NpcBarterLines BarterLinesFor(WorldObject npc)
        {
            bool pcMale = PcIsMaleForDialog;
            bool npcMale = NpcIsMaleForDialog(npc);
            MesFile mes = _texts.File($"mes/gd_npc_{(npcMale ? "m" : "f")}2{(pcMale ? "m" : "f")}.mes");

            Formats.Dialog.DialogScript overrideDlg = npc && npc.DialogOverrideNum > 0
                ? _texts.Dialog(npc.DialogOverrideNum) : null;
            if (mes == null && overrideDlg == null) return null;
            return new Formats.Dialog.NpcBarterLines(mes, overrideDlg, pcMale, listener: _hero.Name, speaker: npc ? npc.DisplayName : "");
        }

        /// <summary>Runs a merchant's <c>SAP_BUY_OBJECT</c> veto script on an item the PC offers for sale
        /// (engine <c>item_check_sell</c>: <c>object_script_execute(item, npc, pc, SAP_BUY_OBJECT, 0)</c>).
        /// Returns the script's <c>run_default</c> — false means the merchant refuses to buy. No-op (true)
        /// when the NPC has no such script.</summary>
        public bool RunBuyObjectScript(WorldObject item, WorldObject npc, WorldObject pc)
        {
            if (npc == null || npc.BuyObjectScriptNum <= 0) return true;

            ScriptFile file = _scriptDb?.Get(npc.BuyObjectScriptNum);
            if (file == null) { Debug.LogWarning($"buy-object script {npc.BuyObjectScriptNum} not in script cache.", this); return true; }

            return RunScriptCore(file, item, npc, Sap.BuyObject, npc.BuyObjectScriptNum, 0, pc);
        }

        /// <summary>Open a container: the dual-panel inventory window with the container's items.</summary>
        public void OpenLoot(WorldObject container)
        {
            // show_inven_loot (tb_ui.c:191, retail 0x57CB10): a body turned to stone gives nothing, and
            // one that holds nothing says so — intgame.mes 2000 — and opens no window. Its coins are an
            // object of its pack like the rest.
            if (container && Interaction.IsCreature(container))
            {
                if ((container.SpellFlags & OsfStoned) != 0) return;
                _packs.ShowMoney(container);
                if (container.Inventory == null || !container.Inventory.Exists(held => held && (held.ObjectFlags & 1u) == 0
                        && (held.Type != ObjectType.Gold || held.GoldQuantity > 0)))
                {
                    _messages.Hint(_texts.Interface(NothingToLootLine)); // intgame.c:8384
                    return;
                }
            }

            // sub_572640 (inven_ui.c:700): a container that spawns its loot once does so at its first
            // opening; and whatever is looked into has its restock armed (inven_ui.c:1082).
            if (container && container.Type == ObjectType.Container && (container.ContainerFlags & SpawnOnce) != 0)
                GenerateInventory(container);
            ArmRestock(container);
            if (container && container.PrototypeNumber == WorldObject.JunkPilePrototype) _pileLookedInto = container;
            _events?.World.RaiseContainerToggled(container, true);
            if (_windows != null)
            {
                UI.InventoryWindow win = _windows.OpenWindow<UI.InventoryWindow>();
                if (win != null) win.OpenLoot(container);
            }
        }

        /// <summary>Pick a loose ground item into the player's inventory: hide its world sprite, take it off the
        /// world state (so it's no longer hovered/clicked), reparent it to the player (so sector streaming
        /// won't destroy it), and add it as a loose inventory item. The item keeps its WorldObject — only its
        /// home changes from "the ground" to "the player's pack".</summary>
        public void PickUpItem(WorldObject item)
        {
            if (item == null || _playerObject == null || item.ParentOid != null) return;

            Vector3 where = item.transform.position; // capture before reparenting (for the float text)
            _itemPictures.InPack(item);
            if (!_packs.Transfer(item, _playerObject)) return;

            UI.FloatingText.Spawn(where + Vector3.up * FloatTextHeight, _texts.Own("Picked up %1", item.DisplayName),
                new Color(1f, 0.95f, 0.7f));
            if (_windows != null) // live-update an open inventory window
                foreach (UI.InventoryWindow w in _windows.GetOpenWindows<UI.InventoryWindow>()) w.Refresh();
        }

        // The cast goal spends with no question before it (anim.c:7204, combat_consume_action_points
        // alone): the bar keeps what was last asked.
        private bool SpendSpellAction(Character.Critter caster, bool friendly)
        {
            if (!Combat.CanAfford(caster, CombatManager.CastApCost)) return false;
            if (!friendly)
            {
                caster.Status.ProneTime = 0;
                BeginNpcAction(caster.Body);
            }
            return Combat.TrySpend(caster, CombatManager.CastApCost);
        }

        private bool CanActivateSpell(Character.Critter caster, Spell spell, WorldObject item = null)
        {
            if (caster == null || caster != LocalCritter || !caster.Body || caster.Body.Off || caster.Body.IsDead ||
                caster.Stats.Hp <= 0 || CombatStats.IsUnconscious(caster) || spell == null || !spell.Enabled) return false;
            if (item && (item.ParentOid != caster.Body.Oid || caster.Body.Inventory?.Contains(item) != true || !IsCharged(item))) return false;
            return Combat.CanAfford(caster, CombatManager.CastApCost);
        }

        public void CastSpell(Spell spell)
        {
            CastSpell(spell, _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift));
        }

        private void CastSpell(Spell spell, bool shift, WorldObject item = null)
        {
            Character.Critter caster = LocalCritter;
            if (!CanActivateSpell(caster, spell, item)) return;
            if (!Targeting.IsCastAtItems(spell)) ReturnToMainMode();
            if (Targeting.NeedsNoAim(spell))
            {
                if (spell.StageTargets[0] != null) DispatchSpell(caster, spell, null, PlayerTile, item);
                else DispatchSpell(caster, spell, caster.Body, sourceItem: item);
                return;
            }

            // spell_ui.c:205: only a spell that is to be aimed asks the bar what it costs.
            if (!Combat.CanSpend(caster, CombatManager.CastApCost)) return;
            AimSpell(spell, item);
            if (shift && Targeting.ShiftCastsOnCaster(spell)) DispatchSpell(caster, spell, caster.Body, sourceItem: item);
        }

        private void AimSpell(Spell spell, WorldObject item)
        {
            if (Targeting.IsCastAtItems(spell)) OpenPackForSpell();
            _targeting.AimSpell(spell, item);
            string hint = spell.Target == SpellTarget.Location ? _texts.Own("click a location") : _texts.Own("click a target");
            UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight,
                $"{spell.Name}: {hint}", new Color(0.7f, 0.85f, 1f));
        }

        // The extra restriction belongs to the picker only. The program still owns its authored mask.
        internal bool CanAimSpellAt(WorldObject target, bool alt)
        {
            if (!_playerObject || !target || _targeting.Mode != AimMode.Spell) return false;
            Spell spell = _targeting.Spell;
            if (!_spellTargets.Matches(spell.StageTargets[0], target, _playerObject, _targeting.Item ? _targeting.Item : _playerObject)) return false;
            if (!spell.Offensive || alt) return true;
            return target != _playerObject && _spellTargets.PcLeaderOf(target) != _playerObject;
        }

        /// <summary>The interface back in its main mode (engine <c>intgame_mode_set(INTGAME_MODE_MAIN)</c>,
        /// intgame.c:4905-5032): a spell, a skill or an item being aimed and an order being given are
        /// dropped, and whichever big window is up closes. Every window that takes the interface's
        /// middle opens through it, and so does the aiming of a spell or a skill at the world.</summary>
        public void ReturnToMainMode() => ReturnToMainMode(false);

        private void ReturnToMainMode(bool keepWorldMap)
        {
            _targeting.Cancel();
            UI.BigWindows.CloseAll(_windows, keepWorldMap);
        }

        // spell_ui_activate (spell_ui.c:176): a spell aimed at a carried item is aimed in the inventory.
        // The barter and the steal window are shut for it; any other inventory window that is open
        // stays; with none open the plain inventory opens.
        private void OpenPackForSpell()
        {
            if (_windows == null) return;
            if (_windows.TryGetOpenWindow(out UI.InventoryWindow open))
            {
                if (open.TakesSpellAim) return;
                _windows.CloseWindow(open);
            }

            UI.InventoryWindow inventory = _windows.OpenWindow<UI.InventoryWindow>();
            if (inventory) inventory.OpenInventory();
        }

        /// <summary>An NPC casts a spell in combat (the AI's chosen action — <c>ai_action_perform_cast</c>):
        /// pays fatigue + resistance through the same <see cref="Character.Casting.Cast"/> the player uses,
        /// with action points committed by the shared world cast.</summary>
        public bool NpcCastSpell(WorldObject caster, Spell spell, WorldObject target, WorldObject sourceItem = null)
        {
            if (!caster || spell == null || !target) return false;
            return DispatchSpell(caster.EnsureCritter(), spell, target, sourceItem: sourceItem,
                consumeItem: false, admitted: ConsumeSource).Ok;

            void ConsumeSource()
            {
                if (!sourceItem) return;
                Character.Casting.DetachSourceItem(sourceItem);
                ConsumeItemCastCharge(sourceItem);
            }
        }

        /// <summary>Casts the aimed spell at the thing, if it takes it. An offensive spell also makes the target
        /// hostile (it fights back). The spell stays aimed: the next click casts it again (<c>spell_ui_apply</c>,
        /// 0x57C110, never leaves the mode).</summary>
        public void ResolveSpellAt(WorldObject target)
        {
            if (!CanAimSpellAt(target, _input.KeyHeld(KeyCode.LeftAlt) || _input.KeyHeld(KeyCode.RightAlt))) return;
            // What is carried is always near enough (0x454700).
            if (!_targeting.Reaches(PlayerTile, target.ParentOid == null ? LiveTileOf(target) : PlayerTile)) return;
            Spell spell = _targeting.Spell;
            WorldObject item = _targeting.Item;
            Character.Critter caster = LocalCritter;
            if (!CanActivateSpell(caster, spell, item)) return;
            DispatchSpell(caster, spell, target, sourceItem: item);
        }

        /// <summary>Casts the aimed spell at a place: one for a location, or one that takes in every critter within its
        /// radius of the tile. The cost is paid once and no critter has to stand there. The spell stays aimed, as in
        /// <see cref="ResolveSpellAt"/>.</summary>
        public void ResolveSpellAtTile(Vector2Int tile)
        {
            if (_targeting.Mode != AimMode.Spell || !_targeting.Reaches(PlayerTile, tile)) return;
            Spell spell = _targeting.Spell;
            WorldObject item = _targeting.Item;
            Character.Critter caster = LocalCritter;
            if (!CanActivateSpell(caster, spell, item)) return;
            DispatchSpell(caster, spell, null, tile, item);
        }

        private WorldObject SpawnSummon(int protoNum, Vector2Int tile, bool stock = true)
        {
            WorldObject wo = _objects.Creature(protoNum, tile, transform);
            if (!wo) return null;
            _map.State.Register(wo);
            _hazards.Track(wo);
            // sub_442260 (object.c:4291): whatever is made at run time and names an inventory set gets
            // its things at once — the coins and loot of an encounter's bandits, of a creature a script
            // makes. (A generator's copy is stocked once it has taken over the generator's set.)
            if (stock) ConsiderRestock(wo);
            return wo;
        }

        private void DespawnSummon(WorldObject wo)
        {
            if (!wo) return;
            _scriptTimeEvents.RemoveObject(OidFor(wo));
            DisbandCritter(wo, force: true);
            ReleaseDestroyedLeader(wo);
            Character.Critter c = wo.Critter;
            if (c != null) { Combat?.Leave(c); _party?.Remove(c); } // out of the turn order + party (+ sim, via MemberLeft)
            _map.State?.Deregister(wo);
            Destroy(wo.gameObject);
        }

        private (Sprite[] frames, float fps) ResolveSpellArt(string path, int palette, int rotation = 0)
            => _art != null ? _art.Effect(path, palette, rotation) : (null, 0f);

        // A resolved eye-candy slot's animation frames (its own palette), or (null, 0) for an empty slot.
        private (Sprite[] frames, float fps) ResolveFx(SpellFx fx)
            => fx != null ? ResolveSpellArt(fx.ArtPath, fx.Palette) : (null, 0f);

        // A maintained spell whose destination fx LOOPS (anim_forever — e.g. Strength of Earth's glow) keeps
        // the overlay attached to the target until the maintenance ends. Returns whether it attached (the
        // caller then skips the one-shot flash).
        private bool AttachMaintainedFx(Character.MaintainedSpell maintained, Spell spell, Transform on, Color col)
        {
            SpellFx fx = spell.DestinationFx;
            if (maintained == null || fx == null || !fx.Loops || !on || _vfx == null) return false;
            (Sprite[] f, float fps) = ResolveFx(fx);
            maintained.OnEnded += _vfx.Attach(on, col, f, fps); // Attach returns the stop action
            return true;
        }

        // Play the spell's CASTING eye-candy on the caster (only when it resolved to real art — there's no
        // procedural cast effect; the impact already covers the no-art case). Follows the caster as they move.
        private void PlayCasting(Spell spell, Color col)
        {
            if (_vfx == null) return;
            (Sprite[] cf, float cfps) = ResolveFx(spell.CastingFx);
            if (cf != null) _vfx.Flash(_playerObject.transform.position, col, cf, cfps, _playerObject.transform);
        }

        /// <summary>The game clock (HUD day/night indicator + rest/skip-time read/advance it). Named <c>Clock</c>,
        /// not <c>Time</c>, so it doesn't shadow <see cref="UnityEngine.Time"/>.</summary>
        public TimeOfDay Clock => _timeOfDay;

        /// <summary>Render pixels per world unit (audio converts tile distances to engine px with it).</summary>
        public float RenderPixelsPerUnit => PixelsPerUnit;

        /// <summary>The tilename.mes surface-sound type under a render tile (DIRT 0 … WOOD 5); 0 when unknown.</summary>
        public int TileSoundAt(Vector2Int tile)
        {
            if (_tables.TileNames == null) return 0;
            // The tile's sector is computable — look it up directly rather than scanning every loaded grid
            // (this runs on every footstep). Sector key and within-sector offset both come from WorldState,
            // so they can't drift apart, and both handle negative tile coordinates.
            if (!_map.Ground.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)) return 0;
            Vector2Int local = WorldState.OffsetInSector(tile.x, tile.y);
            uint aid = tiles[local.y * WorldState.SectorSize + local.x];
            return _tables.TileNames.SoundOf(Formats.Tiles.TileArtId.Num1(aid),
                Formats.Tiles.TileArtId.TileType(aid), Formats.Tiles.TileArtId.Flippable1(aid));
        }

        internal event System.Action<WorldObject, string, WorldObject, Vector2Int, int> CombatActionStarted;

        internal void RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail = 0)
            => CombatActionStarted?.Invoke(actor, verb, target, tile, detail);

        private System.Action<WorldObject> _footDown;

        /// <summary>For the animators of those who walk (<see cref="SpriteFrameAnimator.FootDown"/>).</summary>
        internal System.Action<WorldObject> FootDown => _footDown ??= NotifyFootstep;

        // A foot has come down: whoever is no monster is heard, on the surface under it (anim.c:11477, sfx.c:298).
        private void NotifyFootstep(WorldObject walker)
        {
            if (!walker || walker.Off || AiKos.IsMonstrous(walker)) return;
            _events?.World.RaiseFootstep(walker, TileSoundAt(LiveTileOf(walker)));
        }

        public void NotifyPortalToggled(WorldObject door, bool opened)
            => _events?.World.RaisePortalToggled(door, opened);

        public void PublishAttack(WorldObject attacker, WorldObject target, Combat.Weapon weapon, bool hit, bool critical)
        {
            _events?.Combat.RaiseAttackResolved(new AttackEvent(attacker, target, weapon, hit, critical));
            if (target && target.HasSurrendered && target.Critter?.Stats.Hp > 0) RespondToAttack(attacker, target);
        }

        /// <summary>Reads the map's <c>SoundScheme: music,ambient</c> line (map.c:1626) and hands the
        /// scheme pair to whoever plays it. No line (or no mapinfo) → scheme 0 = silence, like retail.</summary>
        private void PublishMapScheme()
        {
            int music = 0, ambient = 0;
            string path = _map.Folder + "/mapinfo.txt";
            if (_vfs != null && _vfs.Exists(path))
                foreach (string raw in System.Text.Encoding.ASCII.GetString(_vfs.ReadAllBytes(path)).Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("LightScheme:", System.StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(line.Substring("LightScheme:".Length).Trim(), out int scheme) && scheme > 0)
                        _light.MapScheme = scheme;
                    if (!line.StartsWith("SoundScheme:", System.StringComparison.OrdinalIgnoreCase)) continue;
                    string[] parts = line.Substring("SoundScheme:".Length).Split(',');
                    if (parts.Length > 0) int.TryParse(parts[0].Trim(), out music);
                    if (parts.Length > 1) int.TryParse(parts[1].Trim(), out ambient);
                }
            SetScheme(music, ambient);
        }

        // Float a short cast result over the affected object (or the player for self spells).
        private void ReportCast(Character.CastResult r, Spell spell, WorldObject onObj)
        {
            string msg = r == Character.CastResult.Ok ? spell.Name
                : r == Character.CastResult.Resisted ? _texts.Own("Resisted!")
                : r == Character.CastResult.NoActionPoints ? _texts.Own("No action points")
                : r == Character.CastResult.NoSight ? _texts.Spell(604)
                : r == Character.CastResult.NotEnoughFatigue ? _texts.Spell(600)
                : r == Character.CastResult.TooManyMaintained ? _texts.Own("Cannot maintain more spells")
                : r == Character.CastResult.LostConcentration ? _texts.Spell(602)
                : r == Character.CastResult.NotKnown ? _texts.Own("Spell not known")
                : r == Character.CastResult.AlreadyActive ? _texts.Own("Spell already active")
                : r == Character.CastResult.Disallowed ? _texts.Own("Cannot cast at this target") : _texts.Own("No target");
            Color c = r == Character.CastResult.Ok ? new Color(0.6f, 0.85f, 1f) : new Color(1f, 0.6f, 0.4f);
            Vector3 at = (onObj ? onObj.transform.position : _playerObject ? _playerObject.transform.position : Vector3.zero)
                         + Vector3.up * FloatTextHeight;
            UI.FloatingText.Spawn(at, msg, c);
        }

        public WorldObject DialogSpeaker => _dialogWith;
        private WorldObject _dialogWith;    // the NPC in the open conversation (SCT_OBJ_IS_IN_DIALOG)

        /// <summary><see cref="IScriptHost"/>: a script opens a dialog on an NPC (<c>SAT_DIALOG</c>) at
        /// <paramref name="dialogLine"/>; when the conversation ends it resumes the script (response 0 →
        /// <paramref name="scriptLine"/> + 1, a negative response → that line — dialog_ui_execute_script).
        /// The engine builds the dialog FILE from the running SCRIPT's number (script_name_build_dlg_name),
        /// NOT the NPC's OBJ_F_DIALOG — so a foreign script's SAT_DIALOG (the shrine tile → script 1777)
        /// opens THAT dialog on the NPC (Virgil's shrine talk), not his everyday 1324.</summary>
        public void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine)
        {
            if (_cutscenes.Postpones(() => StartDialog(obj, dialogLine, scriptNum, scriptLine))) return;
            if (!(obj is WorldObject npc) || !npc) return;
            // Line 0 is a real line (the newsboy's greetings are lines 0/10/20/30/40 and his script picks
            // one at random); OpenConversation falls back to line 1 only when the file has no line 0.
            OpenConversation(npc, scriptNum > 0 ? scriptNum : npc.DialogNum, dialogLine >= 0 ? dialogLine : 1, scriptLine);
        }

        // Open the conversation UI on a .dlg line. <paramref name="dialogNum"/> is the dialog FILE to load
        // (the running script's number for a script-opened dialog, else the NPC's own). scriptLine ≥ 0 ⇒
        // the dialog was opened by a SAT_DIALOG at that script line; the ended conversation hands control back.
        private void OpenConversation(WorldObject npc, int dialogNum, int startLine, int scriptLine)
        {
            // Engine dialog_ui_start_dialog bails while a PC conversation is already active
            // (INTGAME_MODE_DIALOG). Without this, a repeating heartbeat/tile trigger reopens the dialog
            // every tick, snapping it back to line 1 — the crash-site Molochean agent's heartbeat does this.
            if (_dialogWith != null) return;
            // Nor does one start for a player who is dead or lies unconscious (retail 0x56747A).
            Character.Critter speaker = LocalCritter;
            if (_playerObject && (_playerObject.IsDead
                || (speaker != null && (CombatStats.IsDead(speaker) || CombatStats.IsUnconscious(speaker))))) return;
            // It also bails in a fight, in the engine's order (dialog_ui_start_dialog, dialog_ui.c:124-145):
            // a hostile NPC can't speak (ai_can_speak / sub_412FD0 — a refused NPC opens nothing and says
            // nothing), and the player leaves combat mode for a conversation — when the party is under
            // attack and may not, the conversation silently does not start. In real-time the
            // sim/heartbeats keep ticking, so the attacking agent's heartbeat would otherwise reopen its
            // dialog every frame while it swings at you.
            if (AiCanSpeak(npc, false) != SpeakOk) return;
            if (!LeaveCombatModeFor()) return;

            var script = _texts.Dialog(dialogNum);
            Debug.Log($"Talk to '{npc.DisplayName}': dialog #{dialogNum} line {startLine} (loaded={script != null})");
            if (script == null) return;
            if (startLine == 0 && !script.TryGet(0, out _)) startLine = 1;

            // Generated-response text (e: goodbye, y:/n: … tokens) — the gd table for the NPC's gender
            // (critter art bit 27: 1 = male), dumb-PC variants later.
            MesFile gdMes = (((npc.ArtId >> 27) & 1) == 0 ? _texts.File("mes/gd_pc2f.mes") : null) ?? _texts.File("mes/gd_pc2m.mes");
            var generated = gdMes != null ? new Arcanum.Formats.Dialog.GeneratedDialogText(gdMes) : null;

            if (_hud == null) return;
            _dialogWith = npc;
            bool focused = false;
            System.Action<int> onEnded = endScriptLine =>
            {
                _dialogWith = null;
                if (focused && _camController && _playerObject)
                {
                    _camController.FollowTarget = _playerObject.transform;
                    _camController.SnapToTarget();
                }
                // The engine resumes the script in the NPC's SAP_DIALOG SLOT when the conversation ends
                // (dialog_ui_execute_script = object_script_execute(pc, npc, 0, SAP_DIALOG, line), retail
                // 0x568480) — whichever script opened the conversation. A foreign scene's options name
                // lines of the NPC's own script this way (1697 → Virgil's 1324:29, "Now LEAVE"). A
                // NEGATIVE dialog response is an explicit "resume at line N" (this is how the agent's
                // `pa 6409` branch reaches the LoopFor/CallScriptEx that opens Virgil's interjection).
                // Response 0 resumes just after the opening SAT_DIALOG, so it needs one (scriptLine ≥ 0).
                if (npc)
                {
                    if (endScriptLine > 0) RunDialogScript(npc, endScriptLine);
                    else if (endScriptLine == 0 && scriptLine >= 0) RunDialogScript(npc, scriptLine + 1);
                }
            };

            // The one spoken to drops its own walk before the first line is shown (sub_424070 on the npc,
            // dialog_ui.c:437) — everybody else keeps theirs; a conversation does not hold the world still.
            if (_controllers.WalkerOf(npc) is ScriptedMoveController npcWalk && npcWalk.IsMoving) npcWalk.WarpTo(npc.Tile);
            if (_controllers.FollowerOf(npc) is FollowerController npcFollow && npcFollow.IsMoving) npcFollow.WarpTo(npc.Tile);

            ApplyFateToConversation(npc); // sub_4C1020, before the first line and the hostility test
            try { _hud.ShowDialog(script, npc, startLine, generated, onEnded); }
            catch
            {
                // The opening line's effect failed: the "one conversation at a time" gate must not stay
                // shut for the rest of the session.
                _dialogWith = null;
                throw;
            }

            if (!_hud.IsDialogOpen || !npc) return; // the NPC only had a last word: no conversation
            RevealForDialog(npc); // dialog_ui.c:195 — only once the conversation is on
            // dialog_ui_start_dialog (retail 0x567460) once the conversation is on: the interface goes
            // back to its main mode (any big window shuts), the player drops its walk and errand
            // (sub_424070 at priority 3) and turns to the one it speaks with.
            ReturnToMainMode();
            if (_camController && _playerObject)
            {
                focused = true;
                _camController.FollowTarget = npc.transform.position.y < _playerObject.transform.position.y ? npc.transform : _playerObject.transform;
                _camController.SnapToTarget();
            }
            _hud.ShowDialogSpeaker(npc);
            if (_playerCtrl)
            {
                _playerCtrl.DropEverything();
                _playerCtrl.FaceTile(npc.Tile);
            }
        }

        // Run the NPC's SAP_DIALOG script at a line (engine object_script_execute(pc, npc, 0, SAP_DIALOG, line)).
        // Returns the engine's run_default: true with no script in the slot (object_script_execute,
        // object.c:3885), false when the slot names a script that is not there (script_flags fails,
        // script.c:308, retail 0x444A21).
        private bool RunDialogScript(WorldObject npc, int line) => RunNamedScript(npc, npc.DialogNum, line);

        // Run a specific dialog/SAP_DIALOG script number on an NPC at a line — the NPC's own for click-to-talk,
        // or a foreign script's number when it opened the conversation (dialog_ui_execute_script resume).
        private bool RunNamedScript(WorldObject npc, int num, int line)
        {
            if (num <= 0) return true;
            ScriptFile file = _scriptDb?.Get(num);
            return file != null && RunScriptCore(file, _playerObject, npc, Sap.Dialog, num, line);
        }

        /// <summary>The travelling party (local player + recruited followers). Null until the player spawns.</summary>
        public Character.Party Party => _party;

        internal void OpenGameplaySheet(Character.Critter subject, bool inspect)
        {
            if (!_windows || _windows.InCharacterCreation) return;
            if (_windows.TryGetOpenWindow(out UI.CharacterSheetWindow open))
            {
                open.Close();
                return;
            }
            if (subject == null || LocalCritter == null || LocalCritter.Stats.Hp <= 0
                || !_playerObject || _playerObject.IsDead) return;
            ReturnToMainMode();
            UI.CharacterSheetWindow.Open(_windows, subject, inspect ? UI.CharacterSheetMode.Passive : UI.CharacterSheetMode.Active);
        }

        // A gameplay sheet suspends the real-time repeat.
        // Leave the player's auto-attack preference and the pending action untouched.
        internal bool ViewingCharacter { get; private set; }
        private Transform _followedBefore; // whom the view followed before a window with the lens opened

        internal void FocusCharacter(WorldObject body)
        {
            if (!body) return;
            ViewingCharacter = true;
            CentreViewOn(body);
        }

        internal void EndCharacterFocus()
        {
            if (!ViewingCharacter) return;
            ViewingCharacter = false;
            ReleaseView();
        }

        /// <summary>Centres the world view on the one a window with the lens is about, for the engine's lens is a
        /// copy of the middle of that view (<c>location_origin_set</c> in charedit_ui.c:1101 and schematic_ui.c:654).
        /// A view the player had moved away is not put back. The windows about the player's own character are
        /// centred by <see cref="RefreshViewLock"/>.</summary>
        internal void CentreViewOn(WorldObject body)
        {
            if (!body || !_camController) return;
            if (!_followedBefore && _camController.FollowTarget != body.transform) _followedBefore = _camController.FollowTarget;
            _camController.FollowTarget = body.transform;
            _camController.SnapToTarget();
        }

        /// <summary>The same on the player's character: the logbook (0x53F27A) and the game menu's pages.</summary>
        internal void CentreViewOnPlayer()
        {
            if (ViewingCharacter || !_camController || !_playerObject) return;
            _camController.FollowTarget = _playerObject.transform;
            _camController.SnapToTarget();
        }

        /// <summary>The window is closed. The engine's view stands still and stays on a follower who was shown;
        /// ours follows, so it goes back to the one it followed.</summary>
        internal void ReleaseView()
        {
            // A conversation that has ended meanwhile no longer holds the view on its NPC.
            Transform before = IsInConversation || !_playerObject ? _followedBefore : _playerObject.transform;
            _followedBefore = null;
            if (!before || !_camController || _camController.FollowTarget == before) return;
            _camController.FollowTarget = before;
            _camController.SnapToTarget();
        }

        // A saved follower whose home sector is the CENTRE sector materializes during the ring-0 load, which runs
        // BEFORE SpawnPlayer creates _party — so its re-recruit hook (RenderObject → RecruitFollower) silently
        // no-ops (_party == null) and the follower is missing on reload. This depends on where you saved (centre
        // sector = miss, outer/streamed-later = hit), which is the "sometimes Virgil isn't in my party". Re-scan
        // the already-streamed objects once the party exists and recruit any follower not yet in it.
        private void RecruitLoadedFollowers()
        {
            if (_party == null || _map.State == null) return;
            IReadOnlyList<WorldObject> objs = _map.State.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject wo = objs[i];
                if (wo && wo.IsFollower && !wo.IsDead && wo.Type == ObjectType.Npc
                    && wo.EnsureCritter() is Character.NpcCharacter npc)
                    RecruitFollower(npc, restoring: true);
            }
        }

        // Detach a critter from the sector that spawned it: reparent under the demo (so destroying that sector's
        // Root on unload/teardown doesn't take it with it) and drop it from every sector handle (so UnloadSector
        // won't flush + deregister it). A recruited follower travels with the party across sector streaming AND
        // map transitions — it's no longer owned by its home sector.
        private void DetachFromSector(WorldObject body)
        {
            if (!body) return;
            body.transform.SetParent(transform, true); // keep world position
            foreach (SectorHandle h in _map.Sectors.Values) h.Objects.Remove(body);
            _map.Arriving?.Objects.Remove(body);
            // The follower's inventory item objects live under the sector root and would be destroyed on unload/
            // teardown — carry them under the body (with the body's OID) so he keeps his gear across map moves.
            if (body.Inventory != null)
                foreach (WorldObject it in body.Inventory)
                {
                    if (!it) continue;
                    it.transform.SetParent(body.transform, false);
                    it.ParentOid = body.Oid;
                    foreach (SectorHandle h in _map.Sectors.Values) h.Objects.Remove(it);
                    _map.Arriving?.Objects.Remove(it);
                }
        }

        // On a map transition the world is torn down and a fresh WorldState built; followers survive (they're
        // reparented under the demo) but are no longer registered or positioned for the new map. Re-place each
        // beside the player's arrival tile and re-register it so it renders, hovers, and follows on the new map.
        private void CarryFollowersTo(Vector2Int playerTile)
        {
            if (_party == null || _map.State == null || _playerCtrl == null) return;
            // Engine teleport.c:308 schedules each follower at the PC's OWN tile, then AI spreads them; the PC's
            // actual placed tile (post-WarpPlayer) is the anchor. Seat each follower on the nearest walkable tile
            // REACHABLE from there — never a geometric nearest (which, at a wall arrival, is the disconnected
            // walkable strip on the void side of the wall — where Virgil used to end up).
            var taken = new HashSet<Vector2Int> { _playerCtrl.Tile };
            foreach (Character.Critter m in _party.Members)
            {
                WorldObject body = m?.Body;
                if (!body || body == _playerObject || !body.IsFollower) continue;
                Vector2Int t = NearestReachableWalkable(_playerCtrl.Tile, taken);
                FollowerController fc = body.GetComponent<FollowerController>();
                if (fc) fc.Warp(t); else { body.Tile = t; body.transform.position = IsoProjection.TileToWorld(t.x, t.y, PixelsPerUnit); }
                _map.State.Register(body);
                _map.State.RegisterByOid(body);
            }
        }

        // Nearest walkable tile reachable from `from` by stepping through walkable tiles (BFS), skipping any in
        // `taken` (adding the one it returns). Unlike FindNearestWalkable's geometric ring search, this stays in
        // the connected region, so it never lands in a walkable pocket cut off by walls (e.g. the void-side seam
        // beside a cave wall). `from` may itself be blocked (a wall arrival tile) — its walkable neighbours seed
        // the search. Returns `from` if nothing reachable (a true dead-end).
        private Vector2Int NearestReachableWalkable(Vector2Int from, HashSet<Vector2Int> taken)
        {
            var q = new Queue<Vector2Int>();
            var seen = new HashSet<Vector2Int> { from };
            q.Enqueue(from);
            int guard = 0;
            while (q.Count > 0 && guard++ < 8192)
            {
                Vector2Int cur = q.Dequeue();
                foreach (Vector2Int d in IsoProjection.DirDelta)
                {
                    var nb = new Vector2Int(cur.x + d.x, cur.y + d.y);
                    if (!seen.Add(nb) || !_map.State.IsWalkable(nb.x, nb.y)) continue;
                    if (taken.Add(nb)) return nb; // first free reachable walkable tile
                    q.Enqueue(nb);                // already taken by an earlier follower — expand past it
                }
            }
            return from;
        }

        /// <summary>Recruit an NPC into the party (dialog <c>jo</c> effect): flag it, add it to the party, attach
        /// the follow AI, and float a notice. Public so the dialog adapter can invoke it.</summary>
        public void RecruitFollower(Character.NpcCharacter npc, bool restoring = false, bool force = false)
        {
            WorldObject body = npc?.Body;
            if (!body) return;
            if (restoring) body.IsFollower = true; // follower records remain carried while an NPC leader resolves
            WorldObject leader = restoring ? FindNpcLeader(body) : _playerObject;
            if (!leader && restoring && string.IsNullOrEmpty(body.LeaderOid)) leader = _playerObject;
            if (!FollowCritter(npc, leader, force, restoring) || restoring) return;
            // The engine says nothing here — critter_follow only refreshes the follower portraits
            // (critter.c:915). The notice is ours and belongs to the notices option.
            if (Gameplay.QuestNotices)
                UI.FloatingText.Spawn(body.transform.position + Vector3.up * FloatTextHeight,
                    _texts.Own("%1 joins you", body.DisplayName), new Color(0.6f, 1f, 0.6f));
        }

        /// <summary>The inverse of <see cref="RecruitFollower"/> — the NPC leaves the party (dialog <c>lv</c>).</summary>
        public void DisbandFollower(Character.NpcCharacter npc)
        {
            WorldObject body = npc?.Body;
            if (body) DisbandCritter(body, force: true);
        }

        /// <summary>Award XP to the local player and apply any level-ups (shared by combat kills + quest `xp`).</summary>
        public void AwardXp(int xp)
        {
            if (LocalCritter is Character.PlayerCharacter pc) pc.GiveExperience(xp);
        }

        private void OnExperienceAwarded(int xp)
        {
            Character.Critter pc = LocalCritter;
            if (pc == null || _tables.Levels == null) return;
            int before = pc.Level;
            int gained = _tables.Levels.LevelUp(pc, out int followerLevel, OnPlayerLevel, Gameplay.NoLevelLimit);
            if (followerLevel > before)
            {
                LevelFollowers(before, followerLevel);
                EducateFollowers();
            }
            if (gained > 0)
            {
                Debug.Log($"LEVEL UP! Now level {pc.Level} (+{gained}, {pc.UnspentPoints} unspent points, {pc.Stats.MaxHp} max HP).");
            }
        }

        // ---- IDialogHost: world-side dialog consequences ----------------------------------------------
        void Character.IDialogHost.RecruitNpc(Character.NpcCharacter npc) => RecruitFollower(npc);
        void Character.IDialogHost.RecruitNpc(Character.NpcCharacter npc, bool force) => RecruitFollower(npc, force: force);
        Character.FollowResult Character.IDialogHost.CheckNpcFollow(Character.NpcCharacter npc, bool ignoreCharismaLimits)
            => CheckFollowerAdmission(npc, _playerObject, ignoreCharismaLimits);
        bool Character.IDialogHost.IsNpcFollowingPc(Character.NpcCharacter npc) => npc?.Body && FindNpcLeader(npc.Body) == _playerObject;
        void Character.IDialogHost.DisbandNpc(Character.NpcCharacter npc) => DisbandFollower(npc);
        void Character.IDialogHost.KillNpc(Character.NpcCharacter npc)
        {
            // A dialog-effect kill is script-driven — retail pays no XP for it (anonymous critter_kill);
            // crediting the player is the CreditScriptedKills divergence.
            if (npc?.Body != null)
            {
                ReportScriptedKill(npc.Body);
                KillCritter(npc.Body, Gameplay.CreditScriptedKills ? _playerObject : null, animate: true);
            }
        }
        // The dialog's `co` is ai_attack(pc, npc, LOUDNESS_NORMAL, 0) (dialog.c:2238, retail 0x4166FB): the
        // NPC is attacked by the player — it drops its KOS override, remembers the attacker and the
        // attacker's party as enemies, and its own followers and the witnesses take sides. The
        // conversation is not torn down from here: it ends itself on the NPC's last word.
        void Character.IDialogHost.StartCombat(Character.NpcCharacter npc)
        {
            if (npc?.Body == null || !_playerObject) return;
            _dialogStartsFight = true;
            try { RespondToAttack(_playerObject, npc.Body); }
            finally { _dialogStartsFight = false; }
        }

        private bool _dialogStartsFight; // a fight begun by the open conversation leaves it to end itself
        void Character.IDialogHost.AdjustNpcReaction(Character.NpcCharacter npc, int delta)
        {
            if (npc?.Body) AdjustReaction(npc.Body, _playerObject, delta);
            else if (npc != null) npc.Reaction += delta;
        }

        void Character.IDialogHost.WaitNpc(Character.NpcCharacter npc) => WaitFollower(npc);
        void Character.IDialogHost.UnwaitNpc(Character.NpcCharacter npc, bool force) => UnwaitFollower(npc, force);

        /// <summary>The place a companion is asked about. The centres of some places, among them Hardin's Pass,
        /// Torin Quarry and the Isle of Despair, lie on no town map, so area_from_loc never names them and the lines
        /// written for them were never heard. Such a place is taken by its own radius.</summary>
        int Character.IDialogHost.PcAreaId()
        {
            int area = CurrentAreaId();
            if (area != 0 || !IsOnStartMap()) return area;
            area = _areas.NearestInRange(PlayerGlobalTile.x, PlayerGlobalTile.y, safe: false);
            return area != 0 && _areas.TryGet(area, out Formats.World.Area place)
                && TownMapAt(new Vector2Int((int)place.TileX, (int)place.TileY)) == 0 ? area : 0;
        }

        string Character.IDialogHost.NpcGenericLine(Character.NpcCharacter npc, int lo, int hi)
            => npc?.Body ? BarterLinesFor(npc.Body)?.GenericLine(lo, hi) : null;

        /// <summary>The dialog <c>wa</c> order (engine <c>ai_npc_wait</c>): the follower leaves the party but
        /// stays put with <c>ONF_AI_WAIT_HERE</c>, retains its leader, and schedules the native patience timer.</summary>
        public void WaitFollower(Character.NpcCharacter npc)
        {
            WorldObject body = npc?.Body;
            if (!body || (body.NpcFlags & WorldObject.OnfAiWaitHere) != 0) return;
            Character.Critter leader = FindNpcLeader(body)?.EnsureCritter();
            DisbandFollower(npc);
            Character.FollowerWaitRules.Begin(body, leader, _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L);
        }

        /// <summary>The dialog <c>uw</c> order (engine <c>ai_npc_unwait</c> → <c>critter_follow</c>): clears
        /// the wait + jilted flags and the NPC rejoins its immediate leader after admission succeeds.</summary>
        public void UnwaitFollower(Character.NpcCharacter npc, bool force = false)
        {
            WorldObject body = npc?.Body;
            if (!body || (body.NpcFlags & WorldObject.OnfAiWaitHere) == 0) return;
            WorldObject leader = FindNpcLeader(body);
            if (!leader || (!force && CheckFollowerAdmission(npc, leader) != Character.FollowResult.Ok)) return;
            body.NpcFlags &= ~WorldObject.OnfAiWaitHere;
            body.WaitUntilMs = -1;
            body.LeaderOid = null;
            FollowCritter(npc, leader, force);
        }

        // ---- The PC's current worldmap area (engine area_of_object, area.c:624) -----------------------

        /// <summary>Engine <c>area_of_object</c>: the current map's MapList <c>Area:</c> column; only when
        /// that's 0 AND this is the overland (START_MAP) does it fall back to location math —
        /// <c>area_from_loc</c>: the PC must stand on a townmap'd sector, the NEAREST area (pure Chebyshev
        /// over gamearea.mes locations, no radius/known test) must share that townmap. 0 = AREA_UNKNOWN.</summary>
        public int CurrentAreaId() => AreaOfTile(PlayerGlobalTile);

        /// <summary>Engine <c>area_of_object</c> for any object of the loaded map (retail 0x4CB6A0): the
        /// map's <c>Area:</c> whatever the object, and only on the START map with area 0 the object's own
        /// location through <c>area_from_loc</c>.</summary>
        public int AreaOfObject(WorldObject obj) => obj ? AreaOfTile(GlobalTileOf(obj)) : 0;

        private int AreaOfTile(Vector2Int globalTile)
        {
            if (!TryGetMapEntry(out MapListEntry entry)) return 0;
            if (entry.Area != 0) return entry.Area;
            return entry.Type == MapType.StartMap ? AreaFromLoc(globalTile) : 0;
        }

        private bool IsOnStartMap() => TryGetMapEntry(out MapListEntry entry) && entry.Type == MapType.StartMap;

        private bool TryGetMapEntry(out MapListEntry entry)
        {
            entry = default;
            if (_tables.Maps == null || string.IsNullOrEmpty(_map.Folder)) return false;
            int slash = _map.Folder.LastIndexOf('/');
            return _tables.Maps.TryGetByName(slash >= 0 ? _map.Folder.Substring(slash + 1) : _map.Folder, out entry);
        }

        // Engine area_from_loc (area.c:585).
        private int AreaFromLoc(Vector2Int loc)
        {
            int pcTownMap = TownMapAt(loc);
            if (pcTownMap == 0) return 0; // TOWNMAP_NONE — wilderness
            int nearest = _areas.Nearest(loc);
            if (nearest == 0 || !_areas.TryGet(nearest, out Area area)) return 0;
            // The nearest area must belong to the SAME townmap as the PC's sector (area.c:612).
            return TownMapAt(new Vector2Int((int)area.TileX, (int)area.TileY)) == pcTownMap ? nearest : 0;
        }

        // Engine townmap_get: the sector's townmap_info (stored in the .sec 0xAA0003 section). Cached —
        // reading a not-currently-loaded sector's header is fine for the occasional dialog check.
        private int TownMapAt(Vector2Int globalTile)
        {
            if (globalTile.x < 0 || globalTile.y < 0 || _vfs == null) return 0;
            long nid = (long)(globalTile.x / SectorTiles) | ((long)(globalTile.y / SectorTiles) << 26);
            if (_map.TownMaps.TryGetValue(nid, out int cached)) return cached;

            int townMap = 0;
            string path = $"{_map.Folder}/{nid}.sec";
            if (_vfs.Exists(path))
            {
                try { townMap = SectorReader.ReadSections(_vfs.ReadAllBytes(path)).TownMapInfo; }
                catch (System.Exception e) { Debug.LogWarning($"[Area] townmap read failed for {path}: {e.Message}", this); }
            }
            _map.TownMaps[nid] = townMap;
            return townMap;
        }

        // ---- IScriptHost: delayed script calls (engine TIMEEVENT_TYPE_SCRIPT on the game clock) --------
        private readonly ScriptTimeEvents _scriptTimeEvents = new ScriptTimeEvents();
        private const string PlayerOid = "PLAYER"; // OID sentinel — the PC's identity is session-stable

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CALL_SCRIPT_IN/_AT</c> (script.c:1981). IN's operand
        /// is scaled ×8 into game-ms by the engine (game time runs at 8× real), so it counts REAL seconds of
        /// unpaused play; AT's is a target game second-of-day whose day boundary is anchored at the module's
        /// start hour (engine subtracts <c>datetime_start_time_in_milliseconds</c>). Both freeze with the
        /// game clock during turn-based combat.</summary>
        public void ScheduleScriptCall(int scriptNum, int line, object triggerer, object attachee, int seconds, bool atTimeOfDay)
        {
            if (_cutscenes.Postpones(() => ScheduleScriptCall(scriptNum, line, triggerer, attachee, seconds, atTimeOfDay))) return; // a fade moves the clock
            GameCalendar cal = _timeOfDay ? _timeOfDay.Calendar : null;
            if (cal == null) return;

            long delayMs;
            if (atTimeOfDay)
            {
                long anchorMs = _tables.StartHour * GameCalendar.MsPerHour;
                long secOfDay = (EventNowMs - anchorMs) / 1000 % 86400;
                if (secOfDay < 0) secOfDay += 86400;
                long d = seconds % 86400 - secOfDay;
                if (d < 0) d += 86400;
                delayMs = d * 1000;
            }
            else
            {
                delayMs = seconds * 8000L;
            }

            if (delayMs <= 0) delayMs = 1; // engine sub_45A950 floors a zero delay to 1 ms
            var call = _scriptTimeEvents.Schedule(EventNowMs + delayMs, scriptNum, line, OidFor(triggerer), OidFor(attachee));
            call.TriggerSector = ScriptSector(call.TriggererOid);
            call.AttacheeSector = ScriptSector(call.AttacheeOid);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_REMOVE_SCRIPT_CALL</c> — cancels the FIRST pending
        /// call matching (script, attachee), like <c>timeevent_clear_one_ex</c>.</summary>
        public void RemoveScriptCall(int scriptNum, object attachee)
        {
            if (!_cutscenes.Postpones(() => RemoveScriptCall(scriptNum, attachee))) _scriptTimeEvents.RemoveFirst(scriptNum, OidFor(attachee));
        }

        private string OidFor(object obj)
            => obj is WorldObject wo ? (wo == _playerObject ? PlayerOid : wo.Oid) : null;

        private bool TravelsWithScriptCall(string oid)
        {
            WorldObject body = ResolveScriptOid(oid, out _);
            return body && TravelsWithParty(body);
        }

        // Recover a stored OID at fire time (the engine re-resolves its ObjectID snapshots the same way);
        // missing = the object isn't materialized right now (other map/unloaded sector) — the caller retries.
        private WorldObject ResolveScriptOid(string oid, out bool missing)
        {
            missing = false;
            if (string.IsNullOrEmpty(oid)) return null;
            WorldObject wo = oid == PlayerOid ? _playerObject : _map.State?.ByOid(oid);
            missing = !wo || IsArriving(wo);
            return wo;
        }

        // Refill the pending queue from the save (engine timeevent_load of the saveable SCRIPT nodes).
        private void RestoreScriptCalls(Saves.WorldSaveData session)
        {
            if (session?.ScriptCalls == null || session.ScriptCalls.Count == 0) return;
            var entries = new List<ScriptTimeEvents.Entry>();
            foreach (Saves.ScriptCallRecord r in session.ScriptCalls)
                entries.Add(new ScriptTimeEvents.Entry
                {
                    ParkedMap = LegacyCallMap(r, session.Map),
                    TriggerSector = r.TriggerSector,
                    AttacheeSector = r.AttacheeSector,
                    FireAtMs = r.FireAtMs,
                    ScriptNum = r.Script,
                    Line = r.Line,
                    TriggererOid = r.TriggererOid,
                    AttacheeOid = r.AttacheeOid,
                });
            _scriptTimeEvents.Restore(entries);
            Debug.Log($"[ScriptTime] restored {entries.Count} pending delayed script call(s).", this);
        }

        // Pumped from the central sim driver: fire everything due on the game clock. Runs as SAP_USE with
        // the stored triggerer/attachee (engine script_timeevent_process).
        private System.Func<ScriptTimeEvents.Entry, bool> _fireScriptCall; // cached — the pump runs at 4 Hz

        // random_between: both ends can come up.
        private static int RandomBetween(int lo, int hi) => Random.Range(lo, hi + 1);

        private void PumpScriptTimeEvents()
        {
            _scriptEffects.Sweep();
            GameCalendar cal = _timeOfDay ? _timeOfDay.Calendar : null;
            if (cal == null || _scriptDb == null || IsChangingMap) return;
            RequestDueScriptSectors(cal.TotalMs);
            if (_map.EventLoads.Count != 0) return;
            _scriptTimeEvents.Pump(cal.TotalMs, _fireScriptCall ??= e =>
            {
                if (IsChangingMap || _map.EventLoads.Count != 0) return false;
                WorldObject trig = ResolveScriptOid(e.TriggererOid, out bool trigMissing);
                WorldObject att = ResolveScriptOid(e.AttacheeOid, out bool attMissing);
                if (trigMissing || attMissing)
                {
                    // A missing object in a fully restored sector has been destroyed. Do not retry forever.
                    return (trigMissing && ParticipantSectorReady(e.TriggerSector))
                        || (attMissing && ParticipantSectorReady(e.AttacheeSector));
                }
                ScriptFile file = _scriptDb.Get(e.ScriptNum);
                if (file == null) return true;               // unknown script — drop the node
                Debug.Log($"[ScriptTime] fire script {e.ScriptNum}@{e.Line} " +
                          $"(trig '{(trig ? trig.DisplayName : "-")}', att '{(att ? att.DisplayName : "-")}').", this);
                // script_timeevent_process loads a temporary script header. SAP_USE supplies the
                // invocation point only. Remove/change-script actions cannot detach the object's use script.
                // What the script schedules is counted from the clock, not from the hour this call was due at
                // (0x45BA30): a call that repeats itself runs once after a night's rest.
                if (!IsGenerator(att))
                {
                    var header = new WorldObject.ScriptSlotState { Flags = file.HeaderFlags, Counters = file.HeaderCounters };
                    RunScriptWithSlot(file, trig, att, Sap.Use, e.ScriptNum, e.Line, header, out _, out _);
                }
                return true;
            });
        }

        // ---- IScriptHost: creation / transfer (script.c:1855/1951/2110/2671) ---------------------------

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CREATE_OBJECT</c> — create a prototype 1–3 tiles from
        /// the anchor (engine <c>target_find_displacement_loc</c>, 10 attempts, else the anchor's tile).
        /// NPCs receive <c>OCF_ENCOUNTER</c>. Items enter the ordinary ground store and props
        /// acquire a placement and a prototype baseline in the current map. The operand is a BASIC
        /// prototype number (script.c:1965 → <c>mp_object_create</c> → <c>sub_4685A0</c>, + 20).</summary>
        public void CreateObject(int basicPrototype, object nearObj)
            => CreateObjectFromProto(basicPrototype + BasicPrototypeOffset, nearObj);

        /// <summary><see cref="CreateObject"/> by the prototype's own number (the one in its <c>.pro</c>
        /// file name) — for the developer probe.</summary>
        public void CreateObjectFromProto(int proto, object nearObj)
        {
            if (!(nearObj is WorldObject near)) return;
            if (!CreateWorldObject(proto, FindDisplacementTile(LiveTileOf(near)), encounter: true))
                Debug.LogWarning($"[Script] CREATE_OBJECT: could not materialize prototype {proto}.", this);
        }

        private readonly Dictionary<string, Saves.WorldPropRecord> _worldProps = new Dictionary<string, Saves.WorldPropRecord>();

        private WorldObject CreateWorldObject(int proto, Vector2Int tile, bool encounter)
        {
            ObjectProtoInfo info = _protos.Get(proto);
            if (info == null || info.Type == ObjectType.Pc) return null;
            if (info.Type == ObjectType.Npc) return SpawnWorldActor(proto, tile, encounter);
            string oid = $"SCRIPT_{System.Guid.NewGuid():N}";
            if (Interaction.IsItemType(info.Type))
            {
                WorldObject item = CreateItemFromProto(proto, -1, oid);
                if (item) NotifyItemDropped(item, tile);
                return item;
            }

            Vector2Int global = tile + _worldDeltas.RenderOrigin;
            var record = new Saves.WorldPropRecord { Oid = oid, Map = _map.Folder, Proto = proto, X = global.x, Y = global.y };
            WorldObject body = MaterializeDynamic(proto, tile, placement: record);
            if (!body) return null;
            _worldProps.Add(oid, record);
            AttachWorldObject(body, tile);
            ConsiderRestock(body);
            return body;
        }

        // Something of the save that cannot be brought back. What stands of it goes without being written down, so the
        // record stays as it was, and the others of its sector still come.
        private void LeaveOutSaved(string oid, System.Exception error)
        {
            Debug.LogError($"{oid} of '{_map.Folder}' cannot be brought back from the save and is left out: {error}", this);
            WorldObject body = _map.State.ByOid(oid);
            if (!body) return;
            _sim?.Unregister(body.Critter);
            _pinnedSpellObjects.Remove(body);
            TakeOut(body);
            DespawnDuplicate(body);
        }

        // Nearby free tile for the console, spells and scripted placement. Wmap rolls only once.
        internal Vector2Int FindDisplacementTile(Vector2Int anchor, int maxDist = 3)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                int dir = Random.Range(0, 9);
                if (dir >= 8) continue;
                int dist = Random.Range(1, maxDist + 1);
                Vector2Int t = anchor + IsoProjection.DirDelta[dir] * dist;
                if (!IsWalkable(t.x, t.y)) continue;
                if (CritterAt(t)) continue;
                return t;
            }
            return anchor;
        }

        private bool CritterAt(Vector2Int tile, bool countDead = false, bool ignoreParty = false)
        {
            // The local PC is outside WorldState's tile index. object_list_location filters OFF
            // and DESTROYED before it tests the requested object types.
            if (!ignoreParty && _playerObject && !_playerObject.Off && PlayerTile == tile) return true;
            List<WorldObject> objs = _map.State?.ObjectsAt(tile);
            if (objs == null) return false;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject obj = objs[i];
                if (!obj || (obj.Type != ObjectType.Npc && obj.Type != ObjectType.Pc)) continue;
                if (obj.Off || (obj.ObjectFlags & 3u) != 0) continue;
                if (!countDead && obj.IsDead) continue;
                if (ignoreParty && (obj == _playerObject || IsFollowerOfPlayer(obj))) continue;
                return true;
            }
            return false;
        }

        private bool IsFollowerOfPlayer(WorldObject obj)
        {
            foreach (WorldObject follower in AllFollowersOf(_playerObject))
                if (follower == obj)
                    return true;
            return false;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CREATE_ITEM</c> — create an item prototype straight
        /// into the parent's inventory (engine creates at the parent's tile then <c>item_transfer</c>s).</summary>
        public void CreateItem(int proto, object parent)
        {
            if (!(parent is WorldObject holder)) return;
            WorldObject item = CreateItemFromProto(proto, -1, $"SCRIPT_{System.Guid.NewGuid():N}");
            if (!item) { Debug.LogWarning($"[Script] CREATE_ITEM: proto {proto} didn't resolve to an item.", this); return; }
            NotifyItemDropped(item, LiveTileOf(holder));
            if (!_packs.Transfer(item, holder)) return;
            _events?.Items.RaiseMoved(item, holder, ItemMove.PickUp);
            Debug.Log($"[Script] CREATE_ITEM: proto {proto} '{item.DisplayName}' → '{holder.DisplayName}'.", this);
        }

        // ---- IScriptHost: sound / eye-candy (script.c:2249-2296, 2508-2664) ----------------------------

        // ---- IScriptHost: reaction + effects (script.c:1719-1740, 2209-2228) ---------------------------

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_REACTION</c> — engine <c>reaction_get</c>
        /// (50 for anything that isn't an NPC): <see cref="Character.ReputationRules.EffectiveReaction"/>.</summary>
        public int GetReaction(object npc, object pc)
        {
            if (!(npc is WorldObject wo) || wo.Type != ObjectType.Npc) return 50;
            // sub_4C0D00 (retail 0x4C0D2B): what an NPC thinks of anything but a player is 50. (A missing
            // operand stands for the local player, as everywhere in this host.)
            if (pc is WorldObject other && other && other.Type != ObjectType.Pc) return 50;
            return wo.EnsureCritter() is Character.NpcCharacter n
                ? Character.ReputationRules.EffectiveReaction(n, PlayerCharacterOf(pc as WorldObject),
                    pcBody: pc as WorldObject ? pc as WorldObject : _playerObject)
                : 50;
        }

        // The AI's reading (sub_4C0CE0): race and looks count for no less than −49.
        private int ReactionForAi(WorldObject npc, WorldObject pc)
            => npc && npc.EnsureCritter() is Character.NpcCharacter n
                ? Character.ReputationRules.EffectiveReaction(n, PlayerCharacterOf(pc), forAi: true,
                    pcBody: pc ? pc : _playerObject)
                : 50;

        // The player character an operand names; a missing one stands for the local player.
        private Character.PlayerCharacter PlayerCharacterOf(WorldObject pc)
            => pc && pc.EnsureCritter() is Character.PlayerCharacter named ? named : _localPlayer?.Character;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ADJUST_REACTION</c> / the SET_REACTION delta —
        /// engine <c>reaction_adj_ex</c> (reaction.c:251). Nothing happens for 0, for anything but an NPC
        /// and a PC, for an NPC this PC mind-controls, or for a LOWERING when the PC's charisma is
        /// extraordinary (≥ 20) and the NPC is in its party. A lowered reaction makes a follower of that
        /// PC look at its leader again (<c>ONF_CHECK_LEADER</c> + <c>OCF2_CHECK_REACTION_BAD</c>).
        /// The amount first passes the PC's own effects — <c>badreactionadj</c> for a loss,
        /// <c>goodreactionadj</c> for a gain (retail 0x4C0EC8: a gnome's +10 on every loss, the doubling of
        /// three backgrounds and an amulet). A change made outside a conversation also makes the NPC
        /// remember the PC — "met before" (<c>sub_4C1360</c>: the PC goes into a remembered row; in a
        /// conversation only the row of the one being talked to moves). A missing PC operand stands for
        /// the local player.</summary>
        public void AdjustReaction(object npc, object pc, int delta) => AdjustReactionCore(npc, pc, delta, false);

        // Domination's reaction penalty precedes installation of the controller in retail.
        private void AdjustReactionCore(object npc, object pc, int delta, bool beforeControl)
        {
            if (delta == 0 || !(npc is WorldObject wo) || wo.Type != ObjectType.Npc) return;
            WorldObject pcBody = pc as WorldObject;
            if (!pcBody) pcBody = _playerObject;
            if (pcBody && pcBody.Type != ObjectType.Pc) return;
            if (!(wo.EnsureCritter() is Character.NpcCharacter n)) return;
            if (!beforeControl && pcBody && MindControllerOf(wo) == pcBody) return;
            if (delta < 0 && pcBody && Character.FollowerRules.PcLeader(wo, FindNpcLeader) == pcBody
                && (pcBody.EnsureCritter()?.Stats.Effective(Character.Stat.Charisma) ?? 0) >= 20) return;
            // reaction_adj stores base + value as it comes (reaction.c:288, sub_4C1490): no bounds.
            Character.Critter payer = pcBody ? pcBody.EnsureCritter() : LocalCritter;
            n.Reaction += payer != null
                ? payer.Effects.Adjust(delta < 0 ? "badreactionadj" : "goodreactionadj", delta)
                : delta;
            if (wo != _dialogWith) n.Met = true;
            if (delta < 0 && pcBody && FindNpcLeader(wo) == pcBody)
            {
                wo.NpcFlags |= WorldObject.OnfCheckLeader;
                wo.CritterFlags2 |= WorldObject.Ocf2CheckReactionBad;
            }
        }

        // ---- Magick persistence (our analog of the engine's magictech run save, magictech.c:866) -------

        // Actor-owned effects live in the character overlay; invocation-owned effects live in the
        // world graph together with every target, summon, temporary flag and restoration value.
        private void CaptureMagickState(Saves.PlayerSaveData save, Character.PlayerCharacter pc)
        {
            save.ActiveEffects = Saves.SpellSaveMapper.CaptureEffects(pc);
            save.MarksInEffects = true;
            save.MaintainedSpells = null; // new saves use the complete world invocation graph
        }

        // Rebuild saved effects + maintained spells after the player (and party) exist again.
        private void RestoreMagickState(Saves.PlayerSaveData saved, Character.PlayerCharacter pc)
        {
            if (saved == null || pc == null) return;

            Saves.SpellSaveMapper.RestoreEffects(saved.ActiveEffects, pc, _tables.FindSpell, withMarks: saved.MarksInEffects);
            if (_saves?.Data?.World?.ActiveSpells != null) return;

            if (saved.MaintainedSpells == null || Character.Casting.Maintenance == null || _tables.Spells == null)
                return;
            foreach (Saves.MaintainRecord r in saved.MaintainedSpells)
            {
                Spell spell = _tables.FindSpell(r.Spell);
                if (spell == null) continue;
                Character.Critter target = r.TargetOid == null ? pc
                    : _map.State?.ByOid(r.TargetOid) is WorldObject wo && wo ? wo.EnsureCritter() : null;
                if (target == null) continue; // target didn't materialize — the spell lapses

                Character.MaintainedSpell m = Character.Casting.Maintenance.Add(pc, target, spell);
                if (m == null) continue;
                m.Timer = r.Timer;

                // Re-link (self) or re-apply (follower) the buff so ending the maintain lifts it again.
                if (target == (Character.Critter)pc)
                {
                    foreach (Character.Effect e in target.Effects.Active)
                        if (e.Id == spell.EffectNum && e.Cause == Character.EffectCause.Spell
                            && !m.AppliedEffects.Contains(e))
                            m.AppliedEffects.Add(e);
                }
                else if (spell.EffectNum >= 0)
                {
                    using Character.CritterEffects.RebuildScope loading = target.Effects.Rebuilding();
                    for (int i = 0; i < spell.EffectCount; i++)
                    {
                        Character.Effect e = Character.Casting.World.BuildEffect(spell, 0f);
                        if (e == null) break;
                        target.Effects.Add(e);
                        m.AppliedEffects.Add(e);
                    }
                }

                Transform anchor = target.Body ? target.Body.transform : _playerObject.transform;
                AttachMaintainedFx(m, spell, anchor, SpellVfxPlayer.CollegeColor(spell.College));
            }
        }

        /// <summary>Teleportation (MTC_MOVEMENT <c>Teleport_Tile</c>, magictech.c:2665): the world map opens
        /// in select mode; the fatigue is charged only when a KNOWN destination is confirmed
        /// (<c>ChargeBeginCost: 0</c>, wmap_ui.c:1930), then the party teleports to the overland there.
        /// The source and destination must pass rules/antiteleport.mes.</summary>
        private void BeginTeleportationCast(Spell spell, WorldObject source)
        {
            WorldObject origin = source ? source : _playerObject;
            if (!CanTeleportFrom(origin))
            {
                // magictech.c:2683-2687: "This place seems to block your attempt to teleport."
                _messages.Warn(_texts.Spell(TeleportBlockedHereLine));
                return;
            }
            // wmap_ui_select opens through the map's own tests (wmap_ui_open_internal): an encounter just
            // fired, a blocked sector, the party under attack — each with the map's line.
            if (!_travel.MayOpenMap()) return;
            _travel.StopForMap();
            UI.WorldMapWindow win = _windows ? _windows.OpenWindow<UI.WorldMapWindow>() : null;
            if (win == null) return;
            bool Allowed(int areaId)
                => _areas.TryGet(areaId, out Formats.World.Area destination)
                    && IsAreaKnown(areaId) && CanTeleportFrom(origin, destination.TileX, destination.TileY);
            // wmap_ui.c:1927: a destination the anti-teleport rules refuse keeps the map open.
            win.BeginTeleportPick(Allowed, areaId =>
            {
                if (!Allowed(areaId)) return;
                // wmap_ui.c charges only a local-PC source. Its confirmation path ignores a failed
                // resource debit; FREE invocation flags are not passed into the world-map picker.
                if (source == _playerObject && LocalCritter != null)
                    Character.SpellResources.Pay(LocalCritter, spell, SpellRules.ChargeCost(spell,
                        LocalCritter.Race == Character.Race.Dwarf, Character.Casting.Mastered(LocalCritter, spell)));
                if (_vfx != null) PlayCasting(spell, SpellVfxPlayer.CollegeColor(spell.College));
                if (_areas.TryGet(areaId, out Formats.World.Area a))
                    Teleport(StartMapId, (int)a.TileX, (int)a.TileY); // the START map; followers carried
            });
        }

        private const int TeleportBlockedHereLine = 10000; // spell.mes

        private bool CanTeleportFrom(WorldObject source, long? destinationX = null, long? destinationY = null)
        {
            if (!source) return false;
            if (_tables.AntiTeleport == null) return true;
            string name = (_map.Folder ?? "").StartsWith("maps/") ? _map.Folder.Substring(5) : _map.Folder;
            if (_tables.Maps == null || !_tables.Maps.TryGetByName(name, out MapListEntry map)) return false;
            Vector2Int sourceTile = GlobalTileOf(source);
            long x = sourceTile.x, y = sourceTile.y;
            bool hasOrigin = map.Type == MapType.StartMap;
            // A map without `Area:` has area 0, whose location (0, 0) is its origin (antiteleport.c:354).
            if (!hasOrigin && map.Area >= 0 && _areas.TryGet(map.Area, out Formats.World.Area area))
            {
                x = area.TileX;
                y = area.TileY;
                hasOrigin = true;
            }
            return _tables.AntiTeleport.Allows(map.MapId, hasOrigin, x, y, destinationX, destinationY);
        }

        // ---- Natural healing (engine TIMEEVENT_TYPE_RESTING, critter.c:1461) ---------------------------
        // Only NPCs WITHOUT a PC leader regen passively: heal_rate HP + 3·heal_rate fatigue per GAME hour
        // (critter_resting_heal uses the adjusted rate). PCs and followers heal by sleeping.
        private void RegenWildNpcs()
        {
            if (!_timeOfDay || _map.State == null || IsChangingMap) return;
            long now = _timeOfDay.Calendar.TotalMs;
            foreach (WorldObject body in _map.State.Objects)
            {
                if (!body || body.Type != ObjectType.Npc || body.Critter == null || IsArriving(body)) continue;
                try
                {
                    AdvanceResting(body, now);
                }
                catch (System.Exception e)
                {
                    ReportFault("The rest", body, e);
                }
            }
        }

        // critter_resting_timeevent_process (0x45EA00) measures whole hours from the actor's
        // own event, including hours on another map. The next delay starts at dispatch.
        private void AdvanceResting(WorldObject body, long now)
        {
            var stats = body.Critter.Stats;
            if (body.IsDead || (stats.HpDamage <= 0 && stats.FatigueDamage <= 0) || CombatPcLeader(body))
            {
                stats.RestingSinceMs = -1;
                return;
            }
            if (stats.RestingSinceMs < 0) stats.RestingSinceMs = now;
            int hours = (int)((now - stats.RestingSinceMs) / GameCalendar.MsPerHour);
            if (hours <= 0) return;
            RestingHeal(body.Critter, hours);
            stats.RestingSinceMs = stats.HpDamage > 0 || stats.FatigueDamage > 0 ? now : -1;
        }

        void Character.IDialogHost.GiveQuestXp(int xpLevel) => AwardQuestXp(xpLevel);

        private void AwardQuestXp(int xpLevel)
        {
            int xp = _tables.Quests != null ? _tables.Quests.Xp(xpLevel) : 0;
            if (xp <= 0) return;
            AwardXp(xp);
            if (Gameplay.QuestNotices && _playerObject)
                UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight,
                    _texts.Own("+%1 XP", xp), new Color(0.6f, 0.85f, 1f));
        }

        // The `pa` dialog gate (retail 0x4158A9): a DIRECT follower of the PC that is not under mind
        // control and whose OBJ_F_NAME is the one asked for — the object's own name, which a unique NPC
        // (Virgil = 6409) carries on the instance and everyone else takes from the prototype.
        bool Character.IDialogHost.PartyHasMemberNamed(int nameId)
        {
            foreach (WorldObject follower in DirectFollowersOf(_playerObject))
                if (follower && (follower.SpellFlags & Character.FollowerRules.MindControlled) == 0
                    && follower.NameIndex == nameId)
                    return true;
            return false;
        }

        private const int QuestAcceptedReaction = 41;       // quest.c:454 — the floor an accepted quest lifts the NPC to
        private const int QuestCompletedReactionBonus = 10; // quest.c:459

        // Applies what a quest change asks for — the world half of the engine's quest_state_set /
        // quest_state_set_internal / quest_unbotch (the record itself is already written by QuestJournal) —
        // and floats a "Quest <status>" notification over the player.
        private void OnQuestChanged(int num, Formats.Quest.QuestSetResult change, object npc)
        {
            if (change.CompleteSound) _events?.Ui.Raise(UiSound.QuestComplete);
            // The notices are ours, not retail's: an option, off by default (GameplaySettings.QuestNotices).
            bool notices = Gameplay.QuestNotices && _playerObject;
            if (change.Highlight && notices)
            {
                string label = Formats.Quest.QuestLog.Label((Formats.Quest.QuestState)change.State);
                UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight,
                    _texts.Own("Quest: %1", _texts.Own(label)), new Color(1f, 0.9f, 0.4f));
            }

            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;

            // quest.c:386 — the XP is paid as soon as "completed" is asked for, before the global state can
            // turn the change into "completed by another" or a botch. Retail relies on it: lying to the
            // firearms master about Mrs. Rolland (quest 1113) pays the XP and leaves the quest botched.
            if (change.PayXp && _tables.Quests != null)
            {
                int xp = _tables.Quests.QuestXp(num);
                if (xp > 0)
                {
                    AwardXp(xp);
                    if (notices)
                        UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight,
                            _texts.Own("+%1 XP", xp), new Color(0.6f, 0.85f, 1f));
                }
            }

            // quest.c:440 — only a quest that really ends up completed shifts the alignment
            // (gamequest.mes column 2 → STAT_ALIGNMENT; the story clamps it to the stat's range).
            if (change.Completed && _tables.Quests != null && pc != null)
                pc.Story.Alignment += _tables.Quests.AlignmentAdjustment(num);

            // quest.c:450 — the NPC the change came through (the dialog partner, or the script's attachee)
            // warms to the PC: taking the quest lifts the reaction to at least 41, finishing it adds 10.
            WorldObject giver = npc as WorldObject;
            if (!giver && npc is Character.NpcCharacter giverCharacter) giver = giverCharacter.Body;
            if (giver && _playerObject)
            {
                if (change.Accepted)
                {
                    int reaction = GetReaction(giver, _playerObject);
                    if (reaction < QuestAcceptedReaction) AdjustReaction(giver, _playerObject, QuestAcceptedReaction - reaction);
                }
                else if (change.Completed)
                {
                    AdjustReaction(giver, _playerObject, QuestCompletedReactionBonus);
                }
            }

            // quest.c:464 — a quest the PC knows about lights the logbook button.
            if (change.Highlight && pc != null) pc.Story.LogbookUnread = true;

            // No save here: the profile is written by the 60-second autosave, an explicit save and the
            // shutdown flush only, and each of those captures the quests through CaptureWorldToSave.
        }

        // Gives the player the starting quest using real logbook data (the first defined quest) — a seed so the
        // journal/notification/persistence flow can be tested. Real story progression also comes from dialog
        // `qu` effects (and the F2 panel). Public so the F2 reinit button can re-run it.
        public void GiveStartingQuests()
        {
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null || _tables.Quests == null) return;
            foreach (int num in _tables.Quests.Numbers)
            {
                pc.Story.SetQuest(num, (int)Arcanum.Formats.Quest.QuestState.Accepted); // first quest → Accepted
                break;
            }
        }

        /// <summary>Debug (F2): wipe quest state back to default, then re-give the starting quest.</summary>
        public void ReinitQuests()
        {
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return;
            pc.Story.ClearQuests();
            GiveStartingQuests();
        }

        /// <summary>Offers what can be done with a thing as buttons over a point of the screen — the
        /// touch screen's menu in place of the secondary button (<see cref="UI.TouchActionMenu"/>). The
        /// game stands still until one is chosen or the menu is put away. False when nothing was shown.</summary>
        public bool OfferActions(Vector2 screenPoint, string title, IReadOnlyList<UI.TouchAction> actions)
        {
            return _hud != null && _hud.OfferActions(screenPoint, title, actions);
        }

        /// <summary>True while a modal UI (a dialog, or any popup window) is open — suppresses click-to-move.</summary>
        /// <summary>A window is open (the inventory, the sheet, the logbook, a map…): the engine is in none
        /// of the modes in which the world is looked at (ui/intgame.c: sub_551910 runs in the main, spell,
        /// skill, dialog, item and follower modes only).</summary>
        public bool HasOpenWindows => _windows != null && _windows.HasOpenWindows();

        public bool IsUiOpen => IsUiOpenApartFromDialog || IsInConversation;

        /// <summary>A conversation is open. Nothing is saved while it is, and the interface answers to
        /// the replies alone.</summary>
        public bool IsInConversation => _hud != null && _hud.IsDialogOpen;

        /// <summary>Ends an open conversation from outside — no reply picked, no script resumed.</summary>
        public void CloseConversation()
        {
            if (IsInConversation) _hud.HideDialog();
        }

        /// <summary>An interface other than the conversation is up. What a conversation orders — an NPC's
        /// paid skill use — goes on under the conversation itself, as the engine's goals do.</summary>
        public bool IsUiOpenApartFromDialog => _isRestMenuOpen // the sleep interface takes the world's clicks away
                                || (_questDebug != null && _questDebug.IsOpen)
                                || (_hud != null && _hud.IsActionMenuOpen)
                                || (_windows != null && _windows.HasOpenWindows());

        // anim.c sub_425BF0 permits paths through other critters outside the walker's combat stance.
        public ActorTraversal MovementFor(WorldObject actor)
            => MovementFor(actor, actor && (actor.CritterFlags & CombatScriptCallbacks.CombatModeFlag) == 0);

        /// <summary>True if a render-space tile is inside a loaded sector and not blocked.</summary>
        public bool IsWalkable(int gx, int gy) => _map.State.IsWalkable(gx, gy);

        /// <summary>Rebuilds the walkability debug overlay so it reflects dynamic blocking changes — e.g. a
        /// door that just opened/closed. Public so interactions can refresh it after they mutate the grid.</summary>
        public void RefreshWalkabilityOverlay()
        {
            if (!_walkOverlay)
            {
                var go = new GameObject("PathfindingOverlay");
                go.transform.SetParent(transform, false);
                _walkOverlay = _components.Add<WalkabilityOverlay>(go);
                _walkOverlay.Init(BuildWalkabilityMesh, _spriteDefaultMaterial);
            }
            _walkOverlay.Invalidate();
        }

        // One vertex-coloured diamond per tile (green = walkable, red = blocked), drawn on top, so
        // the parsed walkability grid is visible against the world. Rebuilt on sector streaming and on
        // dynamic blocking changes; its visibility is toggled by DebugFlags.ShowWalkabilityOverlay (F1).
        private void BuildWalkabilityMesh(Mesh mesh)
        {
            mesh.Clear();
            if (!_map.State.HasBounds) return;

            float hw = IsoProjection.HalfWidth / PixelsPerUnit, hh = IsoProjection.HalfHeight / PixelsPerUnit;
            var walk = new Color32(0, 220, 0, 45);
            var block = new Color32(235, 0, 0, 125);
            var verts = new List<Vector3>();
            var cols = new List<Color32>();
            var tris = new List<int>();

            for (int gy = _map.State.MinY; gy <= _map.State.MaxY; gy++)
                for (int gx = _map.State.MinX; gx <= _map.State.MaxX; gx++)
                {
                    Vector3 c = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit);
                    Color32 col = IsWalkable(gx, gy) ? walk : block;
                    int b = verts.Count;
                    verts.Add(c + new Vector3(0f, hh, 0f));   // top
                    verts.Add(c + new Vector3(hw, 0f, 0f));   // right
                    verts.Add(c + new Vector3(0f, -hh, 0f));  // bottom
                    verts.Add(c + new Vector3(-hw, 0f, 0f));  // left
                    cols.Add(col); cols.Add(col); cols.Add(col); cols.Add(col);
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                }

            mesh.SetVertices(verts);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
        }

        /// <summary>Nearest walkable tile to <paramref name="tile"/> (outward ring search), or the tile itself.</summary>
        public Vector2Int FindNearestWalkable(Vector2Int tile) => _map.State.FindNearestWalkable(tile);

        // ---- sprite helpers --------------------------------------------------------------------

        // ---- camera ----------------------------------------------------------------------------

        // FrameCamera runs after ring zero. The sector already owns its roofs in order.
        internal static Vector3? BuildingFocus(SectorHandle openingSector, float pixelsPerUnit)
        {
            List<Roof> roofs = openingSector.Roofs;
            if (roofs.Count == 0) return null;
            Vector3 Center(Roof roof) => IsoProjection.TileToWorld(roof.Block.x * 4 + 2, roof.Block.y * 4 + 2, pixelsPerUnit);

            Vector3 average = Vector3.zero;
            foreach (Roof roof in roofs) average += Center(roof);
            average /= roofs.Count;

            Vector3 best = Center(roofs[0]);
            float bestDistance = (best - average).sqrMagnitude;
            for (int i = 1; i < roofs.Count; i++)
            {
                Vector3 position = Center(roofs[i]);
                float distance = (position - average).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = position;
                }
            }

            return best;
        }

        private void FrameCamera(Vector3 min, Vector3 max)
        {
            Camera cam = Camera.main;
            if (!cam) return;
            _scriptTargetCamera = cam;

            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BackgroundColor;

            // Sort transparent sprites by their Z (orthographic default). Combined with the unique
            // per-sprite Z assigned in Place(), this gives every sprite a distinct, camera-independent
            // draw order — so overlapping sprites can never swap as the camera moves (which looked
            // like a tile "changing type" after a few pans).
            cam.transparencySortMode = TransparencySortMode.Orthographic;

            // Open at ~1:1 (one texel ≈ one screen pixel) centred on the centre sector — the
            // crisp, stable, faithful scale. Below 1:1 (zoomed out) detailed sprites alias under
            // any camera movement; that's inherent to pixel art, so we don't default into it.
            float oneToOne = Screen.height / (2f * PixelsPerUnit);
            float fit = (max.y - min.y) * 0.5f + 1f;
            // Open on an actual building — the roof nearest the buildings' average position, so
            // we land ON a structure even when they're spread out (the average itself can be a gap).
            Vector3 center = _playerFocus ?? BuildingFocus(_map.Sectors[Vector2Int.zero], PixelsPerUnit)
                ?? IsoProjection.TileToWorld(SectorTiles / 2, SectorTiles / 2, PixelsPerUnit);
            cam.transform.position = new Vector3(center.x, center.y, -10f);
            cam.orthographicSize = Mathf.Clamp(oneToOne, 3f, fit);

            // Pan/zoom to roam. You can still zoom out to the overview, but it will look grainy
            // (downscaled pixel art) — zoom back toward 1:1 for the faithful view.
            var controller = _components.Add<IsoCameraController>(cam.gameObject);
            _camController = controller;
            controller.World = this;
            controller.IsInputLocked = _cameraInputLocks > 0; // a map window may already be open
            controller.PixelsPerUnit = PixelsPerUnit;
            controller.MinOrthoSize = 2f;
            controller.MaxOrthoSize = fit + 2f;
            controller.SetBounds(new Vector2(min.x, min.y), new Vector2(max.x, max.y));
            controller.CentreOn(center);
            controller.FollowTarget = _playerObject ? _playerObject.transform : null; // track the avatar
            controller.Follow = true;

            var hover = _components.Add<HoverController>(cam.gameObject);
            hover.Cam = cam; // mouse-over highlight + name tooltip
            hover.Demo = this;
            _hoverCtrl = hover;

            _questDebug = _components.Add<QuestDebugPanel>(cam.gameObject);
            _questDebug.Init(_tables.Quests, _localPlayer, ReinitQuests); // F2 debug seeding
        }
    }
}
