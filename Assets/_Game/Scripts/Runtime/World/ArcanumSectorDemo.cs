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
using Light2D = UnityEngine.Rendering.Universal.Light2D;
using ShadowCaster2D = UnityEngine.Rendering.Universal.ShadowCaster2D;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Milestone-2 demo: loads one or more adjacent Arcanum sectors and renders their
    /// terrain + objects (walls, doors, scenery) + roofs, stitched at their true map
    /// positions, with a pan/zoom camera (<see cref="IsoCameraController"/>) to roam.
    /// Sectors come from the game module archive (<c>modules/Arcanum.dat</c>); art and
    /// <c>.mes</c> tables from <c>arcanum2.dat</c>. Both auto-located via <see cref="GameDataLocator"/>.
    /// </summary>
    public sealed partial class ArcanumSectorDemo : MonoBehaviour, IScriptHost, Character.IDialogHost
    {
        [Header("Source archives (auto-located if left at defaults)")]
        public string AssetsArchive = "arcanum2.dat";
        public string ModuleArchive = "modules/Arcanum.dat";

        [Tooltip("Centre sector to load (virtual path inside the module archive).")]
        public string SectorPath = "maps/arcanum1-024-fixed/101602821844.sec";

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
        [Tooltip("Drive a global Light2D through a day/night colour cycle. World sprites + terrain are put " +
                 "on a 2D-lit material so the light tints them.")]
        public bool EnableDayNight = true;
        [Tooltip("Optional: assign a 'Universal Render Pipeline/2D/Sprite-Lit-Default' material. If empty, " +
                 "one is created from that shader at runtime.")]
        public Material LitSpriteMaterial;
        [Tooltip("Multiplier on the original's game clock (8 game seconds a real second: a game hour is 7.5 real " +
                 "minutes). 1 = the original; raise it only to watch a day go by.")]
        public float ClockSpeed = 1f;

        [Tooltip("Spawn point lights from each sector's light list (torches, lamps, braziers).")]
        public bool ShowLights = true;
        [Range(0.5f, 30f)] public float LightRadius = 6f;
        [Range(0f, 5f)] public float LightIntensity = 1.2f;
        [Tooltip("Only lights within this world-radius of the camera stay enabled (perf). Off-screen lights " +
                 "cost nothing while disabled.")]
        public float LightCullRadius = 24f;
        [Tooltip("Animate multi-frame object sprites (lantern/torch flames, fires, fountains, flags).")]
        public bool AnimateScenery = true;
        [Tooltip("Wobble lamp glow intensity with noise. Off by default — reads oddly with our flat lights.")]
        public bool FlickerLights = false;
        [Tooltip("Characters get a blob shadow under their feet + a sun-driven sprite-projection shadow.")]
        public bool EnableShadows = true;
        [Header("New character (chargen — UI is a later step)")]
        [Tooltip("The PC's race: sets the paper-doll body art AND the dialog race gate.")]
        public Character.Race PlayerRace = Character.Race.Human;
        [Tooltip("Female PC if checked (art gender bit 0); male otherwise (bit 1).")]
        public bool PlayerFemale = false;
        [Tooltip("EXPERIMENTAL: point lights cast hard 2D shadows from walls. Costly (a ShadowCaster2D per " +
                 "wall) and 2D shadows don't always read well on isometric art — try it and judge.")]
        public bool CastShadows = false;
        [Range(0f, 1f)] public float ShadowStrength = 0.6f;

        [Tooltip("Brightness multiplier for scenery sprites. Lower it to stop bright glow/effect " +
                 "scenery (e.g. the cyan fungus) from swamping the buildings.")]
        [Range(0f, 1f)] public float SceneryBrightness = 0.6f;

        [Tooltip("Hide projectile scenery (Tesla bolts, fireballs, bullets, thrown weapons) — combat " +
                 "effects that were saved into this sector mid-flight and aren't real scenery.")]
        public bool HideProjectiles = true;

        [Tooltip("Roof screen offset in pixels (engine default -120,-200). Tweak Y to align roof " +
                 "edges with the wall tops; more negative Y lifts roofs, less negative drops them.")]
        public Vector2 RoofScreenOffset = new Vector2(-120f, -200f);

        [Header("View")]
        public Color BackgroundColor = new Color(0.04f, 0.04f, 0.06f, 1f);

        [Tooltip("Log every portal's art id / type / frame / hotspot on load — for diagnosing door rendering.")]
        public bool LogPortals = false;

        [Tooltip("Print every spell, visual effect, race and background at startup for catalog diagnostics.")]
        [SerializeField] private bool LogDataCatalogs;

        [Tooltip("World-units above an object where script FLOAT_LINE/PRINT_LINE text appears.")]
        public float FloatTextHeight = 1.5f;

        [Tooltip("Log each object heartbeat that runs (with distance) + scripted off/kill — for debugging self-gating NPCs.")]
        public bool LogHeartbeats = false;
        public bool LogTileScripts = false; // diagnose tile-script registration + firing (player + followers)

        private const float PixelsPerUnit = 100f;
        private const int SectorTiles = SectorTerrain.Size; // 64
        private const int TerrainSortingOrder = -20000;     // batched terrain draws behind all objects/roofs
        private const int OF_NoBlock = 0x400;               // OBJ_F_FLAGS bit: object doesn't block movement
        private const int OF_Off = 0x2;                     // OBJ_F_FLAGS bit: object is switched off (hidden)
        private const int OF_Invulnerable = 0x400000;       // OBJ_F_FLAGS bit: damage-immune (obj_flags.h:33)
        private const int OIF_NoDisplay = 0x10;             // OBJ_F_ITEM_FLAGS bit: hidden from the inventory UI
        private const int OF_ClickThrough = 0x800;          // OBJ_F_FLAGS bit: cursor ignores it (trees, ground clutter)
        private const int DeadHpDamage = 1000;              // OBJ_F_HP_DAMAGE ≥ this ⇒ placed dead (real max HP never near it; kill sentinel = 32000)
        private const int OSCF_NoAutoAnimate = 0x1;         // OBJ_F_SCENERY_FLAGS bit: frames are STATES, don't loop them
        private const int OSCF_Nocturnal = 0x4;             // OBJ_F_SCENERY_FLAGS bit: on at night, off by day
        private const int ArtFrameShift = 14;               // ART_ID_FRAME_SHIFT (generic art-id frame, 5 bits)

        // Shared rendering state, set up once and reused across every loaded sector.
        private DatVirtualFileSystem _vfs;
        private Material _material;
        private Material _additiveMaterial; // for glows / flames / lamp halos (additive blend)
        private UnityEngine.Rendering.Universal.Light2D _globalLight;
        private TimeOfDay _timeOfDay;
        private LightCuller _lightCuller;
        private NocturnalController _nocturnal;
        private TileArtPathResolver _tileResolver;
        private FacadeArtResolver _facades;   // large buildings stored in the tile layer (TIG type 11)
        private TileMapRenderer _tileMap;     // terrain/tile generation (Arcanum.World)
        private SceneryArtResolver _scenery;
        private ContainerArtResolver _containers;
        private ItemArtResolver _items;
        private WallArtResolver _walls;
        private PortalArtResolver _portals;
        private RoofArtResolver _roofResolver;
        private CritterArtResolver _critters;
        private MonsterArtResolver _monsters;
        private UniqueNpcArtResolver _uniqueNpcs;
        private ProtoLibrary _protos;

        [Tooltip("Pack object/critter sprites into a shared texture atlas. MEASURED to give ~0 draw-call " +
                 "reduction on its own (the scene is depth-interleaved with terrain meshes/shadows/lights, so " +
                 "the 2D renderer can't form contiguous same-atlas runs). Kept off; it's a building block for " +
                 "the depth-buffer mesh approach (documentation_unity/terrain-rendering.md). Leave off unless experimenting.")]
        public bool UseSpriteAtlas = false;
        private MesFile _descriptionMes;  // object names (id < 30000)
        internal string GameDescription(int id) => _gameDescMes?.Get(id);
        private MesFile _gameDescMes;     // module-specific names (id >= 30000), if present
        private Character.LevelTable _levelTable; // XP-per-level + level-up rules (rules/xp_level.mes)

        // Decoded art + the sprites built from it. Art is map-independent, so this cache deliberately
        // OUTLIVES sector unloads and map transitions — it used to be six dictionaries and an atlas field
        // right here, which made a global resource look like world state and left it with no owner to
        // measure or free it. See Scripts/World/ArtCache.cs (namespace Arcanum.Runtime.Art).
        private ArtCache _art;

        /// <summary>The session-wide art cache (decoded <c>.art</c> + built sprites), shared with the UI.</summary>
        public ArtCache Art => _art;

        private Vector3? _playerFocus; // where the player spawned, so the camera opens on them
        private GameObject _player;    // the controllable avatar (camera follow target)
        private WorldObject _playerObject; // the player's inventory holder
        private Character.Party _party;    // the travelling party (local player + recruited followers)
        private WorldSimulation _sim;      // central per-frame/heartbeat driver (effect ticks, fatigue regen)
        private bool _worldReady;
        private Spell _pendingSpell; // an other-target spell awaiting a target click (see CastSpell)
        private WorldObject _pendingSpellItem; // the wand/scroll paying for _pendingSpell (null = the caster pays)
        private QuestDebugPanel _questDebug;  // F2 debug panel to seed/inspect quest state
        private Arcanum.Formats.Quest.QuestLog _questLog;  // gamequestlog.mes descriptions
        [ApanasikDI.Inject(true)] private UI.WindowsManager _windows;  // UGUI window manager for popup windows (inventory, etc.)
        private UI.InterfaceHud _hud;  // main interface HUD; dialog renders into its rotwin area
        [ApanasikDI.Inject(true)] private Character.LocalPlayer _localPlayer;  // controlled PC's character data
        [ApanasikDI.Inject(true)] private SpellVfxPlayer _vfx;                 // pooled spell projectile/impact visuals
        [ApanasikDI.Inject(true)] private Character.GameState _gameState;     // global flags/vars/story state (persisted)
        [ApanasikDI.Inject(true)] private GameEvents _events;                  // semantic gameplay moments (audio et al. subscribe)
        [ApanasikDI.Inject(true)] private Audio.AudioService _audio;           // fed the listener position each frame
        [ApanasikDI.Inject(true)] private Saves.SaveSystem _saves;            // character persistence

        /// <summary>The save system (for tooling: which profile is being played, exporting one).</summary>
        public Saves.SaveSystem SaveProfile => _saves;

        // ── streaming ──
        private SectorHandle _loadingHandle;                                    // the sector currently being filled
        private readonly Dictionary<Vector2Int, SectorHandle> _sectors = new Dictionary<Vector2Int, SectorHandle>();
        private readonly Dictionary<Vector2Int, List<ObjectInstance>> _mobIndex = new Dictionary<Vector2Int, List<ObjectInstance>>();
        private string _mapFolder;
        private int _centerCx, _centerCy;                                       // start sector (render origin)
        private RoofFadeController _roofFade;
        private PlayerController _playerCtrl;
        private IsoCameraController _camController;

        // ── map transitions ── (see documentation_unity/saves.md)
        private MapList _mapList;                                            // map id → folder (rules/MapList.mes), loaded once
        private AreaList _areas;                                            // mes/gamearea.mes — SAT_GET_AREA lookup
        private readonly Dictionary<long, JumpPoint> _jumpPoints = new Dictionary<long, JumpPoint>(); // global packed loc → transition, per map
        private bool _quickSavePending;                                     // a quick save asked for while the party was being put down
        private bool _keepUnconsciousOnJump;
        private JumpPoint? _pendingJump;                                    // a triggered transition, handled by StreamLoop (serialized with streaming)
        private bool _transitioning;                                        // true while a map is being torn down + reloaded
        private Vector2Int _prevPlayerTile;                                 // last tile the player occupied (fire jumps on tile entry)
        private HoverController _hoverCtrl;                                 // repointed at the new WorldState after a transition
        private WalkabilityOverlay _walkOverlay;
        private ScriptVm _scriptVm;                                        // runs object SAP_USE scripts (e.g. door teleporters)
        private ScriptDatabase _scriptDb;                                  // all .scr preloaded + parsed at startup (cached by num)

        // Diagnostics (logged once after loading).
        private int _wallsCount, _sceneryCount, _portalsCount, _crittersCount, _containersCount, _groundItemsCount, _objUnresolved;

        // Ever-increasing Z so each sprite gets a unique depth (breaks sort ties deterministically).
        private float _zCursor;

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

            _vfs = new DatVirtualFileSystem();
            _vfs.MountFile(modulePath); // sectors + mobile objects
            _vfs.MountGameArchives(new[] { AssetsArchive, "arcanum1.dat", "arcanum3.dat", "arcanum4.dat" },
                name => name == AssetsArchive ? _assetsPath : GameDataLocator.Find(name));

            // The module's LOOSE folder overlays its .dat, exactly like the engine (and the community's
            // preferred modding workflow): modules/Arcanum/ carries the streamed music MP3s among others.
            string looseModule = Path.ChangeExtension(modulePath, null);
            if (Directory.Exists(looseModule)) _vfs.MountDirectory(looseModule);

            // Built here, right after the mounts, so it is available to everything that boots later
            // (GameInitializer registers it for injection) — not in SetupResolvers, which runs mid-boot.
            _art = new ArtCache(_vfs, PixelsPerUnit, UseSpriteAtlas);
        }

        private void Start()
        {
            if (GetComponent<Combat.CombatHud>() == null) gameObject.AddComponent<Combat.CombatHud>(); // over-head bars + AP/turn UI
            if (!GetComponent<UI.GameCursor>()) gameObject.AddComponent<UI.GameCursor>().Init(this); // the engine's pointer art
            if (_sim == null) _sim = gameObject.AddComponent<WorldSimulation>(); // central effect-tick / heartbeat driver
            // Phase zero may already have built the spell catalogue before this component starts.
            _sim.Maintenance = Character.Casting.Maintenance;
            // Freeze real-time regen / effect ticks during turn-based combat — game time advances per turn there,
            // so fatigue shouldn't recover (and buffs shouldn't expire) while the player deliberates.
            // A saved NPC may register several frames before the player or another follower.
            // Resume all deadlines together once the initial sector rings and party are ready.
            _sim.IsPaused = () => !_worldReady || IsCreatingCharacter || Combat.TurnBasedActive;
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
            SetupResolvers(_assetsPath);
            CreateDayNight();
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
            _scriptDb = ScriptDatabase.Load(vfs);
#else
            var task = _bootData = System.Threading.Tasks.Task.Run(() =>
            {
                ScriptDatabase scripts = ScriptDatabase.Load(vfs);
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
            WireCombatScriptCallbacks();
            Character.Advancement.AptitudePointsChanged = OnAptitudePointsChanged;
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
                nameof(CaptureTownMapFog), nameof(CaptureTownMapNotes), nameof(CaptureSectorBlocks),
                nameof(CaptureActor), nameof(SaveHotkeys), nameof(FlushWithInventory));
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
            if (AtTitle)
            {
                if (_timeOfDay) _timeOfDay.Paused = true;
                // The fade canvas outlives the ending scene and blocks clicks above the title.
                UI.ScreenFader.Instance.SetClear();
                BootMenuChanged?.Invoke(true);
                UI.MainMenuWindow menu = _windows.OpenWindow<UI.MainMenuWindow>();
                while (AtTitle) yield return null;
                menu.Close();
                BootMenuChanged?.Invoke(false);
            }
            _worldState = new WorldState { PixelsPerUnit = PixelsPerUnit, StatAdjustment = EnvironmentStatAdjustment };
            if (_saves != null) _saves.OnBeforeSave = CaptureWorldToSave; // sync world state into every save
            if (_saves != null) _saves.HoldAutoSave = () => WorldMapTravelActive || IsChangingMap || IsInConversation;
            _worldDeltas.PixelsPerUnit = PixelsPerUnit; // for transform→tile conversion at flush

            // Resume from the save session (map + global tile + clock) when one exists — the analog of the
            // engine loading Save\Current over the module; else parse the inspector's start sector.
            Vector2Int? resumeTile = null;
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
                _worldDeltas.LoadFrom(session);
                RestoreScriptCalls(session);
                if (session.ClockSectors != null)
                    foreach (var pair in session.ClockSectors) _clockSectors[pair.Key] = new HashSet<long>(pair.Value);
                RestoreBlasts(session);
                RestoreHotkeys(session);
                _generators.Load(session.MonsterGenerators);
                RestoreWmapRnd(session);
                RestoreTownMapFog(session);
                RestoreTownMapNotes(session);
                RestoreSectorBlocks(session);
                RestoreMapArrival(session);
                _mapFolder = session.Map;
                _centerCx = session.GlobalX / SectorTiles;
                _centerCy = session.GlobalY / SectorTiles;
                resumeTile = new Vector2Int(session.GlobalX - _centerCx * SectorTiles,
                                            session.GlobalY - _centerCy * SectorTiles);
                Debug.Log($"[Save] Resuming in '{_mapFolder}' at global ({session.GlobalX},{session.GlobalY}).", this);
            }
            else
            {
                // Parse the centre sector: "maps/<map>/<id>.sec" → folder + sector (x, y); it's the render origin.
                _mapEnteredAtMs = 0; // a new game: on this map since the clock began
                _mapFolder = SectorPath.Substring(0, SectorPath.LastIndexOf('/'));
                string idText = Path.GetFileNameWithoutExtension(SectorPath);
                if (!long.TryParse(idText, out long centerId))
                {
                    Debug.LogError($"{nameof(ArcanumSectorDemo)}: sector path '{SectorPath}' has no numeric sector id.", this);
                    yield break;
                }
                _centerCx = (int)(centerId & 0x3FFFFFF);
                _centerCy = (int)((centerId >> 26) & 0x3FFFFFF);
            }
            // Delta positions are stored in GLOBAL tiles; the store needs this session's render origin.
            _worldDeltas.RenderOrigin = new Vector2Int(_centerCx * SectorTiles, _centerCy * SectorTiles);

            if (_saves == null || _saves.IsNewGame)
            {
                IsCreatingCharacter = true;
                if (_timeOfDay) _timeOfDay.Paused = true;
                CreatePlayerData();
                BootMenuChanged?.Invoke(true);
                yield return RunCharacterCreation();
                if (_returningToTitle) yield break;
                BootMenuChanged?.Invoke(false);
            }

            yield return BuildMobileIndex();

            // Per-map init (clears the jump/tile/sector-script dicts + loads map.jmp) MUST run before the
            // initial sectors register their tile scripts — LoadJumpPoints's Clear() used to run after the
            // ring load and wiped every boot-registered tile script (the shrine trigger among them).
            LoadJumpPoints();

            // Stream the initial window in, nearest ring first; spawn the player once the centre is up.
            for (int ring = 0; ring <= SectorRadius; ring++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring) continue; // this ring only
                        yield return LoadSectorAsync(dx, dy);
                    }

                if (ring == 0)
                {
                    if (!_sectors.ContainsKey(Vector2Int.zero))
                    {
                        if (session != null)
                        {
                            // The saved session points at a missing sector (e.g. a travel destination that
                            // never existed). Drop the session — the CHARACTER survives — and boot the
                            // default start instead of a dead, empty world.
                            Debug.LogWarning($"{nameof(ArcanumSectorDemo)}: resume sector missing in '{_mapFolder}' " +
                                             "— dropping the session and falling back to the default start.", this);
                            _saves.Data.World.Map = null;
                            _saves.RequestSave();
                            yield return InitWorldSystem(progress);
                            yield break;
                        }
                        Debug.LogError($"{nameof(ArcanumSectorDemo)}: start sector '{SectorPath}' failed to load.", this);
                        yield break;
                    }
                    SpawnPlayer();
                    RecruitLoadedFollowers(); // ring-0 followers streamed in before _party existed (see method)
                    if (resumeTile != null) WarpPlayer(resumeTile.Value);      // resume where the save left off
                    if (session != null && _timeOfDay != null)
                    {
                        if (session.CalendarDays >= 0) _timeOfDay.Calendar.Set(session.CalendarDays, session.CalendarMs);
                        else if (session.Hour >= 0f) _timeOfDay.Hour = session.Hour; // legacy hour-only session
                    }
                    else if (_timeOfDay != null) _timeOfDay.Hour = ModuleStartHour; // a new game: gameinit.c:113
                    CreateRoofFade();
                    RebuildRoofFade();
                    var (mn, mx) = WorldBounds();
                    FrameCamera(mn, mx);
                }
                progress((ring + 1f) / (SectorRadius + 1f));
            }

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
                    ApplyPermanentSpellState(_playerObject);
                });
            }
            RestoreLoadedWorldItems();
            RebindFollowerControllers();
            if (session?.CombatTurn != null && Combat.Mode == CombatMode.TurnBased && LocalCritter != null)
            {
                Character.Critter current = session.CombatTurn == "PLAYER" ? LocalCritter : _worldState.ByOid(session.CombatTurn)?.EnsureCritter();
                if (current != null)
                {
                    CombatEngaged = true;
                    _playerObject.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
                    Combat.RestorePlayerMode(LocalCritter, current, session.CombatAp, session.CombatTurnSequence);
                }
            }
            Debug.Log($"{nameof(ArcanumSectorDemo)}: streamed {_sectors.Count} sector(s) (radius {SectorRadius}). " +
                      $"Objects placed — {_wallsCount} walls, {_sceneryCount} scenery, {_portalsCount} portals, " +
                      $"{_crittersCount} critters; {_objUnresolved} unresolved. " +
                      $"{_worldState.BlockedCount} blocked tiles, {_worldState.Objects.Count} world objects, " +
                      $"{_lightsCount} lights.", this);
            if (_tileMap.BlendMisses > 0)
                Debug.Log($"[Tiles] {_tileMap.BlendMisses} blend tile(s) had no existing variant → base fallback " +
                          $"(would need intermediate-terrain routing). Samples: {string.Join(", ", _tileMap.BlendMissSamples)}", this);

            _worldReady = true;
            RestoreClockSectors();
            StartCoroutine(StreamLoop()); // keep the window loaded around the player as it moves
            _sim?.Every(AiSweepSeconds, TickStandpoints); // forced pass before FIRST_HEARTBEAT
            _sim?.Every(AiSweepSeconds, TickObjectHeartbeats); // object/AI heartbeats, on the central sim driver
            _sim?.Every(AiSweepSeconds, TickKosPerception); // NPCs spot the player and decide kill-on-sight (ai_check_kos), each on its AI tick
            _sim?.Every(AiSweepSeconds, PumpScriptTimeEvents); // delayed CALL_SCRIPT_IN/_AT on the game clock (timeevent_ping fires them the frame they fall due)
            _sim?.Every(0.25f, PumpRandomEncounters); // TIMEEVENT_TYPE_RANDOM_ENCOUNTER on the game clock (wmap_rnd.c)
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
            if (_saves != null) _saves.LoadingWorld = false;
            if (_saves != null && _saves.IsNewGame)
            {
                _saves.Data.Player.Portrait = PlayerPortrait;
                _saves.Data.Player.PlayerName = PlayerName;
                _saves.AcceptCharacter();
            }
            progress(1f);
        }

        // Shutdown, NOT a map change: the art cache is global on purpose. Disposing it destroys every
        // texture it built and clears ArtTextureFactory.ActiveAtlas — a static that otherwise kept live
        // atlas pages alive across editor Play→Stop→Play.
        private void OnDestroy()
        {
            if (_menuHoldsTime) Time.timeScale = 1f; // a load or a quit from the menu takes the world away under it
            ClearForecast();
            ClearMagickRuntime();
            ClearCombatScriptCallbacks();
            ClearWorldResolvers();
            if (Character.Advancement.AptitudePointsChanged == OnAptitudePointsChanged)
                Character.Advancement.AptitudePointsChanged = null;
            foreach (SectorHandle handle in _sectors.Values) handle.Terrain?.Dispose();
            _tileMap?.Dispose();
            _art?.Dispose();
            _art = null;
            DatVirtualFileSystem mounted = _vfs;
            if (_bootData != null && !_bootData.IsCompleted)
                _bootData.ContinueWith(_ => mounted.Dispose(), System.Threading.Tasks.TaskScheduler.Default);
            else mounted?.Dispose();
        }

        // Fires a map transition when the player steps onto a jump-point tile. Detection only — the actual
        // teardown/reload runs in StreamLoop (TransitionTo), so it never races an in-flight sector load.
        // Upload any sprite-atlas pages written this frame (cheap when nothing changed), before rendering.
        private void LateUpdate() => _art?.ApplyDirty();

        // The main menu stops the game: mainmenu_ui_start raises the time events' pause counter
        // (mainmenu_ui.c:1561, retail 0x5411A9) and timeevent_ping then advances neither the game clock
        // nor the animation clock (sub_45B300, timeevent.c:827-840) — the hour, every timed event and
        // every animation stand still until the menu closes (0x54157D). No other window does this: the
        // clock runs on under a dialog, the inventory, the sheet, the logbook, the maps and barter.
        private readonly HashSet<Combat.NpcCombatant> _activeBrains = new HashSet<Combat.NpcCombatant>();

        internal void TrackCombatant(Combat.NpcCombatant brain, bool active)
        {
            if (active) _activeBrains.Add(brain);
            else _activeBrains.Remove(brain);
        }

        private bool _menuHoldsTime;

        private void HoldTimeUnderTheMainMenu()
        {
            bool held = _playerObject && _windows != null && _windows.IsWindowOpen<UI.MainMenuWindow>();
            if (held) Time.timeScale = 0f; // every frame: whatever else restores the scale must not lift it
            else if (_menuHoldsTime) Time.timeScale = 1f;
            _menuHoldsTime = held;
        }

        /// <summary>Whether the main menu is holding the game still (probes).</summary>
        public bool IsTimeHeldByMenu => _menuHoldsTime;

        private void Update()
        {
            if (AtTitle || IsCreatingCharacter) return;
            UpdateSpellVisibility();
            TickSceneryFire(Time.deltaTime);
            if (_playerObject && _worldState != null) _worldState.TrackPlayerSector(_playerObject, PlayerTile);
            if (_playerBackground != null && _playerBackground.Index >= 66 && _playerBackground.Index <= 68 && _playerObject)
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

            // Combat-music state: fighting = any enabled non-panicked combat brain near the player.
            if (Time.time >= _nextCombatMusicCheck)
            {
                _nextCombatMusicCheck = Time.time + 1f;
                bool fighting = false;
                foreach (Combat.NpcCombatant brain in _activeBrains)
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
            if (_worldReady && !_transitioning && _loadingHandle == null && _worldDeltas != null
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

            Controls.InputMap input = Controls.InputMap.Instance;
            if (input.DownGlobal(Controls.GameAction.SceneryDiagnostics)) DumpSceneryDiagnostics();
            if (input.DownGlobal(Controls.GameAction.QuickSave)) QuickSave();
            if (_quickSavePending && !IsChangingMap)
            {
                _quickSavePending = false;
                QuickSave();
            }
            if (input.DownGlobal(Controls.GameAction.QuickLoad)) QuickLoad();

            RefreshViewLock();
            TickRest();
            TickTownMapFog();
            if (_transitioning || _pendingJump.HasValue || _playerCtrl == null) return;
            bool anyTileTriggers = _jumpPoints.Count > 0 || _tileScriptNum.Count > 0 || _sectorScriptNum.Count > 0;
            if (!anyTileTriggers) return;

            FireArrivalTileScript(); // deferred arrival-tile script (boot spawns the PC after sectors register)

            // Party followers can trigger tile scripts independently of the PC (engine fires them for ANY
            // critter) — this is how a follower-gated scene (e.g. Virgil reacting at the crash site) runs.
            if (_tileScriptNum.Count > 0) CheckFollowerTileScripts();

            Vector2Int t = _playerCtrl.Tile;
            if (t == _prevPlayerTile) return;
            _prevPlayerTile = t;
            long loc = PackGlobalLoc(t);

            // Tile scripts fire on the tile the PC steps onto (a scripted teleport queues _pendingJump).
            if (LogTileScripts && _tileScriptNum.Count > 0)
                Debug.Log($"[TileScript] player → tile {t} loc={loc:X}, registered={_tileScriptNum.ContainsKey(loc)} (of {_tileScriptNum.Count} tiles).", this);
            if (_tileScriptNum.Count > 0) { RunTileScript(loc, _playerObject); if (_pendingJump.HasValue) return; }
            // A jump point on that tile takes precedence over a sector-enter this same step.
            if (_jumpPoints.Count > 0 && _jumpPoints.TryGetValue(loc, out JumpPoint jp)) { _pendingJump = jp; return; }
            // Sector script fires when the PC crosses into a new sector.
            if (_sectorScriptNum.Count > 0) PumpSectorScript();
        }

        private readonly Dictionary<WorldObject, Vector2Int> _followerTiles = new Dictionary<WorldObject, Vector2Int>();

        // Party movement includes catch-up warps. Other NPCs report completed steps through ActorTraversal.
        private void CheckFollowerTileScripts()
        {
            if (_party == null) return;
            var members = _party.Members;
            for (int i = 0; i < members.Count; i++)
            {
                WorldObject body = members[i]?.Body;
                if (!body || body == _playerObject) continue;
                if (!_followerTiles.TryGetValue(body, out Vector2Int prev)) { _followerTiles[body] = body.Tile; continue; }
                if (prev == body.Tile) continue;
                _followerTiles[body] = body.Tile;
                long floc = PackGlobalLoc(body.Tile);
                if (LogTileScripts)
                    Debug.Log($"[TileScript] follower '{body.DisplayName}' (name {body.NameIndex}) → tile {body.Tile} loc={floc:X}, registered={_tileScriptNum.ContainsKey(floc)}.", this);
                RunTileScript(floc, body);
                if (_pendingJump.HasValue) return; // a follower-triggered teleport
            }
        }

        // F9 — log a before/after snapshot of the per-GameObject scenery/wall/door/roof layers (counts + build
        // cost + draw stats), so the load they put on the system can be compared (e.g. against a RenderSprite path).
        private void DumpSceneryDiagnostics()
        {
            var roots = new List<Transform>(_sectors.Count);
            foreach (SectorHandle h in _sectors.Values)
                if (h.Root != null) roots.Add(h.Root.transform);

            string perType = $"{_wallsCount} walls, {_sceneryCount} scenery, {_portalsCount} portals, " +
                             $"{_crittersCount} critters, {_containersCount} containers, {_groundItemsCount} items; " +
                             $"{_objUnresolved} unresolved";
            Debug.Log(SceneryDiagnostics.Snapshot(roots, perType));
            // The art cache is session-wide and never evicts, so its size is the thing to watch over a long
            // play-through — it belongs in the same snapshot as the scenery counts.
            if (_art != null) Debug.Log($"{_art.Stats()}; {_terrainTiles.Count} terrain grid(s), " +
                                        $"{(_sim != null ? _sim.Active.Count : 0)} ticked critter(s)");
        }

        // Render-space tile → the engine's packed global location (x = low 32 bits, y = high 32 bits),
        // the key space jump points are stored in. Render tile is relative to the centre sector's origin.
        private long PackGlobalLoc(Vector2Int renderTile)
        {
            long gx = (long)_centerCx * SectorTiles + renderTile.x;
            long gy = (long)_centerCy * SectorTiles + renderTile.y;
            return (gx & 0xFFFFFFFFL) | (gy << 32);
        }

        // ── sector & tile scripts (engine sector_object_list.c + tile_script.c) ──
        // A sector carries one script that runs when the PC enters it (SAP_USE, triggerer = PC); a sector can
        // also carry per-tile scripts that fire when a critter steps onto the tile. Both keep persistent local
        // flags/counters (so a story beat runs once). Keyed by absolute sector id / packed global tile loc, so
        // they survive streaming; cleared on a map change (like jump points).
        private readonly Dictionary<long, int> _sectorScriptNum = new Dictionary<long, int>();
        private readonly Dictionary<long, WorldObject.ScriptSlotState> _sectorScriptSlots = new Dictionary<long, WorldObject.ScriptSlotState>();
        private readonly Dictionary<long, int> _tileScriptNum = new Dictionary<long, int>();
        private readonly Dictionary<long, WorldObject.ScriptSlotState> _tileScriptSlots = new Dictionary<long, WorldObject.ScriptSlotState>();
        private long _currentPlayerSector = long.MinValue; // the sector the PC currently occupies
        private bool _sectorScriptRan;                     // its sector script already ran this occupancy

        // A zero script number overrides an authored slot. The file coordinates are global within a map.
        private readonly Dictionary<(string map, bool tile, long key), Saves.LocationScriptRecord> _locationScripts
            = new Dictionary<(string, bool, long), Saves.LocationScriptRecord>();

        private void RegisterLocationScript(bool tile, long key, int number, uint flags, uint counters)
        {
            var numbers = tile ? _tileScriptNum : _sectorScriptNum;
            var slots = tile ? _tileScriptSlots : _sectorScriptSlots;
            if (slots.ContainsKey(key)) return;
            if (_locationScripts.TryGetValue((_mapFolder, tile, key), out var record))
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
            var slots = tile ? _tileScriptSlots : _sectorScriptSlots;
            WorldObject.ScriptSlotState slot = slots[key];
            uint flags = slot.Flags, counters = slot.Counters;
            string map = _mapFolder;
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
            if (_mapFolder != map) return;
            var numbers = tile ? _tileScriptNum : _sectorScriptNum;
            if (number > 0) numbers[key] = number;
            else
            {
                numbers.Remove(key);
                (tile ? _tileScriptSlots : _sectorScriptSlots).Remove(key);
            }
        }

        // Parse a loaded sector's sector-script + tile-scripts and register them (called from LoadSectorAsync).
        private void RegisterSectorScripts(SectorReader.PreparedSector data, long sectorId, int dx, int dy)
        {
            using var sample = ScriptsMarker.Auto();
            SectorReader.SectorSections s = data.Sections;

            _loadingHandle.LightScheme = s.LightScheme;
            _loadingHandle.AptitudeAdjustment = s.AptitudeAdjustment;
            if (s.SectorScriptNum > 0)
                RegisterLocationScript(false, sectorId, s.SectorScriptNum, s.SectorScriptFlags, s.SectorScriptCounters);

            try
            {
                int registered = 0; long sampleLoc = 0; int sampleScr = 0; long sgx = 0, sgy = 0;
                foreach (SectorReader.TileScriptEntry ts in data.TileScripts)
                {
                    long gx = (long)(_centerCx + dx) * SectorTiles + ts.TileX;
                    long gy = (long)(_centerCy + dy) * SectorTiles + ts.TileY;
                    long loc = (gx & 0xFFFFFFFFL) | (gy << 32);           // same space as PackGlobalLoc
                    RegisterLocationScript(true, loc, ts.ScriptNum, ts.Flags, ts.Counters);
                    registered++;
                    if (sampleLoc == 0) { sampleLoc = loc; sampleScr = ts.ScriptNum; sgx = gx; sgy = gy; }
                }
                if (LogTileScripts && registered > 0)
                    Debug.Log($"[TileScript] sector ({_centerCx + dx},{_centerCy + dy}) registered {registered} tile(s); e.g. scr {sampleScr} @ global ({sgx},{sgy}) loc={sampleLoc:X}.", this);
            }
            catch (System.Exception ex) { Debug.LogWarning($"tile-script read failed: {ex.Message}", this); }

            _scriptRegisteredSectors.Add(new Vector2Int(_centerCx + dx, _centerCy + dy));
            PumpSectorScript(); // the just-loaded sector may be the one the PC is standing in
            FireArrivalTileScript();
        }

        // Fires the tile script under the PC's ARRIVAL tile once its sector's script list registers
        // (engine sub_444270 → tile_script_exec runs on teleport arrival too; jump points stay
        // suppressed — our transitions land ON the reciprocal jump tile, which would insta-bounce).
        // Called from the registration hook AND the per-frame pump, so it works whichever of
        // spawn/registration happens first (boot loads sectors before the player exists).
        private bool _arrivalTileScriptPending;
        private readonly HashSet<Vector2Int> _scriptRegisteredSectors = new HashSet<Vector2Int>();

        private void FireArrivalTileScript()
        {
            if (!_arrivalTileScriptPending || _playerCtrl == null || _playerObject == null) return;
            Vector2Int t = _playerCtrl.Tile;
            long loc = PackGlobalLoc(t);
            var sector = new Vector2Int((int)((loc & 0xFFFFFFFFL) >> 6), (int)((loc >> 32) >> 6));
            // Resolve only once the PC's OWN sector registered — its tiles are either known now or never.
            if (!_scriptRegisteredSectors.Contains(sector)) return;
            _arrivalTileScriptPending = false;
            if (_tileScriptNum.ContainsKey(loc))
            {
                if (LogTileScripts) Debug.Log($"[TileScript] arrival tile {t} fires (deferred to registration).", this);
                RunTileScript(loc, _playerObject);
            }
        }

        // Absolute sector id for a render tile (matches the .sec nid packing at LoadSectorAsync).
        private long SectorIdOf(Vector2Int renderTile)
        {
            long sx = _centerCx + (renderTile.x >= 0 ? renderTile.x / SectorTiles : (renderTile.x - SectorTiles + 1) / SectorTiles);
            long sy = _centerCy + (renderTile.y >= 0 ? renderTile.y / SectorTiles : (renderTile.y - SectorTiles + 1) / SectorTiles);
            return (sx & 0x3FFFFFFL) | (sy << 26);
        }

        // Run the current sector's script once per entry — the engine fires it on the PC entering a sector
        // (SAP_USE, triggerer = PC). Handles late registration: fires as soon as the sector the PC stands in
        // has its script loaded. Re-entering a sector re-arms it (once-only is the script's own local flag).
        private void PumpSectorScript()
        {
            if (_playerCtrl == null || _playerObject == null) return;
            long sectorId = SectorIdOf(_playerCtrl.Tile);
            if (sectorId != _currentPlayerSector) { _currentPlayerSector = sectorId; _sectorScriptRan = false; }
            if (_sectorScriptRan || !_sectorScriptNum.TryGetValue(sectorId, out int num) || num <= 0) return;

            _sectorScriptRan = true;
            ScriptFile file = _scriptDb?.Get(num);
            if (file == null) return;
            Debug.Log($"[SectorScript] enter sector → run script {num}.", this);
            RunLocationScript(false, sectorId, num, file, _playerObject);
        }

        // Run the tile script at a stepped-on tile (SAP_USE, triggerer = the stepper). Engine object.c:5250.
        private void RunTileScript(long loc, WorldObject triggerer)
        {
            if (!_tileScriptNum.TryGetValue(loc, out int num) || num <= 0) return;
            ScriptFile file = _scriptDb?.Get(num);
            if (file == null) return;
            if (LogTileScripts)
                Debug.Log($"[TileScript] FIRE script {num} — triggerer '{(triggerer ? triggerer.DisplayName : "?")}' (name {(triggerer ? triggerer.NameIndex : 0)}).", this);
            RunLocationScript(true, loc, num, file, triggerer);
        }

        internal bool RunNpcStepScript(WorldObject actor, Vector2Int tile)
        {
            if (actor.Type != ObjectType.Npc || actor.IsFollower || _tileScriptNum.Count == 0
                || _transitioning || _pendingJump.HasValue) return false;
            RunTileScript(PackGlobalLoc(tile), actor);
            return _pendingJump.HasValue || _pendingNpcTeleport.Actor == actor;
        }

        // Loads the current map's jump points (map.jmp) into a loc-keyed lookup. Most maps have none.
        private void LoadJumpPoints()
        {
            _jumpPoints.Clear();
            _sectorScriptNum.Clear(); _sectorScriptSlots.Clear();   // per-map; re-registered as sectors stream
            _tileScriptNum.Clear(); _tileScriptSlots.Clear();
            _scriptRegisteredSectors.Clear();                       // per-map, global sector coords
            _followerTiles.Clear();
            _pendingNpcTeleport = default;
            _currentPlayerSector = long.MinValue; _sectorScriptRan = false;
            string path = _mapFolder + "/map.jmp";
            if (!_vfs.Exists(path)) return;
            try
            {
                foreach (JumpPoint jp in JumpPointReader.Read(_vfs.ReadAllBytes(path)))
                    _jumpPoints[jp.SrcLoc] = jp;
            }
            catch (System.Exception ex) { Debug.LogWarning($"jump-point read failed '{path}': {ex.Message}", this); return; }
            if (_jumpPoints.Count > 0)
                Debug.Log($"{nameof(ArcanumSectorDemo)}: {_jumpPoints.Count} jump point(s) in {_mapFolder}.", this);
        }

        // Spawns the global Light2D and the TimeOfDay clock that cycles it through dawn→day→dusk→night.
        // No-op unless day/night is enabled and a lit material was resolved (else the world is unlit and a
        // global light would just darken nothing meaningfully).
        private void CreateDayNight()
        {
            if (!EnableDayNight || _material == null) return;

            // URP allows only one global light per blend style — reuse the scene's if it already has one.
            UnityEngine.Rendering.Universal.Light2D global = null;
            foreach (var l in FindObjectsByType<UnityEngine.Rendering.Universal.Light2D>(FindObjectsSortMode.None))
                if (l.lightType == UnityEngine.Rendering.Universal.Light2D.LightType.Global) { global = l; break; }

            if (global == null)
            {
                var lightGo = new GameObject("GlobalLight2D");
                lightGo.transform.SetParent(transform, false);
                global = lightGo.AddComponent<UnityEngine.Rendering.Universal.Light2D>();
                global.lightType = UnityEngine.Rendering.Universal.Light2D.LightType.Global;
            }
            _globalLight = global;

            _timeOfDay = gameObject.AddComponent<TimeOfDay>();
            _timeOfDay.Paused = !_worldReady;
            _timeOfDay.ClockSpeed = ClockSpeed;
            _timeOfDay.Bind(_globalLight);

            _lightCuller = gameObject.AddComponent<LightCuller>();
            _lightCuller.CullRadius = LightCullRadius;

            _nocturnal = gameObject.AddComponent<NocturnalController>();
            _nocturnal.Init(_timeOfDay);
        }

        // Spawns a point Light2D per entry in the sector's light list (torches/lamps/braziers). Only useful
        // with the lit pipeline (a global light + lit material); skipped otherwise.
        private void RenderLights(SectorReader.PreparedSector data, int offX, int offY, Transform root)
        {
            using var sample = LightsMarker.Auto();
            var lights = data.Lights;
            _loadingHandle.Lights = lights;
            _lightFrame = -1;
            _loadingHandle.LightStartTime = Time.time;
            if (!ShowLights || !_material || lights.Count == 0) return;

            Transform parent = NewChild("Lights", root);
            foreach (SectorReader.SectorLight light in lights)
            {
                int gx = offX + light.TileX, gy = offY + light.TileY;
                Vector3 pos = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                    + IsoProjection.ScreenOffset(light.OffsetX, light.OffsetY, PixelsPerUnit);
                Color c = (light.R | light.G | light.B) == 0 ? new Color(1f, 0.82f, 0.55f) : (Color)new Color32(light.R, light.G, light.B, 255);
                SpawnPointLight(parent, $"Light_{gx}_{gy}", pos, c);
            }
            _lightsCount += lights.Count;
        }

        // Creates one point light at a world position, registered with the culler. Used for both the
        // sector light list and object-attached lights (lamps/torches).
        private Light2D SpawnPointLight(Transform parent, string name, Vector3 pos, Color color)
        {
            pos.z = 0f;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;

            var l2d = go.AddComponent<Light2D>();
            l2d.lightType = Light2D.LightType.Point;
            l2d.color = color;
            l2d.intensity = LightIntensity;
            l2d.pointLightOuterRadius = LightRadius;
            l2d.pointLightInnerRadius = LightRadius * 0.25f;
            if (CastShadows) { l2d.shadowsEnabled = true; l2d.shadowIntensity = ShadowStrength; }
            _lightCuller?.Add(l2d);
            return l2d;
        }

        // Spawns a light for an object that emits one (lamps, torches, braziers — OBJ_F_LIGHT_AID, on the
        // instance or inherited from its prototype). Most objects have no light, so this returns fast.
        // Also animates the lamp's own sprite (flame frames) and flickers the glow.
        private void TrySpawnObjectLight(ObjectInstance obj, int gx, int gy, Transform parent, SpriteRenderer objSprite, string objArtPath)
        {
            if (!ShowLights || _material == null) return;

            ObjectProtoInfo proto = _protos.Get(obj.PrototypeNumber);
            uint aid = obj.LightAid ?? proto?.LightAid ?? 0u;
            // Only a real light-type art id (TypeLight = 9) is a light. Most objects store TIG_ART_ID_INVALID
            // (0xFFFFFFFF) here meaning "no light" — those must NOT spawn a light (that was the over-spawn).
            if (ArtId.Type(aid) != ArtId.TypeLight) return;

            int col = obj.LightColor ?? proto?.LightColor ?? 0;
            Color c = col != 0
                ? new Color32((byte)((col >> 16) & 0xFF), (byte)((col >> 8) & 0xFF), (byte)(col & 0xFF), 255)
                : new Color(1f, 0.82f, 0.55f); // warm flame default
            Vector3 pos = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                + IsoProjection.ScreenOffset(obj.OffsetX, obj.OffsetY, PixelsPerUnit);
            Light2D light = SpawnPointLight(parent, $"ObjLight_{gx}_{gy}", pos, c);
            _lightsCount++;

            if (FlickerLights)
                light.gameObject.AddComponent<LightFlicker>().Init(light, (gx * 7 + gy * 13) % 100 * 0.137f);

            // Scenery already passed through the animation check at placement, including nocturnal lamps.
            if (obj.Type != ObjectType.Scenery && obj.Type != ObjectType.Container) TryAnimateSprite(objSprite, objArtPath, gx, gy, 0);
        }

        // Glow/flame/halo art that should be drawn additively (Arcanum blits these additively — rendered
        // with normal alpha their dark pixels show as a black halo).
        private static bool IsAdditiveArt(string path)
        {
            string n = path;
            return n.Contains("glow") || n.Contains("lowlight") || n.Contains("lampeffect")
                || n.Contains("magelight") || n.Contains("lightframes") || n.Contains("_light")
                || n.Contains("flicker") || n.Contains("halo");
        }

        // Plays a multi-frame object sprite (lantern/torch flames, fires, fountains, flags). Single-frame
        // art is left static. Each instance starts on a different frame so a row of lamps isn't in lockstep.
        private void TryAnimateSprite(SpriteRenderer sr, string artPath, int gx, int gy, uint sceneryFlags)
        {
            // object.c:sub_43F710 leaves state frames and explicit animation goals alone.
            if ((sceneryFlags & OSCF_NoAutoAnimate) != 0) return;
            if (!AnimateScenery || !sr || artPath == null || _art == null || !_art.CanAnimate(artPath)) return;
            if (sr.GetComponent<SpriteFrameAnimator>()) return;

            (Sprite[] frames, float fps) = GetCritterAnimation(artPath, 0);
            if (frames != null && frames.Length > 1)
                sr.gameObject.AddComponent<SpriteFrameAnimator>()
                    .Init(frames, fps > 0f ? fps : 8f, (gx * 7 + gy * 13) % frames.Length);
        }

        private int _lightsCount;

        internal void BindWorldResolvers()
        {
            WorldObject.AuthoredEffectFactory = BuildAuthoredEffect;
            Character.ReputationRules.IsMindControlledBy = IsMindControlledBy;
        }

        internal void ClearWorldResolvers()
        {
            if (WorldObject.AuthoredEffectFactory == BuildAuthoredEffect) WorldObject.AuthoredEffectFactory = null;
            if (Character.ReputationRules.IsMindControlledBy == IsMindControlledBy) Character.ReputationRules.IsMindControlledBy = null;
        }

        private bool IsMindControlledBy(WorldObject npc, WorldObject pc) => MindControllerOf(npc) == pc;

        // The effects an NPC is made with (WorldObject.LayAuthoredEffects), by number and cause.
        private Character.Effect BuildAuthoredEffect(int number, int cause)
        {
            Character.Effect effect = Character.RaceStatsResolver.BuildEffect(_effectMes, number,
                number == Encumbrance.EffectId ? "Encumbrance" : $"Effect {number}", (Character.EffectCause)cause, 0f);
            if (effect != null) effect.Id = number;
            return effect;
        }

        private void SetupResolvers(string assetsPath)
        {
            // The shared sprite atlas (object/critter sprites pack into common pages and batch, sorting
            // unchanged) belongs to the ArtCache built in Awake — nothing to set up here any more.

            // Use the SpriteRenderer's built-in default material (leave _material null) rather than
            // a runtime-created one. A material made at runtime via Shader.Find can render wrong on a
            // cold editor Play until a recompile rebuilds its shader; the built-in default is always ready.
            _material = null;

            // Day/night needs the world on a 2D-lit material so the global Light2D tints it. Prefer an
            // assigned material; else build one from the URP 2D lit sprite shader. Falls back to unlit.
            if (EnableDayNight)
            {
                if (LitSpriteMaterial != null) _material = LitSpriteMaterial;
                else
                {
                    Shader lit = Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default");
                    if (lit != null) _material = new Material(lit);
                    else Debug.LogWarning("[DayNight] Sprite-Lit-Default shader not found; day/night tint disabled (assign LitSpriteMaterial).", this);
                }
            }

            // Additive material for glow/flame/halo art (so dark halo pixels add nothing instead of showing black).
            Shader add = Shader.Find("Arcanum/SpriteAdditive");
            if (add != null) _additiveMaterial = new Material(add);

            // Capture that default sprite material (warm shader) so batched-terrain meshes can copy it.
            var probe = new GameObject("~spriteMatProbe") { hideFlags = HideFlags.HideAndDontSave };
            _spriteDefaultMaterial = probe.AddComponent<SpriteRenderer>().sharedMaterial;
            Destroy(probe);

            _tileResolver = TileArtPathResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/tile/tilename.mes")));
            if (_vfs.Exists("art/facade/facadename.mes"))
                _facades = FacadeArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/facade/facadename.mes")));
            _tileMap = new TileMapRenderer(_vfs, _tileResolver, _facades, PixelsPerUnit);
            _scenery = SceneryArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/scenery/scenery.mes")));
            _containers = ContainerArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/container/container.mes")));
            _items = new ItemArtResolver(
                MesReader.Read(_vfs.ReadAllBytes("art/item/item_ground.mes")),
                MesReader.Read(_vfs.ReadAllBytes("art/item/item_inven.mes")),
                MesReader.Read(_vfs.ReadAllBytes("art/item/item_paper.mes")),
                MesReader.Read(_vfs.ReadAllBytes("art/item/item_schematic.mes")));
            _walls = WallArtResolver.FromMes(
                MesReader.Read(_vfs.ReadAllBytes("art/wall/wallname.mes")),
                MesReader.Read(_vfs.ReadAllBytes("art/wall/structure.mes")));
            _portals = PortalArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/portal/portal.mes")));
            _roofResolver = RoofArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/roof/roofname.mes")));
            _critters = CritterArtResolver.Create();
            _monsters = MonsterArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/monster/monster.mes")));
            _uniqueNpcs = UniqueNpcArtResolver.FromMes(MesReader.Read(_vfs.ReadAllBytes("art/unique_npc/unique_npc.mes")));
            // The engine's missing-art table (name.c name_missing_art_init): which animation/weapon pairs ship
            // per body, so e.g. an armed critter's walk resolves to the sheathed walk set.
            MissingArtTable missingArt = MissingArtTable.Probe(_vfs.Exists, _critters, _monsters, _uniqueNpcs);
            _critters.MissingArt = missingArt;
            _monsters.MissingArt = missingArt;
            _uniqueNpcs.MissingArt = missingArt;
            _protos = new ProtoLibrary(Path.Combine(Path.GetDirectoryName(assetsPath), "data", "proto"));
            if (_vfs.Exists("mes/description.mes")) _descriptionMes = MesReader.Read(_vfs.ReadAllBytes("mes/description.mes"));
            if (_vfs.Exists("mes/gamedesc.mes")) _gameDescMes = MesReader.Read(_vfs.ReadAllBytes("mes/gamedesc.mes"));
            // quest.c: the XP table is the engine's own (quest_init); the quest metadata is the module's and
            // optional, and the logbook texts are read only when the metadata is there (quest_mod_load).
            MesFile questMeta = LoadMesIfExists("rules/gamequest.mes");
            _questLog = Arcanum.Formats.Quest.QuestLog.FromMes(
                questMeta != null ? LoadMesIfExists("mes/gamequestlog.mes") : null,
                LoadMesIfExists("rules/xp_quest.mes"),
                questMeta,
                questMeta != null ? LoadMesIfExists("mes/gamequestlogdumb.mes") : null);
            if (_vfs.Exists("rules/xp_level.mes"))
                _levelTable = new Character.LevelTable(MesReader.Read(_vfs.ReadAllBytes("rules/xp_level.mes")));
            // Map index for resolving a jump point's dst_map id → map folder (shared across all maps).
            if (_vfs.Exists("rules/MapList.mes"))
                _mapList = MapList.Read(_vfs.ReadAllBytes("rules/MapList.mes"));
            // Worldmap areas (gamearea.mes) — SAT_GET_AREA / area-based NPC scripts (Virgil's arrival lines).
            if (_vfs.Exists("mes/gamearea.mes"))
                _areas = AreaList.FromMes(MesReader.Read(_vfs.ReadAllBytes("mes/gamearea.mes")));

            _effectMes = LoadMesIfExists("rules/effect.mes"); // shared: race effects + spell EFFECT components
            BindWorldResolvers();
            // Generated-dialog tables (PC-to-male/female-NPC canned lines) for the e:/y:/n:… response tokens.
            _gdMale = LoadMesIfExists("mes/gd_pc2m.mes");
            _gdFemale = LoadMesIfExists("mes/gd_pc2f.mes");
            // NPC-side generated tables (NPC gender × PC gender) — barter chatter ranges (documentation_unity/barter.md).
            _gdNpcM2M = LoadMesIfExists("mes/gd_npc_m2m.mes");
            _gdNpcM2F = LoadMesIfExists("mes/gd_npc_m2f.mes");
            _gdNpcF2M = LoadMesIfExists("mes/gd_npc_f2m.mes");
            _gdNpcF2F = LoadMesIfExists("mes/gd_npc_f2f.mes");
            // AI tuning rows (flee/KOS/alignment thresholds per OBJ_F_NPC_AI_DATA packet) for ai_check_kos.
            MesFile aiParamsMes = LoadMesIfExists("rules/ai_params.mes");
            if (aiParamsMes != null) _aiParams = AiParamsTable.Read(aiParamsMes);
            // Reputations: member-factions + per-origin/faction reaction effects, and their logbook names.
            MesFile repMes = LoadMesIfExists("rules/gamerep.mes");
            if (repMes != null) Character.ReputationRules.Table = ReputationTable.Read(repMes);
            Character.ReputationRules.Names = LoadMesIfExists("mes/gamereplog.mes");
            // Blessings/curses (bless.c/curse.c): logbook lines + the effect.mes number each one applies.
            _blessTable = BlessCurseTable.Read(LoadMesIfExists("mes/gamebless.mes"));
            _curseTable = BlessCurseTable.Read(LoadMesIfExists("mes/gamecurse.mes"));
            _techMes = LoadMesIfExists("mes/tech.mes"); // schematic receipt lines 88/89 (+ discipline names)
            // World-map random encounters (wmap_rnd.c): charts + tables from rules/wmap_rnd.mes.
            // A malformed file disables the system, exactly like the engine's mod_load.
            try
            {
                MesFile wmapRndMes = LoadMesIfExists("rules/wmap_rnd.mes");
                if (wmapRndMes != null) _wmapRnd.Data = WmapRndData.FromMes(wmapRndMes);
            }
            catch (Formats.DatFormatException e)
            {
                Debug.LogWarning($"[WmapRnd] rules/wmap_rnd.mes is malformed — encounters disabled: {e.Message}", this);
            }
            ScriptVm.Log = s => Debug.LogWarning(s); // the VM assembly is engine-free; route its warnings here
            WireSpellEyeCandy(); // resolve real eye-candy .art for the starter spells (procedural fallback if absent)
            WireSpellRules();    // build the real spell catalog (+ eye-candy, EFFECT buffs) and swap it live
            WireRaceStats();     // parse each race's stat modifiers from effect.mes
            WireBackgrounds();   // parse chargen backgrounds from backgrnd.mes + gameback.mes
        }

        // Parses the per-race stat modifiers from rules/effect.mes (the EFFECT_RACE_SPECIFIC effects) and logs
        // them so the values can be checked against the manual. Applied to the PC via ApplyRaceEffect.
        private void WireRaceStats()
        {
            if (_effectMes == null) { Debug.Log("[RaceStats] rules/effect.mes not found — races have no stat modifiers."); return; }
            _raceStats = new Character.RaceStatsResolver(_effectMes);
            if (!LogDataCatalogs) return;
            foreach (Character.Race r in System.Enum.GetValues(typeof(Character.Race)))
            {
                int[] d = _raceStats.Deltas(r);
                int[] rs = _raceStats.ResistDeltas(r);
                int[] bsk = _raceStats.BasicSkillDeltas(r);
                int[] tsk = _raceStats.TechSkillDeltas(r);
                string skills = "";
                for (int i = 0; i < bsk.Length; i++) if (bsk[i] != 0) skills += $" {(Character.BasicSkill)i}{bsk[i]:+0;-0}";
                for (int i = 0; i < tsk.Length; i++) if (tsk[i] != 0) skills += $" {(Character.TechSkill)i}{tsk[i]:+0;-0}";
                Debug.Log($"[RaceStats] {r}: ST{d[0]:+0;-0;0} DX{d[1]:+0;-0;0} CN{d[2]:+0;-0;0} BE{d[3]:+0;-0;0} " +
                          $"IN{d[4]:+0;-0;0} PE{d[5]:+0;-0;0} WP{d[6]:+0;-0;0} CH{d[7]:+0;-0;0} | " +
                          $"resist N{rs[0]:+0;-0;0} F{rs[1]:+0;-0;0} E{rs[2]:+0;-0;0} P{rs[3]:+0;-0;0} M{rs[4]:+0;-0;0}" +
                          $" | apt{_raceStats.Aptitude(r):+0;-0;0} | skills{(skills.Length > 0 ? skills : " none")}");
            }
        }

        // Apply a race's stat modifiers to a critter as a permanent Race-cause effect, replacing any prior one.
        private void ApplyRaceEffect(Character.Critter c, Character.Race race)
        {
            if (c == null || _raceStats == null) return;
            // Who the character is, at creation and at every load — not an effect gained in play.
            using Character.CritterEffects.RebuildScope making = c.Effects.Rebuilding();
            c.Effects.RemoveBySource(GenderEffectSource);
            if (PlayerFemale)
            {
                Character.Effect gender = Character.RaceStatsResolver.BuildEffect(
                    _effectMes, 330, "Female", Character.EffectCause.Gender, 0f);
                if (gender != null)
                {
                    gender.Source = GenderEffectSource;
                    c.Effects.Add(gender);
                }
            }
            c.Effects.RemoveBySource(RaceEffectSource);
            c.Effects.Add(new Character.Effect
            {
                Name = $"Race: {race}",
                Cause = Character.EffectCause.Race,
                Duration = 0f,
                Source = RaceEffectSource,
                StatDeltas = _raceStats.Deltas(race),
                MagickPointsDelta = _raceStats.MagickPoints(race),
                TechPointsDelta = _raceStats.TechPoints(race),
                AptitudeDelta = _raceStats.Aptitude(race),
                ResistDeltas = _raceStats.ResistDeltas(race),
                BasicSkillDeltas = _raceStats.BasicSkillDeltas(race),
                TechSkillDeltas = _raceStats.TechSkillDeltas(race),
                Modifiers = _raceStats.For(race).Modifiers.ToArray(),
            });
        }

        // Parse chargen backgrounds (backgrnd.mes blocks + gameback.mes text) and log them for verification.
        private void WireBackgrounds()
        {
            MesFile bg = LoadMesIfExists("rules/backgrnd.mes");
            MesFile desc = LoadMesIfExists("mes/gameback.mes");
            if (bg == null) { Debug.Log("[Backgrounds] rules/backgrnd.mes not found — no backgrounds."); return; }
            _backgrounds = new Character.BackgroundLibrary(bg, desc);
            if (!LogDataCatalogs) return;
            Debug.Log($"[Backgrounds] parsed {_backgrounds.All.Count} backgrounds:");
            foreach (Character.BackgroundLibrary.Background b in _backgrounds.All)
                Debug.Log($"[Backgrounds]   #{b.Index} '{b.Name}' effect={b.EffectNum} gold={b.Gold} cond='{b.Conditions}'");
        }

        /// <summary>Apply a chosen background to the PC: its effect.mes modifiers (as an `EffectCause.Background`
        /// effect). Inventory and gold are generated on shop entry.</summary>
        public void SetPlayerBackground(Character.BackgroundLibrary.Background bg)
        {
            Character.Critter pc = LocalCritter;
            if (pc == null) return;
            using Character.CritterEffects.RebuildScope making = pc.Effects.Rebuilding(); // as the race: creation and load
            pc.Effects.RemoveBySource(BackgroundEffectSource);            // drop the previous background's effect
            _playerBackground = bg;
            if (bg == null) { pc.RecomputeDerived(); return; }
            if (_effectMes != null && bg.EffectNum > 0)
            {
                Character.Effect e = Character.RaceStatsResolver.BuildEffect(
                    _effectMes, bg.EffectNum, $"Background: {bg.Name}", Character.EffectCause.Background, 0f);
                if (e != null) { e.Source = BackgroundEffectSource; pc.Effects.Add(e); }
            }
            pc.RecomputeDerived();
        }

        // The entire catalog is used at runtime. Only the diagnostic dump is optional.
        private void WireSpellRules()
        {
            _antiTeleport = new Formats.World.AntiTeleportRules(LoadMesIfExists("rules/antiteleport.mes"));
            MesFile spellNames = LoadMesIfExists("mes/spell.mes");
            MesFile spellList = LoadMesIfExists("rules/spelllist.mes");
            MesFile magictech = LoadMesIfExists("rules/magictech.mes");
            if (LogDataCatalogs)
                Debug.Log($"[SpellRules] data: spell.mes={spellNames != null}, spelllist.mes={spellList != null}, magictech.mes={magictech != null}");
            if (spellNames == null || spellList == null)
            {
                Debug.Log("[SpellRules] spell-rules data missing — keeping the hand-authored spells.");
                return;
            }

            var resolver = new SpellRulesResolver(spellNames, spellList, magictech);
            System.Collections.Generic.List<Spell> catalog = resolver.BuildCatalog();

            // Resolve real eye-candy for every spell — all 6 fx slots, with overlay layer/loop/speed flags
            // (engine animfx chain). Slots whose art isn't in this install go null → procedural fallback.
            MesFile spellEc = LoadMesIfExists("rules/spelleyecandy.mes");
            MesFile ecNames = LoadMesIfExists("art/eye_candy/eye_candy.mes");
            if (spellEc != null && ecNames != null)
            {
                var eye = new SpellEyeCandyResolver(spellNames, spellEc, ecNames);
                foreach (Spell s in catalog)
                {
                    eye.ResolveInto(s);
                }
            }

            // EFFECT components (buffs/curses): Casting resolves the spell's effect.mes number into a fresh
            // Effect per application (Count× per cast). Maintained buffs get duration 0 — removed when the
            // maintenance ends; duration spells use the engine formula (see Casting.EffectDuration).
            Character.Casting.EffectResolver = (spell, duration) =>
            {
                if (_effectMes == null || spell.EffectNum < 0) return null;
                Character.Effect e = Character.RaceStatsResolver.BuildEffect(_effectMes, spell.EffectNum,
                    spell.Name, Character.EffectCause.Spell, duration);
                if (e != null) e.Id = spell.EffectNum; // rebuildable id — the save records live effects by it
                return e;
            };

            // Maintained spells (53 of the 80): the upkeep tracker, ticked by the sim so it pauses with game time.
            if (Character.Casting.Maintenance == null) Character.Casting.Maintenance = new Character.SpellMaintenance();
            if (_sim != null) _sim.Maintenance = Character.Casting.Maintenance;

            _spellCatalog = catalog;
            _learnableSpellCatalog = catalog.FindAll(spell => spell.Id >= 0 && spell.Id < 80);
            WireMagickRuntime();
            if (!LogDataCatalogs) return;
            int effectSpells = 0, summonSpells = 0, maintainedSpells = 0;
            foreach (Spell s in catalog)
            {
                if (s.EffectNum >= 0) effectSpells++;
                if (s.SummonProto >= 0) summonSpells++;
                if (s.IsMaintained) maintainedSpells++;
            }
            Debug.Log($"[SpellRules] catalog LIVE: {catalog.Count} spells — {maintainedSpells} maintained, " +
                      $"{effectSpells} EFFECT, {summonSpells} summon.");
            foreach (Spell s in catalog)
            {
                string dmg = "-";
                if (s.DamageMin != null)
                {
                    var parts = new System.Collections.Generic.List<string>(s.DamageMin.Length);
                    for (int i = 0; i < s.DamageMin.Length; i++) parts.Add($"{s.DamageMin[i]}-{s.DamageMax[i]}");
                    dmg = string.Join("/", parts);
                }
                string upkeep = s.IsMaintained ? $" maint={s.MaintainCost}@{s.MaintainPeriod}s" : "";
                Debug.Log($"[SpellRules]   #{s.Id} {s.College} L{s.Level} '{s.Name}' cost={s.FatigueCost} range={s.Range} " +
                          $"heal={s.HealMin}-{s.HealMax} dmg=[{dmg}] tgt={s.Target}{upkeep}");
            }
        }

        // The eye-candy path if it resolved AND exists in the install, else null (→ animated procedural fallback).
        private string ExistingArt(string path) => path != null && _vfs.Exists(path) ? path : null;

        // Loads the spell eye-candy data (spelllist + SpellEyeCandy + eye_candy names) and sets each starter
        // spell's projectile/impact .art from it (engine animfx chain — see SpellEyeCandyResolver). Anything
        // that doesn't resolve stays null → the animated procedural visual. Logs each result for verification.
        private void WireSpellEyeCandy()
        {
            MesFile spellNames = LoadMesIfExists("mes/spell.mes");
            MesFile spellEc = LoadMesIfExists("rules/spelleyecandy.mes");
            MesFile ecNames = LoadMesIfExists("art/eye_candy/eye_candy.mes");
            if (LogDataCatalogs)
                Debug.Log($"[SpellEyeCandy] data: spell.mes={spellNames != null}, SpellEyeCandy={spellEc != null}, eye_candy={ecNames != null}");
            if (spellEc == null || ecNames == null)
            {
                Debug.Log("[SpellEyeCandy] eye-candy data missing — spells use procedural visuals.");
                return;
            }

            var resolver = new SpellEyeCandyResolver(spellNames, spellEc, ecNames);
            if (LogDataCatalogs)
            {
                Debug.Log($"[SpellEyeCandy] mapped {resolver.NameCount} spell names.");
                if (spellNames != null)
                {
                    for (int n = 0; n < 80; n++)
                    {
                        string name = spellNames.Get(n);
                        if (!string.IsNullOrEmpty(name)) Debug.Log($"[SpellEyeCandy]   {n}: '{name}'");
                    }
                }
            }

            foreach (Spell s in Character.SpellLibrary.Starter)
            {
                resolver.ResolveInto(s);
                for (int t = 0; t < SpellFxType.Count; t++)
                {
                    if (s.Fx[t] == null) continue;
                    bool ok = ExistingArt(s.Fx[t].ArtPath) != null;
                    if (LogDataCatalogs)
                        Debug.Log($"[SpellEyeCandy] '{s.Name}' (#{s.Id}) fx{t} -> {s.Fx[t].ArtPath} " +
                                  (ok ? "[OK]" : "[missing → procedural]"));
                    if (!ok) s.Fx[t] = null;
                }
            }
        }

        private MesFile LoadMesIfExists(string path) =>
            _vfs.Exists(path) ? MesReader.Read(_vfs.ReadAllBytes(path)) : null;

        private static readonly ProfilerMarker SavePlayerMarker = new ProfilerMarker("Arcanum.Sector.SavePlayer");
        private static readonly ProfilerMarker SaveItemsMarker = new ProfilerMarker("Arcanum.Sector.SaveItems");
        private static readonly ProfilerMarker SaveFlushMarker = new ProfilerMarker("Arcanum.Sector.SaveFlush");
        private static readonly ProfilerMarker HeartbeatsMarker = new ProfilerMarker("Arcanum.Sector.Heartbeats");
        private static readonly ProfilerMarker PerceptionMarker = new ProfilerMarker("Arcanum.Sector.Perception");
        private static readonly ProfilerMarker StandpointsMarker = new ProfilerMarker("Arcanum.Sector.Standpoints");
        private static readonly ProfilerMarker ItemSweepMarker = new ProfilerMarker("Arcanum.Sector.ItemSweep");
        private static readonly ProfilerMarker ReadMarker = new ProfilerMarker("Arcanum.Sector.Read");
        private static readonly ProfilerMarker ScriptsMarker = new ProfilerMarker("Arcanum.Sector.Scripts");
        private static readonly ProfilerMarker TerrainMarker = new ProfilerMarker("Arcanum.Sector.Terrain");
        private static readonly ProfilerMarker ObjectsMarker = new ProfilerMarker("Arcanum.Sector.Objects");
        private static readonly ProfilerMarker RoofsMarker = new ProfilerMarker("Arcanum.Sector.Roofs");
        private static readonly ProfilerMarker LightsMarker = new ProfilerMarker("Arcanum.Sector.Lights");
        private static readonly ProfilerMarker MobilesMarker = new ProfilerMarker("Arcanum.Sector.Mobiles");
        private static readonly ProfilerMarker RoofFadeMarker = new ProfilerMarker("Arcanum.Sector.RoofFade");
        private static readonly ProfilerMarker UnloadMarker = new ProfilerMarker("Arcanum.Sector.Unload");
        private static readonly ProfilerMarker ParseObjectsMarker = new ProfilerMarker("Arcanum.Sector.ParseObjects");
        private static readonly ProfilerMarker BlockingMarker = new ProfilerMarker("Arcanum.Sector.Blocking");
        private static readonly ProfilerMarker RestoreItemsMarker = new ProfilerMarker("Arcanum.Sector.RestoreItems");

        private readonly HashSet<Vector2Int> _failedSectors = new HashSet<Vector2Int>();

        private static SectorReader.PreparedSector PrepareSector(byte[] bytes)
        {
            using var parse = ParseObjectsMarker.Auto();
            return new SectorReader.PreparedSector(bytes);
        }

        // Streams one sector in across several frames (terrain → objects → roofs → mobiles, yielding
        // between phases). Everything is registered into the sector's handle so UnloadSector reverses it
        // exactly. The sector only counts as walkable once fully loaded (MarkSectorLoaded at the end).
        private IEnumerator LoadSectorAsync(int dx, int dy, bool forEvent = false)
        {
            var sec = new Vector2Int(dx, dy);
            if (_sectors.ContainsKey(sec)) yield break;

            long nid = (long)(_centerCx + dx) | ((long)(_centerCy + dy) << 26);
            if (!TrySectorSource(_mapFolder, nid, out string path)) yield break;

            SectorReader.PreparedSector data = path == null ? FillTerrain() : null;
            ObjectLayer layer = null;
            int tileIndex = 0;
            if (_forecasts.TryGetValue(sec, out Forecast forecast))
            {
                _forecasts.Remove(sec);
                if (path != null && forecast.Path == path && forecast.Version == _vfs.MountVersion && _vfs.ResidentReader(path) != null)
                {
                    while (!forecast.Work.IsCompleted) yield return null;
                    data = forecast.Work.Result;
                    if (data != null)
                    {
                        ForecastHits++;
                        tileIndex = forecast.TileIndex;
                        if (ShowObjects) layer = forecast.Layer;
                    }
                }
                if (layer == null) DiscardLayer(forecast.Layer);
            }

            if (data == null)
            {
                byte[] bytes;
                try
                {
                    using (ReadMarker.Auto()) bytes = _vfs.ReadAllBytes(path);
                }
                catch (IOException ex)
                {
                    _failedSectors.Add(sec);
                    Debug.LogWarning($"Cannot read {path}: {ex.Message}", this);
                    yield break;
                }
#if UNITY_WEBGL && !UNITY_EDITOR
                try { data = PrepareSector(bytes); }
                catch (System.Exception ex)
                {
                    _failedSectors.Add(sec);
                    Debug.LogWarning($"Cannot prepare {path}: {ex.Message}", this);
                    yield break;
                }
#else
                var request = System.Threading.Tasks.Task.Run(() => PrepareSector(bytes));
                while (!request.IsCompleted) yield return null;
                if (request.IsFaulted)
                {
                    _failedSectors.Add(sec);
                    Debug.LogWarning($"Cannot prepare {path}: {request.Exception.GetBaseException().Message}", this);
                    yield break;
                }
                data = request.Result;
#endif
            }
            if (data.ObjectError != null) Debug.LogWarning($"objects read failed: {data.ObjectError}", this);
            if (IsSectorStreaming && !_transitioning)
            {
                while (tileIndex < SectorTerrain.TileCount)
                {
                    tileIndex = WarmTiles(data, tileIndex);
                    yield return null;
                }
            }

            // Cancellation is safe only up to the first world mutation. Once reserved,
            // finish publication and let normal sector retirement reverse it.
            if (IsSectorStreaming && !_transitioning && (_pendingJump.HasValue
                || (!forEvent && !WithinWindow(sec, WorldState.SectorOf(PlayerTile.x, PlayerTile.y), SectorRadius))))
            {
                DiscardLayer(layer);
                yield break;
            }

            var handle = new SectorHandle { Sector = sec, Root = new GameObject($"Sector_{dx}_{dy}") };
            handle.Root.transform.SetParent(transform, false);
            _sectors[sec] = handle;          // reserve so a re-request doesn't double-load
            _loadingHandle = handle;
            Transform root = handle.Root.transform;
            int offX = dx * SectorTiles, offY = dy * SectorTiles;

            RegisterSectorScripts(data, nid, dx, dy); // sector-enter + per-tile scripts (engine sector.c)
            if (BatchTerrain && IsSectorStreaming && !_transitioning)
            {
                // Terrain counts starts. TerrainStep covers subsequent work on the same handle.
                _terrainTiles[sec] = data.Terrain.TileArtIds;
                TileMapRenderer.TerrainResources build;
                bool pending;
                using (TerrainMarker.Auto())
                {
                    long deadline = SliceDeadline();
                    build = _tileMap.BeginTerrain(data.Terrain, offX, offY, root, _material ?? _spriteDefaultMaterial, TerrainSortingOrder);
                    handle.Terrain = build;
                    pending = build.Advance(deadline);
                }
                while (pending)
                {
                    yield return null;
                    using (TerrainStepMarker.Auto()) pending = build.Advance(SliceDeadline());
                }
            }
            else RenderTerrain(data.Terrain, offX, offY, root);
            yield return null;
            if (ShowObjects)
            {
                layer ??= CreateLayer(data, sec, root, IsSectorStreaming && !_transitioning);
                if (layer.Ready) StagedLayers++;
                layer.Parent.SetParent(root, false);
                while (AdvanceObjects(layer.Build)) yield return null;
                yield return null;
            }
            if (ShowRoofs) { RenderRoofs(data.Roofs, offX, offY, root); yield return null; }
            long lightDeadline = IsSectorStreaming && !_transitioning ? SliceDeadline() : long.MaxValue;
            RenderLights(data, offX, offY, root);
            if (System.Diagnostics.Stopwatch.GetTimestamp() >= lightDeadline) yield return null;

            using (BlockingMarker.Auto())
            {
                AddBlocking(data, offX, offY);
                // The opening (gap) tile a door sits on is passable through the wall (above), so a CLOSED door
                // must block it; an OPEN door leaves it clear. Windows (type bit 10) sit on window panes, which
                // the wall already blocks — they don't toggle blocking (you don't walk through a window).
                foreach (WorldObject o in handle.Objects)
                    if (o.Type == ObjectType.Portal && ((o.ArtId >> 10) & 1) == 0)
                        RefreshSpellObjectBlocking(o.Tile, handle);
            }
            yield return null;

            if (ShowObjects)
            {
                IEnumerator mobiles = RenderSectorMobiles(NewChild("Mobiles", root), dx, dy);
                while (AdvanceMobiles(mobiles)) yield return null;
                yield return null;
            }

            _loadingHandle = null;
            RestoreSectorProps(handle);
            RestoreSectorActors(handle);
            if (_clockSectors.TryGetValue(_mapFolder, out var clockSectors)) clockSectors.Remove(nid);
            _worldState.MarkSectorLoaded(sec);  // now walkable + pathable
            using (RestoreItemsMarker.Auto()) RestoreLoadedWorldItems();
            RebuildRoofFade();
        }

        // Reverses a LoadSectorAsync: deregister its objects, release its blocked tiles, destroy its subtree.
        // Object changes are flushed into the delta store first (the engine flushes sector .difs on unload) —
        // their GameObjects die here, but their state survives for the save and the next visit.
        private void UnloadSector(Vector2Int sec)
        {
            using var sample = UnloadMarker.Auto();
            if (!_sectors.TryGetValue(sec, out SectorHandle handle)) return;
            if (!_transitioning) TransferDepartedNpcs(handle);
            using var removals = new WorldState.RemovalBatch(_worldState);
            foreach (WorldObject o in handle.Objects)
                if (o)
                {
                    if (TravelsWithParty(o))
                    {
                        FlushWithInventory(o);
                        continue;
                    }
                    if (!_transitioning && (IsActiveSpellObject(o) || o.ActiveCombatant || IsInCombat(o) || IsTemporaryEncounter(o) || KeepForEvent(o)))
                    {
                        o.transform.SetParent(transform, true);
                        _pinnedSpellObjects.Add(o);
                    }
                    else
                    {
                        FlushWithInventory(o);
                        _worldDeltas.Release(o);
                        DeregisterInventoryItems(o);
                        _worldState.Deregister(o);
                    }
                }
            foreach (Vector2Int t in handle.Blocked)
            {
                _worldState.Unblock(t);
                _worldState.UnblockTerrain(t);
            }
            _worldState.MarkSectorUnloaded(sec);
            _sectors.Remove(sec);
            _lightFrame = -1;
            _terrainTiles.Remove(sec); // its 16 KB footstep-surface grid goes with it
            if (handle.Root)
            {
                if (_nocturnal) _nocturnal.ReleaseSector(handle.Root.transform);
                Destroy(handle.Root);
            }

            handle.Terrain?.Dispose();
            RebuildRoofFade();
        }

        // Capture full item records before their holder/sector disappears, alongside authored object deltas.
        private void FlushWithInventory(WorldObject holder)
        {
            if (!holder) return;
            if (holder.Type == ObjectType.Npc && !holder.IsFollower && !string.IsNullOrEmpty(holder.Oid)
                && NeedsActorRecord(holder))
                _worldActors[holder.Oid] = CaptureWorldActor(holder);
            else
            {
                _worldDeltas.Flush(holder);
                if (_worldProps.Count > 0 && !string.IsNullOrEmpty(holder.Oid) && _worldProps.TryGetValue(holder.Oid, out var prop))
                {
                    Vector2Int tile = GlobalTileOf(holder);
                    prop.X = tile.x;
                    prop.Y = tile.y;
                }
            }
            if (IsItem(holder.Type)) CaptureItemLocation(holder, FindSpellObject(holder.ParentOid));
            if (holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
                if (item)
                {
                    item.ParentOid = holder.Oid;
                    FlushWithInventory(item);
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
                using var capture = SavePlayerMarker.Auto();
                Saves.PlayerSaveMapper.Capture(pc, _saves.Data.Player, _gameState);
                _saves.Data.Player.Background = _playerBackground != null ? _playerBackground.Index : -1;
                CaptureMagickState(_saves.Data.Player, pc);
            }

            // The world section is only valid while the world actually EXISTS. A save fired mid-load
            // (autosave before the spawn) or during teardown (editor Stop destroys the player before a
            // second shutdown flush) must keep the previous snapshot instead of writing an empty one.
            if (_playerObject == null || _playerCtrl == null || _worldState == null) return;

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
            if (_worldState != null)
            {
                using var sample = SaveFlushMarker.Auto();
                IReadOnlyList<WorldObject> objs = _worldState.Objects;
                for (int i = 0; i < objs.Count; i++)
                    FlushWithInventory(objs[i]);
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
            using (SaveItemsMarker.Auto()) _worldItems.WriteTo(w);

            // The session: where we are and when (player tile in global coords, like jump-point dst_loc).
            if (_playerCtrl != null)
            {
                Vector2Int t = _playerCtrl.Tile;
                w.Map = _mapFolder;
                w.GlobalX = _centerCx * SectorTiles + t.x;
                w.GlobalY = _centerCy * SectorTiles + t.y;
                w.Hour = _timeOfDay != null ? _timeOfDay.Hour : -1f;
                w.CalendarDays = _timeOfDay != null ? _timeOfDay.Calendar.Days : -1;
                w.CalendarMs = _timeOfDay != null ? _timeOfDay.Calendar.MsOfDay : 0.0;
            }

            RememberClockSectors();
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

            w.Hotkeys = SaveHotkeys();

            // Laid charges waiting to go off (the engine's saveable TIMEEVENT_TYPE_TRAPS nodes).
            w.Blasts = null;
            if (_blasts.Count > 0)
            {
                w.Blasts = new List<Saves.BlastRecord>();
                foreach (PendingBlast b in _blasts)
                    w.Blasts.Add(new Saves.BlastRecord { FireAtMs = b.FireAtMs, Spell = b.Spell, Map = b.Map, X = b.GlobalX, Y = b.GlobalY, ObjectOid = b.ObjectOid });
            }

            // Random-encounter state: the deadline + per-entry fire counts (the engine's wmap_rnd_save).
            CaptureTownMapFog(w);
            CaptureTownMapNotes(w);
            CaptureSectorBlocks(w);
            w.WmapNextFireMs = _wmapRnd.NextFireMs;
            w.MapEnteredAtMs = MapArrivalForSave();
            w.WmapTriggers = null;
            if (_wmapRnd.TriggerCounts.Count > 0)
            {
                w.WmapTriggers = new List<Saves.WmapTriggerRecord>();
                foreach (KeyValuePair<int, int> t in _wmapRnd.TriggerCounts)
                    w.WmapTriggers.Add(new Saves.WmapTriggerRecord { Num = t.Key, Count = t.Value });
            }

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
            if (_saves == null || _saves.IsNewGame || IsInConversation || IsChangingMap) return false;
            int? latest = _saves.LastSlot();
            return latest.HasValue && LoadSlot(latest.Value);
        }

        public bool AtTitle => _saves?.AtTitle == true;
        private bool _returningToTitle;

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

        private MesFile _saveMessages;

        /// <summary>Save now (the quick-save key / the main menu's Save Game): the world syncs via OnBeforeSave first.
        /// False when there's nothing to save yet (no live player).</summary>
        public bool QuickSave()
        {
            // No game is saved in the middle of a conversation: the engine's dialog takes the quick-save
            // key (retail 0x54B5D0) and its menu there has no Save Game — a conversation is never on disk.
            if (_saves == null || _saves.IsNewGame || !_playerCtrl || IsInConversation) return false;
            if (IsOthersTurn)
            {
                ShowHudWarning(MesLine(ref _saveMessages, "mes/mainmenu.mes", 5065));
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
            _saves.RequestSave(); // OnBeforeSave syncs the world first
            UI.FloatingText.Spawn(_player.transform.position + Vector3.up * FloatTextHeight,
                "Game saved", new Color(0.7f, 1f, 0.7f));
            return true;
        }

        /// <summary>Whether a sector can be loaded at a GLOBAL tile of a map — it has a file of its own, or
        /// its terrain grid supplies a template or a generated sector. False outside the map.</summary>
        public bool MapTileExists(int mapId, Vector2Int globalTile)
        {
            string name = _mapList?.GetName(mapId);
            if (string.IsNullOrEmpty(name) || _vfs == null || globalTile.x < 0 || globalTile.y < 0) return false;
            long nid = (long)(globalTile.x / SectorTiles) | ((long)(globalTile.y / SectorTiles) << 26);
            return TrySectorSource(("maps/" + name).ToLowerInvariant(), nid, out _);
        }

        /// <summary>The player's tile in GLOBAL (engine) coordinates — render tile + this session's origin.</summary>
        public Vector2Int PlayerGlobalTile => PlayerTile + (_worldDeltas != null ? _worldDeltas.RenderOrigin : Vector2Int.zero);

        /// <summary>Walk the plotted local-map route (the map's travel button) — leg-by-leg pathing.</summary>
        public void PlayerWalkRoute(System.Collections.Generic.IEnumerable<Vector2Int> waypoints)
            => _playerCtrl?.SetRoute(waypoints);

        /// <summary>A prototype's parsed info (the crafting UI reads component disciplines/complexity).</summary>
        public ObjectProtoInfo ProtoInfo(int protoNum) => _protos?.Get(protoNum);

        /// <summary>A prototype's display name via description.mes/gamedesc.mes; null when unnamed.</summary>
        public string ProtoDisplayName(int protoNum)
        {
            int? desc = _protos?.Get(protoNum)?.Description;
            if (!desc.HasValue) return null;
            return (desc.Value < 30000 ? _descriptionMes : _gameDescMes)?.Get(desc.Value);
        }

        /// <summary>Executes a craft (schematic_ui.c <c>schematic_ui_process</c>): finds one unworn match
        /// per component slot among the alternatives, consumes both (ammo stacks decrement, everything else
        /// is destroyed), and creates <c>Qty</c> products — the matched alternative index picks the product
        /// variant. Deterministic: no roll, no XP. False when a component is missing.</summary>
        public bool CraftSchematic(SchematicInfo s) => CraftSchematic(s, _playerObject);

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
            ShowHudMessage(SchematicMessage(schematic, known));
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

        /// <summary><see cref="IScriptHost"/>: <c>SAT_SET_WRITTEN_START</c> — retarget a written object's
        /// text (no-op for non-written objects, like the engine).</summary>
        public void SetWrittenStart(object obj, int start)
        {
            if (obj is WorldObject wo && wo.Type == ObjectType.Written) wo.WrittenStartLine = start;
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

        /// <summary><see cref="IScriptHost"/>: a script grants the PC a reputation (<c>SAT_ADD_REPUTATION</c>).
        /// Only the local PC carries reputations here (engine reputation_add is PC-only too).</summary>
        public void AddReputation(object obj, int reputation)
        {
            if (_localPlayer != null && _localPlayer.Character is Character.PlayerCharacter pc)
                pc.Story.AddReputation(reputation);
        }

        /// <summary><see cref="IScriptHost"/>: a script strips a reputation (<c>SAT_REMOVE_REPUTATION</c>).</summary>
        public void RemoveReputation(object obj, int reputation)
        {
            if (_localPlayer != null && _localPlayer.Character is Character.PlayerCharacter pc)
                pc.Story.RemoveReputation(reputation);
        }

        // ── blessings & curses (engine bless.c / curse.c) ────────────────────────────────────────────────
        // PC-only like the engine (bless_add bails on non-PCs). Adding records the id + game time (for the
        // logbook's chronological merge), applies the entry's effect.mes modifiers as a permanent
        // Bless/Curse-cause effect, and floats the activation message (the entry's own, else the generic
        // key-1000 line). Removing drops the mark and ONE matching effect (engine effect_remove_one_typed).

        /// <summary>The parsed gamebless.mes (the logbook renders entry text from it).</summary>
        public BlessCurseTable BlessTable => _blessTable;

        /// <summary>The parsed gamecurse.mes.</summary>
        public BlessCurseTable CurseTable => _curseTable;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ADD_BLESSING</c> → bless_add.</summary>
        public void AddBlessing(object obj, int bless) => AddBlessCurse(bless, true);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_REMOVE_BLESSING</c> → bless_remove.</summary>
        public void RemoveBlessing(object obj, int bless) => RemoveBlessCurse(bless, true);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ADD_CURSE</c> → curse_add.</summary>
        public void AddCurse(object obj, int curse) => AddBlessCurse(curse, false);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_REMOVE_CURSE</c> → curse_remove.</summary>
        public void RemoveCurse(object obj, int curse) => RemoveBlessCurse(curse, false);

        private void AddBlessCurse(int id, bool bless)
        {
            if (_localPlayer == null || !(_localPlayer.Character is Character.PlayerCharacter pc)) return;
            long now = _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;
            bool added = bless ? pc.Story.AddBlessing(id, now) : pc.Story.AddCurse(id, now);
            if (!added) return; // duplicate — engine bless_has guard

            BlessCurseTable table = bless ? _blessTable : _curseTable;
            BlessCurseEntry entry = table?.Get(id);
            ApplyBlessCurseEffect(pc, entry, bless);

            // bless_add / curse_add (bless.c:173-181, curse.c:172-180): the message window says so, with
            // the mark's picture and sound; the description of the mark is the text under the header.
            ShowHudMessage(BlessCurseMessage(table, entry, bless));
        }

        private void RemoveBlessCurse(int id, bool bless)
        {
            if (_localPlayer == null || !(_localPlayer.Character is Character.PlayerCharacter pc)) return;
            bool removed = bless ? pc.Story.RemoveBlessing(id) : pc.Story.RemoveCurse(id);
            if (!removed) return;

            BlessCurseEntry entry = (bless ? _blessTable : _curseTable)?.Get(id);
            if (entry == null || entry.EffectNum <= 0) return;
            pc.Effects.RemoveFirstById(entry.EffectNum);
        }

        /// <summary>Applies a blessing/curse entry's effect.mes modifiers to the PC — shared by receipt and
        /// by the load path (effects aren't saved, so held marks re-apply theirs after the save loads).</summary>
        private void ApplyBlessCurseEffect(Character.PlayerCharacter pc, BlessCurseEntry entry, bool bless)
        {
            if (pc == null || entry == null || entry.EffectNum <= 0) return;
            Character.Effect e = Character.RaceStatsResolver.BuildEffect(_effectMes, entry.EffectNum,
                bless ? $"Blessing {entry.Id}" : $"Curse {entry.Id}",
                bless ? Character.EffectCause.Bless : Character.EffectCause.Curse, 0f);
            if (e == null) return;
            e.Id = entry.EffectNum;
            e.Source = entry;
            pc.Effects.Add(e);
        }

        // World-space AABB of the currently loaded tile region (for the camera clamp/zoom fit).
        private (Vector3 min, Vector3 max) WorldBounds()
        {
            if (!_worldState.HasBounds) return (Vector3.zero, Vector3.zero);
            Vector3[] corners =
            {
                IsoProjection.TileToWorld(_worldState.MinX, _worldState.MinY, PixelsPerUnit),
                IsoProjection.TileToWorld(_worldState.MaxX, _worldState.MinY, PixelsPerUnit),
                IsoProjection.TileToWorld(_worldState.MinX, _worldState.MaxY, PixelsPerUnit),
                IsoProjection.TileToWorld(_worldState.MaxX, _worldState.MaxY, PixelsPerUnit),
            };
            Vector3 mn = corners[0], mx = corners[0];
            foreach (Vector3 c in corners) { mn = Vector3.Min(mn, c); mx = Vector3.Max(mx, c); }
            return (mn, mx);
        }

        // ── continuous streaming around the player ──

        private bool SectorExists(int dx, int dy)
        {
            long nid = (long)(_centerCx + dx) | ((long)(_centerCy + dy) << 26);
            return TrySectorSource(_mapFolder, nid, out _);
        }

        // Nearest in-window sector that exists but isn't loaded (loads in expanding rings), or null.
        private Vector2Int? NearestMissing(Vector2Int pc, int r)
        {
            Vector2Int? best = null;
            int bestD2 = int.MaxValue;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var s = new Vector2Int(pc.x + dx, pc.y + dy);
                    if (_sectors.ContainsKey(s) || _failedSectors.Contains(s)) continue;
                    int d2 = dx * dx + dy * dy;
                    if (d2 < bestD2 && SectorExists(s.x, s.y)) { bestD2 = d2; best = s; }
                }
            return best;
        }

        // Farthest loaded sector beyond the keep window (Chebyshev > keepR), or null.
        private Vector2Int? FarthestOutside(Vector2Int pc, int keepR)
        {
            Vector2Int? worst = null;
            int worstD = keepR;
            foreach (Vector2Int s in _sectors.Keys)
            {
                int cheb = Mathf.Max(Mathf.Abs(s.x - pc.x), Mathf.Abs(s.y - pc.y));
                if (cheb > worstD) { worstD = cheb; worst = s; }
            }
            return worst;
        }

        private void RefreshCameraBounds()
        {
            if (_camController == null) return;
            var (mn, mx) = WorldBounds();
            _camController.SetBounds(new Vector2(mn.x, mn.y), new Vector2(mx.x, mx.y));
        }

        // Keeps a window of sectors loaded around the player: fills the nearest missing in-window sector
        // (one at a time, each spread over frames by LoadSectorAsync), then unloads sectors that have
        // drifted beyond the keep window (one ring of hysteresis so boundary-walking doesn't thrash).
        private IEnumerator StreamLoop()
        {
            int keepR = SectorRadius + 1;
            while (_player != null)
            {
                // A jump point was triggered: perform the map transition here (serialized with streaming
                // so it can't race an in-flight LoadSectorAsync), then resume the loop on the new map.
                if (_pendingJump.HasValue)
                {
                    _pendingNpcTeleport = default;
                    JumpPoint jp = _pendingJump.Value;
                    _pendingJump = null;
                    bool keepUnconscious = _keepUnconsciousOnJump;
                    _keepUnconsciousOnJump = false;
                    yield return TransitionTo(jp, keepUnconscious);
                    continue;
                }

                if (_pendingNpcTeleport.Actor) CompleteNpcTeleport();

                Vector2Int pc = _playerCtrl != null
                    ? WorldState.SectorOf(_playerCtrl.Tile.x, _playerCtrl.Tile.y)
                    : Vector2Int.zero;

                // Serialize out-of-window event loads with ordinary streaming and map changes.
                Vector2Int? requested = NextEventSector();
                if (requested.HasValue)
                {
                    Vector2Int sector = requested.Value;
                    IsSectorStreaming = true;
                    yield return LoadSectorAsync(sector.x, sector.y, forEvent: true);
                    _eventLoads.Remove(sector);
                    if (!_worldState.IsSectorLoaded(sector) && !IsChangingMap) _failedSectors.Add(sector);
                    if (!IsChangingMap && !Combat.TurnBasedActive)
                    {
                        TickWaitingFollowers();
                        RegenWildNpcs();
                        PumpScriptTimeEvents();
                        ProcessBlasts();
                    }
                    yield return null;
                    continue;
                }

                Vector2Int? load = NearestMissing(pc, SectorRadius);
                if (load.HasValue)
                {
                    IsSectorStreaming = true;
                    yield return LoadSectorAsync(load.Value.x, load.Value.y);
                    RefreshCameraBounds();
                    RefreshWalkabilityOverlay(); // keep the debug overlay in sync with newly-streamed blocking
                    // A completed nested coroutine can resume us in its final publication frame.
                    yield return null;
                    continue;
                }

                Vector2Int? drop = FarthestOutside(pc, keepR);
                IsSectorStreaming = drop.HasValue;
                if (drop.HasValue)
                {
                    UnloadSector(drop.Value);
                    RefreshWalkabilityOverlay();
                }
                else if (_playerCtrl) ForecastSectors(pc, _playerCtrl.StreamingTarget);

                yield return null;
            }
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

        private IEnumerator TransitionTo(JumpPoint jp, bool keepUnconscious)
        {
            _transitioning = true;
            float changeBegan = Time.realtimeSinceStartup;
            int changeBeganFrame = Time.frameCount;

            string destName = _mapList?.GetName(jp.DstMap);
            if (string.IsNullOrEmpty(destName))
            {
                Debug.LogWarning($"{nameof(ArcanumSectorDemo)}: jump point targets unknown map id {jp.DstMap}; ignoring.", this);
                _transitioning = false;
                yield break;
            }

            int destCx = jp.DstX / SectorTiles, destCy = jp.DstY / SectorTiles;
            var destTile = new Vector2Int(jp.DstX - destCx * SectorTiles, jp.DstY - destCy * SectorTiles);
            string destFolder = ("maps/" + destName).ToLowerInvariant();
            // teleport.c sub_4D3E20: whoever is taken to another map leaves combat mode.
            bool sameMap = string.Equals(destFolder, MapFolder, System.StringComparison.OrdinalIgnoreCase);
            bool keepMode = sameMap && CombatEngaged;
            Character.Critter previousTurn = keepMode ? Combat.Current : null;
            int previousPoints = Combat.ActionPoints;
            long previousSequence = Combat.TurnSequence;
            if (_playerCtrl) _playerCtrl.DropCombatTarget();
            if (!sameMap) DropCombatMode();
            else
            {
                // A same-map jump also rebuilds the sector ring. No old turn entry may point
                // to a non-traveller whose GameObject is about to be destroyed.
                Combat.LeavePlayerMode();
                Combat.EndCombat();
            }
            // map_open_in_game → tb_ui sub_57CE10 (map.c:840, tb_ui.c:313-317): the interface is back in
            // its main mode on the new map — the book, the sheet, the inventory do not come along, and a
            // follower who stays behind is no longer anybody's crafter.
            ReturnToMainMode(keepWorldMap: true);
            Debug.Log($"{nameof(ArcanumSectorDemo)}: map transition → '{destName}' (id {jp.DstMap}) @ global ({jp.DstX},{jp.DstY}).", this);

            // Hold a black, input-blocking loading cover over the whole transition (engine's map-load
            // window): the world tears down and the destination streams in over many frames, and the
            // player is only placed at the end — so without this the half-loaded map and the player-pop
            // show. The Cutscene context mutes gameplay hotkeys/ESC so it's unclosable while loading.
            UI.ScreenFader.Instance.SetBlack();
            Controls.InputMap.Instance.PushContext(Controls.InputContext.Cutscene);

            // teleport.c:196-208. Waiting removes a direct follower from both lists.
            if (!keepUnconscious)
            {
                foreach (WorldObject follower in new List<WorldObject>(DirectFollowersOf(_playerObject)))
                    if (follower && follower.EnsureCritter() is Character.NpcCharacter npc && CombatStats.IsUnconscious(npc))
                        WaitFollower(npc);
            }

            // Full teardown + re-stream around the destination tile. A same-folder jump (rare) is handled the
            // same way — it just reloads the map re-centred on the target — so there's no special case.
            if (_party != null)
                foreach (Character.Critter traveller in new List<Character.Critter>(_party.Members))
                    ResetTravellingNpc(traveller.Body);
            HashSet<string> pendingEncounters = jp.DstMap == CurrentMapId ? ActiveEncounterIds() : null;
            RememberClockSectors();
            _eventLoads.Clear();
            PrepareSpellsForMapTransition();
            _scriptTimeEvents.ChangeMap(_mapFolder, destFolder, TravelsWithScriptCall);
            TeardownWorld();
            EnterMap(destFolder);
            _townMapBySector.Clear(); // sector ids repeat between maps
            _fogPrevTile = new Vector2Int(int.MinValue, int.MinValue); // arriving on a map is a change of sector (map.c:1347)
            PublishMapScheme();
            _centerCx = destCx;
            _centerCy = destCy;
            _worldDeltas.RenderOrigin = new Vector2Int(_centerCx * SectorTiles, _centerCy * SectorTiles);

            yield return BuildMobileIndex();

            // Per-map init before the sectors register (see InitWorldSystem — Clear() must precede the load).
            LoadJumpPoints();

            // Stream the initial window around the destination, nearest ring first (mirrors InitWorldSystem).
            for (int ring = 0; ring <= SectorRadius; ring++)
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring) continue;
                        yield return LoadSectorAsync(dx, dy);
                    }

            if (!_sectors.ContainsKey(Vector2Int.zero))
                Debug.LogWarning($"{nameof(ArcanumSectorDemo)}: destination '{destName}' centre sector missing; player may be off-map.", this);

            WarpPlayer(destTile);
            CarryFollowersTo(destTile); // followers travel with the party — re-place + re-register on the new map
            ReindexTravelingSpellObjects();
            if (pendingEncounters != null) RestoreSectorActors(null, pendingEncounters);
            RestorePendingSpellGraph();
            RestoreLoadedWorldItems();
            RebindFollowerControllers();
            RestoreClockSectors();
            if (_hoverCtrl != null) _hoverCtrl.World = _worldState; // hover holds a WorldState ref — repoint it
            RebuildRoofFade();
            RefreshCameraBounds();
            RefreshWalkabilityOverlay();

            LastMapChangeSeconds = Time.realtimeSinceStartup - changeBegan;
            LastMapChangeFrames = Time.frameCount - changeBeganFrame;
            Debug.Log($"{nameof(ArcanumSectorDemo)}: now in '{destName}' — {_sectors.Count} sector(s), " +
                      $"{_worldState.Objects.Count} objects, {_jumpPoints.Count} jump point(s), " +
                      $"{LastMapChangeSeconds:0.00} s over {LastMapChangeFrames} frame(s).", this);

            // An ambush that ended a journey stands there before the party is seen to land: the engine
            // makes its monsters at the roll (wmap_rnd_encounter_spawn), before the map is closed.
            _transitioning = false;
            if (keepMode && CombatEngaged)
            {
                if (previousTurn != null && previousTurn.Body && _party != null && _party.Contains(previousTurn))
                    Combat.RestorePlayerMode(LocalCritter, previousTurn, previousPoints, previousSequence);
                else Combat.EnterPlayerMode(LocalCritter);
            }
            TrySpawnPendingEncounter();

            // Snap the camera onto the warped player before revealing, so the fade-in doesn't show it
            // sliding into place; then lift the loading cover.
            _camController?.SnapToTarget();
            Controls.InputMap.Instance.PopContext(Controls.InputContext.Cutscene);
            UI.ScreenFader.Instance.FadeIn(0.35f);
        }

        // Reverses everything the current map added (sectors, world state, lights, roofs, mobiles, jump
        // points), but leaves the player and the demo-level components alone. Sprite caches are kept —
        // they're keyed by art path and the art archives are map-independent.
        private void TeardownWorld()
        {
            _weaponFlights.Clear();
            _selectedThrowItem = null;
            foreach (Vector2Int sec in new List<Vector2Int>(_sectors.Keys)) UnloadSector(sec);
            _sectors.Clear();
            // Safety net: destroy any world critter still parented to the demo root (a live combatant that
            // MakeHostile/MakeFlee reparented and that outlived its sector) — everything except the player
            // and the party bodies, which cross the map on purpose. Without this a hostile you never killed
            // leaks to the next map.
            SweepStrayCombatants();
            _mobIndex.Clear();
            _jumpPoints.Clear();
            // Sector coords repeat across maps, so a leftover grid would answer the NEXT map's footstep
            // lookups with the old map's surfaces. UnloadSector drops them one by one; this is the backstop.
            ClearForecast();
            _failedSectors.Clear();
            _terrainTiles.Clear();
            _lightCuller?.Clear();
            _nocturnal?.Clear();
            _worldState = new WorldState { PixelsPerUnit = PixelsPerUnit, StatAdjustment = EnvironmentStatAdjustment };
            _zCursor = 0f;
            _lightsCount = 0;
            _wallsCount = _sceneryCount = _portalsCount = _crittersCount = _containersCount = _groundItemsCount = _objUnresolved = 0;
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
            if (!_worldState.IsWalkable(renderTile.x, renderTile.y) && !HasWalkableNeighbor(renderTile))
                renderTile = FindNearestWalkable(renderTile);
            _playerCtrl.WarpTo(renderTile);
            _prevPlayerTile = renderTile;
            // The engine runs the tile SCRIPT under a teleport arrival (sub_444270 → tile_script_exec) —
            // map TRANSITIONS keep the player, so SpawnPlayer's pending flag never re-arms without this
            // (the Brehgo cave entrance scr 2884 fires here). Jump points stay seed-suppressed above.
            _arrivalTileScriptPending = true;
        }

        /// <summary>Put the player on a render tile of the current map.</summary>
        public void WarpPlayerTo(Vector2Int renderTile) => WarpPlayer(renderTile);

        // Whether any of the 8 neighbours of a tile is walkable (so a critter placed here can step off it).
        private bool HasWalkableNeighbor(Vector2Int t)
        {
            foreach (Vector2Int d in IsoProjection.DirDelta)
                if (_worldState.IsWalkable(t.x + d.x, t.y + d.y)) return true;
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
            if (_hud == null) _hud = FindFirstObjectByType<UI.InterfaceHud>();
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
            _scriptVm ??= new ScriptVm(this, new RuntimeScriptGlobals(_gameState, _localPlayer));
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

            bool runDefault = _scriptVm.Execute(file, ctx, startLine);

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
        private static void SetScriptSlot(WorldObject wo, Sap sap, int num)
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

        /// <summary>Whether an object has a look-at script (so the cursor/UI can show it's examinable).</summary>
        public bool HasExamineScript(WorldObject obj) => obj != null && obj.ExamineScriptNum > 0;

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


        /// <summary>Resolve every native SFO form using its own membership and vicinity rules.</summary>
        public object[] ResolveFocus(int sfoType, int sfoValue, ScriptContext ctx)
            => ResolveScriptFocus(sfoType, sfoValue, ctx);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_OBJECT_TYPE</c> — the engine object type
        /// (OBJ_F_TYPE; PC = 15), −1 for nothing.</summary>
        public int GetObjectType(object obj) => obj is WorldObject wo ? (int)wo.Type : -1;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_MAGICTECH_ADJUSTMENT</c> — the counter-aptitude
        /// resistance ratio the target imposes on the item's effect (item.c <c>sub_461620</c> via
        /// <see cref="ItemPower"/>).</summary>
        public int MagictechAdjustmentRatio(object item, object source, object target)
            => item is WorldObject it && source is WorldObject src && target is WorldObject tgt
                ? ItemPower.AdjustmentRatio(ItemComplexityOf(it), AptitudeOf(src), AptitudeOf(tgt))
                : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_MAGICTECH_ADJUSTMENT_EX</c> — the percentage of
        /// the item's magick/tech power the source realises (item.c <c>item_effective_power_ratio</c>).</summary>
        public int ItemEffectivePowerRatio(object item, object source)
            => item is WorldObject it && source is WorldObject src
                ? ItemPower.EffectivePowerRatio(ItemComplexityOf(it), AptitudeOf(src))
                : 100;

        // OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY: resolved from instance-over-prototype at materialization.
        private int ItemComplexityOf(WorldObject wo)
            => wo.ItemComplexity;

        // STAT_MAGICK_TECH_APTITUDE, or null when the object isn't a critter (the engine's obj-type guard).
        private static int? AptitudeOf(WorldObject wo)
            => wo.Type == ObjectType.Npc || wo.Type == ObjectType.Pc ? wo.Critter?.MagickAptitude ?? 0 : (int?)null;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CHANGE_ART_NUM</c> — swap the object's art number
        /// (<see cref="ArtId.NumSet"/>, the tig_art_num_set port with its type-specific shifts) and
        /// re-render; committed only when the new art resolves (the engine's tig_art_exists guard —
        /// frame reset is implicit in our re-render).</summary>
        public void ChangeArtNum(object obj, int num)
        {
            if (!(obj is WorldObject wo) || num < 0) return;
            uint oldAid = wo.ArtId;
            uint newAid = ArtId.NumSet(oldAid, (uint)num);
            if (newAid == 0 || newAid == oldAid) return;
            wo.ArtId = newAid;
            Sprite s = wo.ReRender?.Invoke(wo);
            if (s && wo.View) wo.View.sprite = s;
            else wo.ArtId = oldAid; // the new art doesn't exist — the engine keeps the old id
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_AREA</c> → <c>area_of_object</c>. The nearest
        /// gamearea.mes area whose origin is within its radius of the object's GLOBAL tile (get_nearest_area
        /// + the radius membership the engine's townmap gate stands in for); 0 = AREA_UNKNOWN. Critters carry
        /// their live position on the transform, so use that.</summary>
        // An object's LIVE local tile — a critter walks away from its authored spawn tile, so its stored
        // .Tile goes stale; read the transform instead. Static objects keep their authored tile. Vicinity
        // and distance checks MUST use this: a follower (Virgil) standing next to the PC still has his spawn
        // tile in .Tile, so a stale check drops him from the crash-site agent's "find Virgil" vicinity loop.
        private Vector2Int LiveTileOf(WorldObject o)
            => o.Type == ObjectType.Npc || o.Type == ObjectType.Pc
                ? IsoProjection.WorldToTile(o.transform.position, PixelsPerUnit) : o.Tile;

        // An object's GLOBAL tile — its live local tile plus the loaded ring's sector origin.
        private Vector2Int GlobalTileOf(WorldObject wo)
        {
            Vector2Int render = LiveTileOf(wo);
            return new Vector2Int(_centerCx * SectorTiles + render.x, _centerCy * SectorTiles + render.y);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_LOCATION</c> — the object's global tile (x, y).</summary>
        public (int x, int y) GetLocation(object obj)
        {
            if (!(obj is WorldObject wo)) return (0, 0);
            Vector2Int g = GlobalTileOf(wo);
            return (g.x, g.y);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_DISTANCE_BETWEEN</c> — tile distance between two
        /// objects (engine object_dist); a large value if either is missing.</summary>
        public int DistanceBetween(object a, object b)
        {
            if (!(a is WorldObject wa) || !(b is WorldObject wb)) return 9999;
            Vector2Int ga = GlobalTileOf(wa), gb = GlobalTileOf(wb);
            return Mathf.Max(Mathf.Abs(ga.x - gb.x), Mathf.Abs(ga.y - gb.y)); // octile/chebyshev, like location_dist
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ACTION_WALK_TO</c> / <c>SAT_ACTION_RUN_TO</c> — give a
        /// critter a scripted move goal to a global tile (the crash-site agent flees once talked down). The
        /// script's (x, y) are global tiles; convert to the loaded ring's local space and drive a
        /// <see cref="ScriptedMoveController"/>.</summary>
        public void ActionMoveTo(object obj, int gx, int gy, bool run)
        {
            if (!(obj is WorldObject wo) || wo.Type != ObjectType.Npc) return;
            var local = new Vector2Int(gx - _centerCx * SectorTiles, gy - _centerCy * SectorTiles);

            // Goal already reached (within a tile): nothing to do. The crash-site Molochean agent's
            // script (1717) tells him to run to his own spawn tile on every heartbeat once he has been
            // talked to; in the original he runs there and stays, to be followed or not.
            if (TileDistance(local, wo.Tile) <= 1) return;

            // Go dedups a same-target re-issue (the heartbeat stutter guard) but a NEW destination PREEMPTS
            // the in-flight goal, like engine anim goals — the agent's post-dialog RUN south must replace
            // his interrupted walk north, not be swallowed by it.
            ScriptedMover(wo).Go(this, wo, PixelsPerUnit, local, run);
        }

        private static ScriptedMoveController ScriptedMover(WorldObject wo)
        {
            ScriptedMoveController mover = wo.ScriptedMovement;
            if (!mover)
            {
                if (!wo.TryGetComponent(out mover)) mover = wo.gameObject.AddComponent<ScriptedMoveController>();
                wo.ScriptedMovement = mover;
            }
            return mover;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_AREA</c> → <c>area_of_object</c> (script.c:2260,
        /// retail call at 0x449484).</summary>
        public int GetArea(object obj) => obj is WorldObject wo && wo ? AreaOfObject(wo) : 0;

        /// <summary><see cref="IScriptHost"/>: open↔close a portal (engine <c>SAT_TOGGLE_OPEN_CLOSED</c>).</summary>
        public void TogglePortal(object obj)
        {
            if (obj is WorldObject wo && wo.Type == ObjectType.Portal)
            {
                if (LogPortals) Debug.Log($"[Script] TOGGLE_OPEN_CLOSED '{wo.DisplayName}' @ {wo.Tile} (was {(wo.IsOpen ? "open" : "closed")})", this);
                bool opening = !wo.IsOpen;
                Interaction.ToggleDoor(wo, _worldState, RefreshWalkabilityOverlay);
                NotifyPortalToggled(wo, opening);
            }
        }

        /// <summary><see cref="IScriptHost"/>: is a portal currently open (engine <c>SCT_OBJ_IS_OPEN</c>).</summary>
        public bool IsOpen(object obj) => obj is WorldObject wo && wo.Type == ObjectType.Portal && wo.IsOpen;

        /// <summary><see cref="IScriptHost"/>: is a critter dead (engine <c>SCT_OBJ_IS_DEAD</c>).</summary>
        public bool IsDead(object obj) => obj is WorldObject wo && wo.IsDead;

        /// <summary><see cref="IScriptHost"/>: a critter's gold (engine <c>SCT_HAS_GOLD</c>).</summary>
        public int GetGold(object obj) => (obj as WorldObject)?.Critter?.Gold ?? 0;

        /// <summary><see cref="IScriptHost"/>: object switched off — <c>OF_OFF</c> (<c>SCT_OBJ_IS_SWITCHED_OFF</c>).</summary>
        public bool IsSwitchedOff(object obj) => (obj as WorldObject)?.Off ?? false;

        /// <summary><see cref="IScriptHost"/>: critter is a PC follower (<c>SCT_OBJ_FOLLOWING_PC</c>; single-PC,
        /// so we test the follower flag rather than comparing leaders).</summary>
        public bool IsFollowingPc(object obj) => _playerObject && IsFollowingPc(obj, _playerObject);
        public bool IsFollowingPc(object obj, object leader) => FindNpcLeader(obj as WorldObject) == leader as WorldObject;

        /// <summary><see cref="IScriptHost"/>: critter is in combat (<c>SCT_OBJ_IS_IN_COMBAT</c>) — in the active
        /// combat stance (script.c SCT_OBJ_IS_IN_COMBAT).</summary>
        public bool IsInCombat(object obj)
        {
            return obj is WorldObject wo && wo && (wo.Type == ObjectType.Pc || wo.Type == ObjectType.Npc)
                && (wo.CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0;
        }

        /// <summary><see cref="IScriptHost"/>: object is at a global tile (<c>SCT_OBJ_IS_AT_LOCATION</c>). The script's
        /// x,y are engine global tiles; moving critters are queried at their live transform position.</summary>
        public bool IsAtTile(object obj, int x, int y)
            => obj is WorldObject wo && wo && GlobalTileOf(wo) == new Vector2Int(x, y);

        /// <summary><see cref="IScriptHost"/>: object within range of a global tile (<c>SCT_OBJ_WITHIN_RANGE</c>).</summary>
        public bool IsWithinRange(object obj, int x, int y, int range)
        {
            if (!(obj is WorldObject wo) || !wo) return false;
            return TileDistance(GlobalTileOf(wo), new Vector2Int(x, y)) <= range;
        }

        private const int OcfUndead = 0x4, OcfAnimal = 0x8; // OBJ_F_CRITTER_FLAGS bits (obj_flags.h)

        /// <summary><see cref="IScriptHost"/>: object's name index == <paramref name="name"/> (<c>SCT_OBJ_IS_NAMED</c>);
        /// read from the prototype (instance-level name overrides are rare and not threaded onto <c>WorldObject</c>).</summary>
        public bool IsNamed(object obj, int name)
            => obj is WorldObject wo
               && (wo.NameIndex == name || _protos?.Get(wo.PrototypeNumber)?.NameIndex == name);

        /// <summary><see cref="IScriptHost"/>: the NPC has talked with the PC before (reaction_met_before) —
        /// reads the persistent critter's Met flag; a never-talked-to NPC has no critter yet ⇒ false.</summary>
        public bool HasMetPc(object obj)
            => obj is WorldObject wo && wo.Critter is Character.NpcCharacter npc && npc.Met;

        /// <summary><see cref="IScriptHost"/>: the object is in the open conversation (the talking NPC or the PC).</summary>
        public bool IsInDialog(object obj)
            => _dialogWith && obj is WorldObject wo && (wo == _dialogWith || wo == _playerObject);

        /// <summary><see cref="IScriptHost"/>: day per the game clock (engine game_time_is_day: 06:00–18:00).</summary>
        public bool IsDaytime()
            => !_timeOfDay || (_timeOfDay.Hour >= 6f && _timeOfDay.Hour < 18f);

        /// <summary>item_find_by_name compares the effective OBJ_F_NAME, including unique instance names.</summary>
        public bool HasItemNamed(object obj, int nameId) => FindItemNamed(obj as WorldObject, nameId);

        /// <summary><see cref="IScriptHost"/>: critter is a monster of a species (art-id monster species).</summary>
        public bool IsMonsterOfType(object obj, int specie)
            => obj is WorldObject wo && ArtId.MonsterSpecie(wo.ArtId) == specie;

        /// <summary><see cref="IScriptHost"/>: the critter has a named item WORN (wield locs 1000–1008) —
        /// <c>SCT_OBJ_IS_WIELDING_ITEM</c>.</summary>
        public bool IsWieldingItemNamed(object obj, int nameId)
        {
            if (!(obj is WorldObject wo) || wo.Inventory == null) return false;
            for (int i = 0; i < wo.Inventory.Count; i++)
                if (wo.Inventory[i] && EquipmentSlots.IsWornLoc(wo.Inventory[i].InvLocation)
                    && wo.Inventory[i].NameIndex == nameId)
                    return true;
            return false;
        }

        /// <summary><see cref="IScriptHost"/>: the PC knows a rumor (<c>SCT_RUMOR_KNOWN</c>) — the local
        /// player's story set; a non-PC object never "knows" one.</summary>
        public bool RumorKnown(object obj, int rumorId)
            => obj is WorldObject wo && wo == _playerObject
               && (_localPlayer?.Character?.Story.RumorKnown(rumorId) ?? false);

        public bool RumorQuelled(int rumorId) => _gameState?.RumorQuelled(rumorId) ?? false;

        private static Character.CharacterStory ScriptStory(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Pc
                ? (wo.Critter as Character.PlayerCharacter)?.Story : null;

        public bool HasBlessing(object obj, int id) => ScriptStory(obj)?.HasBlessing(id) ?? false;
        public bool HasCurse(object obj, int id) => ScriptStory(obj)?.HasCurse(id) ?? false;
        public bool HasReputation(object obj, int id) => ScriptStory(obj)?.HasReputation(id) ?? false;

        public bool IsWaitingForLeader(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc
                && (wo.NpcFlags & WorldObject.OnfAiWaitHere) != 0;

        public bool IsJilted(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc
                && (wo.NpcFlags & WorldObject.OnfJilted) != 0;

        // ai_surrendered/ai_danger_source: fleeing takes precedence over surrendered.
        public bool HasSurrendered(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc
                && (wo.CritterFlags & (WorldObject.OcfFleeing | WorldObject.OcfSurrendered)) == WorldObject.OcfSurrendered;

        public bool IsProwling(object obj)
            => obj is WorldObject wo && wo && (wo.Type == ObjectType.Pc || wo.Type == ObjectType.Npc)
                && (wo.CritterFlags & 0x1) != 0; // OCF_IS_CONCEALED

        public bool IsIdentified(object obj)
            => obj is WorldObject wo && wo && wo.Type >= ObjectType.Weapon && wo.Type <= ObjectType.Generic
                && (wo.ItemComplexity <= 0 || (wo.ItemFlags & 0x1) != 0); // OIF_IDENTIFIED

        /// <summary>The script condition SCT_CAN_OPEN_PORTAL uses the same unlock script, directional lock
        /// rules and party keys as movement across this door.</summary>
        public bool CanOpenPortal(object actor, object portal, int direction)
            => MayUnlockPortal(actor as WorldObject, portal as WorldObject, direction);

        /// <summary><see cref="IScriptHost"/>: can open a container (<c>SCT_OBJ_CAN_OPEN_CONTAINER</c>,
        /// script.c:1002 — <c>ai_attempt_open_container</c>).</summary>
        public bool CanOpenContainer(object actor, object container)
            => container is WorldObject c && c.Type == ObjectType.Container
               && AttemptOpenContainer(actor as WorldObject, c) == OpenOk;

        /// <summary><see cref="IScriptHost"/>: <c>SCT_OBJ_CAN_SEE_OBJ</c> (script.c:1069) —
        /// <c>ai_can_see(observer, target) == 0</c>.</summary>
        public bool CanSeeObj(object observer, object target)
            => observer is WorldObject a && target is WorldObject b && a && b
               && AiKos.SeeShortfall(a, b, this) == 0;

        /// <summary><see cref="IScriptHost"/>: <c>SCT_OBJ_CAN_HEAR_OBJ</c> (script.c:1080) —
        /// <c>ai_can_hear(listener, source, LOUDNESS_NORMAL) == 0</c>.</summary>
        public bool CanHearObj(object listener, object source)
            => listener is WorldObject a && source is WorldObject b && a && b
               && AiKos.HearShortfall(a, b, this, AiKos.LoudnessNormal) == 0;

        /// <summary><see cref="IScriptHost"/>: critter is an animal (<c>SCT_OBJ_IS_ANIMAL</c> — <c>OCF_ANIMAL</c>).</summary>
        public bool IsAnimal(object obj)
            => obj is WorldObject wo && wo.Type == ObjectType.Npc
               && ((_protos?.Get(wo.PrototypeNumber)?.CritterFlags ?? 0) & OcfAnimal) != 0;

        /// <summary><see cref="IScriptHost"/>: critter is undead (<c>SCT_OBJ_IS_UNDEAD</c> — <c>OCF_UNDEAD</c>).</summary>
        public bool IsUndead(object obj)
            => obj is WorldObject wo && wo.Type == ObjectType.Npc
               && ((_protos?.Get(wo.PrototypeNumber)?.CritterFlags ?? 0) & OcfUndead) != 0;

        /// <summary><see cref="IScriptHost"/>: add/remove gold (<c>SAT_ADJUST_GOLD</c>).</summary>
        public void AdjustGold(object obj, int amount)
        {
            if (obj is WorldObject wo && wo.Critter != null)
                wo.Critter.Gold = Mathf.Max(0, wo.Critter.Gold + amount);
        }

        /// <summary><see cref="IScriptHost"/>: critter joins the party (<c>SAT_CRITTER_FOLLOWS</c>).</summary>
        public void CritterFollow(object obj)
        {
            CritterFollow(obj, _playerObject);
        }

        public void CritterFollow(object obj, object leader)
        {
            if (obj is WorldObject wo && wo.EnsureCritter() is Character.NpcCharacter npc)
                FollowCritter(npc, leader as WorldObject, force: true);
        }

        /// <summary><see cref="IScriptHost"/>: critter leaves the party (<c>SAT_CRITTER_DISBANDS</c>).</summary>
        public void CritterDisband(object obj)
        {
            if (obj is WorldObject wo && wo.EnsureCritter() is Character.NpcCharacter npc) DisbandFollower(npc);
        }

        /// <summary><see cref="IScriptHost"/>: a critter's stat level (<c>SAT_GET_STAT</c>, script.c:1746) —
        /// <c>stat_level_get</c> for every one of the 28 STAT_* (stat.c:336), not only the primaries: the
        /// shipped scripts read the aptitude (16) in 26 actions, the race (27), the gender (26) and the
        /// damage bonus (9). Intelligence reads as 1 for a critter the engine calls dumb.</summary>
        public int GetStat(object obj, int stat)
        {
            int value = StatLevel(obj, stat);
            return stat == StatIntelligence && value > LowIntelligence && obj is WorldObject wo && wo
                && HasDumbBackground(wo.Critter) ? 1 : value;
        }

        /// <summary>Engine <c>stat_level_get</c> (stat.c:336) for any of the 28 stats — what the game
        /// itself reads; the script action's own rule for a dumb critter is in <see cref="GetStat"/>.</summary>
        public int StatLevel(object obj, int stat)
        {
            if (!(obj is WorldObject wo) || !wo) return 0;
            Character.Critter c = wo.EnsureCritter();
            if (c == null) return 0;
            if (stat >= 0 && stat < 8) return c.Stats.Effective((Character.Stat)stat);
            switch (stat)
            {
                case 8: return Character.DerivedStats.CarryWeight(c.Stats);
                case 9: return CombatStats.DamageBonus(c);
                case 10: return Mathf.Clamp(CombatStats.AcAdjustment(c), -9, 95); // stat.c:50, 86
                case 11: return CombatStats.Speed(c);
                case 12: return Character.DerivedStats.HealRate(c);
                case 13: return Character.PoisonEffects.PoisonRecovery(c);
                case 14: return Character.DerivedStats.ReactionModifier(c);
                case 15: return Character.DerivedStats.MaxFollowers(c);
                case 16: return c.MagickAptitude;
                case 17: return c.Level;
                case 18: return c is Character.PlayerCharacter ? c.Xp : StoredStat(wo, 18);
                case 19: return Character.SkillActions.EffectiveAlignment(c);
                case 20: return c is Character.PlayerCharacter pc ? pc.Story.FatePoints : StoredStat(wo, 20);
                case 21: return c.UnspentPoints;
                case 22: return c.MagickPoints;
                case 23: return c.TechPoints;
                case 24: return c.Stats.PoisonLevel;
                case 25:
                    return Mathf.Clamp(c.Effects.Adjust("age", c is Character.PlayerCharacter hero
                    ? hero.BaseAge : StoredStat(wo, 25)), 20, 1000); // stat.c:65, 101
                case 26: // GENDER_FEMALE 0, GENDER_MALE 1; the PC's is in its art id (bit 27)
                    return wo.StatBase != null && wo.StatBase.Length > 26 ? Mathf.Clamp(wo.StatBase[26], 0, 1)
                        : (wo.ArtId & 0x08000000) != 0 ? 1 : 0;
                case 27:
                    return wo.StatBase != null && wo.StatBase.Length > 27 ? Mathf.Clamp(wo.StatBase[27], 0, 11)
                        : (int)c.Race;
                default: return 0; // not a stat (STAT_IS_VALID)
            }
        }

        private const int StatIntelligence = 4, LowIntelligence = 4; // STAT_INTELLIGENCE, LOW_INTELLIGENCE (stat.h)

        // The three backgrounds critter_is_dumb (0x45FC00) counts as dumb whatever the intelligence;
        // only the player has a background.
        private const int BackgroundIdiotSavant = 55, BackgroundFrankensteinMonster = 74,
            BackgroundBrideOfFrankenstein = 75;

        private bool HasDumbBackground(Character.Critter c)
        {
            if (!(c is Character.PlayerCharacter) || _playerBackground == null) return false;
            int background = _playerBackground.Index;
            return background == BackgroundIdiotSavant || background == BackgroundFrankensteinMonster
                || background == BackgroundBrideOfFrankenstein;
        }

        private static int StoredStat(WorldObject wo, int stat)
            => wo.StatBase != null && wo.StatBase.Length > stat ? wo.StatBase[stat] : 0;

        /// <summary><see cref="IScriptHost"/>: a critter's skill level (<c>SAT_GET_SKILL</c>). Skills 0–11 basic,
        /// 12+ tech (engine IS_TECH_SKILL split).</summary>
        public int GetSkill(object obj, int skill)
        {
            if (!(obj is WorldObject wo) || wo.Critter == null) return 0;
            // Effective LEVELS (0–20; engine basic/tech_skill_level) — script thresholds use that scale.
            if (skill >= 0 && skill < 12) return Character.Advancement.SkillLevel(wo.Critter, (Character.BasicSkill)skill);
            int tech = skill - 12;
            return tech >= 0 && tech < 4 ? Character.Advancement.SkillLevel(wo.Critter, (Character.TechSkill)tech) : 0;
        }

        /// <summary><see cref="IScriptHost"/>: critter knows a spell by id (<c>SCT_KNOWS_SPELL</c>).</summary>
        public bool KnowsSpell(object obj, int spell)
            => obj is WorldObject wo && wo && wo.KnowsSpell(spell);

        // Engine DmgType (Normal,Poison,Electrical,Fire,Magic,Acid) → our DamageType (Normal,Poison,Electrical,Fire,Fatigue).
        private static readonly int[] ScriptDmgToOurs = { 0, 1, 2, 3, 4, 0 };

        /// <summary><see cref="IScriptHost"/>: make a critter attack (<c>SAT_ATTACK</c>) — turns it hostile to the PC
        /// (NPC-vs-NPC targeting isn't modelled, so the explicit target is approximated as the player).</summary>
        public void Attack(object attacker, object target)
        {
            if (attacker is WorldObject wo && !wo.IsDead && wo.Type == ObjectType.Npc) MakeHostile(wo);
        }

        /// <summary><see cref="IScriptHost"/>: deal typed damage to a critter (<c>SAT_DAMAGE</c>); kills it at 0 HP.</summary>
        public void Damage(object obj, int amount, int type, object attacker = null)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            Character.Critter c = wo.EnsureCritter();
            var dmg = new int[Arcanum.Runtime.Combat.Weapon.DamageTypeCount];
            dmg[type >= 0 && type < ScriptDmgToOurs.Length ? ScriptDmgToOurs[type] : 0] = amount;
            if (c == null) { DamageObstacle(null, wo, dmg, false); return; }
            WorldObject credit = Gameplay.CreditScriptedKills ? attacker as WorldObject : null;
            Arcanum.Runtime.Combat.CombatStats.ApplyDamage(c, dmg, credit ? credit.EnsureCritter() : null);
            // Lethal → the full critter_kill pipeline (SAP_DYING, death event, combat wrap-up). Kill
            // credit (XP for a scripted hit on the PC's behalf) is the CreditScriptedKills divergence —
            // retail's scripted damage is anonymous (script.c NULL attacker; documentation_unity/gameplay-options.md).
            if (Arcanum.Runtime.Combat.CombatStats.IsDead(c))
                KillCritter(wo, Gameplay.CreditScriptedKills ? attacker as WorldObject : null, animate: true);
        }

        /// <summary><see cref="IScriptHost"/>: heal hit points (<c>SAT_HEAL_HP</c>).</summary>
        public void HealHp(object obj, int amount)
        {
            if (obj is WorldObject wo && wo.EnsureCritter() is Character.Critter c)
                c.Stats.HpDamage = Mathf.Max(0, c.Stats.HpDamage - amount);
        }

        /// <summary><see cref="IScriptHost"/>: heal fatigue (<c>SAT_HEAL_FATIGUE</c>).</summary>
        public void HealFatigue(object obj, int amount)
        {
            if (obj is WorldObject wo && wo.EnsureCritter() is Character.Critter c)
                c.Stats.FatigueDamage = Mathf.Max(0, c.Stats.FatigueDamage - amount);
        }

        /// <summary><see cref="IScriptHost"/>: have a critter cast a spell at a target (<c>SAT_CAST_SPELL</c>).</summary>
        public void CastSpell(object source, int spell, object target)
        {
            CastSpellWithOptions(source, spell, target, false, false);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_CAST_SPELL_ON</c>. Resolves the spell from the catalog; a
        /// Conjure-Spirit spell (<see cref="Spell.RaisesSpirit"/> — set from its OSF_SPOKEN_WITH_DEAD ObjFlag
        /// component) cast on a dead critter raises it as a talkable spirit. Everything else — including a
        /// Conjure-Spirit cast on a live target — routes to the normal cast path. Data-driven: no per-scene case.</summary>
        public void CastSpellOn(object source, int spell, object target)
        {
            CastSpellWithOptions(null, spell, target, true, false);
        }

        /// <summary><see cref="IScriptHost"/>: reveal a world-map area to the PC (<c>SAT_MARK_MAP_LOCATION</c>).</summary>
        public void MarkMapLocation(object pc, int area)
        {
            // area_set_known does nothing for an object that is not the local player's (area.c:424-436):
            // a script set off by an NPC marks nothing.
            if (!(pc is WorldObject who) || who != _playerObject) return;
            _localPlayer?.Character?.Story.MarkAreaKnown(area);
            Debug.Log($"[Script] mark map location: area {area} known.", this);
        }

        /// <summary>Whether a world-map area is known to the PC (engine <c>area_is_known</c>) — the world-map
        /// snap only pulls travel toward areas the player has discovered.</summary>
        public bool IsAreaKnown(int area)
            => _localPlayer?.Character?.Story?.AreaKnown(area) ?? false;

        /// <summary>Reveal a world-map area (engine <c>area_set_known</c>) — used by travel auto-discovery when
        /// the party passes within an area's radius.</summary>
        public void MarkAreaKnown(int area)
            => _localPlayer?.Character?.Story?.MarkAreaKnown(area);

        /// <summary><see cref="IScriptHost"/>: the PC learns a rumor (<c>SAT_SET_RUMOR</c>).</summary>
        public void SetRumor(object pc, int rumor) => _localPlayer?.Character?.Story.SetRumorKnown(rumor);

        /// <summary><see cref="IScriptHost"/>: mark a rumor's quest quelled (<c>SAT_QUELL_RUMOR</c>) — global,
        /// only when the object is the local PC. Backed by <see cref="GameState"/>.</summary>
        public void QuellRumor(object pc, int rumor)
        {
            if (pc is WorldObject wo && wo == _playerObject) _gameState?.SetRumorQuelled(rumor);
        }

        /// <summary><see cref="IScriptHost"/>: run another object's attachment-point script
        /// (<c>SAT_CALL_SCRIPT_EX</c>). A <c>SAP_DIALOG</c> call opens the attachee's conversation at the line
        /// (the tile/cutscene dispatcher); other points run the object's corresponding slot script.</summary>
        public void RunObjectScript(object triggerer, object attachee, int sap, int line)
        {
            if (!(attachee is WorldObject npc)) return;
            var point = (Sap)sap;
            if (point == Sap.Dialog)
            {
                if (npc.DialogNum > 0) RunDialogScript(npc, line); // opens the conversation via SAT_DIALOG
                return;
            }
            int num = ScriptNumFor(npc, point);
            ScriptFile file = num > 0 ? _scriptDb?.Get(num) : null;
            if (file != null)
                RunScriptCore(file, triggerer as WorldObject ?? _playerObject, npc, point, num, line);
        }

        // Share the write-side slot map: CALL_SCRIPT_EX must reach every stored attachment point.
        private static int ScriptNumFor(WorldObject wo, Sap sap) => wo.ScriptNumber(sap);

        /// <summary><see cref="IScriptHost"/>: load a parsed script by number for <c>SAT_CALL_SCRIPT</c>.</summary>
        public ScriptFile GetScript(int num) => _scriptDb?.Get(num);

        // ── endgame slideshow (engine slide_ui.c): SAT_QUEUE_SLIDE appends; slide_ui_start(type) clears
        // the queue, runs the type's module script (997 endgame / 998 death / 999 credits — dword_5A5700)
        // which does the actual queueing, falls back to slide 0 for an empty death show, and plays.
        private SlideTable _slideTable;
        private readonly List<int> _slideQueue = new List<int>();
        private const int EndGameScriptNum = 997, PcDeathScriptNum = 998, CreditsScriptNum = 999;
        private bool _slidesPlaying;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_QUEUE_SLIDE</c> — append a slide to the pending show
        /// (engine <c>slide_ui_enqueue</c>; the queue is transient, exactly like the engine's).</summary>
        public void QueueSlide(int slide) => _slideQueue.Add(slide);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_END_GAME_AND_PLAY_SLIDES</c> — the endgame show
        /// (engine <c>ui_end_game</c> → <c>slide_ui_start(END_GAME)</c>, deferred 50 ms — we defer to the
        /// next frame instead so the triggering script finishes cleanly).</summary>
        public void EndGameAndPlaySlides() => StartCoroutine(StartSlideShowNextFrame(EndGameScriptNum, defaultDeathSlide: false));

        private IEnumerator StartSlideShowNextFrame(int prepareScript, bool defaultDeathSlide)
        {
            yield return null;
            PlaySlideShow(prepareScript, defaultDeathSlide);
        }

        // The player-death flow: slide_ui_start(DEATH) — script 998 queues story-state death slides,
        // an empty queue falls back to the default death slide 0.
        private void PlayDeathSlides() => PlaySlideShow(PcDeathScriptNum, defaultDeathSlide: true);

        internal void PlayCredits() => PlaySlideShow(CreditsScriptNum, defaultDeathSlide: false);

        // slide_ui_start: clear the queue, run the prepare script (all objects NULL, line 0, SAP_USE) so it
        // queues slides, then play them over black. Credits return to the existing title menu.
        private void PlaySlideShow(int prepareScript, bool defaultDeathSlide)
        {
            if (_slidesPlaying) return;
            bool credits = prepareScript == CreditsScriptNum;
            if (!credits) _saves?.AbandonSession();
            if (_slideTable == null && _vfs != null && _vfs.Exists("rules/slide.mes"))
                _slideTable = SlideTable.Read(MesReader.Read(_vfs.ReadAllBytes("rules/slide.mes")));

            _slideQueue.Clear();
            ScriptFile file = _scriptDb?.Get(prepareScript);
            if (file != null)
                RunScriptWithSlot(file, null, null, Sap.Use, prepareScript, 0,
                    new WorldObject.ScriptSlotState(), out _, out _);

            var ids = new List<int>(_slideQueue);
            _slideQueue.Clear();
            if (ids.Count == 0 && defaultDeathSlide) ids.Add(SlideTable.DefaultDeathSlide);
            if (_slideTable == null || ids.Count == 0)
            {
                if (!credits) ReturnToTitle(false);
                return;
            }

            _slidesPlaying = true;
            UI.ScreenFader.Instance.SetBlack(); // the world vanishes behind the show
            UI.SlideShowPlayer.Instance.Play(_vfs, _slideTable, ids, () =>
            {
                _slidesPlaying = false;
                if (credits) UI.ScreenFader.Instance.SetClear();
                else ReturnToTitle(false);
            });
        }

        // ── fades (engine gfade.c / tig_video_fade): 48 gamma steps ≈ 0.8 s at 60 Hz — the float
        // "duration" contributes nothing in retail (truncated per-step to 0 ms), steps are the pacing. ──
        private const float FadeSeconds = 0.8f;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_FADE</c> (script.c:2444) — fade out NOW, then:
        /// advance the game clock, play the movie (unsupported — logged) or sound, and fade back in after
        /// the delay in GAME time (0 = immediately).</summary>
        public void Fade(int seconds, int soundId, int movieId, int delaySeconds)
        {
            UI.ScreenFader.Instance.FadeOut(FadeSeconds, () =>
            {
                if (seconds > 0) _timeOfDay?.Calendar.Advance(seconds * 1000.0);
                if (movieId > 0) Debug.LogWarning($"[Script] SAT_FADE movie {movieId} — Bink playback not supported, skipped.", this);
                else if (soundId > 0) PlaySound(soundId);
                if (delaySeconds != 0) StartCoroutine(FadeInAfterGameTime(delaySeconds));
                else UI.ScreenFader.Instance.FadeIn(FadeSeconds);
            });
        }

        // The engine schedules the fade-in as a TIMEEVENT_TYPE_FADE on the game clock (so it also waits
        // out time frozen by turn-based combat); poll the calendar the same way.
        private IEnumerator FadeInAfterGameTime(int delaySeconds)
        {
            long target = (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L) + delaySeconds * 1000L;
            while (_timeOfDay && _timeOfDay.Calendar.TotalMs < target) yield return null;
            UI.ScreenFader.Instance.FadeIn(FadeSeconds);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_FADE_AND_TELEPORT</c> (script.c:2405 →
        /// <c>teleport_do</c>) — fade out, advance the clock, play the sound/movie, teleport, fade in.
        /// Only a local player move needs the screen cover.</summary>
        public void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            bool localPlayer = wo == _playerObject;
            if (localPlayer) UI.ScreenFader.Instance.FadeOut(FadeSeconds, Travel);
            else Travel();

            void Travel()
            {
                if (seconds > 0) _timeOfDay?.Calendar.Advance(seconds * 1000.0);
                if (movieId > 0) Debug.LogWarning($"[Script] FADE_AND_TELEPORT movie {movieId} — Bink playback not supported, skipped.", this);
                else if (soundId > 0) PlaySoundOn(soundId, obj);
                Teleport(wo, mapId, x, y);
                if (localPlayer) UI.ScreenFader.Instance.FadeIn(FadeSeconds);
            }
        }

        // ── the July 2026 script-action tail: object/critter state, clock getters, world toggles ──

        /// <summary><see cref="IScriptHost"/>: <c>SAT_DESTROY</c> → <c>object_destroy</c>. Items leave
        /// their holder's inventory; world objects tombstone in the save delta like a consumed object.</summary>
        public void DestroyObject(object obj)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            if (wo == _playerObject) return; // the engine never destroys the local PC from a script
            NotifyObjectConsumed(wo);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_TOGGLE_ITEM_INVENTORY_DISPLAY</c> — toggle
        /// <c>OIF_NO_DISPLAY</c> on an item (the inventory grid skips flagged items).</summary>
        public void ToggleItemNoDisplay(object obj)
        {
            if (obj is WorldObject wo && wo && wo.Type >= ObjectType.Weapon && wo.Type <= ObjectType.Generic)
                wo.ItemFlags ^= OIF_NoDisplay;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GIVE_SPELL_MASTERY_IN_COLLEGE</c> →
        /// <c>spell_mastery_set</c>: refused while a mastery exists or the college isn't at level 5.</summary>
        public void GiveSpellMastery(object obj, int college)
        {
            if (obj is WorldObject wo && wo) wo.TryGrantSpellMastery(college);
        }

        public int GetSpellMastery(object obj) => obj is WorldObject wo && wo ? wo.SpellMastery : -1;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_TRANSFORM_ATTACHEE_INTO_BASIC_PROTOTYPE</c>
        /// (script.c:1804): spawn the proto at the object's tile, carry the HP ratio over, destroy the
        /// original, and hand the new object back as the attachee. The operand is a BASIC prototype
        /// number: the engine creates through <c>mp_object_create</c> → <c>sub_4685A0</c>, which adds 20
        /// (proto.c:481).</summary>
        public object TransformToProto(object obj, int basicPrototype)
        {
            if (!(obj is WorldObject wo) || !wo) return obj;
            int proto = basicPrototype + BasicPrototypeOffset;
            int hpRatio = 100;
            if (wo.Critter != null && wo.Critter.Stats.MaxHp > 0)
                hpRatio = wo.Critter.Stats.Hp * 100 / wo.Critter.Stats.MaxHp;
            WorldObject spawned = CreateWorldObject(proto, LiveTileOf(wo), encounter: false);
            if (!spawned)
            {
                Debug.LogWarning($"[Script] TRANSFORM_ATTACHEE: proto {proto} did not materialize — attachee kept.", this);
                return obj;
            }
            Character.Critter c = spawned.EnsureCritter();
            if (c != null && c.Stats.MaxHp > 0)
                c.Stats.HpDamage = Mathf.Min(c.Stats.MaxHp - 1, c.Stats.MaxHp * (100 - hpRatio) / 100);
            DestroyObject(wo);
            return spawned;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_HIT_POINTS</c> → current + max.</summary>
        public (int current, int max) GetHitPoints(object obj)
            => obj is WorldObject wo && wo && wo.EnsureCritter() is Character.Critter c
                ? (c.Stats.Hp, c.Stats.MaxHp) : (0, 0);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_FATIGUE_POINTS</c> → current + max.</summary>
        public (int current, int max) GetFatiguePoints(object obj)
            => obj is WorldObject wo && wo && wo.EnsureCritter() is Character.Critter c
                ? (c.Stats.Fatigue, c.Stats.MaxFatigue) : (0, 0);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_CURRENT_HOUR</c> (timeevent.c:241).</summary>
        public int GetCurrentHour() => _timeOfDay ? _timeOfDay.Calendar.Hour : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_CURRENT_MINUTE</c> (timeevent.c:253).</summary>
        public int GetCurrentMinute() => _timeOfDay ? _timeOfDay.Calendar.Minute : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_HOURS_SINCE_STARTUP</c> — total game hours
        /// (timeevent.c:247: hour-of-day + 24·days).</summary>
        public int GetHoursSinceStartup()
            => _timeOfDay ? _timeOfDay.Calendar.Hour + 24 * _timeOfDay.Calendar.Days : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_DAY_SINCE_STARTUP</c> — 1-based (timeevent.c:259).</summary>
        public int GetDaySinceStartup() => (_timeOfDay ? _timeOfDay.Calendar.Days : 0) + 1;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_APPLY_UNRESISTABLE_DAMAGE</c> —
        /// <c>CDF_IGNORE_RESISTANCE</c>: raw typed damage, no resistance shaving.</summary>
        public void DamageUnresistable(object obj, int amount, int type, object attacker = null)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            Character.Critter c = wo.EnsureCritter();
            var dmg = new int[Arcanum.Runtime.Combat.Weapon.DamageTypeCount];
            dmg[type >= 0 && type < ScriptDmgToOurs.Length ? ScriptDmgToOurs[type] : 0] = amount;
            if (c == null) { DamageObstacle(null, wo, dmg, false, ignoreResistance: true); return; }
            WorldObject credit = Gameplay.CreditScriptedKills ? attacker as WorldObject : null;
            Arcanum.Runtime.Combat.CombatStats.ApplyDamage(c, dmg, credit ? credit.EnsureCritter() : null,
                ignoreResistance: true);
            if (Arcanum.Runtime.Combat.CombatStats.IsDead(c))
                KillCritter(wo, Gameplay.CreditScriptedKills ? attacker as WorldObject : null, animate: true); // like SAT_DAMAGE
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GRANT_ONE_FATE_POINT</c> — PC only.</summary>
        public void GrantFatePoint(object obj)
        {
            if (obj is WorldObject wo && wo == _playerObject &&
                _localPlayer?.Character is Character.PlayerCharacter pc)
                pc.Story.FatePoints++;
        }

        /// <summary><see cref="IScriptHost"/>: the free/unresistable cast variants — cast with no fatigue
        /// charge (we model neither the charge bypass nor resistance rolls as separate systems).</summary>
        public void CastSpellFree(object source, int spell, object target)
        {
            CastSpellWithOptions(source, spell, target, true, false);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_STOP_SPELL</c> → <c>magictech_stop_spell</c> —
        /// strip the spell's active effects/maintain from the target.</summary>
        public void StopSpell(int spell, object obj)
        {
            if (obj is WorldObject wo && wo) Character.Casting.Maintenance?.StopSpell(wo, spell);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ADJUST_STAT</c> → <c>stat_base_set(get + delta)</c>.
        /// Aptitude-point writes also run the native equipment refresh and its scripts.</summary>
        public void AdjustStat(object obj, int stat, int delta)
        {
            if (!(obj is WorldObject wo) || !wo || wo.EnsureCritter() is not Character.Critter c) return;
            if (stat == 22 || stat == 23)
            {
                int current = stat == 22 ? c.BaseMagickPoints : c.BaseTechPoints;
                c.SetAptitudePoints(stat, (int)System.Math.Clamp((long)current + delta, 0, 210));
                return;
            }
            if (stat < 0 || stat >= Character.CritterStats.BasicCount) return;
            var s = (Character.Stat)stat;
            c.Stats.SetBase(s, Mathf.Clamp(c.Stats.Base(s) + delta, 1, 20));
            c.Stats.RecalculateDerived();
        }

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

        /// <summary><see cref="IScriptHost"/>: <c>SAT_SET_FACTION</c> — NPCs only.</summary>
        public void SetFaction(object obj, int faction)
        {
            if (obj is WorldObject wo && wo && wo.Type == ObjectType.Npc) wo.Faction = faction;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_FACTION</c>.</summary>
        public int GetFaction(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc ? wo.Faction : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_ORIGIN</c>.</summary>
        public int GetOrigin(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc ? wo.Origin : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_SOCIAL_CLASS</c>.</summary>
        public int GetSocialClass(object obj)
            => obj is WorldObject wo && wo && wo.Type == ObjectType.Npc ? wo.SocialClass : 0;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_ARMOR</c> — the armor-appearance bits of the
        /// CURRENT art id (tig_art_critter_id_armor_get: critter nibble, monster 3 bits).</summary>
        public int GetArmorAppearance(object obj)
        {
            if (!(obj is WorldObject wo) || !wo) return 0;
            int artType = Formats.Art.ArtId.Type(wo.ArtId);
            if (artType == Formats.Art.ArtId.TypeCritter) return (int)((wo.ArtId >> 20) & 0xF);
            if (artType == Formats.Art.ArtId.TypeMonster) return (int)((wo.ArtId >> 20) & 0x7);
            return 0;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_ARMOR_COVERAGE</c> → <c>item_armor_coverage</c>:
        /// −1 unless an ARMOR item, else the coverage bits of its inventory art (shift 14).</summary>
        public int GetArmorCoverage(object obj)
        {
            if (!(obj is WorldObject wo) || !wo || wo.Type != ObjectType.Armor) return -1;
            uint invAid = Formats.Art.ArtId.WithItemDisposition(wo.ArtId, Formats.Art.ArtId.ItemDispositionInventory);
            return (int)((invAid >> 14) & 0x7); // ITEM_ID_ARMOR_COVERAGE_SHIFT, MAX_COVERAGE − 1
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_WEAPON_TYPE</c> — the wielded weapon's art
        /// subtype ((aid &gt;&gt; 6) &amp; 15), or 1 (unarmed).</summary>
        public int GetWeaponType(object obj)
        {
            if (!(obj is WorldObject wo) || !wo || wo.Inventory == null) return 1;
            foreach (WorldObject it in wo.Inventory)
                if (it && it.Type == ObjectType.Weapon && it.InvLocation == 1004) // ITEM_INV_LOC_WEAPON
                    return (int)((it.ArtId >> 6) & 15);                           // ITEM_ID_SUBTYPE_SHIFT
            return 1; // TIG_ART_WEAPON_TYPE_UNARMED
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_RENAME</c> — <c>OBJ_F_NAME</c> is a description
        /// index; the display name re-resolves from it.</summary>
        public void Rename(object obj, int nameId)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            wo.NameIndex = nameId;
            string desc = (nameId < 30000 ? _descriptionMes : _gameDescMes)?.Get(nameId);
            if (desc != null) wo.DisplayName = desc;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_DRAIN_CHARGES</c> → <c>item_ammo_transfer(…,
        /// CHARGE)</c>: remove battery charges from the critter's charge stack (ammo type 2); fails
        /// silently when the stack is short, like the engine.</summary>
        public void DrainCharges(object obj, int qty)
        {
            if (obj is WorldObject holder && qty > 0) Character.SpellResources.ConsumeCells(holder, qty);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GET_SCROLL_DISTANCE</c> → the local PC's
        /// <c>PERCEPTION/2 + 3</c> tiles (scroll.c:555).</summary>
        public int GetScrollDistance()
        {
            Character.Critter pc = LocalCritter;
            return pc != null ? pc.Stats.Effective(Character.Stat.Perception) / 2 + 3 : 0;
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_TOGGLE_INVULNERABILITY</c> — <c>OF_INVULNERABLE</c>;
        /// honoured by the script damage paths (combat damage honouring is a follow-up).</summary>
        public void ToggleInvulnerable(object obj)
        {
            if (obj is WorldObject wo && wo)
            {
                wo.Invulnerable = !wo.Invulnerable;
                wo.ObjectFlags = wo.Invulnerable ? wo.ObjectFlags | (uint)OF_Invulnerable : wo.ObjectFlags & ~(uint)OF_Invulnerable;
            }
        }

        /// <summary><see cref="IScriptHost"/>: <c>SCT_OBJ_IS_INVULNERABLE</c>.</summary>
        public bool IsInvulnerable(object obj) => obj is WorldObject wo && wo && wo.Invulnerable;

        // Monster generators: ArcanumSectorDemo.Generators.cs.

        /// <summary><see cref="IScriptHost"/>: <c>SAT_QUEUE_NEWSPAPER</c> — the same 25-slot queue the
        /// dialog <c>np</c> effect feeds (engine <c>newspaper_enqueue</c>; persisted with the save).</summary>
        public void QueueNewspaper(int num, bool priority) => _gameState?.Newspapers.Enqueue(num, priority);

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

            if (AiCanSpeak(wo, true) == SpeakOk && wo.Type == ObjectType.Npc)
                text += BarkLine(wo, _playerObject, 4100, 4199) ?? "";
            if (text.Length == 0) return;
            UI.FloatingText.Spawn(wo.transform.position + Vector3.up * FloatTextHeight, text, Color.white);
        }

        private MesFile _newspaperMes;

        /// <summary>Engine <c>written_ui_newspaper_headline</c>: the paper number is its own headline key in
        /// <c>mes/gamenewspaper.mes</c>; "" when there is no such paper.</summary>
        public string NewspaperHeadline(int newspaper)
        {
            if (_vfs == null) return "";
            _newspaperMes ??= LoadMesIfExists("mes/gamenewspaper.mes");
            return Formats.Text.WrittenText.Headline(_newspaperMes, newspaper);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_SET_AUTOLEVEL_SCHEME</c> —
        /// <c>OBJ_F_CRITTER_AUTO_LEVEL_SCHEME</c>. Only stores the scheme (script.c:2788): nothing is bought
        /// until the next level-up.</summary>
        public void SetAutolevelScheme(object obj, int scheme)
        {
            if (obj is WorldObject wo && wo) wo.AutoLevelScheme = scheme;
        }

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

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ACTION_BECOME_PRONE</c> →
        /// <c>anim_goal_make_knockdown</c>: the fall-down animation held on its last frame (the critter
        /// stays alive — the pose is the whole effect).</summary>
        public void BecomeProne(object obj)
        {
            if (!(obj is WorldObject wo) || !wo) return;
            var animator = wo.GetComponent<SpriteFrameAnimator>();
            if (!animator) animator = wo.gameObject.AddComponent<SpriteFrameAnimator>();
            Arcanum.Runtime.Combat.CombatAnim.PlayDeath(animator, this, wo.ArtId, CritterArtResolver.RotationOf(wo.ArtId), null);
        }

        /// <summary><see cref="IScriptHost"/>: float a line of the script's <c>.dlg</c> over an object
        /// (<c>SAT_FLOAT_LINE</c>).</summary>
        public void FloatLine(object obj, int scriptNum, int lineNum)
            => ShowDialogLine(obj as WorldObject, scriptNum, lineNum, "FLOAT_LINE");

        /// <summary><see cref="IScriptHost"/>: show a line of the script's <c>.dlg</c> as a message in the
        /// HUD's rotwin message block (<c>SAT_PRINT_LINE</c> → engine <c>ui_display_msg</c>): the shrine
        /// prophecy, sign text, etc. The script names the kind of message (script.c:2968). Falls back to
        /// a float over the object if the HUD isn't up.</summary>
        public void PrintLine(object obj, int scriptNum, int lineNum, int messageKind)
        {
            // script_print_line (script.c:2958): a script with nothing attached prints nothing.
            if (obj is WorldObject attachee && attachee)
                ShowDialogLine(attachee, scriptNum, lineNum, "PRINT_LINE", toHud: true, messageKind);
        }

        // A line of the script's own .dlg (dialog number == script number), said without a conversation:
        // script_float_line / script_print_line (retail 0x44B1F0, 0x44B390) build it through sub_413A30 →
        // sub_416840 — the line's EFFECT field runs (24 shipped floated lines set quests, flags, rumors
        // and reactions this way), `g:` / `i:` give their generated lines, a female PC gets the female
        // text and @name@ codes are replaced. ai_can_speak is not asked.
        private void ShowDialogLine(WorldObject obj, int scriptNum, int lineNum, string tag, bool toHud = false,
            int messageKind = (int)UI.UiMessageKind.Exclamation)
        {
            Formats.Dialog.DialogScript dlg = Formats.Dialog.DialogLocator.Load(_vfs, scriptNum);
            if (dlg == null)
            {
                if (LogPortals) Debug.Log($"[Script] {tag} {scriptNum}:{lineNum} — no .dlg", this);
                return;
            }

            string text = SpokenLine(dlg, lineNum, obj);
            Debug.Log($"[Script] {tag} '{(obj != null ? obj.DisplayName : "?")}': {text}", this);
            if (toHud)
            {
                // A printed line belongs to the message window and never takes a spoken line's place:
                // an empty one shows nothing.
                if (string.IsNullOrWhiteSpace(text)) return;
                if (Hud)
                {
                    ShowHudMessage(PrintedMessage(messageKind, text));
                    return; // the message window has it — drawn now, or held back as a hint
                }
            }

            if (!obj) return;
            // dialog_ui_float_line → dialog_ui_npc_say (retail 0x568430, 0x568540): the speaker turns to
            // the player, the line replaces the one over its head — an empty one too — and is green when
            // a player character says it.
            if (!toHud && obj.Type == ObjectType.Npc) TurnToPlayer(obj);
            SayOverHead(obj, text, obj == _playerObject ? Color.green : Color.white);
        }

        private string SpokenLine(Formats.Dialog.DialogScript dlg, int lineNum, WorldObject speaker)
        {
            if (_localPlayer?.Character is Character.PlayerCharacter pc && speaker
                && speaker.EnsureCritter() is Character.NpcCharacter npc)
                return Formats.Dialog.DialogConversation.SayLine(dlg, lineNum,
                    new Character.DialogContextAdapter(pc, npc, _gameState, this));

            // Said by something that is not an NPC (a sign, a chest, the player itself): the text for the
            // PC's gender with the names put in. Whatever effect such a line carries is not run.
            if (!dlg.TryGet(lineNum, out Formats.Dialog.DialogLine line)) return " ";
            bool male = !_playerObject || ((_playerObject.ArtId >> 27) & 1) == 1;
            return Formats.Dialog.DialogText.Expand(line.NpcSpeech(male),
                _playerObject ? _playerObject.DisplayName : "", speaker ? speaker.DisplayName : "");
        }

        /// <summary><see cref="IScriptHost"/>: toggle an object's <c>OF_OFF</c> state (<c>SAT_TOGGLE_STATE</c>).</summary>
        public void ToggleOff(object obj)
        {
            if (obj is WorldObject wo)
            {
                SetObjectOff(wo, !wo.Off);
                if (LogHeartbeats) Debug.Log($"[Heartbeat] TOGGLE_STATE '{wo.DisplayName}' → {(wo.Off ? "off/hidden" : "on")}", this);
            }
        }

        /// <summary><see cref="IScriptHost"/>: kill a critter (<c>SAT_KILL</c> → engine <c>critter_kill</c>): it
        /// becomes a <b>lootable corpse in place</b>, keeping its inventory — e.g. the crash-site bodies whose
        /// packs hold the camera/quest items. No killer ⇒ no XP (that's the separate <see cref="KillCritter"/>
        /// combat path).</summary>
        public void Kill(object obj)
        {
            if (obj is WorldObject wo && !wo.IsDead)
            {
                if (LogHeartbeats) Debug.Log($"[Heartbeat] KILL '{wo.DisplayName}' @ {wo.Tile} → corpse", this);
                // Engine SAT_KILL = critter_kill: the dying script + death event still run; NO kill credit
                // (no attacker) and a static corpse — the crash-site self-kills place bodies, not XP.
                KillCritter(wo, killer: null, animate: false);
            }
        }

        // Set/clear an object's OF_OFF (hidden/inactive) state and show/hide its view.
        private void SetObjectOff(WorldObject wo, bool off)
        {
            if (wo == null) return;
            wo.Off = off;
            if (wo.LightArtId != 0) _lightFrame = -1;
            wo.ObjectFlags = off ? wo.ObjectFlags | (uint)OF_Off : wo.ObjectFlags & ~(uint)OF_Off;
            // The view too: an object that was created switched off has its view disabled, and switching
            // the object on must show it — unless it is not to be drawn (a sleeper in its bed).
            RefreshSpellVisibility(wo);
            if (wo.gameObject != null) wo.gameObject.SetActive(!off);
        }

        // ---- day/night standpoints (engine ai_standpoints_process, ai.c:2685) ------------------

        /// <summary>Engine <c>ai_is_day</c>: 6:00–20:59.</summary>
        private bool IsAiDay => _timeOfDay && _timeOfDay.Hour >= 6f && _timeOfDay.Hour < 21f;

        // The current map's MapList id (0 = unknown) — cached per map folder.
        private string _mapIdFor; private int _mapIdCache;
        private int CurrentMapId
        {
            get
            {
                if (_mapFolder == _mapIdFor) return _mapIdCache;
                _mapIdFor = _mapFolder;
                _mapIdCache = 0;
                string name = _mapFolder != null && _mapFolder.StartsWith("maps/") ? _mapFolder.Substring(5) : _mapFolder;
                if (_mapList != null && !string.IsNullOrEmpty(name))
                    foreach (Formats.World.MapListEntry e in _mapList.Entries)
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
            if (Combat.TurnBasedActive || (npc.ScriptedMovement && npc.ScriptedMovement.IsMoving)) return;
            var target = new Vector2Int(tether.x - _centerCx * SectorTiles + RandomBetween(-radius, radius),
                tether.y - _centerCy * SectorTiles + RandomBetween(-radius, radius));
            RouteLighting lighting = (npc.NpcFlags & WorldObject.OnfWanders) == 0 ? CaptureRouteLighting() : null;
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

        /// <summary>For the developer tools: makes an NPC a wanderer whose day and night standpoint is
        /// the tile it stands on (<paramref name="tether"/>), or reports how far it has strayed from it.</summary>
        public string DescribeWander(WorldObject npc, bool tether)
        {
            if (!npc || npc.Type != ObjectType.Npc) return "no NPC";
            Vector2Int here = GlobalTileOf(npc);
            if (tether)
            {
                long packed = ((long)here.y << 32) | (uint)here.x;
                npc.StandpointDay = npc.StandpointNight = packed;
                npc.NpcFlags |= WorldObject.OnfWanders;
                npc.StandpointSnapDone = true;
            }

            var home = new Vector2Int((int)(npc.StandpointDay & 0xFFFFFFFFL), (int)(npc.StandpointDay >> 32));
            int strayed = Mathf.Max(Mathf.Abs(here.x - home.x), Mathf.Abs(here.y - home.y));
            return $"tile={here.x},{here.y} home={home.x},{home.y} strayed={strayed} wanders={(npc.NpcFlags & WorldObject.OnfWanders) != 0}";
        }

        private void TickStandpoints()
        {
            using var sample = StandpointsMarker.Auto();
            if (_worldState == null || !_timeOfDay) return;
            float now = Time.time;
            Vector2Int playerTile = _playerCtrl ? _playerCtrl.Tile : Vector2Int.zero;
            bool day = IsAiDay;
            int hour = (int)_timeOfDay.Hour;
            bool staggered = hour == 6 || hour == 21;
            using var batch = new WorldState.RemovalBatch(_worldState);
            System.Collections.Generic.IReadOnlyList<WorldObject> objs = _worldState.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject wo = objs[i];
                if (!wo || wo.Type != ObjectType.Npc || wo.IsDead || now < wo.NextStandpointTick) continue;
                if (wo.IsFollower || IsNpcPickupPending(wo) || !string.IsNullOrEmpty(wo.LeaderOid)
                    || (wo.NpcFlags & WorldObject.OnfAiWaitHere) != 0 || IsInCombat(wo) || IsGenerator(wo)) continue;
                if (wo == _dialogWith) continue; // sub_4A8570: not while it is being talked to
                // The engine looks at the standpoint on the NPC's own AI tick (ai.c:2448) — which is also
                // what the one-in-a-thousand of the staggered hours below is counted in.
                int distance = CombatGeometry.TileDistance(playerTile, LiveTileOf(wo));
                wo.NextStandpointTick = now + AiTickSeconds(distance);
                if (wo.StandpointSnapDone && (distance > 30 || Combat.TurnBasedActive
                    || (!IsAsleep(wo) && !CombatStats.CanAct(wo.Critter)))) continue;

                long sp = day ? wo.StandpointDay : wo.StandpointNight;
                // The forced pass is LOAD-time only (the engine's map-open sweep) — consume it even for
                // OFF critters, so an NPC revealed LATER (the Molochean agent: heartbeat toggles him on
                // and re-homes him 27 tiles north) WALKS to its new standpoint like the engine's normal
                // pass, instead of teleporting. Off critters don't move; their snap window still closes.
                bool force = !wo.StandpointSnapDone;
                wo.StandpointSnapDone = true;
                if (ProcessWaypoints(wo, force, day)) continue;
                bool asleep = IsAsleep(wo);
                if (!asleep && (wo.Off || (wo.ObjectFlags & OfDontDraw) != 0)) continue; // ai.c:2699
                if (sp == 0) continue; // unset field — no schedule

                bool elsewhere = wo.TeleportMap != 0 && wo.TeleportMap != CurrentMapId;
                if (elsewhere && !force) continue;
                if (!force && staggered && RandomBetween(1, 1000) != 1) continue;

                var target = new Vector2Int((int)(sp & 0xFFFFFFFFL), (int)(sp >> 32)); // LOCATION_GET_X/Y
                Vector2Int global = GlobalTileOf(wo);
                int dist = Mathf.Max(Mathf.Abs(target.x - global.x), Mathf.Abs(target.y - global.y));
                int wanderRange = (wo.NpcFlags & (WorldObject.OnfWanders | WorldObject.OnfWandersInDark)) != 0 ? 4 : 1;
                if (dist <= wanderRange)
                {
                    ArrivedAtStandpoint(wo, target); // its bed, once
                    // A change of sleep state consumes this tick.
                    if (wanderRange > 1 && !asleep && !IsAsleep(wo)) Wander(wo, target, wanderRange);
                    continue;
                }

                // Away from the standpoint: a sleeper wakes and walks from the next tick; the "looked for
                // the bed" latch is dropped (ai.c:2757-2766).
                if (asleep)
                {
                    WakeUp(wo);
                    continue;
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
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_SET_DAY/NIGHT_STANDPOINT</c>(<c>_EX</c>) — scripts
        /// re-home an NPC; the EX variants also set which map the standpoint lives on.</summary>
        public void SetStandpoint(object obj, bool night, int x, int y, int? map = null)
        {
            if (!(obj is WorldObject wo) || wo.Type != ObjectType.Npc) return;
            long loc = ((long)x & 0xFFFFFFFFL) | ((long)y << 32); // location_make
            if (night) wo.StandpointNight = loc;
            else wo.StandpointDay = loc;
            if (map.HasValue) wo.TeleportMap = map.Value; // EX: OBJ_F_CRITTER_TELEPORT_MAP
        }

        // ---- heartbeats (engine ai_timeevent_process) ------------------------------------------

        // Periodic per-object tick. SAP_FIRST_HEARTBEAT runs once; SAP_HEARTBEAT runs only within 30 tiles of the
        // player (engine sub_4AD420). Driven by WorldSimulation's sweep (registered in InitWorldSystem); the
        // PER-OBJECT interval is the engine's ai_timeevent schedule — see AiTickSeconds: 250 game ms next to
        // the player, 5000 at 30 tiles and beyond, so distant NPCs tick less often.
        private void TickObjectHeartbeats()
        {
            using var sample = HeartbeatsMarker.Auto();
            if (_worldState == null || _playerCtrl == null) return;
            float now = Time.time;
            Vector2Int playerTile = _playerCtrl.Tile; // live tile (NOT _playerObject.Tile — the stale spawn marker)
            using var batch = new WorldState.RemovalBatch(_worldState);
            System.Collections.Generic.IReadOnlyList<WorldObject> objs = _worldState.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                WorldObject wo = objs[i];
                // NOTE: OFF objects still tick — the engine's ai_timeevent_process gates only on
                // dead/combat/distance, and that's exactly how authored-off NPCs REVEAL themselves
                // (the crash-site Molochean agent scr 1717, Arbalah scr 2787: IF self switched off →
                // TOGGLE_STATE). Skipping them left the 336 authored-off NPCs hidden forever.
                if (!wo) continue;
                if (now >= wo.NextHeartbeat && ShouldExpireEncounter(wo, playerTile))
                {
                    ConsumePersistedObject(wo);
                    // A veto ends this event too. Allow normal streaming until the next activation.
                    if (wo && (wo.ObjectFlags & 1u) == 0) wo.EncounterDestroyVetoed = true;
                    continue;
                }
                if (wo.IsDead)
                {
                    if (wo.CombatMemory?.WipeAtMs > 0 && _timeOfDay) CheckCorpseFocus(wo, _timeOfDay.Calendar.TotalMs);
                    continue;
                }
                if (IsGenerator(wo))
                {
                    TickGenerator(wo, playerTile);
                    continue;
                }

                bool wantsFirst = !wo.FirstHeartbeatDone && (wo.FirstHeartbeatScriptNum != 0
                    || (wo.Type == ObjectType.Npc && wo.Inventory != null && wo.Inventory.Count != 0));
                // NEW_SECTOR keeps a critter on the sweep even with no heartbeat left (Virgil's greeter
                // removes itself, but his sector-arrival script must keep watching his position).
                if (now < wo.NextHeartbeat) continue;
                bool pickupOnly = !wo.IsFollower && wo.HeartbeatScriptNum == 0 && !wantsFirst && wo.NewSectorScriptNum == 0
                    && (wo.NpcFlags & (WorldObject.OnfDemaintainSpells | CheckWield | CheckWeapon)) == 0 && !CanOfferHealing(wo)
                    && (wo.CritterFlags & (CombatScriptCallbacks.CombatModeFlag | WorldObject.OcfSurrendered | WorldObject.OcfFleeing)) == 0;
                if (pickupOnly && (wo.Type != ObjectType.Npc || wo.Off || IsAsleep(wo))) continue;

                int dist = CombatGeometry.TileDistance(playerTile, LiveTileOf(wo));
                if (pickupOnly)
                {
                    if (dist <= 30 && _playerObject && !_playerObject.Off) TryIdlePickup(wo, RandomBetween(1, 100));
                }
                else
                {
                    RunHeartbeat(wo, dist);
                    TickNewSector(wo);
                }
                wo.NextHeartbeat = now + AiTickSeconds(dist);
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
                wo.FollowerMovement.WarpTo(LiveTileOf(leader));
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
                    && !wo.TryGetComponent(out NpcCombatant _)) UpdateIdleFlight(wo);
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

        private static int TileDistance(Vector2Int a, Vector2Int b)
        {
            int dx = a.x - b.x, dy = a.y - b.y;
            return Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dy * dy));
        }

        // ---- terrain ---------------------------------------------------------------------------

        private void RenderTerrain(SectorTerrain terrain, int offX, int offY, Transform sectorRoot)
        {
            using var sample = TerrainMarker.Auto();
            Material terrainBase = _material ?? _spriteDefaultMaterial;
            // Retained for footstep surfaces, keyed by sector coord so UnloadSector can drop it again.
            _terrainTiles[WorldState.SectorOf(offX, offY)] = terrain.TileArtIds;
            _loadingHandle.Terrain = _tileMap.RenderSector(terrain, offX, offY, sectorRoot, terrainBase, TerrainSortingOrder, BatchTerrain,
                (name, parent, sprite, pos, order) => Place(name, parent, sprite, pos, order));
        }

        // ---- objects ---------------------------------------------------------------------------

        private static bool AdvanceObjects(IEnumerator build)
        {
            using var sample = ObjectsMarker.Auto();
            using var profile = SceneryDiagnostics.Measure("Objects");
            return build.MoveNext();
        }

        // One layer is staged under an inactive parent. Do not publish partial collision,
        // AI, inventory or save state between slices. Preserve source ordinals and draw order.
        private IEnumerator RenderObjects(List<ObjectInstance> objects, long sectorId, int offX, int offY, ObjectLayer layer, bool paced)
        {
            int wallsCount = 0, sceneryCount = 0, portalsCount = 0, crittersCount = 0;
            int containersCount = 0, groundItemsCount = 0, objUnresolved = 0;
            Transform parent = layer.Parent;
            long deadline = paced ? SliceDeadline() : long.MaxValue;
            var staged = new List<(WorldObject Body, ObjectInstance Record, string Path, bool Blocking, bool Nocturnal)>(objects.Count);

            // Pre-index walls by tile. A portal takes its display art from the wall slot it sits in (a
            // door-slot wall → the swinging-door art; a window slot → window art) — the art stored on the
            // portal is just a placeholder. Engine a_name_portal_aid_from_wall_aid; see documentation/art-and-graphics.md notes.
            var wallByTile = new Dictionary<(int, int), uint>();
            foreach (ObjectInstance w in objects)
                if (w.Type == ObjectType.Wall && w.Location.HasValue)
                {
                    uint waid = w.CurrentArtId ?? _protos.Get(w.PrototypeNumber)?.CurrentArtId ?? 0u;
                    if (ArtId.Type(waid) == ArtId.TypeWall) wallByTile[(w.TileX, w.TileY)] = waid;
                }

            for (int ordinal = 0; ordinal < objects.Count; ordinal++)
            {
                if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
                {
                    yield return null;
                    deadline = SliceDeadline();
                }
                bool blocking = false, nocturnal = false;
                ObjectInstance obj = objects[ordinal];
                if (!obj.Location.HasValue) continue;
                if (obj.Type != ObjectType.Scenery && obj.Type != ObjectType.Wall && obj.Type != ObjectType.Portal
                    && obj.Type != ObjectType.Npc && obj.Type != ObjectType.Pc && obj.Type != ObjectType.Container
                    && obj.Type != ObjectType.Trap && !IsItem(obj.Type))
                    continue;
                // Native sector lists admit every object type, but reject inventory objects. Their
                // stale location must not create a loose second copy beside the actual holder.
                if (obj.IsInInventory || ((obj.Flags ?? _protos.Get(obj.PrototypeNumber)?.Flags ?? 0) & 0x1000) != 0)
                    continue;

                uint? artIdOpt = obj.CurrentArtId;
                if (!artIdOpt.HasValue)
                {
                    var info = _protos.Get(obj.PrototypeNumber);
                    if (info != null) artIdOpt = info.CurrentArtId;
                }
                if (!artIdOpt.HasValue) { objUnresolved++; continue; }

                uint artId = artIdOpt.Value;
                // Portal art comes from the wall it occupies (door slot → swing door, window slot → window),
                // not the placeholder art stored on the portal object.
                if (obj.Type == ObjectType.Portal && wallByTile.TryGetValue((obj.TileX, obj.TileY), out uint wallAid))
                {
                    uint? derived = _portals.DeriveFromWall(wallAid, _walls.Resolve(wallAid));
                    if (derived.HasValue) artId = derived.Value;
                }
                int artType = ArtId.Type(artId);
                string path = ResolveObjectArt(artId);
                if (path == null || !_vfs.Exists(path)) { objUnresolved++; continue; }

                if (HideProjectiles && artType == ArtId.TypeScenery && IsProjectileArt(path)) continue;

                // Critters are multi-rotation animated art (pick the facing); walls need the engine's
                // per-rotation hotspot shift + in-place flip; scenery and portals draw their current state
                // frame (art-id bits 14–18) with the raw frame hotspot; everything else is a plain frame-0 sprite.
                Sprite sprite;
                if (artType == ArtId.TypeCritter)
                    sprite = GetCritterSprite(path, CritterArtResolver.RotationOf(artId), 0, CritterArtResolver.PaletteOf(artId));
                else if (artType == ArtId.TypeWall)
                    sprite = GetWallSprite(path, (int)((artId >> 11) & 7));
                else if (artType == ArtId.TypePortal)
                {
                    int prot = (int)((artId >> 11) & 7);
                    sprite = GetPortalSprite(path, prot, (int)((artId >> ArtFrameShift) & 0x1F), PortalFlip(prot));
                }
                else if (artType is ArtId.TypeScenery or ArtId.TypeContainer)
                    sprite = GetStateFrameSprite(path, (int)((artId >> ArtFrameShift) & 0x1F));
                else
                    sprite = GetSprite(path);
                if (sprite == null) { objUnresolved++; continue; }

                int gx = offX + obj.TileX, gy = offY + obj.TileY;
                Vector3 pos = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                    + IsoProjection.ScreenOffset(obj.OffsetX, obj.OffsetY, PixelsPerUnit);
                // Two walls can share a tile (a corner: a face piece + a corner piece). Sub-order them
                // so the front (S/E, rotations {2,3,4,5}) draws over the back (N/W, {0,1,6,7}) wall,
                // instead of tying at (gx+gy)*2+1 and hiding one behind the other arbitrarily.
                int order = (gx + gy) * 2 + 1;
                if (obj.Type == ObjectType.Wall)
                {
                    int rot = (int)((artId >> 11) & 7);
                    order = (gx + gy) * 2 + (rot >= 2 && rot <= 5 ? 1 : 0);
                }
                var sr = Place($"{obj.Type}_{obj.TileX}_{obj.TileY}", parent, sprite, pos, order, staged: true);
                if (obj.Type == ObjectType.Wall)
                {
                    wallsCount++;
                    // Walls block movement (the engine blocks per-edge in object_traversal_is_blocked; we
                    // approximate per-tile). Only the OPENING centre pieces of a doorway/archway are passable
                    // gaps (d*a/d*b/d6* and the doorless p* arch centres) — a closed door re-blocks its own
                    // leaf below. Everything else — jambs, corners, solid wall, window panes — blocks.
                    if (!IsPortalOpeningPiece((int)((artId >> 14) & 0x3F)))
                        blocking = true;
                    // Cardinal directions 1 & 3 (rotation/2) are drawn mirrored (engine flag); the
                    // hotspot shift is already baked into GetWallSprite, only the mirror remains.
                    int cardinal = (int)((artId >> 11) & 7) / 2;
                    sr.flipX = (cardinal == 1 || cardinal == 3);
                    // Walls occlude the point lights (ShadowCaster2D auto-boxes from the sprite bounds).
                    if (CastShadows) { var sc = sr.gameObject.AddComponent<ShadowCaster2D>(); sc.castsShadows = true; sc.selfShadows = false; }
                }
                else if (obj.Type == ObjectType.Portal)
                {
                    portalsCount++;
                    // Hotspot shift + cardinal-1/3 mirror are baked into the sprite by GetPortalSprite
                    // (engine tig_art_frame_data) — no SpriteRenderer.flipX here.
                    if (LogPortals)
                        Debug.Log($"[Portal] '{ResolveName(obj)}' tile=({gx},{gy}) " +
                                  $"{(((artId >> 10) & 1) == 1 ? "WINDOW" : "door")} num={(int)((artId >> 19) & 0x1FF)} " +
                                  $"rot={(int)((artId >> 11) & 7)} frame={(int)((artId >> 14) & 0x1F)} frames={PortalFrameCount(path)} " +
                                  $"aid=0x{artId:X8} off=({obj.OffsetX},{obj.OffsetY}) path={path}", this);
                }
                else if (obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc) crittersCount++;
                else if (obj.Type == ObjectType.Container) containersCount++;
                else if (IsItem(obj.Type)) groundItemsCount++;
                else if (obj.Type == ObjectType.Scenery)
                {
                    sceneryCount++;
                    if (_additiveMaterial != null && IsAdditiveArt(path))
                    {
                        sr.sharedMaterial = _additiveMaterial; // lamp halo / glow → additive, no black oreol
                        sr.sortingOrder += 2;                  // draw the glow over the lamp/post it sits on
                    }
                    else
                        sr.color = new Color(SceneryBrightness, SceneryBrightness, SceneryBrightness, 1f);

                    int sceneryFlags = obj.SceneryFlags ?? _protos.Get(obj.PrototypeNumber)?.SceneryFlags ?? 0;
                    int objFlags = obj.Flags ?? _protos.Get(obj.PrototypeNumber)?.Flags ?? 0;

                    TryAnimateSprite(sr, path, gx, gy, (uint)sceneryFlags);

                    // Nocturnal scenery (lit lamps/glows) is off by day, on at night (engine sub_4DDD90);
                    // plain OF_OFF scenery is hidden. Both via the OSCF_NOCTURNAL / OF_OFF flags.
                    if ((sceneryFlags & OSCF_Nocturnal) != 0) nocturnal = true;
                    else if ((objFlags & OF_Off) != 0) sr.gameObject.SetActive(false);
                }

                // Scenery & containers block their tile unless flagged passable (OF_NO_BLOCK) or disabled
                // (OF_OFF) — engine path.c blocks SCENERY/CONTAINER objects at the destination tile, so
                // fireplaces, bookshelves, chests, etc. stop the player; rugs/debris carry OF_NO_BLOCK.
                // (Walls/portals handled above; critters move, so we don't bake them into the static grid.)
                if (obj.Type == ObjectType.Scenery || obj.Type == ObjectType.Container)
                {
                    int blockFlags = obj.Flags ?? _protos.Get(obj.PrototypeNumber)?.Flags ?? 0;
                    if ((blockFlags & (OF_NoBlock | OF_Off)) == 0)
                        blocking = true;
                }

                var body = CreateWorldObject(sr, obj, gx, gy, artId, Saves.WorldDeltas.SectorObjectKey(sectorId, ordinal));
                staged.Add((body, obj, path, blocking, nocturnal));
            }

            layer.Ready = true;
            if (paced) yield return null;
            using var publish = PublishMarker.Auto();
            _wallsCount += wallsCount;
            _sceneryCount += sceneryCount;
            _portalsCount += portalsCount;
            _crittersCount += crittersCount;
            _containersCount += containersCount;
            _groundItemsCount += groundItemsCount;
            _objUnresolved += objUnresolved;
            parent.gameObject.SetActive(true);
            foreach (var entry in staged)
            {
                WorldObject body = entry.Body;
                Transform view = body.transform;
                Vector3 position = view.localPosition;
                position.z = _zCursor;
                _zCursor += 0.0001f;
                view.localPosition = position;
                if (entry.Nocturnal) _nocturnal?.Add(body.gameObject);
                if (entry.Blocking) BlockTile(body.Tile);
                TrySpawnObjectLight(entry.Record, body.Tile.x, body.Tile.y, parent, body.View, entry.Path);
                PublishWorldObject(body, entry.Record);
            }
        }

        // Mobile objects (NPCs, monsters, dynamic items) live in per-map ".mob" files — one object
        // record each, in the same format as the sector object list — NOT in the .sec. Their
        // OBJ_F_LOCATION is an absolute map tile; convert it relative to the centre sector's origin.
        // Pre-parse every .mob once and group the parsed objects by render-sector: located objects by
        // their own sector, inventory items by their holder's sector. Spread over frames (parse is heavy).
        private IEnumerator BuildMobileIndex()
        {
            var all = new List<ObjectInstance>();
            var oidToSector = new Dictionary<string, Vector2Int>();
            int n = 0;
            foreach (string mobPath in _vfs.EnumerateFiles(_mapFolder + "/"))
            {
                if (!mobPath.EndsWith(".mob")) continue;
                ObjectInstance obj;
                try
                {
                    byte[] bytes = _vfs.ReadAllBytes(mobPath);
                    int off = 0;
                    obj = ObjectInstanceReader.Read(bytes, ref off);
                    _scriptDb?.ApplyPlacementCorrections(mobPath, bytes, obj);
                }
                catch { continue; }
                all.Add(obj);
                if (obj.Location.HasValue)
                {
                    long loc = obj.Location.Value;
                    var sec = new Vector2Int((int)(loc & 0xFFFFFFFF) / SectorTiles - _centerCx,
                                             (int)((loc >> 32) & 0xFFFFFFFF) / SectorTiles - _centerCy);
                    IndexAdd(sec, obj);
                    string oid = ObjectInstance.OidKey(obj.Oid);
                    if (oid != null) oidToSector[oid] = sec;
                }
                if (++n % 400 == 0) yield return null;
            }
            foreach (ObjectInstance obj in all) // inventory items → their holder's sector
            {
                if (!obj.IsInInventory) continue;
                string parent = ObjectInstance.OidKey(obj.ParentOid);
                if (parent != null && oidToSector.TryGetValue(parent, out var sec)) IndexAdd(sec, obj);
            }
            Debug.Log($"Mobile index: {all.Count} objects across {_mobIndex.Count} sectors", this);
        }

        private void IndexAdd(Vector2Int sec, ObjectInstance obj)
        {
            if (!_mobIndex.TryGetValue(sec, out var list)) { list = new List<ObjectInstance>(); _mobIndex[sec] = list; }
            list.Add(obj);
        }

        // Renders one render-sector's mobiles (NPCs/monsters, containers, ground items) under <paramref
        // name="parent"/>, then wires its inventory items to their holders (all in the same sector group).
        private static bool AdvanceMobiles(IEnumerator build)
        {
            using var sample = MobilesMarker.Auto();
            return build.MoveNext();
        }

        private IEnumerator RenderSectorMobiles(Transform parent, int dx, int dy)
        {
            if (!_mobIndex.TryGetValue(new Vector2Int(dx, dy), out var list)) yield break;
            bool paced = IsSectorStreaming && !_transitioning;
            long deadline = paced ? SliceDeadline() : long.MaxValue;
            parent.gameObject.SetActive(false);
            var staged = new List<(WorldObject Body, ObjectInstance Record, string Path)>(list.Count);
            int originX = _centerCx * SectorTiles, originY = _centerCy * SectorTiles;
            var pendingItems = new List<WorldObject>();

            foreach (ObjectInstance obj in list)
            {
                if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
                {
                    yield return null;
                    deadline = SliceDeadline();
                }
                uint? artIdOpt = obj.CurrentArtId ?? _protos.Get(obj.PrototypeNumber)?.CurrentArtId;
                if (obj.IsInInventory)
                {
                    if (IsItem(obj.Type))
                    {
                        WorldObject it = CreateInventoryItem(parent, obj, artIdOpt ?? 0);
                        if (it) staged.Add((it, obj, null));
                    }
                    continue;
                }
                if (!obj.Location.HasValue || !artIdOpt.HasValue) continue;
                long loc = obj.Location.Value;
                int absX = (int)(loc & 0xFFFFFFFF), absY = (int)((loc >> 32) & 0xFFFFFFFF);
                uint artId = artIdOpt.Value;
                int gx = absX - originX, gy = absY - originY;
                Vector3 posv = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                    + IsoProjection.ScreenOffset(obj.OffsetX, obj.OffsetY, PixelsPerUnit);

                int npcArtType = ArtId.Type(artId);
                if (npcArtType == ArtId.TypeCritter || npcArtType == ArtId.TypeMonster || npcArtType == ArtId.TypeUniqueNpc)
                {
                    string artPath = ResolveObjectArt(artId);
                    if (artPath == null || !_vfs.Exists(artPath)) continue;
                    int rotation = CritterArtResolver.RotationOf(artId);
                    (Sprite[] frames, float fps) = GetCritterAnimation(artPath, rotation, CritterArtResolver.PaletteOf(artId));
                    if (frames == null || frames.Length == 0 || frames[0] == null) continue;
                    var sr = Place($"NPC_{absX}_{absY}", parent, frames[0], posv, (gx + gy) * 2 + 2);
                    if (frames.Length > 1)
                        sr.gameObject.AddComponent<SpriteFrameAnimator>().Init(frames, fps, 0, artId);
                    if (EnableShadows) sr.gameObject.AddComponent<CritterShadow>().Init(_timeOfDay, _lightCuller);
                    staged.Add((CreateWorldObject(sr, obj, gx, gy, artId, null), obj, null));
                    _crittersCount++;
                }
                else
                {
                    string path = ResolveObjectArt(artId);
                    if (path == null || !_vfs.Exists(path)) { _objUnresolved++; continue; }
                    // Scenery and containers draw their current state frame.
                    Sprite sprite = ArtId.Type(artId) is ArtId.TypeScenery or ArtId.TypeContainer
                        ? GetStateFrameSprite(path, (int)((artId >> ArtFrameShift) & 0x1F))
                        : GetSprite(path);
                    if (sprite == null) { _objUnresolved++; continue; }
                    var sr = Place($"{obj.Type}_{absX}_{absY}", parent, sprite, posv, (gx + gy) * 2 + 1);
                    if (_additiveMaterial != null && IsAdditiveArt(path)) sr.sharedMaterial = _additiveMaterial; // glow → additive
                    staged.Add((CreateWorldObject(sr, obj, gx, gy, artId, null), obj, path));
                    if (obj.Type == ObjectType.Container) _containersCount++;
                    else if (IsItem(obj.Type)) _groundItemsCount++;
                }
            }
            if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) yield return null;
            parent.gameObject.SetActive(true);
            foreach (var entry in staged)
            {
                WorldObject body = entry.Body;
                ObjectInstance obj = entry.Record;
                if (obj.IsInInventory)
                {
                    // A save change or earlier duplicate may have claimed this ID during staging.
                    if (_worldItems.Owns(body.Oid) || _worldState.ByOid(body.Oid) || !_worldDeltas.OnMaterialized(body, _mapFolder))
                    {
                        Destroy(body.gameObject);
                        continue;
                    }
                    Character.SpellResources.Track(body);
                    _worldState.RegisterByOid(body);
                    pendingItems.Add(body);
                    continue;
                }

                Vector2Int tile = body.Tile;
                PublishWorldObject(body, obj);
                if (entry.Path == null) continue;
                if (obj.Type == ObjectType.Scenery)
                    TryAnimateSprite(body.View, entry.Path, tile.x, tile.y, body.SceneryFlags);
                TrySpawnObjectLight(obj, tile.x, tile.y, parent, body.View, entry.Path);
            }

            foreach (WorldObject item in pendingItems)
            {
                WorldObject holder = _worldState.ByOid(item.ParentOid);
                List<WorldObject> inv = holder?.EnsureInventory();
                // Dedup by OID: an inventory item can be indexed under both its (stale) own location and its
                // holder's sector, so it may be created twice for one sector. Add once; destroy the extra.
                if (inv != null && (item.Oid == null || !inv.Exists(i => i.Oid == item.Oid)))
                {
                    inv.Add(item);
                    item.transform.SetParent(holder.transform, false);
                }
                else
                {
                    // holder == null is a real drop (item lost); the inv.Exists case is the expected dedup of the
                    // double-indexed copy — only worth flagging the former.
                    if (LogHeartbeats && holder == null)
                        Debug.Log($"[Loot] '{item?.DisplayName}' dropped → holder not loaded (parent {item?.ParentOid})", this);
                    if (item) { _worldState.Deregister(item); Destroy(item.gameObject); }
                }
            }
            // Now that this sector's authored inventory is grouped under its holders, swap each just-recruited
            // follower's authored gear for his saved overlay (must run AFTER grouping, or the group pass re-adds
            // the authored items over the restored ones).
            if (_followersToRestore.Count > 0)
            {
                foreach (WorldObject fb in _followersToRestore) RestoreFollowerInventory(fb);
                _followersToRestore.Clear();
            }
            RebindFollowerControllers();
        }

        private readonly List<WorldObject> _followersToRestore = new List<WorldObject>(); // recruited this sector-load

        // All sprites of a critter animation (one .art file = one anim) for a given facing rotation.
        // Missing/undecodable art yields an EMPTY frame array — every caller already guards on
        // `frames == null || frames.Length == 0`, so an empty array reads the same as the old null.
        private (Sprite[], float) GetCritterAnimation(string path, int rotation, int palette = 0)
            => _art != null ? _art.CritterAnimation(path, rotation, palette) : (System.Array.Empty<Sprite>(), 0f);

        // Display name for an object: OBJ_F_DESCRIPTION (instance, else prototype) → description.mes
        // (or gamedesc.mes for module ids ≥ 30000), mirroring engine object_name's base case.
        private string ResolveName(ObjectInstance obj)
        {
            int? desc = obj.Description;
            if (!desc.HasValue) desc = _protos.Get(obj.PrototypeNumber)?.Description;
            if (!desc.HasValue) return null;
            MesFile mes = desc.Value < 30000 ? _descriptionMes : _gameDescMes;
            return mes?.Get(desc.Value);
        }

        internal static bool IsItem(ObjectType t) => t >= ObjectType.Weapon && t <= ObjectType.Generic;

        // ── Hover rollover — the rotwin info block (engine intgame_examine_object, ui/intgame.c). Each object
        // type shows a different set of fields; this is the text-only port (the engine also draws a portrait +
        // HP/fatigue bars). WALL/PROJECTILE show nothing (the engine skips them). Labels/strings come from
        // mes/intgame.mes; reaction names from mes/reaction.mes (order Love(0)…Hatred(6)).
        private const uint SceneryMarksTownMap = 0x8; // OSCF_MARKS_TOWNMAP
        private static readonly string[] ReactionNames =
            { "Love", "Amiable", "Courteous", "Neutral", "Suspicious", "Dislike", "Hatred" };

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
                    return RolloverItem(obj);
            }
        }

        // Critter panel: name, then either "Dead", or reaction (NPC) + level + HP. HP is cur/max for your own
        // critter and followers, a percentage for everyone else (engine intgame_examine_critter).
        private string RolloverCritter(WorldObject obj)
        {
            var sb = new System.Text.StringBuilder(obj.EffectiveName ?? "");
            if (obj.IsDead) { sb.Append("\nDead"); return sb.ToString(); }

            Character.Critter cr = obj.EnsureCritter();
            if (obj.Type == ObjectType.Npc && cr is Character.NpcCharacter npc)
            {
                // While the player prowls, the line tells how safe it is from this NPC (intgame.c:6448).
                string prowling = ProwlingStateLine(obj);
                int raw = Character.ReputationRules.EffectiveReaction(npc, _localPlayer?.Character);
                sb.Append(prowling != null ? "\n" + prowling : $"\nReaction: {raw} ({ReactionName(raw)})");
            }
            if (cr != null)
            {
                sb.Append($"\nLevel: {Mathf.Max(1, cr.Level)}");
                int cur = cr.Stats.Hp, max = cr.Stats.MaxHp;
                bool own = obj == _playerObject || obj.IsFollower;
                sb.Append(own ? $"\nHP: {cur}/{max}" : $"\nHP: {(max > 0 ? Mathf.RoundToInt(100f * cur / max) : 0)}%");
            }
            return sb.ToString();
        }

        // reaction_translate thresholds (game/reaction.c): ≤0 Hatred … >100 Love.
        private static string ReactionName(int r)
        {
            int i = r <= 0 ? 6 : r <= 20 ? 5 : r <= 40 ? 4 : r <= 60 ? 3 : r <= 80 ? 2 : r <= 100 ? 1 : 0;
            return ReactionNames[i];
        }

        // Item panel: name, a quantity line for stacks (gold/ammo), and the weight (engine intgame_examine_item —
        // weapon/armour stat lines and magic power are a later pass).
        private string RolloverItem(WorldObject obj)
        {
            var sb = new System.Text.StringBuilder(obj.DisplayName ?? "");
            if (obj.Type == ObjectType.Gold && obj.GoldQuantity > 0) sb.Append($"\nQuantity: {obj.GoldQuantity}");
            else if (obj.Type == ObjectType.Ammo && obj.AmmoQuantity > 0) sb.Append($"\nQuantity: {obj.AmmoQuantity}");
            int weight = obj.Weight > 0 ? obj.Weight : (_protos?.Get(obj.PrototypeNumber)?.Weight ?? 0);
            if (weight > 0) sb.Append($"\nWeight: {weight} stone");
            return sb.ToString();
        }

        // An item that lives inside an inventory: a WorldObject with no map sprite (inactive GameObject),
        // tracked only in the OID index so it can be grouped under its holder and shown when looting.
        private WorldObject CreateInventoryItem(Transform parent, ObjectInstance obj, uint artId)
        {
            string oid = ObjectInstance.OidKey(obj.Oid);
            if (_worldItems.Owns(oid) || _worldState.ByOid(oid)) return null;
            var go = new GameObject($"Item_{obj.PrototypeNumber}");
            go.transform.SetParent(parent, false);
            go.SetActive(false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = obj.Type;
            wo.ArtId = artId;
            wo.DisplayName = ResolveName(obj);
            wo.PrototypeNumber = obj.PrototypeNumber;
            wo.InvLocation = obj.InvLocation;
            ObjectProtoInfo proto = _protos.Get(obj.PrototypeNumber);
            InitializeItemData(wo, obj, proto);
            NameKey(wo);
            wo.Oid = ObjectInstance.OidKey(obj.Oid);
            wo.ParentOid = ObjectInstance.OidKey(obj.ParentOid);
            // The inventory icon is the item art at the "inventory" disposition (a compact, cell-shaped
            // frame) — not the ground art. The .pro stores OBJ_F_ITEM_INV_AID as 0 (the engine derives it),
            // so derive it ourselves: take the ground art id and set its disposition to inventory.
            uint? invAid = obj.InvAid ?? _protos.Get(obj.PrototypeNumber)?.InvAid;
            if ((!invAid.HasValue || invAid.Value == 0) && ArtId.Type(artId) == ArtId.TypeItem)
                invAid = ArtId.WithItemDisposition(artId, ArtId.ItemDispositionInventory);

            string iconPath = null;
            if (invAid.HasValue && invAid.Value != 0)
            {
                string p = ResolveObjectArt(invAid.Value);
                if (p != null && _vfs.Exists(p)) iconPath = p;
            }
            if (iconPath == null) iconPath = ResolveObjectArt(artId); // fall back to the ground art
            // Centered pivot (full rect) — this is a UI icon, not a world sprite anchored on its hotspot.
            if (iconPath != null && _vfs.Exists(iconPath)) wo.DeferIcon(_art, iconPath);
            return wo;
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
        private const int BasicPrototypeOffset = 20;

        /// <summary>Creates an item from a <c>BP_*</c> basic prototype number (engine
        /// <c>object_create(sub_4685A0(bp), …)</c>).</summary>
        private WorldObject CreateItemFromBasicPrototype(int basicPrototype, string oid = null)
            => CreateItemFromProto(basicPrototype + BasicPrototypeOffset, -1, oid);

        // Starting gear, created items and restored records share this path. A restored record keeps its OID.
        private WorldObject CreateItemFromProto(int protoNum, int invLocation, string oid = null, Transform parent = null)
        {
            ObjectProtoInfo proto = _protos?.Get(protoNum);
            if (proto == null || !IsItem(proto.Type)) return null;
            uint artId = proto.CurrentArtId;

            // Art may be missing in a module. A valid item still exists and uses a one-cell footprint.
            uint? invAid = proto.InvAid;
            if ((!invAid.HasValue || invAid.Value == 0) && ArtId.Type(artId) == ArtId.TypeItem)
                invAid = ArtId.WithItemDisposition(artId, ArtId.ItemDispositionInventory);
            string iconPath = null;
            if (_vfs != null)
            {
                if (invAid.HasValue && invAid.Value != 0) iconPath = ExistingArt(ResolveObjectArt(invAid.Value));
                iconPath ??= ExistingArt(ResolveObjectArt(artId));
            }

            var go = new GameObject($"StartItem_{protoNum}");
            go.transform.SetParent(parent ? parent : (_player ? _player.transform : transform), false);
            go.SetActive(false);
            var wo = go.AddComponent<WorldObject>();
            wo.Type = proto.Type;
            wo.ArtId = artId;
            wo.PrototypeNumber = protoNum;
            wo.InvLocation = invLocation;
            InitializeItemData(wo, null, proto);
            wo.DisplayName = proto.Description.HasValue
                ? (proto.Description.Value < 30000 ? _descriptionMes : _gameDescMes)?.Get(proto.Description.Value)
                : null;
            NameKey(wo);
            wo.Oid = oid ?? $"START_{protoNum}_{invLocation}";
            wo.DeferIcon(_art, iconPath);
            _worldState?.RegisterByOid(wo);
            return wo;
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
                if (p == null || !IsItem(p.Type)) continue;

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

        // Creates the runtime WorldObject for a placed object and registers it in the world state.
        // <paramref name="sectorKey"/> names an object that came out of a sector's own list: most of those
        // (walls, scenery, portals, traps) carry no object id, and the key stands in for it.
        private WorldObject CreateWorldObject(SpriteRenderer sr, ObjectInstance obj, int gx, int gy, uint artId, string sectorKey)
        {
            var wo = sr.gameObject.AddComponent<WorldObject>();
            ObjectProtoInfo statProto = _protos.Get(obj.PrototypeNumber);
            wo.Type = obj.Type;
            wo.Tile = new Vector2Int(gx, gy);
            wo.ArtId = artId;
            wo.DisplayName = ResolveName(obj);
            wo.PrototypeNumber = obj.PrototypeNumber;
            // OBJ_F_CRITTER_DESCRIPTION_UNKNOWN — shown until the PC has met the critter (engine
            // critter_description_get: "Half Elf Priest" until you talk to Arbalah, then her name).
            if (obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc)
            {
                int? unk = obj.DescriptionUnknown ?? statProto?.DescriptionUnknown;
                if (unk.HasValue)
                    wo.UnknownName = (unk.Value < 30000 ? _descriptionMes : _gameDescMes)?.Get(unk.Value);
            }
            wo.NameIndex = obj.NameIndex ?? statProto?.NameIndex ?? 0; // OBJ_F_NAME (unique NPCs set it on the instance)
            // Dialog scripts usually live on the prototype, not the instance — fall back to it.
            wo.DialogNum = obj.DialogNum != 0 ? obj.DialogNum : (statProto?.DialogNum ?? 0);
            wo.ReactionBase = obj.ReactionBase ?? statProto?.ReactionBase ?? 50; // dialog reaction
            wo.Portrait = obj.Portrait ?? statProto?.Portrait ?? 0; // party-UI portrait id
            // Real stats: instance override (rare) else the prototype's authored base stats (the common case).
            if (!IsItem(wo.Type)) SetRouteObjectLight(wo, obj, statProto);
            wo.Material = obj.Material ?? statProto?.Material ?? 0;
            wo.SoundEffect = obj.SoundEffect ?? statProto?.SoundEffect ?? 0;
            wo.SpellFlags = obj.SpellFlags ?? statProto?.SpellFlags ?? 0;
            wo.ObjectFlags = (uint)(obj.Flags ?? statProto?.Flags ?? 0);
            wo.PortalFlags = (uint)(obj.PortalFlags ?? statProto?.PortalFlags ?? 0);
            wo.ContainerFlags = (uint)(obj.ContainerFlags ?? statProto?.ContainerFlags ?? 0);
            wo.SceneryFlags = (uint)(obj.SceneryFlags ?? statProto?.SceneryFlags ?? 0);
            wo.TrapFlags = (uint)(obj.TrapFlags ?? statProto?.TrapFlags ?? 0);
            wo.DestroyedArtId = obj.DestroyedArtId ?? statProto?.DestroyedArtId ?? uint.MaxValue;
            wo.SceneryRespawnDelay = obj.SceneryRespawnDelay ?? statProto?.SceneryRespawnDelay ?? 0;
            wo.CritterFlags2 = (uint)(obj.CritterFlags2 ?? statProto?.CritterFlags2 ?? 0);
            wo.ManaStore = obj.ManaStore ?? statProto?.ManaStore ?? 0;
            wo.ItemFlags = obj.ItemFlags ?? statProto?.ItemFlags ?? 0;
            wo.ItemComplexity = obj.ItemComplexity ?? statProto?.ItemComplexity ?? 0;
            wo.ExperienceWorth = obj.ExperienceWorth ?? statProto?.ExperienceWorth ?? 0;
            wo.ExperiencePool = obj.ExperiencePool ?? statProto?.ExperiencePool ?? 0;
            // Merchant data: the barter markup % and the store container this NPC trades from (engine
            // critter_substitute_inventory_get — barter shows the store's goods, not the NPC's own pack),
            // plus the sale-veto script and the override dlg that carries per-NPC barter chatter.
            wo.RetailPriceMultiplier = obj.RetailPriceMultiplier ?? statProto?.RetailPriceMultiplier ?? 0;
            wo.SubstituteInventoryOid = ObjectInstance.OidKey(obj.SubstituteInventoryOid);
            wo.InventorySource = obj.InventorySource ?? statProto?.InventorySource ?? 0;
            wo.GeneratorData = obj.GeneratorData ?? 0;
            wo.BuyObjectScriptNum = obj.BuyObjectScriptNum != 0 ? obj.BuyObjectScriptNum : (statProto?.BuyObjectScriptNum ?? 0);
            wo.DialogOverrideNum = obj.DialogOverrideNum != 0 ? obj.DialogOverrideNum : (statProto?.DialogOverrideNum ?? 0);
            // Hostility data (ai_check_kos): ONF flags, the ai_params row, social class, faction, KOS veto script.
            wo.NpcFlags = obj.NpcFlags ?? statProto?.NpcFlags ?? 0;
            wo.Waypoints = obj.Waypoints;
            wo.WaypointCurrent = obj.WaypointCurrent ?? 0;
            wo.NpcWait = obj.NpcWait ?? statProto?.NpcWait ?? 0;
            wo.CombatMemory = Saves.NpcCombatMemory.From(obj.CombatFocus ?? statProto?.CombatFocus,
                obj.LastAttacker ?? statProto?.LastAttacker, obj.EnemyOids ?? statProto?.EnemyOids);
            wo.FleeingFromOid = ObjectInstance.OidKey(obj.FleeingFrom ?? statProto?.FleeingFrom);
            wo.LeaderOid = ObjectInstance.OidKey(obj.NpcLeader ?? statProto?.NpcLeader);
            List<string> followerOids = obj.FollowerOids ?? statProto?.FollowerOids;
            wo.FollowerOids = followerOids != null ? new List<string>(followerOids) : null;
            wo.LockDifficulty = obj.LockDifficulty ?? statProto?.LockDifficulty ?? 0;
            wo.NotifyNpc = obj.NotifyNpc ?? statProto?.NotifyNpc ?? 0;
            wo.KeyId = obj.KeyId ?? statProto?.KeyId ?? 0;
            wo.HpPoints = obj.HpPoints ?? statProto?.HpPoints ?? 0;
            wo.HpAdjustment = obj.HpAdjustment ?? statProto?.HpAdjustment ?? 0;
            wo.FatiguePoints = obj.FatiguePoints ?? statProto?.FatiguePoints ?? 0;
            wo.FatigueAdjustment = obj.FatigueAdjustment ?? statProto?.FatigueAdjustment ?? 0;
            wo.AutoLevelScheme = obj.AutoLevelScheme ?? statProto?.AutoLevelScheme ?? 0;
            wo.CritterFlags = obj.CritterFlags ?? statProto?.CritterFlags ?? 0;
            wo.AiPacket = obj.AiData ?? statProto?.AiData ?? 0;
            wo.SocialClass = obj.SocialClass ?? statProto?.SocialClass ?? 0;
            wo.Origin = obj.Origin ?? statProto?.Origin ?? 0;
            wo.Faction = obj.Faction ?? statProto?.Faction ?? 0;
            // Day/night home tiles (ai_standpoints_process) + the map the standpoints live on.
            wo.StandpointDay = obj.StandpointDay ?? statProto?.StandpointDay ?? 0;
            wo.StandpointNight = obj.StandpointNight ?? statProto?.StandpointNight ?? 0;
            wo.TeleportMap = obj.TeleportMap ?? statProto?.TeleportMap ?? 0;
            wo.WillKosScriptNum = obj.WillKosScriptNum != 0 ? obj.WillKosScriptNum : (statProto?.WillKosScriptNum ?? 0);
            wo.StatBase = obj.StatBase ?? statProto?.StatBase;
            // The effect list is one field with its causes beside it: a placed object that has its own
            // replaces the prototype's whole (Sebastian's prototype says half-orc, his object human).
            wo.AuthoredEffects = obj.Effects ?? statProto?.Effects;
            wo.AuthoredEffectCauses = obj.Effects != null ? obj.EffectCauses ?? statProto?.EffectCauses : statProto?.EffectCauses;
            wo.SpellTech = obj.SpellTech ?? statProto?.SpellTech;
            wo.BasicSkills = obj.BasicSkills ?? statProto?.BasicSkills;
            wo.TechSkills = obj.TechSkills ?? statProto?.TechSkills;
            wo.Resistances = obj.Resistances ?? statProto?.Resistances;
            wo.NaturalDamage = obj.NaturalDamage ?? statProto?.NaturalDamage;
            wo.UnarmedBonusDamage = obj.UnarmedBonusDamage ?? statProto?.UnarmedBonusDamage;
            wo.ArmorAc = obj.ArmorAc ?? statProto?.ArmorAc;
            wo.ArmorResist = obj.ArmorResist ?? statProto?.ArmorResist;

            wo.UseScriptNum = obj.UseScriptNum != 0 ? obj.UseScriptNum : (statProto?.UseScriptNum ?? 0);
            wo.ExamineScriptNum = obj.ExamineScriptNum != 0 ? obj.ExamineScriptNum : (statProto?.ExamineScriptNum ?? 0);
            wo.HeartbeatScriptNum = obj.HeartbeatScriptNum != 0 ? obj.HeartbeatScriptNum : (statProto?.HeartbeatScriptNum ?? 0);
            wo.FirstHeartbeatScriptNum = obj.FirstHeartbeatScriptNum != 0 ? obj.FirstHeartbeatScriptNum : (statProto?.FirstHeartbeatScriptNum ?? 0);
            wo.ResurrectScriptNum = obj.ResurrectScriptNum != 0 ? obj.ResurrectScriptNum : (statProto?.ResurrectScriptNum ?? 0);
            wo.DyingScriptNum = obj.DyingScriptNum != 0 ? obj.DyingScriptNum : (statProto?.DyingScriptNum ?? 0);
            wo.EnterCombatScriptNum = obj.EnterCombatScriptNum != 0 ? obj.EnterCombatScriptNum : (statProto?.EnterCombatScriptNum ?? 0);
            wo.NewSectorScriptNum = obj.NewSectorScriptNum != 0 ? obj.NewSectorScriptNum : (statProto?.NewSectorScriptNum ?? 0);
            wo.View = sr;
            wo.Blocks = obj.Type == ObjectType.Wall;
            // Non-pickable background (trees, bushes, ground clutter): the engine's cursor passes through anything
            // flagged OF_CLICK_THROUGH (target.c) — no highlight, no rollover, no click. Effective flags = instance else proto.
            wo.ClickThrough = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_ClickThrough) != 0;
            // Authored OF_OFF: the object starts hidden (the engine draws/ticks it only once a script or its
            // own gate heartbeat toggles it on — e.g. Arbalah, hidden until the Brehgo quest reveals her).
            // 336 shipped NPC mobs carry this; we previously honoured it for scenery only, so authored-off
            // NPCs wrongly rendered (a big part of the "overcrowded map" look). A saved delta overrides below.
            wo.Off = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_Off) != 0;
            wo.Invulnerable = ((obj.Flags ?? statProto?.Flags ?? 0) & OF_Invulnerable) != 0;
            wo.IsOpen = obj.Type == ObjectType.Portal && ((artId >> 14) & 0x1F) != 0; // portal frame ≠ 0 = open
            if (obj.Type == ObjectType.Portal)
                wo.PortalOpenable = PortalFrameCount(ResolveObjectArt(artId)) > 1; // single-frame = "Non Opening"
            wo.ReRender = ReRenderObject;
            wo.Oid = ObjectInstance.HasObjectId(obj.Oid) ? ObjectInstance.OidKey(obj.Oid) : sectorKey;
            wo.ParentOid = ObjectInstance.OidKey(obj.ParentOid);
            wo.HpDamage = obj.HpDamage; // damage taken; applied to current HP when the Critter is built (spawn-wounded)
            if (IsItem(wo.Type))
            {
                InitializeItemData(wo, obj, statProto);
                NameKey(wo);
            }
            else InitializeScriptAttachments(wo, obj, statProto);

            return wo;
        }

        private void PublishWorldObject(WorldObject wo, ObjectInstance obj)
        {
            SpriteRenderer sr = wo.View;
            uint artId = wo.ArtId;
            int gx = wo.Tile.x, gy = wo.Tile.y;
            if (wo.Type == ObjectType.Npc && !string.IsNullOrEmpty(wo.Oid) && _worldActors.ContainsKey(wo.Oid))
            {
                Destroy(sr.gameObject);
                return;
            }
            if (IsItem(obj.Type) && (_worldItems.Owns(ObjectInstance.OidKey(obj.Oid)) ||
                _worldState.ByOid(ObjectInstance.OidKey(obj.Oid))))
            {
                Destroy(sr.gameObject);
                return;
            }
            // Fire the first heartbeat ASAP so already-dead crash bodies resolve to corpses essentially at load
            // (the engine's random 0–5s jitter just spreads AI load; objects already stream in across frames).
            if (wo.HeartbeatScriptNum != 0 || wo.FirstHeartbeatScriptNum != 0)
                wo.NextHeartbeat = Time.time;
            if (wo.LightArtId != 0) wo.LightStartTime = Time.time;
            WorldObject existingSpellObject = _worldState.ByOid(wo.Oid);
            if (existingSpellObject && _pinnedSpellObjects.Contains(existingSpellObject))
            {
                RebindPinnedSpellObject(existingSpellObject, _loadingHandle, new Vector2Int(gx, gy));
                Destroy(sr.gameObject);
                return;
            }
            // Save overlay (documentation_unity/saves.md — engine base-then-save): snapshot the authored baseline,
            // then apply any saved delta; a consumed / player-carried object doesn't materialize at all.
            if (!_worldDeltas.OnMaterialized(wo, _mapFolder)) { Destroy(sr.gameObject); return; }
            QueueStoredCombatFocus(wo);
            TrackSceneryRespawn(wo);
            TrackLockTimer(wo);
            TrackRestock(wo);
            TrackDecay(wo);
            RelinkBedOccupant(wo);
            if (wo.View && (wo.ObjectFlags & 0x100u) != 0) wo.View.enabled = false; // OF_DONTDRAW (a sleeper in its bed)
            Character.SpellResources.Track(wo);
            ApplyPermanentSpellState(wo);
            if ((wo.ObjectFlags & SpottedTrapFlag) != 0) ShowTrapMarker(wo);
            if (wo.Type == ObjectType.Npc && !wo.IsDead) _sim?.Register(wo.EnsureCritter());
            if (wo.ArtId != artId)
            {
                artId = wo.ArtId; // the delta carried an art change (an opened door, a swapped frame, …)
                Sprite deltaSprite = ReRenderObject(wo);
                if (deltaSprite != null) sr.sprite = deltaSprite;
                wo.IsOpen = wo.Type == ObjectType.Portal && ((wo.ArtId >> 14) & 0x1F) != 0; // recompute post-delta
            }
            if (wo.Tile.x != gx || wo.Tile.y != gy)
            {
                // The delta moved it — a corpse rests where it fell, a follower holds its spot.
                sr.transform.position = IsoProjection.TileToWorld(wo.Tile.x, wo.Tile.y, PixelsPerUnit);
                wo.SortAt((wo.Tile.x + wo.Tile.y) * 2 + 1); // the moving-critter sort convention
            }

            _worldState.Register(wo);
            TrackSceneryFire(wo);
            _worldState.RegisterByOid(wo);
            _loadingHandle?.Objects.Add(wo);

            // Crash-site bodies are placed dead in the data (OBJ_F_HP_DAMAGE ≥ max HP — the 32000 kill sentinel),
            // not killed by a script — and saved kills arrive the same way via the delta. The engine renders
            // them as corpses from that dead state (critter_is_dead = hp_current ≤ 0). Mark + pose them so
            // they read as lootable bodies (e.g. Isaac Zapruder + the camera).
            if ((obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc) && (wo.IsDead || wo.HpDamage >= DeadHpDamage))
            {
                wo.IsDead = true;
                // Critters are created force-stood (a 1-frame STAND art means NO SpriteFrameAnimator was added),
                // so ensure one exists, then pose the corpse the way the engine renders the dead (anim.c): the
                // FALL_DOWN art at its last frame.
                var sfa = sr.GetComponent<SpriteFrameAnimator>() ?? sr.gameObject.AddComponent<SpriteFrameAnimator>();
                Arcanum.Runtime.Combat.CombatAnim.SetCorpse(sfa, this, artId, CritterArtResolver.RotationOf(artId));
            }
            else if (wo.Type == ObjectType.Npc)
            {
                // A follower travels detached from its home sector, so revisiting that map streams its authored
                // mob back in as a SECOND copy beside the carried one — drop the duplicate (else two Virgils).
                if (IsCarriedFollowerDuplicate(wo)) DespawnDuplicate(wo);
                // Otherwise a saved follower re-joins the party as its map object appears; his saved inventory
                // overlay replaces the authored mob gear AFTER this sector's items are grouped (below).
                else if (wo.IsFollower && wo.EnsureCritter() is Character.NpcCharacter follower)
                {
                    RecruitFollower(follower, restoring: true);
                    _followersToRestore.Add(wo);
                }
            }

            // A saved-off object (OnMaterialized set wo.Off from the delta) must DEACTIVATE its GameObject
            // too — the engine's SetObjectOff does both. Without this the object keeps Off set but renders:
            // the "present after reload" asymmetry. Live hides already go through SetObjectOff; this makes
            // reload match (documentation_unity/saves.md). (Off objects still TICK heartbeats — that's how authored-off
            // NPCs reveal themselves; see TickObjectHeartbeats.)
            if (wo.Off && wo.gameObject.activeSelf) wo.gameObject.SetActive(false);
            wo.RefreshSortBand();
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
            _worldState?.Deregister(body);
            foreach (SectorHandle h in _sectors.Values) h.Objects.Remove(body);
            _loadingHandle?.Objects.Remove(body);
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
            if (recs == null || recs.Count == 0 || _party == null || _worldState == null) return;
            foreach (Saves.FollowerRecord rec in new List<Saves.FollowerRecord>(recs))
            {
                if (string.IsNullOrEmpty(rec?.Oid) || _worldState.ByOid(rec.Oid)) continue;
                Vector2Int tile = _worldState.FindNearestWalkable(PlayerTile + new Vector2Int(1, 0));
                WorldObject body = SpawnSummon(rec.Proto, tile, stock: false);
                if (!body) { Debug.LogWarning($"[Save] couldn't respawn follower proto {rec.Proto}.", this); continue; }
                body.Oid = rec.Oid;
                body.NameIndex = rec.NameIndex;
                if (!string.IsNullOrEmpty(rec.DisplayName)) body.DisplayName = rec.DisplayName;
                body.Portrait = rec.Portrait;
                body.DialogNum = rec.DialogNum;
                body.HpDamage = rec.HpDamage;
                body.ExperienceWorth = rec.ExperienceWorth ?? _protos?.Get(rec.Proto)?.ExperienceWorth ?? 0;
                body.ExperiencePool = rec.ExperiencePool ?? _protos?.Get(rec.Proto)?.ExperiencePool ?? 0;
                body.ReactionBase = rec.Reaction;
                if (rec.Growth == null) ApplyAuthoredMobStats(body); // a save from before followers stored their stats
                else if (rec.Growth.Effects == null) ApplyAuthoredMobEffects(body); // … or their effect list
                if (rec.ArtId != 0 && rec.ArtId != body.ArtId)
                {
                    body.ArtId = rec.ArtId;
                    Sprite s = ReRenderObject(body);
                    if (s != null && body.View != null) body.View.sprite = s;
                }
                _worldState.RegisterByOid(body);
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
                    _worldState?.Deregister(it);
                    Destroy(it.gameObject);
                }
            holder.Inventory.Clear();
        }

        // Produces the sprite for a WorldObject's current art id (used when its state changes, e.g. a
        // door opening swaps the frame). Mirrors the per-type dispatch used at initial placement.
        private Sprite ReRenderObject(WorldObject wo)
        {
            string path = ResolveObjectArt(wo.ArtId);
            if (path == null || !_vfs.Exists(path)) return null;
            int artType = ArtId.Type(wo.ArtId);
            if (artType == ArtId.TypeCritter) return GetCritterSprite(path, CritterArtResolver.RotationOf(wo.ArtId), 0, CritterArtResolver.PaletteOf(wo.ArtId));
            if (artType == ArtId.TypeWall) return GetWallSprite(path, (int)((wo.ArtId >> 11) & 7));
            if (artType == ArtId.TypePortal)
            {
                int prot = (int)((wo.ArtId >> 11) & 7);
                return GetPortalSprite(path, prot, (int)((wo.ArtId >> ArtFrameShift) & 0x1F), PortalFlip(prot));
            }
            if (artType is ArtId.TypeScenery or ArtId.TypeContainer)
                return GetStateFrameSprite(path, (int)((wo.ArtId >> ArtFrameShift) & 0x1F));
            return GetSprite(path);
        }

        // Cardinal directions 1 & 3 (rotations {2,3,6,7}) draw mirrored — same rule as walls.
        private static bool PortalFlip(int rotation) => (rotation / 2) == 1 || (rotation / 2) == 3;

        // Portal sprite at a specific frame, anchored EXACTLY like the engine (tig_art_frame_data for
        // walls/portals): rotations {0,1,6,7} shift the hotspot by (-40,+20); the cardinal-1/3 mirror flips
        // the PIXELS in place and remaps hot_x → width - hot_x - 2 (NOT SpriteRenderer.flipX, which shifts
        // sprites whose hotspot sits outside the image — exactly the door-offset bug).
        private Sprite GetPortalSprite(string path, int rotation, int frame, bool flip)
            => _art?.Portal(path, rotation, frame, flip);

        // Wall sprite anchored with the engine's per-rotation hotspot shift baked into the pivot
        // (tig_art_frame_data): walls/portals at rotations {0,1,6,7} move the hotspot by (-40,+20).
        // The cardinal 1/3 mirror is left to SpriteRenderer.flipX in RenderObjects (the in-place
        // mirror regressed the village walls), so this returns the un-mirrored sprite.
        private Sprite GetWallSprite(string path, int rotation) => _art?.Wall(path, rotation);

        public bool IsCreatingCharacter { get; private set; }
        public event System.Action<bool> BootMenuChanged;
        private Character.RaceStatsResolver _raceStats;  // per-race stat modifiers parsed from effect.mes
        private System.Collections.Generic.List<Spell> _spellCatalog; // real spells parsed from data (null ⇒ use the demo trio)

        /// <summary>All parsed spells (the character sheet's spells page browses/buys from it); null until loaded.</summary>
        private List<Spell> _learnableSpellCatalog;
        public System.Collections.Generic.IReadOnlyList<Spell> SpellCatalog => _learnableSpellCatalog ?? _spellCatalog;
        private MesFile _effectMes; // rules/effect.mes — shared by race effects + spell EFFECT components
        private BlessCurseTable _blessTable, _curseTable; // mes/gamebless.mes + gamecurse.mes
        private MesFile _techMes; // mes/tech.mes — schematic learn messages (88/89)
        private MesFile _gdMale, _gdFemale; // mes/gd_pc2m|f.mes — generated dialog lines (goodbye/yes/no tokens)
        private MesFile _gdNpcM2M, _gdNpcM2F, _gdNpcF2M, _gdNpcF2F; // mes/gd_npc_*.mes — NPC barter chatter
        private AiParamsTable _aiParams; // rules/ai_params.mes — per-packet AI thresholds (KOS, flee, …)
        private Character.BackgroundLibrary _backgrounds; // chargen backgrounds parsed from backgrnd.mes + gameback.mes
        private Character.BackgroundLibrary.Background _playerBackground; // the PC's chosen background (for removal on change)

        /// <summary>The PC's chosen background (the logbook's Background page shows it); null if none.</summary>
        public Character.BackgroundLibrary.Background PlayerBackground => _playerBackground;

        /// <summary>The parsed chargen backgrounds (the creation window's stepper browses them).</summary>
        public Character.BackgroundLibrary Backgrounds => _backgrounds;

        /// <summary>The PC's chosen name (dialog @pcname@ reads the body's DisplayName).</summary>
        public string PlayerName => _playerObject ? _playerObject.DisplayName : null;

        /// <summary>The PC's chosen portrait — a gameport.mes number (engine OBJ_F_CRITTER_PORTRAIT); -1 = unset.</summary>
        public int PlayerPortrait { get; private set; } = -1;

        /// <summary>Set the PC's name (the creation window's name field).</summary>
        public void SetPlayerName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (_playerObject) _playerObject.DisplayName = name.Trim();
        }

        /// <summary>Set the PC's portrait (gameport.mes number).</summary>
        public void SetPlayerPortrait(int portrait)
        {
            PlayerPortrait = portrait;
        }

        private enum CreationStage { Picker, Preview, Identity, Allocation, Shop, Start }

        private bool? _advanceCreation;

        internal void NavigateCreation(bool forward)
        {
            if (IsCreatingCharacter && !_advanceCreation.HasValue) _advanceCreation = forward;
        }

        private IEnumerator RunCharacterCreation()
        {
            if (!_windows || !_windows.HasWindow<UI.CharacterCreationWindow>())
                throw new System.InvalidOperationException("The character creation window is missing.");
            _windows.InCharacterCreation = true;
            Character.Race initialRace = PlayerRace;
            bool initialFemale = PlayerFemale;
            CreationStage stage = CreationStage.Picker;
            if (!_windows.HasWindow<UI.MainMenuWindow>())
                throw new System.InvalidOperationException("The character picker is missing.");
            PregenCount = CountPregens();
            void ResetDraft(string name = null)
            {
                PregenIndex = 0;
                _party.Remove(LocalCritter);
                for (int slot = 0; slot < HotkeySlots; slot++) ClearHotkey(slot);
                ClearInventory(_playerObject);
                Destroy(_player);
                _playerBackground = null;
                PlayerPortrait = -1;
                PlayerRace = initialRace;
                PlayerFemale = initialFemale;
                CreatePlayerData();
                SetPlayerName(name);
            }
            Character.AdvancementSnapshot opening = null;
            while (stage != CreationStage.Start)
            {
                _advanceCreation = null;
                UI.BaseWindow window;
                int choice = -1;
                if (stage == CreationStage.Picker)
                {
                    window = _windows.OpenWindow<UI.MainMenuWindow>(menu => menu.CharacterPicker = index =>
                    {
                        if (_advanceCreation.HasValue) return;
                        choice = index;
                        NavigateCreation(index == 0 || index == 1);
                    });
                }
                else if (stage == CreationStage.Identity || stage == CreationStage.Preview)
                {
                    window = _windows.OpenWindow<UI.CharacterCreationWindow>(page => page.Preview = stage == CreationStage.Preview);
                }
                else if (stage == CreationStage.Allocation)
                {
                    UI.CharacterSheetMode mode = opening == null ? UI.CharacterSheetMode.Create : UI.CharacterSheetMode.Revisit;
                    opening ??= new Character.AdvancementSnapshot(LocalCritter);
                    window = UI.CharacterSheetWindow.Open(_windows, LocalCritter, mode, opening);
                }
                else
                {
                    window = TryOpenChargenShop();
                }

                if (!window)
                {
                    // A missing screen cannot authorize starting a game.
                    stage = stage == CreationStage.Shop ? CreationStage.Allocation : CreationStage.Picker;
                    yield return null;
                    continue;
                }

                window.HasMenuNavigation = true;
                GameObject bar = stage != CreationStage.Allocation && stage != CreationStage.Shop ? null : BuildChargenBar(window.transform,
                    () => NavigateCreation(false), () => NavigateCreation(true));
                bool cancelArmed = false;
                var input = Controls.GameInput.Instance;
                KeyCode cancel = Controls.InputMap.Instance.BindingOf(Controls.GameAction.Cancel);
                while (window.IsShown && !_advanceCreation.HasValue)
                {
                    yield return null;
                    if (window is UI.InventoryWindow inventory && inventory.QuantityOwnsInput)
                    {
                        cancelArmed = false;
                        continue;
                    }
                    if (input.KeyDown(cancel)) cancelArmed = true;
                    if (cancelArmed && input.KeyUp(cancel)) NavigateCreation(false);
                    else if (stage != CreationStage.Identity && stage != CreationStage.Picker
                        && input.KeyDown(KeyCode.Return)) NavigateCreation(true);
                }

                bool next = _advanceCreation == true && window.IsShown;
                if (bar) Destroy(bar);
                if (window.IsShown) window.Close();
                window.HasMenuNavigation = false;
                switch (stage)
                {
                    case CreationStage.Picker:
                        if (next) stage = choice == 0 ? CreationStage.Preview : CreationStage.Identity;
                        else
                        {
                            ReturnToTitle(false);
                            yield break;
                        }
                        break;
                    case CreationStage.Preview:
                        if (next && StartPregen())
                        {
                            stage = CreationStage.Start;
                            break;
                        }
                        ResetDraft();
                        stage = CreationStage.Picker;
                        break;
                    case CreationStage.Identity:
                        if (!next) ResetDraft();
                        stage = next ? CreationStage.Allocation : CreationStage.Picker;
                        break;
                    case CreationStage.Allocation:
                        if (!next)
                        {
                            // NEW_CHAR constructs a new PC. The menu's name buffer survives the pop.
                            ResetDraft(PlayerName);
                            opening = null;
                        }
                        stage = next ? CreationStage.Shop : CreationStage.Identity;
                        break;
                    case CreationStage.Shop:
                        stage = next ? CreationStage.Start : CreationStage.Allocation;
                        break;
                }
            }
            EquipStartingItems();
            _windows.InCharacterCreation = false;
            _advanceCreation = null;
        }

        private UI.InventoryWindow TryOpenChargenShop()
        {
            try
            {
                return OpenChargenShop();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[ChargenShop] failed to open: {e.Message}", this);
                return null;
            }
        }

        private UI.InventoryWindow OpenChargenShop()
        {
            if (_windows == null || !_windows.HasWindow<UI.InventoryWindow>() || _mapList == null
                || _vfs == null || _protos == null) return null;

            GenerateStartingInventory();
            MapListEntry? shopMap = null;
            foreach (MapListEntry e in _mapList.Entries)
                if (e.Type == MapType.ShoppingMap) { shopMap = e; break; }
            if (shopMap == null) return null;

            // The shopping map holds one keeper NPC (engine object_list_rect head) + its store container.
            string folder = ("maps/" + shopMap.Value.Name).ToLowerInvariant();
            ObjectInstance keeper = null;
            var mobs = new System.Collections.Generic.List<ObjectInstance>();
            foreach (string mobPath in _vfs.EnumerateFiles(folder + "/"))
            {
                if (!mobPath.EndsWith(".mob")) continue;
                try { int off = 0; mobs.Add(ObjectInstanceReader.Read(_vfs.ReadAllBytes(mobPath), ref off)); }
                catch { /* skip malformed */ }
            }
            foreach (ObjectInstance m in mobs)
                if (m.Type == ObjectType.Npc) { keeper = m; break; }
            if (keeper == null) { Debug.LogWarning($"[ChargenShop] no keeper NPC on '{folder}'.", this); return null; }

            WorldObject merchant = null, store = null;
            UI.InventoryWindow window = null;
            bool opened = false;

            void Retire()
            {
                RetireShopObject(store);
                RetireShopObject(merchant);
                store = null;
                merchant = null;
            }

            try
            {
                merchant = CreateShopObject(keeper);
                foreach (ObjectInstance obj in mobs)
                {
                    if (obj.Type != ObjectType.Container || merchant.SubstituteInventoryOid == null
                        || ObjectInstance.OidKey(obj.Oid) != merchant.SubstituteInventoryOid) continue;
                    store = CreateShopObject(obj);
                    break;
                }

                GenerateInventory(merchant);
                if (store) GenerateInventory(store);
                window = _windows.OpenWindow<UI.InventoryWindow>();
                if (!window) return null;
                window.OpenBarter(merchant, Retire);
                opened = true;
                return window;
            }
            finally
            {
                if (!opened)
                {
                    if (window && window.IsShown) window.Close();
                    Retire();
                }
            }
        }

        // The pregame bottom bar (retail's BackBut 323 / NextBut 321 band), hung directly under a
        // creation-flow window. Built at runtime and torn down with its step, so the reusable window
        // prefabs stay untouched.
        private GameObject BuildChargenBar(Transform windowRoot,
            UnityEngine.Events.UnityAction onBack, UnityEngine.Events.UnityAction onNext)
        {
            _uiSprites ??= new UI.UiSpriteProvider(_vfs);
            var bar = new GameObject("ChargenBar", typeof(RectTransform));
            var rt = (RectTransform)bar.transform;
            rt.SetParent(windowRoot, false);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(800f, 56f);
            rt.anchoredPosition = Vector2.zero; // directly under the window
            var bg = bar.AddComponent<UnityEngine.UI.Image>();
            bg.color = new Color(0.09f, 0.06f, 0.04f, 0.92f);

            ShopBarButton(rt, "Back", 323, new Vector2(-360f, 0f), onBack);
            ShopBarButton(rt, "Next", 321, new Vector2(360f, 0f), onNext);
            return bar;
        }

        private void ShopBarButton(RectTransform bar, string name, int artNum, Vector2 pos, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(bar, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(62f, 48f);
            rt.anchoredPosition = pos;
            var img = go.AddComponent<UnityEngine.UI.Image>();
            Sprite s = _uiSprites?.GetInterfaceSprite(artNum);
            if (s != null) img.sprite = s;
            var btn = go.AddComponent<UnityEngine.UI.Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);
        }

        private UI.UiSpriteProvider _uiSprites; // lazy — the chargen shop bar binds its arrows from it

        private InvenSourceTable _invenSources; // rules/InvenSource.mes (lazy — chargen shop only, so far)
        private static readonly object BackgroundEffectSource = new object();
        private static readonly object GenderEffectSource = new object();
        private static readonly object RaceEffectSource = new object(); // identity key for the PC's race effect

        /// <summary>Apply a chosen race + gender to the live player: rewrite the art-id body (bits 24–26) and
        /// gender (bit 27) bits, then re-render the avatar (keeping worn gear). The dialog `ra` race gate and the
        /// gender text-variant read these bits off the PC body. Called live by the character-creation UI.</summary>
        public void SetPlayerRaceGender(Character.Race race, bool female)
        {
            PlayerRace = race; PlayerFemale = female;
            if (LocalCritter != null) { LocalCritter.Race = race; ApplyRaceEffect(LocalCritter, race); } // identity + stat mods
            if (!_playerObject) return;
            uint art = _playerObject.ArtId;
            art = (art & ~(7u << 24)) | ((uint)Character.RaceArt.BodyType(race) << 24); // body TYPE, bits 24-26
            art = (art & ~(1u << 27)) | ((uint)(female ? 0 : 1) << 27); // gender bit 27 (1 = male)
            _playerObject.ArtId = art;
            if (!_playerCtrl) return;
            _playerCtrl.SetBaseArt(art);
            _playerCtrl.ApplyEquipment(_playerObject); // re-apply worn gear + force a sprite reload
        }

        private void CreatePlayerData()
        {
            // Chosen race → paper-doll "body" type (bits 24-26; many races share one body), chosen gender →
            // bit 27 (1 = male, 0 = female); leather armour, unarmed (so both idle and walk animate).
            // Restore the character's identity BEFORE the art id is built — a fresh game keeps the
            // inspector defaults until the chargen sets them (race -1 = legacy/new save).
            Saves.PlayerSaveData savedPlayer = _saves != null && !_saves.IsNewGame ? _saves.Data.Player : null;
            if (savedPlayer != null && savedPlayer.Race >= 0)
            {
                PlayerRace = (Character.Race)savedPlayer.Race;
                PlayerFemale = savedPlayer.Female;
            }

            int gender = PlayerFemale ? 0 : 1, body = Character.RaceArt.BodyType(PlayerRace);
            const int armor = 2, weapon = 1;
            uint baseArtId = ((uint)ArtId.TypeCritter << 28) | ((uint)gender << 27)
                           | ((uint)body << 24) | ((uint)armor << 20) | (uint)weapon;

            var go = new GameObject("Player");
            go.transform.SetParent(transform, false);
            _player = go;
            // Inventory holder for the player (the "you" side of the loot window).
            _playerObject = go.AddComponent<WorldObject>();
            _playerObject.Type = ObjectType.Pc;
            _playerObject.DisplayName = savedPlayer == null ? "" : "You";
            if (savedPlayer != null)
            {
                if (!string.IsNullOrEmpty(savedPlayer.PlayerName)) _playerObject.DisplayName = savedPlayer.PlayerName;
                PlayerPortrait = savedPlayer.Portrait;
            }
            _playerObject.ArtId = baseArtId; // carries the PC's critter bits (gender → dialog text variant)
            _playerObject.Oid = "PLAYER";
            _playerObject.EnsureInventory();
            if (_saves != null && !_saves.IsNewGame) RestorePlayerScripts(_playerObject, _saves.Data.World);

            // The character-data layer for the controlled PC. Start from the engine default stats, then either
            // load a saved character or prepare the draft for the creation screens.
            if (_localPlayer != null)
            {
                var pc = new Character.PlayerCharacter(_playerObject, Character.CritterStats.Default());
                pc.ExperienceAwarded += OnExperienceAwarded;
                pc.TrainingAccepted += EducateFollowers;
                pc.Race = PlayerRace; // identity (dialog `ra` gate) — the art body is a many-to-one mapping
                _localPlayer.Character = pc;
                _playerObject.Critter = pc; // link the body → the real PC, so EnsureCritter() on the player
                                            // object (e.g. casting a spell on yourself) can't build a duplicate
                ApplyRaceEffect(pc, PlayerRace); // race stat modifiers (from effect.mes)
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
                    SetPlayerBackground(_backgrounds?.Find(0));
                }
                else
                {
                    // Restore the effect independently of the saved purse and inventory.
                    if (savedPlayer.Background >= 0) SetPlayerBackground(_backgrounds?.Find(savedPlayer.Background));

                    Saves.PlayerSaveMapper.Apply(savedPlayer, pc, _gameState, FindSpell);

                    // Blessings/curses: their effects must be live again (effects aren't saved — same
                    // as the background's above; the marks themselves restored in Apply).
                    // A load, not a blessing received: the damage is not moved (CritterEffects.Rebuilding).
                    using (pc.Effects.Rebuilding())
                    {
                        foreach (Character.BlessCurseMark m in pc.Story.Blessings)
                            ApplyBlessCurseEffect(pc, _blessTable?.Get(m.Id), true);
                        foreach (Character.BlessCurseMark m in pc.Story.Curses)
                            ApplyBlessCurseEffect(pc, _curseTable?.Get(m.Id), false);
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

        private void SpawnPlayer()
        {
            if (!_playerObject) CreatePlayerData();
            var go = _player;
            var start = FindNearestWalkable(new Vector2Int(SectorTiles / 2, SectorTiles / 2)); // centre, nudged off any wall
            _playerObject.View = go.AddComponent<SpriteRenderer>();
            _playerCtrl = go.AddComponent<PlayerController>();
            _playerCtrl.Init(this, Camera.main, PixelsPerUnit, _playerObject.ArtId, start);
            _prevPlayerTile = start; // seed tile-entry tracking so a jump point under the spawn doesn't insta-fire
            // …but the engine DOES run the tile SCRIPT under a teleport arrival (sub_444270 →
            // tile_script_exec is called from object_teleported_timeevent_process too). The sector's
            // script list registers async, so remember to fire it when it does — the Brehgo cave's
            // entrance tile (scr 2884) arms the ghost-conjure flag this way.
            _arrivalTileScriptPending = true;
            if (EnableShadows) go.AddComponent<CritterShadow>().Init(_timeOfDay, _lightCuller);
            _worldState.TrackPlayerSector(_playerObject, start);
            if (_saves != null && !_saves.IsNewGame)
            {
                // Older profiles lack the world record that would supply their equipment.
                if (string.IsNullOrEmpty(_saves.Data.World.Map)) GiveStartingItems();
                else RestorePlayerItems();
            }
            _playerCtrl.ApplyEquipment(_playerObject); // reflect the armour/weapon on the avatar sprite

            _playerFocus = IsoProjection.TileToWorld(start.x, start.y, PixelsPerUnit);
            PublishMapScheme();
        }

        /// <summary>Loads a critter clip (frames + fps) for an art id whose anim/rotation are already set. Public for the player.</summary>
        public bool TryLoadCritterAnim(uint artId, out Sprite[] frames, out float fps)
        {
            frames = null; fps = 0f;
            if (_critters == null || ArtId.Type(artId) != ArtId.TypeCritter) return false;
            string path = _critters.Resolve(artId);
            if (path == null || !_vfs.Exists(path)) return false;
            (frames, fps) = GetCritterAnimation(path, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId));
            return frames != null && frames.Length > 0;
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
            string path = ArtId.Type(artId) switch
            {
                ArtId.TypeCritter => _critters?.Resolve(artId),
                ArtId.TypeMonster => _monsters?.Resolve(artId, forceStand: false),
                ArtId.TypeUniqueNpc => _uniqueNpcs?.Resolve(artId, forceStand: false),
                _ => null,
            };
            if (path == null || !_vfs.Exists(path)) return false;
            if (_art?.File(path) is ArtFile art && art.RotationCount > 0)
            {
                motion = art.Rotations[Mathf.Clamp(CritterArtResolver.RotationOf(artId), 0, art.RotationCount - 1)].Frames;
                actionFrame = art.ActionFrame;
            }
            (frames, fps) = GetCritterAnimation(path, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId));
            return frames != null && frames.Length > 0;
        }

        /// <summary>Nearest render-space tile under a world point (for click-to-move).</summary>
        public Vector2Int WorldToTileRender(Vector3 world) => IsoProjection.WorldToTile(world, PixelsPerUnit);

        // The runtime world — every object + the per-tile walkability grid. Single source of truth.
        private WorldState _worldState;

        // World-state deltas vs the map data — our in-memory Save\Current (documentation_unity/saves.md).
        private readonly Saves.WorldDeltas _worldDeltas = new Saves.WorldDeltas();

        private void AddBlocking(SectorReader.PreparedSector data, int offX, int offY)
        {
            bool[] blocked = data.Blocked;
            for (int i = 0; i < blocked.Length; i++)
                if (blocked[i]) BlockTerrainTile(new Vector2Int(offX + (i % SectorTiles), offY + (i / SectorTiles)));

            // Terrain blocking beyond the block mask — engine tile_is_blocking (tile.c:166): after the block
            // mask, a FACADE tile blocks unless its walkable bit is set, and any other tile blocks when its
            // terrain name carries TF_BLOCK (a_name_tile_is_blocking, num1/type/flippable1). The TF_BLOCK path is
            // what marks cave rock / interior void as impassable — without it those tiles read as walkable, so the
            // PC spawns inside rock and can path into the black entrance void.
            SectorTerrain terrain = data.Terrain;
            Formats.Tiles.TileNameTable tnt = EnsureTileNameTable();
            for (int i = 0; i < terrain.TileArtIds.Length; i++)
            {
                uint aid = terrain.TileArtIds[i];
                var t = new Vector2Int(offX + (i % SectorTiles), offY + (i / SectorTiles));
                if (ArtId.Type(aid) == ArtId.TypeFacade)
                {
                    if (!FacadeArtResolver.Walkable(aid)) BlockTerrainTile(t);
                }
                else if (tnt != null && ArtId.Type(aid) == ArtId.TypeTile &&
                         (tnt.FlagsOf(Formats.Tiles.TileArtId.Num1(aid), Formats.Tiles.TileArtId.TileType(aid),
                              Formats.Tiles.TileArtId.Flippable1(aid)) & Formats.Tiles.TileFlags.Block) != 0)
                {
                    BlockTerrainTile(t, isTileArtBlock: true);
                }
            }
            _worldState.ExpandBounds(offX, offY, offX + SectorTiles - 1, offY + SectorTiles - 1);
        }

        private void BlockTerrainTile(Vector2Int tile, bool isTileArtBlock = false)
        {
            _worldState.BlockTerrain(tile, isTileArtBlock);
            _loadingHandle?.Blocked.Add(tile);
        }

        // Records object blockers separately from terrain so water walking cannot bypass walls or doors.
        private void BlockTile(Vector2Int t) { _worldState.Block(t); _loadingHandle?.Blocked.Add(t); }

        // Wall p_piece values that are a passable OPENING centre — i.e. a DOORWAY gap (build_wall_file_name
        // piece table): door centres d3a/d4a/d4b/d6a–d6d. These are the only pieces the engine's traversal
        // check (object.c) treats as passable for walking; a closed door re-blocks its own opening, a doorless
        // wide doorway (d6) stays open. Everything else blocks — jambs, corners, solid wall, window panes, AND
        // the p* "portal arch" pieces, which are decorative SOLID structures (e.g. the bates bookshelves built
        // from p4 pieces), not walk-through arches.
        internal static bool IsPortalOpeningPiece(int pPiece)
        {
            switch (pPiece)
            {
                case 22:
                case 25:
                case 26:
                case 29:
                case 30:
                case 31:
                case 32: // d3a, d4a/b, d6a–d6d
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The runtime world state (objects + walkability). Public for the player/AI/interaction.</summary>
        public WorldState World => _worldState;

        /// <summary>The player's object (its <see cref="WorldObject.Inventory"/> holds carried items).</summary>
        public WorldObject Player => _playerObject;
        public Character.GameState GameState => _gameState;
        /// <summary>The loaded map's folder (e.g. <c>maps/arcanum1-024-fixed</c>).</summary>
        public string MapFolder => _mapFolder;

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
            => _aiParams != null ? _aiParams.For(npc != null ? npc.AiPacket : 0) : AiParamsTable.DefaultRow;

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

        // The KOS perception scan (the ai.c target-search loop, MVP: the player is the only scanned
        // target). Idle NPCs within sight of the player run ai_check_kos; a hit turns them hostile.
        private void TickKosPerception()
        {
            using var sample = PerceptionMarker.Auto();
            if (Combat.TurnBasedActive || _worldState == null || !_playerCtrl || !_playerObject || _playerObject.IsDead) return;
            Vector2Int playerTile = PlayerTile;
            IReadOnlyList<WorldObject> objects = _worldState.Objects;
            float now = Time.time;
            for (int i = 0; i < objects.Count; i++)
            {
                // The engine looks for a target on the NPC's own AI tick (ai_timeevent_process → ai_process,
                // ai.c:288 → ai_find_target, ai.c:1906 → ai_check_kos), not on one sweep of everybody: the
                // nearer the NPC, the sooner it notices.
                WorldObject npc = objects[i];
                if (!npc || npc.Type != ObjectType.Npc || now < npc.NextKosTick) continue;
                npc.NextKosTick = now + AiTickSeconds(TileDistance(playerTile, LiveTileOf(npc)));
                ConsiderKos(npc, playerTile);
            }
        }

        private void ConsiderKos(WorldObject npc, Vector2Int playerTile)
        {
            if (!npc || npc.Type != ObjectType.Npc || npc.IsDead || npc.Off || npc.IsFollower || !_playerObject || _playerObject.IsDead) return;
            if (TileDistance(npc.Tile, playerTile) > 10 || HasSurrendered(npc) || npc.TryGetComponent(out NpcCombatant _)) return;
            if (IsAsleep(npc)) return; // a sleeper acquires no target (ai.c:779)
            // ai_find_target (ai.c:1987): a concealed critter is listened for as something silent; and
            // one that is noticed without being a danger is turned to (ai.c:2038).
            bool concealed = IsConcealed(_playerObject);
            if (!AiKos.Perceives(npc, _playerObject, this, concealed ? AiKos.LoudnessSilent : AiKos.LoudnessNormal)) return;
            KosReason reason = AiKos.Check(npc, _playerObject, this);
            if (reason == KosReason.No)
            {
                if (concealed && npc && !npc.IsDead)
                {
                    Vector2Int delta = playerTile - LiveTileOf(npc);
                    if (delta != Vector2Int.zero) SetRotation(npc, IsoProjection.DirNearest(delta.x, delta.y));
                }

                return;
            }

            Debug.Log($"[KOS] {npc.DisplayName} attacks on sight ({reason}).", npc);
            MakeHostile(npc, reactsToPlayer: false);
        }

        // Protection assist (engine AI_KOS_GUARD / ai_check_protect): when someone is attacked, nearby
        // same-faction NPCs join in, and town guards defend any non-monstrous victim (their protect-my-
        // origin rule — NPC origins aren't modelled, so guards protect all locals). Bounded: MakeHostile
        // is idempotent, so a faction chain terminates once everyone has a combat brain.
        private float _nextCombatMusicCheck;
        private bool _combatMusicActive;
        private bool _notifyingWitnesses;
        private readonly List<Character.Critter> _attackWitnesses = new List<Character.Critter>();

        /// <summary>ai.c 0x4A9E10 checks two squares around the participants, then tests
        /// whether each witness can perceive the victim. Silent, ordinary and loud weapons use 2, 8 and 15.</summary>
        public void NotifyAttack(WorldObject attacker, WorldObject victim, int soundRadius = 8)
        {
            if (_worldState == null || !attacker || !victim || _notifyingWitnesses) return;
            _notifyingWitnesses = true;
            try
            {
                NotifyFollowerCombatFocus(attacker, victim);
                Vector2Int source = attacker == Player ? PlayerTile : attacker.Tile;
                Vector2Int target = victim == Player ? PlayerTile : victim.Tile;
                int distance = CombatGeometry.TileDistance(source, target);
                _attackWitnesses.Clear();
                if (distance < 30) _worldState.CollectTurnActors(source, soundRadius, _attackWitnesses);
                if (distance > 1) _worldState.CollectTurnActors(target, soundRadius, _attackWitnesses);
                foreach (Character.Critter witness in _attackWitnesses)
                {
                    WorldObject other = witness?.Body;
                    if (!other || other == victim || other == attacker || other.Type != ObjectType.Npc || other.IsDead || other.Off) continue;
                    if ((other.NpcFlags & 8) == 0 && !string.IsNullOrEmpty(other.LeaderOid)
                        && (other.LeaderOid == attacker.Oid || other.LeaderOid == victim.Oid)) continue;
                    if (IsAsleep(other)) WakeUp(other); // sub_4A9F10 (0x4A9F10): woken before it sees or hears
                    if (!AiKos.Perceives(other, victim, this, soundRadius)) continue;
                    if (Protects(other, victim)) EngageNpc(other, attacker);
                    else if (Protects(other, attacker)) EngageNpc(other, victim);
                    else if (!other.IsFollower && !HasSurrendered(other) && other.SocialClass != AiKos.SocialClassGuard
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
            if (_sectors.TryGetValue(sector, out SectorHandle handle) && handle.Root && handle.Objects.Contains(wo))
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
            if (_player) keep.Add(_player.transform);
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
                if (child.GetComponent<WorldObject>() is WorldObject wo && wo &&
                    (wo.IsDead || child.GetComponent<Combat.NpcCombatant>()))
                {
                    FlushWithInventory(wo);
                    DeregisterInventoryItems(wo);
                    _worldState?.Deregister(wo);
                    Destroy(child.gameObject);
                }
            }
        }

        private void MakeFlee(WorldObject npc, WorldObject danger)
        {
            if (!npc || npc.IsDead || npc.TryGetComponent(out NpcCombatant _)) return;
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

        /// <summary>Turn an NPC hostile: it gets a combat brain and fights the player. Reparented to the demo
        /// so the sector streamer won't destroy it mid-fight. Idempotent. Nearby protectors (faction mates,
        /// town guards) join in via <see cref="BroadcastProtect"/>.</summary>
        public void MakeHostile(WorldObject npc) => MakeHostile(npc, reactsToPlayer: true);

        private void MakeHostile(WorldObject npc, bool reactsToPlayer)
        {
            if (!npc || npc.IsDead) return;
            if (npc.TryGetComponent(out NpcCombatant existing))
            {
                if (reactsToPlayer && existing.enabled && existing.Panicked) existing.SetTarget(_playerObject);
                return;
            }
            if (LocalCritter == null) return; // no player yet — a fight can't form without them in the order
            // A fight ends any open conversation — close it so the dialog frame doesn't linger (and keep
            // blocking movement via IsUiOpen). Harmless when no dialog is open (e.g. a right-click attack).
            if (!_dialogStartsFight && _hud && _hud.IsDialogOpen) _hud.HideDialog();
            npc.transform.SetParent(transform, true);
            npc.gameObject.AddComponent<Combat.NpcCombatant>().Init(this, PixelsPerUnit, considerFlight: reactsToPlayer);
            if (!npc || npc.IsDead) return;
            Combat.Join(LocalCritter);
            if (_party != null)                 // recruited followers fight alongside you (combat assist)
                foreach (Character.Critter member in _party.Members)
                    if (member != LocalCritter) Combat.Join(member);
            Character.Critter foe = npc.EnsureCritter();
            Combat.Join(foe);
            _sim?.Register(foe);                // tick the foe's effects/regen too (e.g. a debuff cast on it)
            if (reactsToPlayer) NotifyAttack(_playerObject, npc);
            else NotifyAttack(npc, _playerObject);
        }

        /// <summary>The player has been killed: the engine's game-over flow — module script 998 queues
        /// story-state death slides, the show plays (default slide 0 otherwise), then the main menu.</summary>
        public void OnPlayerDeath() => OnPlayerDeath(null);

        private void OnPlayerDeath(WorldObject killer)
        {
            if (_playerObject == null || _playerObject.IsDead) return;
            _playerObject.IsDead = true;
            _playerObject.RefreshSortBand();
            NotifyWornItems(_playerObject, killer, CombatScriptCallbacks.ParentDying);
            DropCombatMode();
            Combat.Leave(LocalCritter);
            Debug.Log("You have died.");
            PlayDeathSlides();
        }

        // Per-profile gameplay toggles (deliberate divergences from retail, default OFF — see
        // documentation_unity/gameplay-options.md). Fallback keeps everything retail before the save loads.
        private static readonly Saves.GameplaySettings RetailGameplay = new Saves.GameplaySettings();
        public Saves.GameplaySettings Gameplay => _saves?.Data?.Gameplay ?? RetailGameplay;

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
            if (critter.DyingScriptNum != 0)
            {
                ScriptFile dying = _scriptDb?.Get(critter.DyingScriptNum);
                if (dying != null && !RunScriptCore(dying, killer, critter, Sap.Dying, critter.DyingScriptNum, 0))
                    return; // the engine lets SAP_DYING skip default death processing
            }
            if (!critter || critter.IsDead || (critter.ObjectFlags & 1u) != 0) return;
            OnCritterLifeChange(critter, Character.Casting.CurrentRun);
            NotifyGeneratedKilled(critter);
            _events?.Combat.RaiseCritterDied(critter);
            // Off the sim's tick list: the corpse's GameObject survives (loot), so the destroyed-body sweep
            // in WorldSimulation.Step would never catch it. Heartbeat already skips the dead; this stops the
            // list growing by one per kill for the rest of the session.
            _sim?.Unregister(critter.Critter);
            if (critter == _playerObject) { OnPlayerDeath(killer); return; }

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
            DropDead(critter, animate);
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
                if (body.IsFollower && body.FollowerMovement && body.FollowerMovement.enabled)
                {
                    WorldObject target = body.FollowerMovement.CurrentTarget;
                    if (target && !target.IsDead && !target.Off && (target.ObjectFlags & 1u) == 0) return;
                    if (body.FollowerMovement.OwnsCombatGoal && (body.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0
                        && CombatStats.CanAct(body.Critter)) return;
                }
                else if (body.ActiveCombatant && body.ActiveCombatant.CurrentTarget) return;
            }
            Combat.EndCombat();
        }

        /// <summary>Flies the missile to its destination and releases the impact callback on arrival.</summary>
        public void FireProjectile(int missileAid, Vector3 from, Vector3 to, uint thrownArtId = 0,
            System.Action onArrive = null, System.Func<float, bool> projectileProgress = null)
        {
            Sprite[] frames = null;
            float fps = 0f;
            if (_vfx != null && (missileAid >= 0 || thrownArtId != 0))
            {
                string path = ResolveObjectArt(missileAid >= 0 ? (uint)missileAid : thrownArtId);
                if (path != null && _vfs.Exists(path))
                {
                    Vector2Int delta = WorldToTileRender(to) - WorldToTileRender(from);
                    (frames, fps) = GetCritterAnimation(path, IsoProjection.DirNearest(delta.x, delta.y));
                }
            }
            if (_vfx != null && (projectileProgress != null || (frames != null && frames.Length > 0 && frames[0])))
                _vfx.Projectile(from, to, frames, fps, onArrive, projectileProgress);
            else
            {
                projectileProgress?.Invoke(1f);
                onArrive?.Invoke();
            }
        }

        // Turn a critter into a lootable corpse in place (engine critter_kill): mark it dead, drop it from combat,
        // stop its brain, pose it as a corpse. The GameObject + inventory stay (loot the body). <paramref
        // name="animate"/>: combat death plays the collapse (you watch them fall); a script SAT_KILL sets the
        // static corpse pose instantly (the crash-site bodies are already dead — you don't watch them die).
        private void DropDead(WorldObject critter, bool animate)
        {
            if (!critter) return;
            DetachDeadFollower(critter);
            critter.IsDead = true;
            critter.RefreshSortBand();
            Combat.Leave(critter.Critter);
            ReturnToSector(critter); // combat reparented it to the demo root — put the corpse back under its
                                     // sector so unload/teardown destroys it (else it leaks across maps)

            GameObject go = critter.View != null ? critter.View.gameObject : critter.gameObject;
            if (go != null)
            {
                var brain = go.GetComponent<Arcanum.Runtime.Combat.NpcCombatant>();
                if (brain != null) brain.enabled = false;
                // Ensure an animator exists — a critter created with a 1-frame STAND art has none, and SetCorpse/
                // PlayDeath need one to drive the sprite.
                var anim = go.GetComponent<SpriteFrameAnimator>() ?? go.AddComponent<SpriteFrameAnimator>();
                int facing = CritterArtResolver.RotationOf(critter.ArtId);
                // The pool of blood is laid when the body has fallen (the dying goal's last step).
                if (animate) Arcanum.Runtime.Combat.CombatAnim.PlayDeath(anim, this, critter.ArtId, facing, () => LayPoolOfBlood(critter));
                else
                {
                    if (!Arcanum.Runtime.Combat.CombatAnim.SetCorpse(anim, this, critter.ArtId, facing) && LogHeartbeats)
                        Debug.Log($"[Heartbeat] '{critter.DisplayName}' (art 0x{critter.ArtId:X8}) has no resolvable FALL_DOWN art — corpse keeps its standing sprite.", this);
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
            WorldObject store = _worldState?.ByOid(npc.SubstituteInventoryOid);
            if (store == null || TileDistance(npc.Tile, store.Tile) > 20) return null;
            return store;
        }

        /// <summary>The barter chatter source for an NPC (engine <c>dialog_copy_npc_generic_msg</c>): the
        /// gd_npc table for its gender × the PC's gender, plus its <c>SAP_DIALOG_OVERRIDE</c> dialog whose
        /// 11999+ lines override individual ranges. Null only when no table loaded at all.</summary>
        public Formats.Dialog.NpcBarterLines BarterLinesFor(WorldObject npc)
        {
            bool pcMale = _playerObject == null || ((_playerObject.ArtId >> 27) & 1) == 1; // critter art gender bit
            bool npcMale = npc == null || ((npc.ArtId >> 27) & 1) == 1;
            MesFile mes = npcMale ? (pcMale ? _gdNpcM2M : _gdNpcM2F) : (pcMale ? _gdNpcF2M : _gdNpcF2F);

            Formats.Dialog.DialogScript overrideDlg = npc != null && npc.DialogOverrideNum > 0
                ? Formats.Dialog.DialogLocator.Load(_vfs, npc.DialogOverrideNum) : null;
            if (mes == null && overrideDlg == null) return null;
            return new Formats.Dialog.NpcBarterLines(mes, overrideDlg, pcMale);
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
            if (container && IsCritter(container))
            {
                if ((container.SpellFlags & OsfStoned) != 0) return;
                ShowGoldAsItem(container);
                if (container.Inventory == null || !container.Inventory.Exists(held => held && (held.ObjectFlags & 1u) == 0
                        && (held.Type != ObjectType.Gold || held.GoldQuantity > 0)))
                {
                    ShowHudMessage(UI.UiMessageKind.Feedback, InterfaceLine(NothingToLootLine)); // intgame.c:8384
                    return;
                }
            }


            // sub_572640 (inven_ui.c:700): a container that spawns its loot once does so at its first
            // opening; and whatever is looked into has its restock armed (inven_ui.c:1082).
            if (container && container.Type == ObjectType.Container && (container.ContainerFlags & SpawnOnce) != 0)
                GenerateInventory(container);
            ArmRestock(container);
            if (container && container.PrototypeNumber == JunkPilePrototype) _pileLookedInto = container;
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
            EnsureInventoryIcon(item);
            if (!TryTransferItem(item, _playerObject)) return;

            UI.FloatingText.Spawn(where + Vector3.up * FloatTextHeight, $"Picked up {item.DisplayName}",
                new Color(1f, 0.95f, 0.7f));
            if (_windows != null) // live-update an open inventory window
                foreach (UI.InventoryWindow w in _windows.GetOpenWindows<UI.InventoryWindow>()) w.Refresh();
        }

        // A ground item can carry a distinct inventory icon with a different pack footprint.
        private void EnsureInventoryIcon(WorldObject wo)
        {
            if (!wo || wo.Icon) return;
            string iconPath = wo.InventoryArtId is uint inventoryArt && ArtId.Type(inventoryArt) == ArtId.TypeItem
                ? ExistingArt(ResolveObjectArt(inventoryArt)) : null;
            if (iconPath == null && ArtId.Type(wo.ArtId) == ArtId.TypeItem)
                iconPath = ExistingArt(ResolveObjectArt(ArtId.WithItemDisposition(wo.ArtId, ArtId.ItemDispositionInventory)));
            if (iconPath == null) { string p = ResolveObjectArt(wo.ArtId); if (p != null && _vfs.Exists(p)) iconPath = p; }
            if (iconPath != null) wo.Icon = GetSprite(iconPath, new Vector2(0.5f, 0.5f));
        }

        /// <summary>How a worn item is drawn on a paper doll (redraw_inven, inven_ui.c:3378): a weapon by
        /// <c>OBJ_F_WEAPON_PAPER_DOLL_AID</c>, armour by <c>OBJ_F_ARMOR_PAPER_DOLL_AID</c>, anything else —
        /// and one whose doll art is missing — by its inventory art.</summary>
        public Sprite PaperDollSprite(WorldObject wo)
        {
            if (!wo) return null;
            if (wo.DollIcon) return wo.DollIcon;
            if ((wo.Type == ObjectType.Weapon || wo.Type == ObjectType.Armor) && _vfs != null
                && wo.PaperDollArtId is uint art && ArtId.Type(art) == ArtId.TypeItem)
            {
                string path = ExistingArt(ResolveObjectArt(art));
                if (path != null) wo.DollIcon = GetSprite(path, new Vector2(0.5f, 0.5f));
            }

            if (wo.DollIcon) return wo.DollIcon;
            EnsureInventoryIcon(wo);
            return wo.Icon;
        }

        /// <summary>True while waiting for the player to click a target for a spell — in that mode a world
        /// click resolves the cast instead of moving (PlayerController routes it to <see cref="ResolveSpellAt"/>).</summary>
        public bool IsTargetingSpell => _pendingSpell != null;

        /// <summary>True while targeting a spell that lands on a ground location — a location-targeted spell
        /// (engine <c>Tgt_Tile…</c>, e.g. Wall of Fire) or any area spell. The next click is a tile, not a
        /// critter, and the payload spreads over every critter within the radius.</summary>
        public bool IsTargetingGroundSpell => _pendingSpell != null
            && (_pendingSpell.Target == SpellTarget.Location || _pendingSpell.AoeRadius > 0);

        /// <summary>Whether the pending spell could be cast at <paramref name="target"/> from where the player
        /// stands (within the spell's range). The PlayerController uses this to walk into range before casting.</summary>
        public bool SpellTargetInRange(WorldObject target)
            => _pendingSpell != null && target != null && _playerCtrl != null
               && TileDistance(_playerCtrl.Tile, target.Tile) <= _pendingSpell.Range;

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

        internal static bool ImmediateSpell(Spell spell, bool shift)
        {
            SpellTargetParameters aim = spell.StageTargets[(int)SpellStage.Begin];
            if (aim == null) return spell.Target == SpellTarget.Self;
            ulong flags = aim.Flags;
            return flags == 0 || flags == SpellTargetFlags.ObjRadius ||
                (flags & (SpellTargetFlags.Self | SpellTargetFlags.Tile)) == SpellTargetFlags.Self ||
                (shift && (flags & (SpellTargetFlags.Object | SpellTargetFlags.ObjNoSelf)) == SpellTargetFlags.Object);
        }

        public void CastSpell(Spell spell)
        {
            Controls.GameInput input = Controls.GameInput.Instance;
            CastSpell(spell, input.KeyHeld(KeyCode.LeftShift) || input.KeyHeld(KeyCode.RightShift));
        }

        private void CastSpell(Spell spell, bool shift, WorldObject item = null)
        {
            Character.Critter caster = LocalCritter;
            if (!CanActivateSpell(caster, spell, item)) return;
            if (!AimsAtItems(spell)) ReturnToMainMode();
            if (ImmediateSpell(spell, shift))
            {
                if (spell.StageTargets[0] != null && ImmediateSpell(spell, false))
                    DispatchSpell(caster, spell, null, PlayerTile, item);
                else DispatchSpell(caster, spell, caster.Body, sourceItem: item);
                return;
            }
            // spell_ui.c:205: only a spell that is to be aimed asks the bar what it costs.
            if (!Combat.CanSpend(caster, CombatManager.CastApCost)) return;
            AimSpell(spell, item);
        }

        private void AimSpell(Spell spell, WorldObject item)
        {
            _pendingSpell = spell;
            _pendingSpellItem = item;
            AimPendingSpellAtItems();
            string hint = spell.Target == SpellTarget.Location ? "click a location" : "click a target";
            UI.FloatingText.Spawn(_playerObject.transform.position + Vector3.up * FloatTextHeight,
                $"{spell.Name}: {hint}", new Color(0.7f, 0.85f, 1f));
        }

        // The extra restriction belongs to the picker only. The program still owns its authored mask.
        internal bool CanAimSpellAt(WorldObject target, bool alt)
        {
            if (!_playerObject || !target || _pendingSpell == null) return false;
            if (!MatchesSpellObject(_pendingSpell.StageTargets[0], target, _playerObject,
                _pendingSpellItem ? _pendingSpellItem : _playerObject)) return false;
            if (!_pendingSpell.Offensive || alt) return true;
            return target != _playerObject && SpellPcLeader(target) != _playerObject;
        }

        /// <summary>The spell waiting for its target is one cast at a carried item (its target mask has
        /// <c>TGT_OBJ_INVEN</c> — in the shipped game Divine Magick alone).</summary>
        public bool PendingSpellAimsAtItems => AimsAtItems(_pendingSpell);

        private static bool AimsAtItems(Spell spell)
            => spell != null && spell.StageTargets[(int)SpellStage.Begin] is SpellTargetParameters aim
               && (aim.Flags & SpellTargetFlags.ObjInven) == SpellTargetFlags.ObjInven;

        /// <summary>The interface back in its main mode (engine <c>intgame_mode_set(INTGAME_MODE_MAIN)</c>,
        /// intgame.c:4905-5032): a spell, a skill or an item being aimed and an order being given are
        /// dropped, and whichever big window is up closes. Every window that takes the interface's
        /// middle opens through it, and so does the aiming of a spell or a skill at the world.</summary>
        public void ReturnToMainMode() => ReturnToMainMode(false);

        private void ReturnToMainMode(bool keepWorldMap)
        {
            CancelSpellTargeting();
            CancelSkillTargeting();
            CancelItemTargeting();
            CancelFollowerOrder();
            UI.BigWindows.CloseAll(_windows, keepWorldMap);
        }

        // spell_ui_activate (spell_ui.c:176): a spell aimed at a carried item is aimed in the inventory.
        // The barter and the steal window are shut for it; any other inventory window that is open
        // stays; with none open the plain inventory opens.
        private void AimPendingSpellAtItems()
        {
            if (!PendingSpellAimsAtItems || _windows == null) return;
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

        /// <summary>Resolve a pending spell on the clicked object's critter. Cancels on a non-critter or
        /// out-of-range click; an offensive spell also makes the target hostile (it fights back).</summary>
        public void ResolveSpellAt(WorldObject target)
        {
            Controls.GameInput input = Controls.GameInput.Instance;
            if (!target) { CancelSpellTargeting(); return; }
            if (!CanAimSpellAt(target, input.KeyHeld(KeyCode.LeftAlt) || input.KeyHeld(KeyCode.RightAlt))) return;
            Spell spell = _pendingSpell;
            WorldObject item = _pendingSpellItem;
            _pendingSpell = null;
            _pendingSpellItem = null;
            Character.Critter caster = LocalCritter;
            if (spell == null || caster == null || !target) return;
            if (!CanActivateSpell(caster, spell, item)) return;
            DispatchSpell(caster, spell, target, sourceItem: item);
        }

        /// <summary>Resolve a pending **area** spell on a ground location — PlayerController routes here when an
        /// area spell's click lands on a tile rather than a critter. Pays the cast cost once, then spreads the
        /// payload over every critter within the radius of the clicked tile; no primary critter is required.</summary>
        public void ResolveSpellAtTile(Vector2Int tile, Vector3 point)
        {
            Spell spell = _pendingSpell;
            WorldObject item = _pendingSpellItem;
            _pendingSpell = null;
            _pendingSpellItem = null;
            Character.Critter caster = LocalCritter;
            if (spell == null || caster == null) return;
            if (!CanActivateSpell(caster, spell, item)) return;
            DispatchSpell(caster, spell, null, tile, item);
        }

        private WorldObject SpawnSummon(int protoNum, Vector2Int tile, bool stock = true)
        {
            ObjectProtoInfo proto = _protos.Get(protoNum);
            uint? aid = proto?.CurrentArtId;
            if (aid == null) return null;
            uint artId = aid.Value;
            int t = ArtId.Type(artId);
            if (t != ArtId.TypeCritter && t != ArtId.TypeMonster && t != ArtId.TypeUniqueNpc) return null;
            string artPath = ResolveObjectArt(artId);
            if (artPath == null || !_vfs.Exists(artPath)) return null;
            (Sprite[] frames, float fps) = GetCritterAnimation(artPath, CritterArtResolver.RotationOf(artId), CritterArtResolver.PaletteOf(artId));
            if (frames == null || frames.Length == 0 || frames[0] == null) return null;

            Vector3 pos = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            SpriteRenderer sr = Place($"Summon_{protoNum}", transform, frames[0], pos, (tile.x + tile.y) * 2 + 2);
            if (frames.Length > 1) sr.gameObject.AddComponent<SpriteFrameAnimator>().Init(frames, fps, 0, aid.Value);
            if (EnableShadows) sr.gameObject.AddComponent<CritterShadow>().Init(_timeOfDay, _lightCuller);

            var wo = sr.gameObject.AddComponent<WorldObject>();
            wo.Type = ObjectType.Npc;
            wo.Faction = proto.Faction ?? 0;
            wo.SocialClass = proto.SocialClass ?? 0;
            wo.Origin = proto.Origin ?? 0;
            wo.Portrait = proto.Portrait ?? 0;
            if (proto.DescriptionUnknown is int unknown)
                wo.UnknownName = (unknown < 30000 ? _descriptionMes : _gameDescMes)?.Get(unknown);
            wo.Tile = tile;
            wo.ArtId = artId;
            wo.NameIndex = proto.NameIndex ?? 0;
            wo.DisplayName = ProtoDisplayName(protoNum) ?? "Summoned creature"; // the proto's real name
            SetRouteObjectLight(wo, null, proto);
            wo.PrototypeNumber = protoNum;
            wo.StatBase = proto.StatBase;
            wo.AuthoredEffects = proto.Effects;
            wo.AuthoredEffectCauses = proto.EffectCauses;
            wo.HpPoints = proto.HpPoints ?? 0;
            wo.HpAdjustment = proto.HpAdjustment ?? 0;
            wo.FatiguePoints = proto.FatiguePoints ?? 0;
            wo.FatigueAdjustment = proto.FatigueAdjustment ?? 0;
            wo.AutoLevelScheme = proto.AutoLevelScheme ?? 0;
            wo.SpellTech = proto.SpellTech;
            wo.BasicSkills = proto.BasicSkills;
            wo.TechSkills = proto.TechSkills;
            wo.Resistances = proto.Resistances;
            wo.NaturalDamage = proto.NaturalDamage;
            wo.ArmorAc = proto.ArmorAc;
            wo.ArmorResist = proto.ArmorResist;
            wo.ReactionBase = proto.ReactionBase ?? 50;
            wo.ResurrectScriptNum = proto.ResurrectScriptNum;
            wo.SpellFlags = proto.SpellFlags ?? 0;
            wo.ObjectFlags = (uint)(proto.Flags ?? 0);
            wo.Off = (wo.ObjectFlags & OF_Off) != 0;
            wo.Invulnerable = (wo.ObjectFlags & OF_Invulnerable) != 0;
            wo.ClickThrough = (wo.ObjectFlags & OF_ClickThrough) != 0;
            wo.PortalFlags = (uint)(proto.PortalFlags ?? 0);
            wo.KeyId = proto.KeyId ?? 0;
            wo.ContainerFlags = (uint)(proto.ContainerFlags ?? 0);
            wo.SceneryFlags = (uint)(proto.SceneryFlags ?? 0);
            wo.TrapFlags = (uint)(proto.TrapFlags ?? 0);
            wo.DestroyedArtId = proto.DestroyedArtId ?? uint.MaxValue;
            wo.SceneryRespawnDelay = proto.SceneryRespawnDelay ?? 0;
            wo.CritterFlags = proto.CritterFlags ?? 0;
            wo.CritterFlags2 = (uint)(proto.CritterFlags2 ?? 0);
            wo.NpcFlags = proto.NpcFlags ?? 0;
            wo.NpcWait = proto.NpcWait ?? 0;
            wo.CombatMemory = Saves.NpcCombatMemory.From(proto.CombatFocus, proto.LastAttacker, proto.EnemyOids);
            wo.FleeingFromOid = ObjectInstance.OidKey(proto.FleeingFrom);
            wo.LeaderOid = ObjectInstance.OidKey(proto.NpcLeader);
            wo.FollowerOids = proto.FollowerOids != null ? new List<string>(proto.FollowerOids) : null;
            wo.AiPacket = proto.AiData ?? 0;
            wo.ExperienceWorth = proto.ExperienceWorth ?? 0;
            wo.ExperiencePool = proto.ExperiencePool ?? 0;
            wo.InventorySource = proto.InventorySource ?? 0;
            wo.View = sr;
            wo.ReRender = ReRenderObject;
            wo.RefreshSortBand();
            _worldState.Register(wo);
            TrackSceneryFire(wo);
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
            _worldState?.Deregister(wo);
            Destroy(wo.gameObject);
        }

        private (Sprite[] frames, float fps) ResolveSpellArt(string path, int palette)
            => !string.IsNullOrEmpty(path) && _vfs.Exists(path) ? GetCritterAnimation(path, 0, palette) : (null, 0f);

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

        public void CancelSpellTargeting() { _selectedThrowItem = null; _pendingSpell = null; _pendingSpellItem = null; }

        /// <summary>The game clock (HUD day/night indicator + rest/skip-time read/advance it). Named <c>Clock</c>,
        /// not <c>Time</c>, so it doesn't shadow <see cref="UnityEngine.Time"/>.</summary>
        public TimeOfDay Clock => _timeOfDay;

        /// <summary>Render pixels per world unit (audio converts tile distances to engine px with it).</summary>
        public float RenderPixelsPerUnit => PixelsPerUnit;

        // Retained per-sector tile art (keyed by the sector's (dx,dy) coordinate — the same key
        // UnloadSector uses, so a streamed-out sector drops its 16 KB grid with it) + the tilename.mes
        // sound column — the footstep surface lookup (a_name_tile_sound).
        private readonly System.Collections.Generic.Dictionary<Vector2Int, uint[]> _terrainTiles =
            new System.Collections.Generic.Dictionary<Vector2Int, uint[]>();
        private Formats.Tiles.TileNameTable _tileNameTable;

        /// <summary>Loads art/tile/tilename.mes once (terrain flags + footstep sounds); null if unavailable.</summary>
        private Formats.Tiles.TileNameTable EnsureTileNameTable()
        {
            if (_tileNameTable == null)
            {
                MesFile tn = LoadMesIfExists("art/tile/tilename.mes");
                if (tn != null) _tileNameTable = Formats.Tiles.TileNameTable.FromMes(tn);
            }
            return _tileNameTable;
        }

        /// <summary>The tilename.mes surface-sound type under a render tile (DIRT 0 … WOOD 5); 0 when unknown.</summary>
        public int TileSoundAt(Vector2Int tile)
        {
            if (EnsureTileNameTable() == null) return 0;
            // The tile's sector is computable — look it up directly rather than scanning every loaded grid
            // (this runs on every footstep). Sector key and within-sector offset both come from WorldState,
            // so they can't drift apart, and both handle negative tile coordinates.
            if (!_terrainTiles.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)) return 0;
            Vector2Int local = WorldState.OffsetInSector(tile.x, tile.y);
            uint aid = tiles[local.y * WorldState.SectorSize + local.x];
            return _tileNameTable.SoundOf(Formats.Tiles.TileArtId.Num1(aid),
                Formats.Tiles.TileArtId.TileType(aid), Formats.Tiles.TileArtId.Flippable1(aid));
        }

        internal event System.Action<WorldObject, string, WorldObject, Vector2Int, int> CombatActionStarted;

        internal void RecordCombatAction(WorldObject actor, string verb, WorldObject target, Vector2Int tile, int detail = 0)
            => CombatActionStarted?.Invoke(actor, verb, target, tile, detail);

        /// <summary>A walker took a step — routed to the audio witness with the surface under it.</summary>
        public void NotifyFootstep(WorldObject walker, Vector2Int tile)
        {
            RecordCombatAction(walker, "step", null, tile);
            // The engine plays footsteps for the walk and the run only (anim.c:11477): the stealth walk
            // of a prowler below Expert is silent.
            if (walker && CritterMovement.Gait(walker, walker.Critter, false) == CritterMovement.StealthWalk) return;
            _events?.World.RaiseFootstep(walker, TileSoundAt(tile));
        }

        public void NotifyPortalToggled(WorldObject door, bool opened)
            => _events?.World.RaisePortalToggled(door, opened);

        public void PublishAttack(WorldObject attacker, WorldObject target, Combat.Weapon weapon, bool hit, bool critical)
        {
            _events?.Combat.RaiseAttackResolved(new AttackEvent(attacker, target, weapon, hit, critical));
            if (HasSurrendered(target) && target.Critter?.Stats.Hp > 0) RespondToAttack(attacker, target);
        }

        /// <summary>Reads the map's <c>SoundScheme: music,ambient</c> line (map.c:1626) and hands the
        /// scheme pair to whoever plays it. No line (or no mapinfo) → scheme 0 = silence, like retail.</summary>
        private void PublishMapScheme()
        {
            int music = 0, ambient = 0;
            string path = _mapFolder + "/mapinfo.txt";
            if (_vfs != null && _vfs.Exists(path))
                foreach (string raw in System.Text.Encoding.ASCII.GetString(_vfs.ReadAllBytes(path)).Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("LightScheme:", System.StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(line.Substring("LightScheme:".Length).Trim(), out int scheme) && scheme > 0)
                        _mapLightScheme = scheme;
                    if (!line.StartsWith("SoundScheme:", System.StringComparison.OrdinalIgnoreCase)) continue;
                    string[] parts = line.Substring("SoundScheme:".Length).Split(',');
                    if (parts.Length > 0) int.TryParse(parts[0].Trim(), out music);
                    if (parts.Length > 1) int.TryParse(parts[1].Trim(), out ambient);
                }
            _events?.World.RaiseSchemeChanged(music, ambient);
        }

        // Float a short cast result over the affected object (or the player for self spells).
        private void ReportCast(Character.CastResult r, Spell spell, WorldObject onObj)
        {
            string msg = r == Character.CastResult.Ok ? spell.Name
                : r == Character.CastResult.Resisted ? "Resisted!"
                : r == Character.CastResult.NoActionPoints ? "No action points"
                : r == Character.CastResult.NoSight ? MesLine(ref _spellMes, "mes/spell.mes", 604)
                : r == Character.CastResult.NotEnoughFatigue ? MesLine(ref _spellMes, "mes/spell.mes", 600)
                : r == Character.CastResult.TooManyMaintained ? "Cannot maintain more spells"
                : r == Character.CastResult.LostConcentration ? MesLine(ref _spellMes, "mes/spell.mes", 602)
                : r == Character.CastResult.NotKnown ? "Spell not known"
                : r == Character.CastResult.AlreadyActive ? "Spell already active"
                : r == Character.CastResult.Disallowed ? "Cannot cast at this target" : "No target";
            Color c = r == Character.CastResult.Ok ? new Color(0.6f, 0.85f, 1f) : new Color(1f, 0.6f, 0.4f);
            Vector3 at = (onObj ? onObj.transform.position : _playerObject ? _playerObject.transform.position : Vector3.zero)
                         + Vector3.up * FloatTextHeight;
            UI.FloatingText.Spawn(at, msg, c);
        }

        private WorldObject _dialogWith;    // the NPC in the open conversation (SCT_OBJ_IS_IN_DIALOG)

        /// <summary><see cref="IScriptHost"/>: a script opens a dialog on an NPC (<c>SAT_DIALOG</c>) at
        /// <paramref name="dialogLine"/>; when the conversation ends it resumes the script (response 0 →
        /// <paramref name="scriptLine"/> + 1, a negative response → that line — dialog_ui_execute_script).
        /// The engine builds the dialog FILE from the running SCRIPT's number (script_name_build_dlg_name),
        /// NOT the NPC's OBJ_F_DIALOG — so a foreign script's SAT_DIALOG (the shrine tile → script 1777)
        /// opens THAT dialog on the NPC (Virgil's shrine talk), not his everyday 1324.</summary>
        public void StartDialog(object obj, int dialogLine, int scriptNum, int scriptLine)
        {
            if (!(obj is WorldObject npc)) return;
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

            string path = Arcanum.Formats.Dialog.DialogLocator.FindPath(_vfs, dialogNum);
            var script = Arcanum.Formats.Dialog.DialogLocator.Load(_vfs, dialogNum);
            Debug.Log($"Talk to '{npc.DisplayName}': dialog #{dialogNum} line {startLine} -> {path ?? "(not found)"}");
            if (script == null) return;
            if (startLine == 0 && !script.TryGet(0, out _)) startLine = 1;

            // Generated-response text (e: goodbye, y:/n: … tokens) — the gd table for the NPC's gender
            // (critter art bit 27: 1 = male), dumb-PC variants later.
            MesFile gdMes = ((npc.ArtId >> 27) & 1) == 0 && _gdFemale != null ? _gdFemale : _gdMale;
            var generated = gdMes != null ? new Arcanum.Formats.Dialog.GeneratedDialogText(gdMes) : null;

            if (_hud == null) _hud = FindFirstObjectByType<UI.InterfaceHud>();
            if (_hud == null) return;
            _dialogWith = npc;
            System.Action<int> onEnded = endScriptLine =>
            {
                _dialogWith = null;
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

        // A gameplay sheet temporarily owns the view and suspends the real-time repeat.
        // Leave the player's auto-attack preference and the pending action untouched.
        internal bool ViewingCharacter { get; private set; }
        private Transform _previousFollowTarget;
        private bool _previousFollow;
        private Vector3 _previousCameraPosition;

        internal void FocusCharacter(WorldObject body)
        {
            if (!body) return;
            if (!ViewingCharacter && _camController)
            {
                _previousFollowTarget = _camController.FollowTarget;
                _previousFollow = _camController.Follow;
                _previousCameraPosition = _camController.transform.position;
            }
            ViewingCharacter = true;
            if (!_camController) return;
            _camController.FollowTarget = body.transform;
            _camController.SnapToTarget();
        }

        internal void EndCharacterFocus()
        {
            if (!ViewingCharacter) return;
            ViewingCharacter = false;
            if (_camController)
            {
                _camController.FollowTarget = _previousFollowTarget;
                _camController.Follow = _previousFollow;
                _camController.transform.position = _previousCameraPosition;
            }
            _previousFollowTarget = null;
        }

        private Character.PortraitCatalog _portraits;
        internal Character.PortraitCatalog Portraits => _portraits ??= new Character.PortraitCatalog(
            LoadMesIfExists("portrait/gameport.mes"), LoadMesIfExists("portrait/userport.mes"));

        /// <summary>A party member's portrait id — the PC's chosen portrait, else the critter's
        /// <c>OBJ_F_CRITTER_PORTRAIT</c>.</summary>
        public int PortraitIdOf(Character.Critter m)
        {
            if (m?.Body == null) return 0;
            return m.Body == _playerObject && PlayerPortrait >= 0 ? PlayerPortrait : m.Body.Portrait;
        }

        public Sprite PortraitSprite(int portraitId, bool large = false)
        {
            string name = Portraits.Name(portraitId);
            if (name == null || _art == null) return null;
            return large
                ? _art.Bmp($"portrait/{name}_b.bmp") ?? _art.Bmp($"portrait/{name}.bmp")
                : _art.Bmp($"portrait/{name}.bmp") ?? _art.Bmp($"portrait/{name}_b.bmp");
        }

        // A saved follower whose home sector is the CENTRE sector materializes during the ring-0 load, which runs
        // BEFORE SpawnPlayer creates _party — so its re-recruit hook (RenderObject → RecruitFollower) silently
        // no-ops (_party == null) and the follower is missing on reload. This depends on where you saved (centre
        // sector = miss, outer/streamed-later = hit), which is the "sometimes Virgil isn't in my party". Re-scan
        // the already-streamed objects once the party exists and recruit any follower not yet in it.
        private void RecruitLoadedFollowers()
        {
            if (_party == null || _worldState == null) return;
            IReadOnlyList<WorldObject> objs = _worldState.Objects;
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
            foreach (SectorHandle h in _sectors.Values) h.Objects.Remove(body);
            _loadingHandle?.Objects.Remove(body);
            // The follower's inventory item objects live under the sector root and would be destroyed on unload/
            // teardown — carry them under the body (with the body's OID) so he keeps his gear across map moves.
            if (body.Inventory != null)
                foreach (WorldObject it in body.Inventory)
                {
                    if (!it) continue;
                    it.transform.SetParent(body.transform, false);
                    it.ParentOid = body.Oid;
                    foreach (SectorHandle h in _sectors.Values) h.Objects.Remove(it);
                    _loadingHandle?.Objects.Remove(it);
                }
        }

        // On a map transition the world is torn down and a fresh WorldState built; followers survive (they're
        // reparented under the demo) but are no longer registered or positioned for the new map. Re-place each
        // beside the player's arrival tile and re-register it so it renders, hovers, and follows on the new map.
        private void CarryFollowersTo(Vector2Int playerTile)
        {
            if (_party == null || _worldState == null || _playerCtrl == null) return;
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
                if (fc) fc.Warp(t); else { body.Tile = t; body.transform.localPosition = IsoProjection.TileToWorld(t.x, t.y, PixelsPerUnit); }
                _worldState.Register(body);
                _worldState.RegisterByOid(body);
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
                    if (!seen.Add(nb) || !_worldState.IsWalkable(nb.x, nb.y)) continue;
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
                    $"{body.DisplayName} joins you", new Color(0.6f, 1f, 0.6f));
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
            if (pc == null || _levelTable == null) return;
            int before = pc.Level;
            int gained = _levelTable.LevelUp(pc, out int followerLevel, OnPlayerLevel);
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
                KillCritter(npc.Body, Gameplay.CreditScriptedKills ? _playerObject : null, animate: true);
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
        int Character.IDialogHost.PcAreaId() => CurrentAreaId();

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
        private AreaList _gameAreas;                // mes/gamearea.mes, loaded on first `ia` check
        private readonly Dictionary<long, int> _townMapBySector = new Dictionary<long, int>(); // .sec townmap_info cache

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
            if (_mapList == null || string.IsNullOrEmpty(_mapFolder)) return 0;
            int slash = _mapFolder.LastIndexOf('/');
            string mapName = slash >= 0 ? _mapFolder.Substring(slash + 1) : _mapFolder;
            if (!_mapList.TryGetByName(mapName, out MapListEntry entry)) return 0;
            if (entry.Area != 0) return entry.Area;
            return entry.Type == MapType.StartMap ? AreaFromLoc(globalTile) : 0;
        }

        /// <summary>Engine <c>area_get_nearest_area_in_range</c> (area.c:549): the nearest area — area 0
        /// left out — whose own radius holds the location, by <c>location_dist</c> (the larger of the two
        /// axis distances), strictly inside. With <paramref name="safe"/> a radius of 0 or less counts as
        /// 64 tiles, so a place that travel never reveals (<c>Radius:-1</c>) can still be arrived at.
        /// Retail's routine (0x4CB4D0) is written differently and gives the same answer for every sector
        /// of the shipped map (documentation/world-maps-quests.md, A-04). 0 = none.</summary>
        public int NearestAreaInRange(long tileX, long tileY, bool safe)
        {
            AreaList areas = EnsureGameAreas();
            if (areas == null) return 0;
            int nearest = 0;
            long nearestDist = 99999;
            foreach (Area a in areas.Areas)
            {
                if (a.Id == 0) continue;
                long radius = safe && a.RadiusTiles <= 0 ? SectorTiles : a.RadiusTiles;
                long dist = System.Math.Max(System.Math.Abs(a.TileX - tileX), System.Math.Abs(a.TileY - tileY));
                if (dist >= radius || dist >= nearestDist) continue;
                nearest = a.Id;
                nearestDist = dist;
            }
            return nearest;
        }

        // Engine area_from_loc (area.c:585) + get_nearest_area (area.c:483).
        private int AreaFromLoc(Vector2Int loc)
        {
            int pcTownMap = TownMapAt(loc);
            if (pcTownMap == 0) return 0; // TOWNMAP_NONE — wilderness
            if (EnsureGameAreas() == null) return 0;

            // Pure nearest by location_dist (Chebyshev); the best distance is seeded with area 0's
            // location, so anything farther than the "unknown" placeholder loses to it.
            long bestDist = long.MaxValue;
            int bestId = 0;
            if (_gameAreas.TryGet(0, out Formats.World.Area zero))
                bestDist = Chebyshev(loc, zero.TileX, zero.TileY);
            foreach (Formats.World.Area a in _gameAreas.Areas)
            {
                if (a.Id == 0) continue;
                long d = Chebyshev(loc, a.TileX, a.TileY);
                if (d < bestDist) { bestDist = d; bestId = a.Id; }
            }

            if (bestId == 0 || !_gameAreas.TryGet(bestId, out Formats.World.Area best)) return 0;
            // The nearest area must belong to the SAME townmap as the PC's sector (area.c:612).
            return TownMapAt(new Vector2Int((int)best.TileX, (int)best.TileY)) == pcTownMap ? bestId : 0;
        }

        private static long Chebyshev(Vector2Int a, long x, long y)
        {
            long dx = System.Math.Abs(a.x - x), dy = System.Math.Abs(a.y - y);
            return dx > dy ? dx : dy;
        }

        // Lazily load mes/gamearea.mes (shared by the `ia` gate and the Teleportation spell).
        private AreaList EnsureGameAreas()
        {
            if (_gameAreas == null && _vfs != null && _vfs.Exists("mes/gamearea.mes"))
                _gameAreas = AreaList.FromMes(MesReader.Read(_vfs.ReadAllBytes("mes/gamearea.mes")));
            return _gameAreas;
        }

        // Engine townmap_get: the sector's townmap_info (stored in the .sec 0xAA0003 section). Cached —
        // reading a not-currently-loaded sector's header is fine for the occasional dialog check.
        private int TownMapAt(Vector2Int globalTile)
        {
            if (globalTile.x < 0 || globalTile.y < 0 || _vfs == null) return 0;
            long nid = (long)(globalTile.x / SectorTiles) | ((long)(globalTile.y / SectorTiles) << 26);
            if (_townMapBySector.TryGetValue(nid, out int cached)) return cached;

            int townMap = 0;
            string path = $"{_mapFolder}/{nid}.sec";
            if (_vfs.Exists(path))
            {
                try { townMap = SectorReader.ReadSections(_vfs.ReadAllBytes(path)).TownMapInfo; }
                catch (System.Exception e) { Debug.LogWarning($"[Area] townmap read failed for {path}: {e.Message}", this); }
            }
            _townMapBySector[nid] = townMap;
            return townMap;
        }

        private const int GameInitStartingHour = 5; // GAMEINIT_MES_NUM_STARTING_HOUR (gameinit.c:11)
        private int _moduleStartHour = -1;

        /// <summary>The hour of day a new game begins at: entry 5 of the module's
        /// <c>rules/gameinit.mes</c> (<c>gameinit_mod_load</c>, gameinit.c:89-117) — 15 in Arcanum. The
        /// engine falls back to 15 when the file is missing and keeps its built-in 10 when the file has
        /// no such entry.</summary>
        private int ModuleStartHour
        {
            get
            {
                if (_moduleStartHour >= 0) return _moduleStartHour;
                MesFile init = _vfs != null ? LoadMesIfExists("rules/gameinit.mes") : null;
                int hour = init == null ? 15 : 10;
                string text = init?.Get(GameInitStartingHour);
                if (!string.IsNullOrEmpty(text) && int.TryParse(text.Trim(), out int parsed) && parsed >= 0 && parsed < 24) hour = parsed;
                if (_vfs != null) _moduleStartHour = hour;
                return hour;
            }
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
            GameCalendar cal = _timeOfDay ? _timeOfDay.Calendar : null;
            if (cal == null) return;

            long delayMs;
            if (atTimeOfDay)
            {
                long anchorMs = ModuleStartHour * GameCalendar.MsPerHour;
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
            => _scriptTimeEvents.RemoveFirst(scriptNum, OidFor(attachee));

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
            WorldObject wo = oid == PlayerOid ? _playerObject : _worldState?.ByOid(oid);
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
                    ParkedMap = r.ParkedMap,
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

        // Random-encounter state from the save: the deadline + per-entry fire counts (wmap_rnd_load
        // matches saved counts back onto table entries by their mes key).
        private void RestoreWmapRnd(Saves.WorldSaveData session)
        {
            if (session == null) return;
            _wmapRnd.NextFireMs = session.WmapNextFireMs;
            _wmapRnd.TriggerCounts.Clear();
            if (session.WmapTriggers != null)
                foreach (Saves.WmapTriggerRecord t in session.WmapTriggers)
                    _wmapRnd.TriggerCounts[t.Num] = t.Count;
        }

        // Pumped from the central sim driver: fire everything due on the game clock. Runs as SAP_USE with
        // the stored triggerer/attachee (engine script_timeevent_process).
        private System.Func<ScriptTimeEvents.Entry, bool> _fireScriptCall; // cached — the pump runs at 4 Hz

        // ---- World-map random encounters (wmap_rnd.c — see documentation/world-maps-quests.md) ---------------------------

        private readonly RandomEncounters _wmapRnd = new RandomEncounters();
        private Formats.World.WmapRndEncounter _pendingEncounter; // spawns once the arrival sector is live
        private Vector2Int _pendingEncounterAt;                   // the location it was rolled for (global tile)
        private EncounterDeparture _pendingEncounterDeparture;
        private bool _wmapTerrainLoaded;

        /// <summary>Realtime until which the world map refuses to open (engine END_RANDOM_ENCOUNTER, 4 s).</summary>
        public float WorldMapLockedUntil { get; private set; }

        private static int RandomBetween(int lo, int hi) => Random.Range(lo, hi + 1); // inclusive, engine random_between

        // The OVERLAND map's terrain.tdf drives encounter terrain; loaded once, lazily (encounters only
        // roll on the overland, whatever map we currently stand on).
        private void EnsureWmapTerrain()
        {
            if (_wmapTerrainLoaded || _vfs == null) return;
            _wmapTerrainLoaded = true;
            string name = _mapList?.GetName(1); // MapList map 1 = the START_MAP overland
            string path = name != null ? ("maps/" + name).ToLowerInvariant() + "/terrain.tdf" : null;
            if (path == null || !_vfs.Exists(path)) return;
            try { _wmapRnd.Terrain = Formats.World.TerrainGrid.Read(_vfs.ReadAllBytes(path)); }
            catch (Formats.DatFormatException e) { Debug.LogWarning($"[WmapRnd] terrain.tdf unreadable: {e.Message}", this); }
        }

        private bool OnOverland
        {
            get
            {
                string name = _mapList?.GetName(1);
                return name != null && string.Equals(_mapFolder, ("maps/" + name).ToLowerInvariant(),
                    System.StringComparison.OrdinalIgnoreCase);
            }
        }

        // The walking/resting half of the engine's repeating game-time event: reschedule first, then
        // roll at the PC's position when on the overland outside any area (wmap_rnd_timeevent_process).
        private void PumpRandomEncounters()
        {
            TrySpawnPendingEncounter();
            if (_wmapRnd.Data == null || !_timeOfDay) return;
            long now = _timeOfDay.Calendar.TotalMs;
            if (_wmapRnd.NextFireMs < 0) { _wmapRnd.Schedule(now, RandomBetween); return; }
            if (WorldMapTravelActive || !_wmapRnd.Due(now)) return;
            _wmapRnd.Schedule(now, RandomBetween);
            // wmap_rnd_check asks whether the rest interface is up — the menu counts, not only an hour
            // slept (wmap_rnd.c:1003): five times the odds.
            if (!RollEncounter(PlayerGlobalTile, sleeping: _isRestMenuOpen, out Formats.World.WmapRndEncounter enc)) return;
            _pendingEncounter = enc; // walking: the monsters simply appear nearby
            // wmap_rnd_timeevent_process (retail 0x559602-0x559627): a map that is up is closed and
            // refuses to open for four seconds; otherwise an open rest menu is closed.
            bool mapWasUp = false;
            if (_windows != null)
            {
                if (_windows.TryGetOpenWindow(out UI.WorldMapWindow world)) { world.Close(); mapWasUp = true; }
                if (_windows.TryGetOpenWindow(out UI.LocalMapWindow town)) { town.Close(); mapWasUp = true; }
            }
            if (mapWasUp) StartEncounterLock();
            else if (_isRestMenuOpen) CloseRestMenu();
        }

        /// <summary>The travel-loop check — called by the world map once per travelled game hour with the
        /// token's interpolated global tile. True = an encounter fired: the caller lands the party there;
        /// the spawn runs when the arrival sector materializes, and the map locks for 4 s.</summary>
        public bool CheckTravelEncounter(Vector2Int globalTile)
        {
            if (_wmapRnd.Data == null || !_timeOfDay) return false;
            long now = _timeOfDay.Calendar.TotalMs;
            if (_wmapRnd.NextFireMs < 0) { _wmapRnd.Schedule(now, RandomBetween); return false; }
            if (!_wmapRnd.Due(now)) return false;
            _wmapRnd.Schedule(now, RandomBetween);
            if (!RollEncounter(globalTile, sleeping: false, out Formats.World.WmapRndEncounter enc)) return false;
            _pendingEncounter = enc;
            StartEncounterLock();
            return true;
        }

        /// <summary>The rest check (engine: sleeping multiplies the encounter frequency ×5 and interrupts
        /// the sleep) — call after resting advances the clock.</summary>
        public void CheckRestEncounter()
        {
            if (_wmapRnd.Data == null || !_timeOfDay) return;
            long now = _timeOfDay.Calendar.TotalMs;
            if (!_wmapRnd.Due(now)) return;
            _wmapRnd.Schedule(now, RandomBetween);
            if (RollEncounter(PlayerGlobalTile, sleeping: true, out Formats.World.WmapRndEncounter enc))
                _pendingEncounter = enc;
        }

        /// <summary>Random encounters are switched off for the session (engine <c>wmap_rnd_disable</c>,
        /// the <c>-norandom</c> command line switch, main.c:131).</summary>
        public bool RandomEncountersDisabled { get; set; }

        private bool _encounterCheckForced;

        /// <summary>For the developer console (<c>/encounters now</c>): the next check is due at once
        /// and its frequency roll — the first draw of <c>wmap_rnd_check</c> — passes. Everything after
        /// that draw is the game's: the power and the terrain of the place, the table, the entry.</summary>
        public void ForceEncounterCheck()
        {
            if (_timeOfDay) _wmapRnd.NextFireMs = _timeOfDay.Calendar.TotalMs;
            _encounterCheckForced = true;
        }

        // The time event's gates (wmap_rnd_timeevent_process, retail 0x5595B0: the START map, and the PC
        // in no area — area_of_object, which on that map is 0 unless the PC's sector has a town map)
        // and then the wmap_rnd_check pipeline for the location rolled.
        private bool RollEncounter(Vector2Int globalTile, bool sleeping, out Formats.World.WmapRndEncounter enc)
        {
            enc = null;
            if (RandomEncountersDisabled) return false; // wmap_rnd_check's first test
            if (_wmapRnd.Data == null || !OnOverland) return false;
            if (CurrentAreaId() != 0) return false;
            EnsureWmapTerrain();
            var ctx = new Formats.World.WmapRndContext
            {
                TileX = globalTile.x,
                TileY = globalTile.y,
                Sleeping = sleeping,
                Hour = _timeOfDay ? (int)_timeOfDay.Hour : 12,
                PcLevel = _playerObject && _playerObject.Critter != null ? _playerObject.Critter.Level : 1,
                InTown = TownMapAt(globalTile) != 0, // townmap_get(sector) != 0 (retail 0x558EDC)
                GlobalFlagSet = f => _gameState != null && _gameState.GlobalFlag(f) != 0,
                WmapTerrainAt = _wmapRnd.WmapTerrainAt,
                RandomBetween = RandomBetween,
                TriggerCounts = _wmapRnd.TriggerCounts,
            };
            if (_encounterCheckForced)
            {
                _encounterCheckForced = false;
                bool first = true;
                ctx.RandomBetween = (lo, hi) =>
                {
                    if (!first) return RandomBetween(lo, hi);
                    first = false;
                    return lo;
                };
            }
            if (!Formats.World.WmapRndCheck.TryRoll(_wmapRnd.Data, in ctx, out enc)) return false;
            _pendingEncounterAt = globalTile; // the engine makes the monsters at once, round this location
            _pendingEncounterDeparture = WorldMapTravelActive ? CaptureEncounterPaths() : null;
            Debug.Log($"[WmapRnd] encounter — table {enc.TableIndex}, entry {{{enc.MessageNum}}} at {globalTile}.", this);
            return true;
        }

        // Materialize a rolled encounter around the player (wmap_rnd_encounter_spawn): origin 6 tiles
        // west or north (50/50), the 0x5594E0 offset walk per slot, blocked tiles fall back to a clear
        // tile within 6 of the party (or the monster is dropped), occupied tiles drop it. The monsters
        // are ORDINARY NPCs — no OCF_ENCOUNTER (that flag belongs to the script CREATE_OBJECT path);
        // hostility comes purely from their proto's faction/KOS/AI.
        private void TrySpawnPendingEncounter()
        {
            if (_pendingEncounter == null || _transitioning || _pendingJump.HasValue) return;
            if (!_playerObject || _playerCtrl == null) return;
            Formats.World.WmapRndEncounter enc = _pendingEncounter;
            _pendingEncounter = null;
            EncounterDeparture departure = _pendingEncounterDeparture;
            _pendingEncounterDeparture = null;

            // The monsters stand round the location the roll was made for (wmap_rnd_encounter_spawn, retail
            // 0x559260) — the party's tile on foot and at rest, the centre of the sector under the cross
            // on a journey. A journey that an ambush breaks off lands the party on that very sector
            // (WorldMapWindow.Land: the anchor of a nearby area is not taken then), so the sector is
            // loaded by now. It is not only where the landing fell back on an earlier place because the
            // sector under the cross cannot be built here — the engine fills such a sector with one
            // plain tile and puts the monsters on it; ours lets the encounter go.
            Vector2Int at = GlobalToRenderTile(_pendingEncounterAt);
            if (_worldState == null || !_worldState.IsSectorLoaded(WorldState.SectorOf(at.x, at.y)))
            {
                Debug.Log($"[WmapRnd] the encounter at {_pendingEncounterAt} is in a sector that cannot be loaded — let go.", this);
                return;
            }

            SpawnEncounter(enc.Spawns, at, departure, enc.MessageNum);
        }

        private void SpawnEncounter(IReadOnlyList<(int Proto, int Count)> spawns, Vector2Int at, EncounterDeparture departure, int entry)
        {
            bool onJourney = departure != null;
            Vector2Int origin = at + (RandomBetween(1, 100) < 51 ? new Vector2Int(-6, 0) : new Vector2Int(0, -6));
            int spawned = 0;
            foreach ((int basicPrototype, int count) in spawns)
            {
                // The table's numbers are basic prototype numbers (wmap_rnd_encounter_build_object →
                // sub_4685A0, retail 0x468867 `add eax, 0x14`).
                int proto = basicPrototype + BasicPrototypeOffset;
                for (int k = 0; k < count; k++) // k restarts per slot, like the engine
                {
                    Vector2Int requested = origin + RandomEncounters.SpawnOffset(k);
                    Vector2Int tile = requested;
                    // tile_is_blocking (retail 0x4D7110, called at 0x55936F): the tile's own blocking — the
                    // sector's block bit, a facade, blocking tile art. A tree or a rock on the tile does
                    // not count.
                    if (_worldState.IsTerrainBlocked(tile))
                    {
                        Vector2Int? displaced = EncounterDisplacement(departure, RandomBetween(0, 8));
                        if (!displaced.HasValue) continue;
                        tile = displaced.Value;
                    }
                    // Any PC or NPC object on the tile, a body too, drops the monster — but the party is
                    // not there yet when the engine tests this on a journey.
                    if (CritterAt(tile, countDead: true, ignoreParty: onJourney)) continue;
                    WorldObject wo = SpawnWorldActor(proto, tile, createdAt: requested, departure: departure);
                    if (!wo) continue;
                    // The survivors face the place they were rolled for (retail 0x55945A-0x55949F).
                    if (tile != at) SetRotation(wo, Formats.World.LocationMath.Rotation(tile.x, tile.y, at.x, at.y));
                    spawned++;
                }
            }
            Debug.Log($"[WmapRnd] spawned {spawned} monster(s) round {at + _worldDeltas.RenderOrigin} (entry {{{entry}}}).", this);
        }

        private void PumpScriptTimeEvents()
        {
            SweepDeadScriptFx();
            GameCalendar cal = _timeOfDay ? _timeOfDay.Calendar : null;
            if (cal == null || _scriptDb == null || IsChangingMap) return;
            _scriptTimeEvents.Pump(cal.TotalMs, _fireScriptCall ??= e =>
            {
                if (IsChangingMap || _eventLoads.Count != 0) return false;
                WorldObject trig = ResolveScriptOid(e.TriggererOid, out bool trigMissing);
                WorldObject att = ResolveScriptOid(e.AttacheeOid, out bool attMissing);
                if (trigMissing || attMissing)
                {
                    // A missing object in a fully restored sector has been destroyed. Do not retry forever.
                    if (trigMissing && !AwaitScriptSector(e.TriggerSector)) return true;
                    if (attMissing && !AwaitScriptSector(e.AttacheeSector)) return true;
                    return false;
                }
                ScriptFile file = _scriptDb.Get(e.ScriptNum);
                if (file == null) return true;               // unknown script — drop the node
                Debug.Log($"[ScriptTime] fire script {e.ScriptNum}@{e.Line} " +
                          $"(trig '{(trig ? trig.DisplayName : "-")}', att '{(att ? att.DisplayName : "-")}').", this);
                long previous = _firingAtMs;
                _firingAtMs = FiredAt(e.FireAtMs, _timeOfDay.Calendar.TotalMs);
                try { RunScriptCore(file, trig, att, Sap.Use, e.ScriptNum, e.Line); }
                finally { _firingAtMs = previous; }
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
            ObjectProtoInfo info = _protos?.Get(proto);
            if (info == null || info.Type == ObjectType.Pc) return null;
            if (info.Type == ObjectType.Npc) return SpawnWorldActor(proto, tile, encounter);
            string oid = $"SCRIPT_{System.Guid.NewGuid():N}";
            if (IsItem(info.Type))
            {
                WorldObject item = CreateItemFromProto(proto, -1, oid);
                if (item) NotifyItemDropped(item, tile);
                return item;
            }

            Vector2Int global = tile + _worldDeltas.RenderOrigin;
            var record = new Saves.WorldPropRecord { Oid = oid, Map = _mapFolder, Proto = proto, X = global.x, Y = global.y };
            WorldObject body = MaterializeDynamic(proto, tile, placement: record);
            if (!body) return null;
            _worldProps.Add(oid, record);
            AttachWorldObject(body, tile);
            ConsiderRestock(body);
            return body;
        }

        private void RestoreSectorProps(SectorHandle handle)
        {
            foreach (Saves.WorldPropRecord record in _worldProps.Values)
            {
                if (record.Map != _mapFolder) continue;
                Vector2Int tile = new Vector2Int(record.X, record.Y) - _worldDeltas.RenderOrigin;
                if (WorldState.SectorOf(tile.x, tile.y) != handle.Sector || _worldState.ByOid(record.Oid)) continue;
                WorldObject body = MaterializeDynamic(record.Proto, tile, placement: record);
                if (!body) continue;
                AttachSpellPinToSector(body, handle, body.Tile);
                TrackRestock(body);
                TrackSceneryRespawn(body);
                TrackLockTimer(body);
            }
        }

        // Nearby free tile for the console, spells and scripted placement. Wmap rolls only once.
        private Vector2Int FindDisplacementTile(Vector2Int anchor, int maxDist = 3)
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
            List<WorldObject> objs = _worldState?.ObjectsAt(tile);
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
            if (!TryTransferItem(item, holder)) return;
            _events?.Items.RaiseMoved(item, holder, ItemMove.PickUp);
            Debug.Log($"[Script] CREATE_ITEM: proto {proto} '{item.DisplayName}' → '{holder.DisplayName}'.", this);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_TRANSFER_ITEM</c> — move the first inventory item
        /// whose <c>OBJ_F_NAME</c> matches from one holder to the other (engine <c>item_find_by_name</c> +
        /// <c>item_transfer</c>; silently no-ops when absent).</summary>
        public void TransferItemNamed(int nameId, object from, object to)
        {
            if (!(from is WorldObject src) || !(to is WorldObject dst)) return;
            WorldObject item = FindItemNamed(src, nameId);
            if (!item) return;
            if (!TryTransferItem(item, dst)) return;
            _events?.Items.RaiseMoved(item, dst, ItemMove.PickUp);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_DESTROY_ITEM_NAMED</c> — find by name and destroy.</summary>
        public void DestroyItemNamed(int nameId, object holder)
        {
            if (!(holder is WorldObject h)) return;
            WorldObject item = FindItemNamed(h, nameId);
            if (!item) return;
            NotifyObjectConsumed(item);
        }

        // ItemData already falls back to the prototype when the instance has no name.
        private static WorldObject FindItemNamed(WorldObject holder, int nameId)
        {
            if (!holder || holder.Inventory == null) return null;
            foreach (WorldObject it in holder.Inventory)
                if (it && it.NameIndex == nameId)
                    return it;
            return null;
        }

        // ---- IScriptHost: sound / eye-candy (script.c:2249-2296, 2508-2664) ----------------------------

        /// <summary><see cref="IScriptHost"/>: <c>SAT_PLAY_SOUND</c> — non-positional
        /// (<c>gsound_play_sfx(id, 1)</c>).</summary>
        public void PlaySound(int soundId) => _audio?.PlayUi(soundId);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_PLAY_SOUND_ON</c> — positioned at the object.</summary>
        public void PlaySoundOn(int soundId, object obj)
        {
            if (obj is WorldObject wo && wo && _audio != null) _audio.PlayAt(soundId, wo.transform.position);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_PLAY_SOUND_SCHEME</c> — switch music + ambient
        /// schemes (<c>gsound_play_scheme</c>); the audio director owns the cross-fade rules.</summary>
        public void PlaySoundScheme(int musicScheme, int ambientScheme)
            => _events?.World.RaiseSchemeChanged(musicScheme, ambientScheme);

        // Script-attached eye-candy overlays (engine animfx nodes), keyed so STOP can find them.
        private sealed class ScriptVisual
        {
            public WorldObject Target;
            public int Index;
            public bool SpellTable;
            public System.Action Stop;
        }

        private readonly List<ScriptVisual> _scriptVisuals = new List<ScriptVisual>();
        private SpellEyeCandyResolver _spellFxTable, _scriptFxTable;
        private bool _fxTablesBuilt;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_PLAY_SPELL_EYE_CANDY</c> — the operand encodes
        /// <c>spell·10 + component</c>, packed into six slots per spell (engine <c>magictech_fx_add</c>).</summary>
        public void PlaySpellEyeCandy(object obj, int fx) => AttachScriptFx(obj as WorldObject, fx, spellTable: true);

        public void StopSpellEyeCandy(object obj, int fx) => DetachScriptFx(obj as WorldObject, fx, spellTable: true);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_PLAY_SCRIPT_EYE_CANDY</c> — entry <paramref name="num"/>
        /// of <c>Rules/ScriptEyeCandy.mes</c> (same row format, keyed 1:1 — engine <c>script_fx_play</c>).</summary>
        public void PlayScriptEyeCandy(object obj, int num) => AttachScriptFx(obj as WorldObject, num, spellTable: false);

        public void StopScriptEyeCandy(object obj, int num) => DetachScriptFx(obj as WorldObject, num, spellTable: false);

        private void AttachScriptFx(WorldObject wo, int fx, bool spellTable)
        {
            if (!wo || _vfx == null) return;
            EnsureFxTables();
            int index = spellTable ? SpellEyeCandyResolver.Pack(fx) : fx;
            SpellFx sfx = spellTable ? _spellFxTable?.ResolvePacked(index) : _scriptFxTable?.ResolveKey(index);
            if (sfx == null) return;
            (Sprite[] frames, float fps) = ResolveFx(sfx);
            (Sprite[] back, float backFps) = ResolveSpellArt(sfx.BackArtPath, sfx.Palette);
            var visual = new ScriptVisual { Target = wo, Index = index, SpellTable = spellTable };
            _scriptVisuals.Add(visual);
            visual.Stop = _vfx.PlayFx(wo.transform.position, Color.white, sfx, frames, fps, back, backFps,
                wo.transform, sfx.Loops || !sfx.Animates, lightSprite: SpellLightSprite(sfx),
                onFinished: () => _scriptVisuals.Remove(visual));
        }

        private void DetachScriptFx(WorldObject wo, int fx, bool spellTable)
        {
            int index = spellTable ? SpellEyeCandyResolver.Pack(fx) : fx;
            for (int i = _scriptVisuals.Count - 1; i >= 0; i--)
            {
                ScriptVisual visual = _scriptVisuals[i];
                if (visual.Target != wo || visual.Index != index || visual.SpellTable != spellTable) continue;
                _scriptVisuals.RemoveAt(i);
                visual.Stop?.Invoke();
            }
        }

        private void SweepDeadScriptFx()
        {
            for (int i = _scriptVisuals.Count - 1; i >= 0; i--)
                if (!_scriptVisuals[i].Target)
                {
                    _scriptVisuals[i].Stop?.Invoke();
                    _scriptVisuals.RemoveAt(i);
                }
        }

        private void EnsureFxTables()
        {
            if (_fxTablesBuilt) return;
            _fxTablesBuilt = true;
            MesFile ecNames = LoadMesIfExists("art/eye_candy/eye_candy.mes");
            if (ecNames == null) return;
            MesFile spellEc = LoadMesIfExists("rules/spelleyecandy.mes");
            MesFile scriptEc = LoadMesIfExists("rules/scripteyecandy.mes");
            if (spellEc != null) _spellFxTable = new SpellEyeCandyResolver(null, spellEc, ecNames);
            if (scriptEc != null) _scriptFxTable = new SpellEyeCandyResolver(null, scriptEc, ecNames);
        }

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

        /// <summary><see cref="IScriptHost"/>: <c>SAT_ADD_EFFECT</c> — append a <c>rules/effect.mes</c>
        /// entry to a critter with the script's literal <c>EFFECT_CAUSE_*</c> (engine <c>effect_add</c>;
        /// duplicates stack as separate entries).</summary>
        public void AddEffect(object obj, int effectNum, int cause)
        {
            if (!(obj is WorldObject wo) || (wo.Type != ObjectType.Npc && wo.Type != ObjectType.Pc)) return;
            Character.Critter c = wo.EnsureCritter();
            if (c == null) return;
            Character.Effect e = Character.RaceStatsResolver.BuildEffect(_effectMes, effectNum,
                $"Effect {effectNum}", (Character.EffectCause)cause, duration: 0f);
            if (e == null)
            {
                Debug.Log($"[Script] ADD_EFFECT {effectNum}: no parseable modifiers in effect.mes.", this);
                return;
            }
            e.Id = effectNum;
            c.Effects.Add(e);
        }

        /// <summary><see cref="IScriptHost"/>: <c>SAT_REMOVE_EFFECT</c> — one stacked instance, first
        /// match only (engine <c>effect_remove_one_typed</c>).</summary>
        public void RemoveEffect(object obj, int effectNum)
        {
            if (obj is WorldObject wo && wo.Critter != null) wo.Critter.Effects.RemoveFirstById(effectNum);
        }

        // ---- Magick persistence (our analog of the engine's magictech run save, magictech.c:866) -------

        // Actor-owned effects live in the character overlay; invocation-owned effects live in the
        // world graph together with every target, summon, temporary flag and restoration value.
        private void CaptureMagickState(Saves.PlayerSaveData save, Character.PlayerCharacter pc)
        {
            save.ActiveEffects = Saves.SpellSaveMapper.CaptureEffects(pc);
            save.MaintainedSpells = null; // new saves use the complete world invocation graph
        }

        // Rebuild saved effects + maintained spells after the player (and party) exist again.
        private void RestoreMagickState(Saves.PlayerSaveData saved, Character.PlayerCharacter pc)
        {
            if (saved == null || pc == null) return;

            Saves.SpellSaveMapper.RestoreEffects(saved.ActiveEffects, pc, FindSpell);
            if (_saves?.Data?.World?.ActiveSpells != null) return;

            if (saved.MaintainedSpells == null || Character.Casting.Maintenance == null || _spellCatalog == null)
                return;
            foreach (Saves.MaintainRecord r in saved.MaintainedSpells)
            {
                Spell spell = _spellCatalog.Find(s => s != null && s.Id == r.Spell);
                if (spell == null) continue;
                Character.Critter target = r.TargetOid == null ? pc
                    : _worldState?.ByOid(r.TargetOid) is WorldObject wo && wo ? wo.EnsureCritter() : null;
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
                else if (spell.EffectNum >= 0 && Character.Casting.EffectResolver != null)
                {
                    using Character.CritterEffects.RebuildScope loading = target.Effects.Rebuilding();
                    for (int i = 0; i < spell.EffectCount; i++)
                    {
                        Character.Effect e = Character.Casting.EffectResolver(spell, 0f);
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
                ShowHudWarning(MesLine(ref _spellMes, "mes/spell.mes", TeleportBlockedHereLine));
                return;
            }
            // wmap_ui_select opens through the map's own tests (wmap_ui_open_internal): an encounter just
            // fired, a blocked sector, the party under attack — each with the map's line.
            if (!MayOpenMap()) return;
            UI.WorldMapWindow win = _windows ? _windows.OpenWindow<UI.WorldMapWindow>() : null;
            if (win == null) return;
            bool Allowed(int areaId)
                => EnsureGameAreas() != null && _gameAreas.TryGet(areaId, out Formats.World.Area destination)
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
                if (EnsureGameAreas() != null && _gameAreas.TryGet(areaId, out Formats.World.Area a))
                    Teleport(StartMapId, (int)a.TileX, (int)a.TileY); // the START map; followers carried
            });
        }

        private const int TeleportBlockedHereLine = 10000; // spell.mes
        private Formats.World.AntiTeleportRules _antiTeleport;

        private bool CanTeleportFrom(WorldObject source, long? destinationX = null, long? destinationY = null)
        {
            if (!source) return false;
            if (_antiTeleport == null) return true;
            string name = (_mapFolder ?? "").StartsWith("maps/") ? _mapFolder.Substring(5) : _mapFolder;
            if (_mapList == null || !_mapList.TryGetByName(name, out MapListEntry map)) return false;
            Vector2Int sourceTile = GlobalTileOf(source);
            long x = sourceTile.x, y = sourceTile.y;
            bool hasOrigin = map.Type == MapType.StartMap;
            // A map without `Area:` has area 0, whose location (0, 0) is its origin (antiteleport.c:354).
            if (!hasOrigin && map.Area >= 0 && EnsureGameAreas() != null
                && _gameAreas.TryGet(map.Area, out Formats.World.Area area))
            {
                x = area.TileX;
                y = area.TileY;
                hasOrigin = true;
            }
            return _antiTeleport.Allows(map.MapId, hasOrigin, x, y, destinationX, destinationY);
        }

        // ---- Natural healing (engine TIMEEVENT_TYPE_RESTING, critter.c:1461) ---------------------------
        // Only NPCs WITHOUT a PC leader regen passively: heal_rate HP + 3·heal_rate fatigue per GAME hour
        // (critter_resting_heal uses the adjusted rate). PCs and followers heal by sleeping.
        private void RegenWildNpcs()
        {
            if (!_timeOfDay || _worldState == null || IsChangingMap) return;
            long now = _timeOfDay.Calendar.TotalMs;
            foreach (WorldObject body in _worldState.Objects)
                if (body && body.Type == ObjectType.Npc && body.Critter != null && !IsArriving(body))
                    AdvanceResting(body, now);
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

        /// <summary><see cref="IScriptHost"/>: <c>SAT_GIVE_QUEST_XP</c> — same table as the dialog
        /// <c>xp</c> effect (critter_give_xp(quest_get_xp(level))); the local PC is the earner.</summary>
        public void GiveQuestXp(object obj, int xpLevel)
        {
            // critter_give_xp pays PCs only; a missing operand (a null handle in the engine) stands for the PC.
            if (obj is WorldObject wo && wo.Type != ObjectType.Pc) return;
            AwardQuestXp(xpLevel);
        }

        private void AwardQuestXp(int xpLevel)
        {
            int xp = _questLog != null ? _questLog.Xp(xpLevel) : 0;
            if (xp <= 0) return;
            AwardXp(xp);
            if (Gameplay.QuestNotices && _player != null)
                UI.FloatingText.Spawn(_player.transform.position + Vector3.up * FloatTextHeight,
                    $"+{xp} XP", new Color(0.6f, 0.85f, 1f));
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
            bool notices = Gameplay.QuestNotices && _player != null;
            if (change.Highlight && notices)
            {
                string label = Formats.Quest.QuestLog.Label((Formats.Quest.QuestState)change.State);
                UI.FloatingText.Spawn(_player.transform.position + Vector3.up * FloatTextHeight,
                    $"Quest {label}", new Color(1f, 0.9f, 0.4f));
            }

            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;

            // quest.c:386 — the XP is paid as soon as "completed" is asked for, before the global state can
            // turn the change into "completed by another" or a botch. Retail relies on it: lying to the
            // firearms master about Mrs. Rolland (quest 1113) pays the XP and leaves the quest botched.
            if (change.PayXp && _questLog != null)
            {
                int xp = _questLog.QuestXp(num);
                if (xp > 0)
                {
                    AwardXp(xp);
                    if (notices)
                        UI.FloatingText.Spawn(_player.transform.position + Vector3.up * FloatTextHeight,
                            $"+{xp} XP", new Color(0.6f, 0.85f, 1f));
                }
            }

            // quest.c:440 — only a quest that really ends up completed shifts the alignment
            // (gamequest.mes column 2 → STAT_ALIGNMENT; the story clamps it to the stat's range).
            if (change.Completed && _questLog != null && pc != null)
                pc.Story.Alignment += _questLog.AlignmentAdjustment(num);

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
            if (pc == null || _questLog == null) return;
            foreach (int num in _questLog.Numbers)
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
            if (_hud == null) _hud = FindFirstObjectByType<UI.InterfaceHud>();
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
        public bool IsWalkable(int gx, int gy) => _worldState.IsWalkable(gx, gy);

        /// <summary>Rebuilds the walkability debug overlay so it reflects dynamic blocking changes — e.g. a
        /// door that just opened/closed. Public so interactions can refresh it after they mutate the grid.</summary>
        public void RefreshWalkabilityOverlay()
        {
            if (!_walkOverlay)
            {
                var go = new GameObject("PathfindingOverlay");
                go.transform.SetParent(transform, false);
                _walkOverlay = go.AddComponent<WalkabilityOverlay>();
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
            if (!_worldState.HasBounds) return;

            float hw = IsoProjection.HalfWidth / PixelsPerUnit, hh = IsoProjection.HalfHeight / PixelsPerUnit;
            var walk = new Color32(0, 220, 0, 45);
            var block = new Color32(235, 0, 0, 125);
            var verts = new List<Vector3>();
            var cols = new List<Color32>();
            var tris = new List<int>();

            for (int gy = _worldState.MinY; gy <= _worldState.MaxY; gy++)
                for (int gx = _worldState.MinX; gx <= _worldState.MaxX; gx++)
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
        public Vector2Int FindNearestWalkable(Vector2Int tile) => _worldState.FindNearestWalkable(tile);

        // Projectile/combat-effect scenery (saved into the map mid-flight): tesla bolts, fireballs,
        // bullets, thrown weapons. Matched by their art filenames so they can be filtered out.
        private static readonly string[] ProjectileTokens =
            { "proj-", "projectile", "-trav", "fly_arrow", "fly-arrow", "shakram", "fireball", "dagger-rot", "arrow-", "bolt-" };

        private static bool IsProjectileArt(string path)
        {
            foreach (string t in ProjectileTokens)
                if (path.Contains(t)) return true;
            return false;
        }

        private string ResolveObjectArt(uint artId)
        {
            switch (ArtId.Type(artId))
            {
                case ArtId.TypeScenery: return _scenery.Resolve(artId);
                case ArtId.TypeContainer: return _containers.Resolve(artId);
                case ArtId.TypeItem: return _items.Resolve(artId);
                case ArtId.TypeWall: return _walls.Resolve(artId);
                case ArtId.TypePortal: return _portals.Resolve(artId);
                case ArtId.TypeCritter: return _critters.Resolve(artId, forceStand: true);
                case ArtId.TypeMonster: return _monsters.Resolve(artId);
                case ArtId.TypeUniqueNpc: return _uniqueNpcs.Resolve(artId);
                default: return null;
            }
        }

        // ---- roofs -----------------------------------------------------------------------------

        private void RenderRoofs(List<SectorReader.RoofCell> roofs, int offX, int offY, Transform sectorRoot)
        {
            using var sample = RoofsMarker.Auto();
            if (roofs.Count == 0) return;

            var parent = NewChild("Roofs", sectorRoot);
            using var profile = SceneryDiagnostics.Measure("Roofs"); // baseline cost of the per-GameObject roof layer

            foreach (var cell in roofs)
            {
                uint aid = cell.ArtId;
                if (((aid >> 13) & 1) != 0) continue;       // skip "fill" roofs (engine does too)

                string path = _roofResolver.Resolve(aid);
                if (path == null || !_vfs.Exists(path)) continue;

                int frame = (int)((aid >> 14) & 0x1F);      // roof piece selects the art frame
                bool flip = (aid & 1) != 0;                 // flags bit 0 → horizontally mirrored (in-place)
                Sprite sprite = GetRoofSprite(path, frame, flip);
                if (sprite == null) continue;

                // Anchor to the 4×4 block's centre tile, then a tunable roof screen offset
                // (engine roof.c uses sx-=120, sy-=200; expose it so the gap to the walls can be dialled in).
                int gx = offX + cell.CellX * 4 + 2, gy = offY + cell.CellY * 4 + 2;
                Vector3 tile = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit);
                Vector3 pos = tile + IsoProjection.ScreenOffset(RoofScreenOffset.x, RoofScreenOffset.y, PixelsPerUnit);
                var roofSr = Place($"Roof_{cell.CellX}_{cell.CellY}", parent, sprite, pos, 20000 + (gx + gy));
                _loadingHandle?.RoofCells.Add((roofSr, new Vector2Int((gx - 2) / 4, (gy - 2) / 4))); // block → roof-cell coord
            }
        }

        // Groups rendered roof cells into buildings (connected 4×4 blocks) and wires the fade controller,
        // so a whole building's roof fades together when the player steps under it.
        // Creates the roof-fade controller once (after the player exists); buildings filled by RebuildRoofFade.
        private void CreateRoofFade()
        {
            if (_player == null || _roofFade != null) return;
            _roofFade = NewChild("RoofFade", transform).gameObject.AddComponent<RoofFadeController>();
            _roofFade.Player = _player.GetComponent<PlayerController>();
            _roofFade.Ppu = PixelsPerUnit;
            _roofFade.Buildings = new List<RoofFadeController.Building>();
        }

        // Re-groups every loaded sector's roof cells into buildings and hands them to the fade controller.
        // Called whenever a sector loads or unloads (a building straddling a boundary splits — acceptable).
        private void RebuildRoofFade()
        {
            using var sample = RoofFadeMarker.Auto();
            if (_roofFade == null) return;
            var cells = new List<(SpriteRenderer sr, Vector2Int cell)>();
            foreach (SectorHandle h in _sectors.Values) cells.AddRange(h.RoofCells);
            _roofFade.Buildings = GroupRoofBuildings(cells);
        }

        private static List<RoofFadeController.Building> GroupRoofBuildings(List<(SpriteRenderer sr, Vector2Int cell)> roofCells)
        {
            var buildings = new List<RoofFadeController.Building>();
            if (roofCells.Count == 0) return buildings;

            var byCell = new Dictionary<Vector2Int, int>();
            for (int i = 0; i < roofCells.Count; i++) byCell[roofCells[i].cell] = i;

            var seen = new bool[roofCells.Count];
            var dirs = new[] { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
            var stack = new Stack<int>();
            for (int i = 0; i < roofCells.Count; i++)
            {
                if (seen[i]) continue;
                var b = new RoofFadeController.Building { Roofs = new List<SpriteRenderer>(), Cells = new HashSet<Vector2Int>() };
                stack.Push(i); seen[i] = true;
                while (stack.Count > 0)
                {
                    int j = stack.Pop();
                    if (roofCells[j].sr != null) b.Roofs.Add(roofCells[j].sr);
                    b.Cells.Add(roofCells[j].cell);
                    foreach (Vector2Int d in dirs)
                        if (byCell.TryGetValue(roofCells[j].cell + d, out int nj) && !seen[nj]) { seen[nj] = true; stack.Push(nj); }
                }
                buildings.Add(b);
            }
            return buildings;
        }

        // ---- sprite helpers --------------------------------------------------------------------

        // These are thin passes to the session-wide ArtCache — the decode and the caching live there now.
        // The names stay because they are this file's vocabulary at ~40 call sites. Each null-checks _art:
        // Awake returns without building it when the .dat files can't be found, and the DataBoot scene load
        // it schedules doesn't take effect until end of frame, so this frame still runs. The bodies these
        // replaced swallowed that case in a catch-all; a bare dereference would turn it into an NRE storm.
        private Sprite GetSprite(string path, Vector2? pivotOverride = null) => _art?.Simple(path, pivotOverride);

        // Number of frames in a portal's art (rotation 0) — >1 means it can open/close, 1 means
        // "Non Opening" (engine portal_open bails when num_frames == 1).
        private int PortalFrameCount(string path) => _art != null ? _art.FrameCount(path) : 0;

        // Scenery or a container at a specific state frame (art-id bits 14–18). Frame 0 uses the path-keyed cache;
        // other frames reuse the frame-aware loader (hotspot pivot, no mirror). Animated scenery gets a frame
        // animator on top; static state scenery (beds/barrels/levers) stays on this frame.
        private Sprite GetStateFrameSprite(string path, int frame)
            => frame == 0 ? GetSprite(path) : GetRoofSprite(path, frame, false);

        private Sprite GetRoofSprite(string path, int frameIndex, bool flip) => _art?.Roof(path, frameIndex, flip);

        // Critter art is multi-rotation (8 facings) and animated; pick the rotation+frame. The art-id palette
        // index (bits 4–5) selects the recolour (e.g. Virgil's brown robe = palette 2, not the default 0).
        private Sprite GetCritterSprite(string path, int rotation, int frame, int palette = 0)
            => _art?.Critter(path, rotation, frame, palette);

        private SpriteRenderer Place(string name, Transform parent, Sprite sprite, Vector3 localPos, int sortingOrder, bool staged = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            // A unique, ever-increasing Z makes every sprite's depth distinct, so the orthographic
            // transparency sort can never tie (and thus never swap two overlapping sprites as the
            // camera moves). Z doesn't affect screen position under an orthographic camera.
            if (!staged)
            {
                localPos.z = _zCursor;
                _zCursor += 0.0001f;
            }
            go.transform.localPosition = localPos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            if (_material != null) sr.sharedMaterial = _material;
            sr.sortingOrder = sortingOrder;
            return sr;
        }

        private static Transform NewChild(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        // ---- camera ----------------------------------------------------------------------------

        // FrameCamera runs after ring zero. The sector already owns the ordered roof cells.
        internal static Vector3? BuildingFocus(SectorHandle openingSector, float pixelsPerUnit)
        {
            var roofs = openingSector.RoofCells;
            if (roofs.Count == 0) return null;
            Vector3 Center(Vector2Int cell) => IsoProjection.TileToWorld(cell.x * 4 + 2, cell.y * 4 + 2, pixelsPerUnit);

            Vector3 average = Vector3.zero;
            foreach (var roof in roofs) average += Center(roof.cell);
            average /= roofs.Count;

            Vector3 best = Center(roofs[0].cell);
            float bestDistance = (best - average).sqrMagnitude;
            for (int i = 1; i < roofs.Count; i++)
            {
                Vector3 position = Center(roofs[i].cell);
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
            Vector3 center = _playerFocus ?? BuildingFocus(_sectors[Vector2Int.zero], PixelsPerUnit)
                ?? IsoProjection.TileToWorld(SectorTiles / 2, SectorTiles / 2, PixelsPerUnit);
            cam.transform.position = new Vector3(center.x, center.y, -10f);
            cam.orthographicSize = Mathf.Clamp(oneToOne, 3f, fit);

            // Pan/zoom to roam. You can still zoom out to the overview, but it will look grainy
            // (downscaled pixel art) — zoom back toward 1:1 for the faithful view.
            var controller = cam.GetComponent<IsoCameraController>() ?? cam.gameObject.AddComponent<IsoCameraController>();
            _camController = controller;
            controller.IsInputLocked = _cameraInputLocks > 0; // a map window may already be open
            controller.PixelsPerUnit = PixelsPerUnit;
            controller.MinOrthoSize = 2f;
            controller.MaxOrthoSize = fit + 2f;
            controller.SetBounds(new Vector2(min.x, min.y), new Vector2(max.x, max.y));
            controller.FollowTarget = _player != null ? _player.transform : null; // track the avatar
            controller.Follow = true;

            var hover = cam.GetComponent<HoverController>() ?? cam.gameObject.AddComponent<HoverController>();
            hover.Cam = cam; hover.World = _worldState; // mouse-over highlight + name tooltip
            hover.Demo = this;
            _hoverCtrl = hover;                          // repointed at the new WorldState on a map transition

            _questDebug = cam.GetComponent<QuestDebugPanel>() ?? cam.gameObject.AddComponent<QuestDebugPanel>();
            _questDebug.Init(_questLog, _localPlayer, ReinitQuests); // F2 debug seeding
        }
    }
}
