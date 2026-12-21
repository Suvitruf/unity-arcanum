using ApanasikDI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.UI;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// Composition root. Builds the DI container, constructs and registers the shared service instances
    /// (the game VFS, the UI sprite provider, the prefab factory, the windows manager, the world demo),
    /// then injects them into every [Inject] scene object. Runs before everything else.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class GameInitializer : MonoBehaviour
    {
        private Container _container;
        private SaveSystem _saves;

        // public Container Container => _container;

        private void Start()
        {
            _container = new Container();

            // The world demo mounts the game-data VFS in Awake, so it's ready by our Start.
            var demo = FindFirstObjectByType<ArcanumSectorDemo>();
            if (demo == null || demo.Vfs == null)
            {
                Debug.LogError($"{nameof(GameInitializer)}: no {nameof(ArcanumSectorDemo)} with a mounted VFS found.", this);
                return;
            }

            _container.RegisterSingleton(demo);                              // game state access for windows
            _container.RegisterSingleton(demo.Vfs);                          // shared game-data VFS
            _container.RegisterSingleton(new UiSpriteProvider(demo.Vfs));    // runtime UI sprites from the install
            _container.RegisterSingleton(new PrefabFactory(_container));     // DI-injected prefab instantiation

            var windows = FindFirstObjectByType<WindowsManager>();
            if (windows != null) _container.RegisterSingleton(windows);

            // Global boot coordinator: runs the async init systems and gates the game on all being ready.
            var boot = new GameObject("GameBoot").AddComponent<Boot.GameBoot>();
            boot.transform.SetParent(transform, false);
            _container.RegisterSingleton(boot);

            _container.RegisterSingleton(new LocalPlayer());  // the controlled PlayerCharacter (set when the PC spawns)
            _container.RegisterSingleton(new GameState());    // shared world flags

            // The session-wide art cache (decoded .art + built sprites + the packing atlas). The world builds
            // it when it mounts the .dats; registering it here is what makes it shared rather than the world's
            // private state — any screen that needs art asks for the same instance. Disposed with the container.
            if (demo.Art != null) _container.RegisterSingleton(demo.Art);

            // Spell visuals: a DI object POOL of reusable effect GameObjects (no per-cast Instantiate), played
            // through SpellVfxPlayer. Rented on cast, returned when the bolt/flash finishes.
            _container.RegisterPooled<SpellVfx>(c => SpellVfx.Create(), initial: 0, capacity: 64,
                onRent: v => v.gameObject.SetActive(true), onReturn: v => v.Recycle());
            _container.RegisterSingleton(new SpellVfxPlayer(_container));

            // Input: the device manager, and on top of it the central action map + modal context stack
            // (documentation_unity/controls.md). Same instances as the static accessors — injection and self-bootstrapped
            // components see one stack.
            _container.RegisterSingleton(Controls.GameInput.Instance);
            _container.RegisterSingleton(Controls.InputMap.Instance);

            _saves = new SaveSystem { LoadingWorld = true };                        // character persistence (JSON, background writer)
            _saves.Init();
            _container.RegisterSingleton(_saves);

            // Audio: preloaded sound bank + services; gameplay publishes GameEvents, AudioDirector is the
            // only subscriber (see documentation_unity/audio.md). All bindings come from the install's mes data.
            var events = new GameEvents();
            _container.RegisterSingleton(events);
            var audioGo = new GameObject("Audio");
            audioGo.transform.SetParent(transform, false);
            var sfx = audioGo.AddComponent<Audio.AudioService>();
            var music = audioGo.AddComponent<Audio.MusicService>();
            Audio.SoundBank bank = Audio.SoundBank.Load(demo.Vfs);
            sfx.Init(bank, demo.RenderPixelsPerUnit);
            music.Init(bank, demo.Vfs, sfx, () => demo.Clock != null ? demo.Clock.Hour : 12f);
            sfx.EffectsVolume = PlayerPrefs.GetFloat(UI.MainMenuWindow.EffectsVolumeKey, 0.8f);
            music.MusicVolume = PlayerPrefs.GetFloat(UI.MainMenuWindow.MusicVolumeKey, 0.8f);
            _container.RegisterSingleton(sfx);
            _container.RegisterSingleton(music);
            _container.RegisterSingleton(new Audio.AudioDirector(events, sfx, music));

            // Surface dialog test/effect codes we don't model yet (helps fill gaps over time).
            Formats.Dialog.DialogScriptEvaluator.OnUnsupported =
                (code, arg) => Debug.Log($"Dialog: unsupported script code '{code}' (arg {arg}) — skipped.");

            // Inject into every scene MonoBehaviour (including inactive windows). The container caches
            // one injection plan per TYPE, so this sweep reflects each component type once — types with
            // no [Inject] members return through the cached Empty plan.
            MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++) _container.InjectInto(all[i]);

            Debug.Log($"{nameof(GameInitializer)}: container ready; swept {all.Length} scene components for injection.", this);

            // Start the async boot behind a loading screen: the world's systems init (resolvers + scripts in
            // parallel, then the world streams in); the loading screen hides — revealing the game — when ready.
            boot.Register(demo.CreateBootSystems());
            var loading = new GameObject("LoadingScreen").AddComponent<Boot.LoadingScreen>();
            loading.transform.SetParent(transform, false);
            loading.Bind(boot);
            demo.BootMenuChanged += visible => loading.gameObject.SetActive(!visible);
            boot.Begin();
        }

        private void Update() => _saves?.Tick(Time.deltaTime);

        private void OnApplicationQuit() => _saves?.Shutdown();

        private void OnDestroy()
        {
            _saves?.Shutdown();
            _container?.Dispose();
        }
    }
}
