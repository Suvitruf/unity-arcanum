using System;
using System.Collections;
using System.Collections.Generic;
using ApanasikDI;
using UnityEngine;
using UnityEngine.UI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Audio;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The endgame/death slideshow (ports the engine's <c>gameslide.c</c> + slide UI): full-screen 800×600
    /// slides from <c>rules/slide.mes</c> — each an 8-bit BMP from <c>slide/</c> with a narration MP3 from
    /// <c>sound/speech/slide/</c>. A slide holds until its narration finishes (or a default hold when the
    /// MP3 is missing); a click or key advances early. Builds its own top-most canvas.
    /// Scripts queue slides via <c>SAT_QUEUE_SLIDE</c>; <c>SAT_END_GAME_AND_PLAY_SLIDES</c> and the
    /// player-death flow play the queue (see documentation_unity/scripting.md).
    /// </summary>
    public sealed class SlideShowPlayer : MonoBehaviour
    {
        [Inject] private ClientSettings _settings;
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;

        private const float DefaultHoldSeconds = 10f; // no-MP3 fallback (credits time via 10second.mp3)
        private const string MusicPath = "sound/music/DwarvenMusic.mp3"; // slide_ui.c:130 — looped under the show

        private const string CacheName = "slide.mp3";

        private GameObject _canvas;
        private RawImage _image;
        private AudioSource _audio;
        private SoundChannel _music;
        private AudioClip _musicClip;
        private bool _advance;
        private bool _abort;

        public bool IsPlaying { get; private set; }

        /// <summary>The number in slide.mes of the slide on the screen, -1 between shows.</summary>
        public int CurrentSlide { get; private set; } = -1;

        private void Awake() => BuildUi();

        /// <summary>Plays <paramref name="slideIds"/> in order (unknown ids are skipped), then invokes
        /// <paramref name="onFinished"/>. A second call while playing is ignored (one show at a time).</summary>
        public void Play(DatVirtualFileSystem vfs, SlideTable table, IReadOnlyList<int> slideIds, Action onFinished)
        {
            if (IsPlaying || vfs == null || table == null || slideIds == null) return;
            IsPlaying = true;
            _keys.PushContext(Controls.InputContext.Cutscene); // the show owns input
            _canvas.SetActive(true);
            StartCoroutine(Show(vfs, table, slideIds, onFinished));
        }

        // However the show ends, the screen and the keys are given back and the game goes on.
        private IEnumerator Show(DatVirtualFileSystem vfs, SlideTable table, IReadOnlyList<int> slideIds, Action onFinished)
        {
            yield return GuardedRoutine.Run(RunShow(vfs, table, slideIds), error => Debug.LogException(error, this));
            _audio.Stop();
            _music.Release();
            if (_musicClip) Destroy(_musicClip);
            if (_image.texture) Destroy(_image.texture);
            _image.texture = null;
            _canvas.SetActive(false);
            CurrentSlide = -1;
            IsPlaying = false;
            _keys.PopContext(Controls.InputContext.Cutscene);
            onFinished?.Invoke();
        }

        private IEnumerator RunShow(DatVirtualFileSystem vfs, SlideTable table, IReadOnlyList<int> slideIds)
        {
            _abort = false;

            // The narration is a voice and the music is music: both keep the volumes of the Options page
            // (gsound_play_voice and gsound_play_music_indefinitely, whose 25 is the length of a fade).
            _audio.volume = _settings.Voice;
            _music.Master = _settings.Music * ClientSettings.Headroom;

            // DwarvenMusic rises as the sounds of the game die away and loops under the whole show
            // (slide_ui.c:130). It is cut when the show ends.
            yield return Mp3Clip.Load(vfs, MusicPath, CacheName, c => _musicClip = c);
            if (_musicClip) _music.Play(_musicClip, loop: true, fadeIn: SoundChannel.LongFade);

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
                CurrentSlide = id;

                AudioClip clip = null;
                yield return Mp3Clip.Load(vfs, "sound/speech/slide/" + slide.Mp3, CacheName, c => clip = c);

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
            _music.Update();
            if (_keys.Down(Controls.GameAction.Cancel, Controls.InputContext.Cutscene))
                _abort = true;                                                     // abort the whole show
            else if (_input.AnyDown) _advance = true; // any key or button skips this slide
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

        private void BuildUi()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _music = new SoundChannel(gameObject);

            _canvas = new GameObject("SlideCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas.transform.SetParent(transform, false);
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6500; // above the fade overlay — the show plays over a faded world
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand; // the whole slide, also on a wide screen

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
