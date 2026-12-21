using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The endgame/death slideshow (ports the engine's <c>gameslide.c</c> + slide UI): full-screen 800×600
    /// slides from <c>rules/slide.mes</c> — each an 8-bit BMP from <c>slide/</c> with a narration MP3 from
    /// <c>sound/speech/slide/</c>. A slide holds until its narration finishes (or a default hold when the
    /// MP3 is missing); a click or key advances early. Builds its own top-most canvas on demand.
    /// Scripts queue slides via <c>SAT_QUEUE_SLIDE</c>; <c>SAT_END_GAME_AND_PLAY_SLIDES</c> and the
    /// player-death flow play the queue (see documentation_unity/scripting.md).
    /// </summary>
    public sealed class SlideShowPlayer : MonoBehaviour
    {
        private const float DefaultHoldSeconds = 10f; // no-MP3 fallback (credits time via 10second.mp3)
        private const string MusicPath = "sound/music/DwarvenMusic.mp3"; // slide_ui.c:130 — looped under the show
        private const float MusicVolume = 0.25f;      // the engine plays it at volume-fade 25

        private static SlideShowPlayer _instance;

        private GameObject _canvas;
        private RawImage _image;
        private AudioSource _audio;
        private AudioSource _music;
        private bool _advance;
        private bool _abort;

        /// <summary>The scene-wide slideshow player, created on first use.</summary>
        public static SlideShowPlayer Instance
        {
            get
            {
                if (!_instance)
                {
                    var go = new GameObject("SlideShowPlayer");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<SlideShowPlayer>();
                    _instance.BuildUi();
                }
                return _instance;
            }
        }

        public bool IsPlaying { get; private set; }

        /// <summary>A show is on — asked without making the player when there is none yet.</summary>
        public static bool IsShowing => _instance && _instance.IsPlaying;

        /// <summary>Plays <paramref name="slideIds"/> in order (unknown ids are skipped), then invokes
        /// <paramref name="onFinished"/>. A second call while playing is ignored (one show at a time).</summary>
        public void Play(DatVirtualFileSystem vfs, SlideTable table, IReadOnlyList<int> slideIds, Action onFinished)
        {
            if (IsPlaying || vfs == null || table == null || slideIds == null) return;
            IsPlaying = true;
            Controls.InputMap.Instance.PushContext(Controls.InputContext.Cutscene); // the show owns input
            _canvas.SetActive(true);
            StartCoroutine(RunShow(vfs, table, slideIds, onFinished));
        }

        private IEnumerator RunShow(DatVirtualFileSystem vfs, SlideTable table, IReadOnlyList<int> slideIds, Action onFinished)
        {
            _abort = false;

            // DwarvenMusic loops quietly under the whole show (slide_ui.c:130).
            AudioClip music = null;
            yield return LoadMp3(vfs, MusicPath, c => music = c);
            if (music)
            {
                _music.clip = music;
                _music.loop = true;
                _music.volume = MusicVolume;
                _music.Play();
            }

            foreach (int id in slideIds)
            {
                if (_abort) break; // ESC ends the whole show (slide_ui.c)
                SlideEntry slide = table.Get(id);
                if (slide == null)
                {
                    Debug.LogWarning($"[SlideShow] unknown slide {id} — skipped.");
                    continue;
                }

                Texture2D tex = LoadBmp(vfs, "slide/" + slide.Bmp);
                if (!tex) continue;
                if (_image.texture) Destroy(_image.texture);
                _image.texture = tex;

                AudioClip clip = null;
                yield return LoadMp3(vfs, "sound/speech/slide/" + slide.Mp3, c => clip = c);

                // Engine fades each slide in from black (48 steps ≈ 0.8 s) before the voiceover.
                _advance = false;
                yield return FadeImage(0f, 1f, 0.8f);

                float hold = DefaultHoldSeconds;
                if (clip)
                {
                    hold = clip.length;
                    _audio.clip = clip;
                    _audio.Play();
                }

                for (float t = 0f; t < hold && !_advance && !_abort; t += Time.unscaledDeltaTime)
                    yield return null;

                _audio.Stop();
                if (clip) Destroy(clip);
                _advance = false; // a skip consumed the hold — the fade-out still plays
                yield return FadeImage(1f, 0f, 0.8f);
            }

            _music.Stop();
            if (music) Destroy(music);
            if (_image.texture) Destroy(_image.texture);
            _image.texture = null;
            _canvas.SetActive(false);
            IsPlaying = false;
            Controls.InputMap.Instance.PopContext(Controls.InputContext.Cutscene);
            onFinished?.Invoke();
        }

        private IEnumerator FadeImage(float from, float to, float seconds)
        {
            for (float t = 0f; t < seconds && !_abort && !_advance; t += Time.unscaledDeltaTime)
            {
                _image.color = new Color(1f, 1f, 1f, Mathf.Lerp(from, to, t / seconds));
                yield return null;
            }
            _image.color = new Color(1f, 1f, 1f, to);
        }

        private void Update()
        {
            if (!IsPlaying) return;
            if (Controls.InputMap.Instance.Down(Controls.GameAction.Cancel, Controls.InputContext.Cutscene))
                _abort = true;                                                     // abort the whole show
            else if (Controls.GameInput.Instance.AnyDown) _advance = true; // any key or button skips this slide
        }

        private static Texture2D LoadBmp(DatVirtualFileSystem vfs, string path)
        {
            try
            {
                BmpImage bmp = BmpReader.Read(vfs.ReadAllBytes(path));
                return BmpTexture.ToTexture(bmp, path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SlideShow] failed to load {path}: {e.Message}");
                return null;
            }
        }

        // Slide MP3s live inside the module .dat — extract to a temp cache file so Unity's MPEG
        // decoder (UnityWebRequest, file-based) can stream it.
        private static IEnumerator LoadMp3(DatVirtualFileSystem vfs, string path, Action<AudioClip> done)
        {
            byte[] bytes = null;
            try { bytes = vfs.ReadAllBytes(path); }
            catch (Exception e) { Debug.LogWarning($"[SlideShow] missing narration {path}: {e.Message}"); }
            if (bytes == null)
            {
                done(null);
                yield break;
            }

            string file = Path.Combine(Application.temporaryCachePath, "slide_" + Path.GetFileName(path));
            File.WriteAllBytes(file, bytes);
            using UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip("file://" + file, AudioType.MPEG);
            yield return req.SendWebRequest();
            done(req.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(req) : null);
        }

        private void BuildUi()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _music = gameObject.AddComponent<AudioSource>();
            _music.playOnAwake = false;
            _music.spatialBlend = 0f;

            _canvas = new GameObject("SlideCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas.transform.SetParent(transform, false);
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6500; // above the fade overlay — the show plays over a faded world
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);

            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(_canvas.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = Color.black;

            var img = new GameObject("Slide", typeof(RectTransform), typeof(RawImage));
            img.transform.SetParent(_canvas.transform, false);
            var rt = (RectTransform)img.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(800, 600); // slides are authored 800×600 — the full design space
            _image = img.GetComponent<RawImage>();
            _image.raycastTarget = false;

            _canvas.SetActive(false);
        }
    }
}
