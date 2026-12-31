using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// Composition root of a session, from one load to the next. Builds its scope inside that of the <see cref="GameApplication"/>,
    /// registers what the session shares (the game VFS, the UI sprite provider, the windows, the world demo, audio, saves), then
    /// injects into every component of the scene. Runs before everything else. The container makes the services and disposes them, except those that are handed over ready made.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class GameInitializer : MonoBehaviour
    {
        private Container _application;
        private Container _container;
        private SaveSystem _saves;

        /// <summary>The scope the session is built in (<see cref="GameApplication"/>, before <c>Start</c>).</summary>
        public void Init(Container application) => _application = application;

        private void Start()
        {
            // The world demo mounts the game-data VFS in Awake, so it's ready by our Start.
            var demo = FindFirstObjectByType<ArcanumSectorDemo>();
            if (!demo || demo.Vfs == null)
            {
                Debug.LogError($"{nameof(GameInitializer)}: no {nameof(ArcanumSectorDemo)} with a mounted VFS found.", this);
                return;
            }

            _container = _application.CreateScope("session");
            RegisterWorld(demo);
            RegisterAudio(demo);
            _saves = _container.Resolve<SaveSystem>();
            _container.Resolve<Audio.AudioDirector>(); // nobody asks for it: it listens to the events

            // Surface dialog test/effect codes we don't model yet (helps fill gaps over time).
            Formats.Dialog.DialogScriptEvaluator.OnUnsupported =
                (code, arg) => Debug.Log($"Dialog: unsupported script code '{code}' (arg {arg}) — skipped.");

            // Every component of the scene, inactive windows included. A service that one of them lacks is reported by
            // its name and does not keep the others from theirs.
            var components = _container.Resolve<ComponentFactory>();
            MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++) components.TryInjectInto(all[i]);
            TranslateCaptions();

            Debug.Log($"{nameof(GameInitializer)}: container ready; swept {all.Length} scene components for injection.", this);

            // Start the async boot behind a loading screen: the world's systems init (resolvers + scripts in
            // parallel, then the world streams in); the loading screen hides — revealing the game — when ready.
            var boot = _container.Resolve<Boot.GameBoot>();
            boot.Register(demo.CreateBootSystems());
            var loading = components.Make<Boot.LoadingScreen>("LoadingScreen", transform);
            loading.Bind(boot, demo.FailedStartHint, demo.LeaveFailedStart);
            boot.Ready += demo.Files.Started;
            demo.BootMenuChanged += visible => loading.gameObject.SetActive(!visible);
            boot.Begin();
        }

        // The captions the interface was built with are texts of our own. The game's texts are not on the screens yet.
        private void TranslateCaptions()
        {
            var language = _container.Resolve<TextLanguage>();
            foreach (TMP_Text caption in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string text = language.Own(caption.text ?? "");
                if (text.Length > 0 && text != caption.text) caption.text = text;
            }
        }

        private void RegisterWorld(ArcanumSectorDemo demo)
        {
            _container.RegisterSingleton(demo);        // game state access for windows
            _container.RegisterSingleton(demo.Vfs);    // shared game-data VFS; the world mounted it and closes it
            _container.RegisterSingleton(demo.Files);
            // The session-wide art cache (decoded .art + built sprites + the packing atlas). The world builds it when it
            // mounts the .dats and disposes it; registered here, any screen that needs art asks for the same one.
            if (demo.Art != null) _container.RegisterSingleton(demo.Art);
            _container.RegisterSingleton(_ => LanguageSettings.Open(LanguageSettings.Current));
            _container.RegisterSingleton(c => new UiSpriteProvider(demo.Vfs, // runtime UI sprites from the install
                LanguageSettings.Letters(LanguageSettings.Current), c.Resolve<ClientSettings>().OriginalFonts ? null : OpenFonts.For));

            var windows = FindFirstObjectByType<WindowsManager>();
            if (windows) _container.RegisterSingleton(windows);
            var hud = FindFirstObjectByType<InterfaceHud>(FindObjectsInactive.Include); // UiSkinHost made it in its Awake
            if (hud) _container.RegisterSingleton(hud);

            _container.RegisterSingleton(c => c.Resolve<ComponentFactory>().Make<Boot.GameBoot>("GameBoot", transform)); // runs the async init systems
            _container.RegisterSingleton(c => new GameTexts(demo.Vfs, c.Resolve<TextLanguage>()));
            _container.RegisterSingleton(c => new GameTables(demo.Vfs, c.Resolve<GameTexts>()));
            _container.RegisterSingleton(_ => demo.OpenPrototypes());
            _container.RegisterSingleton(_ => new ObjectArt(demo.Vfs));
            _container.RegisterSingleton(c => new HudMessages(hud, c.Resolve<GameTexts>(), c.Resolve<GameTables>(), c.Resolve<ProtoLibrary>(), c.Resolve<LocalPlayer>()));
            _container.RegisterSingleton(_ => new LocalPlayer()); // the controlled PlayerCharacter (set when the PC spawns)
            _container.RegisterSingleton(_ => new GameState());   // shared world flags
            _container.RegisterSingleton(_ => new GameEvents());
            _container.RegisterSingleton(c => c.Resolve<ComponentFactory>().Make<Cutscenes>("Cutscenes", transform));
            _container.RegisterSingleton(c => new TownMapBook(demo.Vfs, c.Resolve<GameTexts>()));
            _container.RegisterSingleton(_ => new Hotkeys(demo));
            _container.RegisterSingleton(_ => new HotkeyDrag());
            _container.RegisterSingleton(_ => new Targeting());
            _container.RegisterSingleton(c => new FollowerOrders(demo, c.Resolve<GameTexts>(), c.Resolve<Targeting>()));
            _container.RegisterSingleton(c => new PointerTargets(demo, c.Resolve<Targeting>(), c.Resolve<Controls.GameInput>()));
            _container.RegisterSingleton(_ => new SectorFiles(demo.Vfs));
            _container.RegisterSingleton(c => new WorldAreas(c.Resolve<GameTables>(), c.Resolve<LocalPlayer>()));
            _container.RegisterSingleton(c => new WorldTravel(demo, c.Resolve<WorldAreas>(), c.Resolve<TownMapBook>(), c.Resolve<GameEvents>(),
                c.Resolve<HudMessages>()));

            _container.RegisterSingleton(c => new RandomEncounters(demo, demo.Vfs, c.Resolve<GameTexts>(), c.Resolve<GameTables>(),
                c.Resolve<GameState>(), c.Resolve<WorldTravel>()));
            _container.RegisterSingleton(c => new HeroIdentity(c.Resolve<LocalPlayer>(), c.Resolve<GameTables>()));
            _container.RegisterSingleton(c => new PortraitGallery(c.Resolve<GameTexts>(), demo.Art, c.Resolve<HeroIdentity>(), c.Resolve<LocalPlayer>()));
            _container.RegisterSingleton(c => new Crafting(demo, windows, c.Resolve<ProtoLibrary>(), c.Resolve<ObjectArt>(), demo.Art, c.Resolve<Packs>()));
            _container.RegisterSingleton<ICreationWorld>(demo);
            _container.RegisterSingleton(c => c.Resolve<ComponentFactory>().Make<CharacterCreation>("CharacterCreation", transform));

            _container.RegisterSingleton<IInventoryWorld>(demo);
            _container.RegisterSingleton(c => new ItemPictures(c.Resolve<ObjectArt>(), demo.Art));
            _container.RegisterSingleton(c => new ItemRules(demo, c.Resolve<HeroIdentity>(), c.Resolve<ObjectArt>(), c.Resolve<ItemPictures>()));
            _container.RegisterSingleton(c => new Packs(demo, c.Resolve<ItemRules>(), c.Resolve<GameTexts>(), c.Resolve<HudMessages>()));
            _container.RegisterSingleton(c => new Trade(demo, c.Resolve<LocalPlayer>(), c.Resolve<GameTables>(), c.Resolve<Packs>()));

            // Spell visuals: a pool of effect GameObjects (no Instantiate for a cast), lent until the bolt or flash is over.
            _container.RegisterPooled(_ => SpellVfx.Create(), onRent: v => v.gameObject.SetActive(true),
                onReturn: v => v.Recycle(), onDiscard: v => v.Discard());
            _container.RegisterSingleton(c => new SpellVfxPlayer(c.Resolve<IObjectPool<SpellVfx>>(), c.Resolve<Audio.AudioService>()));
            _container.RegisterSingleton(c => new ScriptEffects(c.Resolve<SpellVfxPlayer>(), c.Resolve<GameTables>(), demo.Art));

            _container.RegisterSingleton(c => new ScriptHost(demo, c.Resolve<LocalPlayer>(), c.Resolve<GameState>(), c.Resolve<HeroIdentity>(),
                c.Resolve<GameTexts>(), c.Resolve<GameTables>(), c.Resolve<HudMessages>(), c.Resolve<ProtoLibrary>(), c.Resolve<Packs>(),
                c.Resolve<Cutscenes>(), c.Resolve<ScriptEffects>(), c.Resolve<Audio.AudioService>(), c.Resolve<GameEvents>()));

            _container.RegisterSingleton(_ => new WorldMaterials());
            _container.RegisterSingleton(c => new WorldLight(demo, demo.Vfs, demo.Art, c.Resolve<SpellVfxPlayer>()));
            _container.RegisterSingleton(c => new SunShadows(demo, c.Resolve<WorldLight>(), c.Resolve<WorldMaterials>()));

            _container.RegisterSingleton(c => new ObjectBuilder(c.Resolve<ProtoLibrary>(), c.Resolve<GameTexts>(), c.Resolve<ObjectArt>(), demo.Art,
                c.Resolve<WorldMaterials>(), c.Resolve<WorldLight>(), c.Resolve<SunShadows>(), () => demo.AnimateScenery));
            _container.RegisterSingleton(c => new SectorLoader(demo, demo.Vfs, c.Resolve<SectorFiles>(), c.Resolve<ProtoLibrary>(), c.Resolve<GameTables>(),
                c.Resolve<ObjectArt>(), demo.Art, c.Resolve<WorldMaterials>(), c.Resolve<WorldLight>(), c.Resolve<ObjectBuilder>()));
            RegisterSpells(demo);

            _container.RegisterSingleton(c => // character persistence (JSON, background writer)
            {
                var saves = new SaveSystem
                {
                    LoadingWorld = true,
                    Story = demo.Files.Story,
                    Texts = c.Resolve<GameTexts>(),
                    Opened = data => TakeLanguage(data, demo, c.Resolve<GameTexts>(), c.Resolve<ProtoLibrary>()),
                };
                saves.Init();
                return saves;
            });
        }

        private static void TakeLanguage(CharacterSaveData data, ArcanumSectorDemo demo, GameTexts texts, ProtoLibrary protos)
        {
            string before = data.Language ?? "", now = LanguageSettings.Current;
            if (before == now) return;
            data.Language = now.Length > 0 ? now : null;
            if (!LanguageSettings.IsAvailable(before)) return; // a language that is no more, or not in this build
            var names = new SavedNames(new GameTexts(demo.Vfs, LanguageSettings.Open(before)), texts, protos);
            names.Translate(data);
        }

        // A preloaded sound bank and the services over it. Gameplay publishes GameEvents, AudioDirector is the only
        // subscriber (documentation_unity/audio.md). All bindings come from the install's mes data.
        private void RegisterSpells(ArcanumSectorDemo demo)
        {
            _container.RegisterSingleton(_ => new ActorControllers());
            _container.RegisterSingleton(c => new SpellTargets(demo, c.Resolve<ActorControllers>()));
            _container.RegisterSingleton(c => new Hazards(demo, c.Resolve<SpellTargets>(), c.Resolve<ObjectArt>(), demo.Art));
            _container.RegisterSingleton(c => new SpellLook(demo, c.Resolve<SpellTargets>(), c.Resolve<WorldMaterials>()));
            _container.RegisterSingleton(c => new SpellPictures(demo, c.Resolve<Hazards>(), c.Resolve<SpellVfxPlayer>(), c.Resolve<GameTables>(), demo.Art));
            _container.RegisterSingleton(c => new SpellEffects(demo, c.Resolve<SpellTargets>(), c.Resolve<SpellPictures>(), c.Resolve<SpellLook>(),
                c.Resolve<ScriptEffects>(), c.Resolve<GameTexts>(), c.Resolve<GameTables>(), c.Resolve<HudMessages>(), c.Resolve<ProtoLibrary>(),
                c.Resolve<WorldAreas>(), c.Resolve<ItemRules>(), c.Resolve<Packs>(), c.Resolve<GameEvents>()));
            _container.RegisterSingleton(c => new SpellCasts(demo, c.Resolve<SpellTargets>(), c.Resolve<SpellPictures>(), c.Resolve<SpellLook>(),
                c.Resolve<SpellEffects>(), c.Resolve<SpellVfxPlayer>(), demo.Art));
        }

        private void RegisterAudio(ArcanumSectorDemo demo)
        {
            var host = new GameObject("Audio");
            host.transform.SetParent(transform, false);
            _container.RegisterSingleton(_ => Audio.SoundBank.Load(demo.Vfs));
            _container.RegisterSingleton(c =>
            {
                var sfx = c.Resolve<ComponentFactory>().Add<Audio.AudioService>(host);
                sfx.Init(c.Resolve<Audio.SoundBank>(), demo.RenderPixelsPerUnit);
                sfx.EffectsVolume = c.Resolve<ClientSettings>().Effects;
                return sfx;
            });
            _container.RegisterSingleton(c =>
            {
                var music = c.Resolve<ComponentFactory>().Add<Audio.MusicService>(host);
                music.Init(c.Resolve<Audio.SoundBank>(), demo.Vfs, c.Resolve<Audio.AudioService>(), () => demo.Clock != null ? demo.Clock.Hour : 12f);
                music.MusicVolume = c.Resolve<ClientSettings>().Music;
                return music;
            });
            _container.RegisterSingleton(c =>
            {
                var voice = c.Resolve<ComponentFactory>().Add<Audio.VoiceService>(host);
                voice.Init(demo.Vfs);
                voice.VoiceVolume = c.Resolve<ClientSettings>().Voice;
                return voice;
            });
            _container.RegisterSingleton(c => new Audio.AudioDirector(c.Resolve<GameEvents>(), c.Resolve<Audio.AudioService>(),
                c.Resolve<Audio.MusicService>(), c.Resolve<Audio.VoiceService>()));
        }

        private void Update() => _saves?.Tick(Time.deltaTime);

        private void OnApplicationQuit() => _saves?.Shutdown();

        // A phone may end the game in the background without OnApplicationQuit. A pause on a computer is a window
        // that has lost the focus.
        private void OnApplicationPause(bool isPaused)
        {
            if (isPaused && Application.isMobilePlatform) _saves?.SaveNow();
        }

        private void OnDestroy()
        {
            _saves?.Shutdown();
            _container?.Dispose();
        }
    }
}
