using ApanasikDI;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Arcanum.Runtime
{
    /// <summary>
    /// The outermost scope: what lives from the start of the program to its end, whatever scene is on. Devices and keys, the
    /// fader, films and slides, brightness, resolution and frame rate. Unity makes it before the first scene, and it serves
    /// every scene that is loaded before the first <c>Start</c> there. A scene with a <see cref="GameInitializer"/> gets the
    /// container instead and builds the session inside it.
    /// </summary>
    /// <remarks>In <c>Awake</c> and <c>OnEnable</c> of a scene nothing is injected yet.</remarks>
    public sealed class GameApplication : MonoBehaviour
    {
        private Container _services;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Begin()
        {
            var host = new GameObject("Application");
            DontDestroyOnLoad(host);
            host.AddComponent<GameApplication>();
        }

        private void Awake()
        {
            _services = new Container();
            _services.RegisterSingleton(_ => new ClientSettings());
            _services.RegisterSingleton(c => new GameInput(() => Time.frameCount, () => Time.unscaledTime,
                new MouseKeyboardSource(), new TouchSource(c.Resolve<ClientSettings>()), new GamepadSource()));
            _services.RegisterSingleton(c => new InputMap(new GameInputKeySource(c.Resolve<GameInput>()), new PlayerPrefsBindingStore()));
            Register<ScreenFader>();
            Register<MoviePlayer>();
            Register<SlideShowPlayer>();
            Register<ScreenModes>();
            Register<ScreenBrightness>();
            Register<FrameRateSettings>();
            Register<RenderStatsOverlay>();

            // These work by themselves, nobody has to ask for them.
            _services.Resolve<ScreenBrightness>();
            _services.Resolve<FrameRateSettings>();
            _services.Resolve<RenderStatsOverlay>();

            SceneManager.sceneLoaded += Serve;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= Serve;
            _services.Dispose();
        }

        private void Register<T>() where T : MonoBehaviour
            => _services.RegisterSingleton(c => c.Resolve<ComponentFactory>().Make<T>(typeof(T).Name, transform));

        private void Serve(Scene scene, LoadSceneMode mode)
        {
            UiInput.Configure(EventSystem.current);
            GameObject[] roots = scene.GetRootGameObjects();
            foreach (GameObject root in roots)
            {
                var session = root.GetComponentInChildren<GameInitializer>(true);
                if (!session) continue;
                session.Init(_services);
                return;
            }

            var components = _services.Resolve<ComponentFactory>();
            foreach (GameObject root in roots) components.InjectInto(root);
        }
    }
}
