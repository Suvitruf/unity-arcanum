using System;
using System.Collections;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.Video;
using Arcanum.Runtime.Controls;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Shows a film over everything, in the middle of a black screen (<c>gmovie_play</c>, retail 0x40DE70, and
    /// <c>tig_movie_play</c>, 0x531530). A key ends it, and so does a finger or a button of a gamepad, but not a
    /// click of the mouse, as in the original. The sound sets the pace: the pictures follow it.
    /// </summary>
    public sealed class MoviePlayer : MonoBehaviour
    {
        [Inject] private GameInput _input;
        [Inject] private InputMap _keys;

        private const float DesignWidth = 800f;   // the width of the original's screen, which most films fill
        private const float LongestStep = 0.25f;  // a stall of the game does not eat the film
        private const string ListPath = "movies/movies.mes";

        private GameObject _canvas;
        private CanvasScaler _scaler;
        private RawImage _image;
        private AudioSource _audio;
        private BinkPictures _pictures;
        private BinkSound _sound;
        private double _clock;

        /// <summary>A film is on. At the end of the program this may be gone before those who ask.</summary>
        public bool IsShowing => _canvas && _canvas.activeSelf;

        /// <summary>The film on the screen and how far it is, for the probes.</summary>
        public string Describe()
            => !IsShowing ? "none" : FormattableString.Invariant(
                $"{_image.texture?.name} at={_clock:0.00} of={_pictures?.Seconds ?? 0:0.00} heard={_audio.isPlaying}");

        private void Awake() => BuildUi();

        /// <summary>The file of a film in <c>movies.mes</c>, or null when the module has none with that number.</summary>
        public static string PathOf(DatVirtualFileSystem vfs, int movie)
        {
            if (vfs == null || !vfs.Exists(ListPath)) return null;
            string file = MesReader.Read(vfs.ReadAllBytes(ListPath)).Get(movie)?.Trim();
            return string.IsNullOrEmpty(file) ? null : "movies/" + file;
        }

        /// <summary>Shows a film with one of its sound tracks, and calls <paramref name="onOver"/> when it has ended or
        /// cannot be shown. One film at a time.</summary>
        public void Play(DatVirtualFileSystem vfs, string path, int soundTrack, Action onOver)
        {
            if (IsShowing || !Open(vfs, path, soundTrack))
            {
                onOver?.Invoke();
                return;
            }
            _keys.PushContext(InputContext.Cutscene);
            _canvas.SetActive(true);
            StartCoroutine(Show(path, onOver));
        }

        /// <summary>Ends the film, as a key does.</summary>
        public void Stop() => _clock = double.PositiveInfinity;

        private bool Open(DatVirtualFileSystem vfs, string path, int soundTrack)
        {
            if (vfs == null || string.IsNullOrEmpty(path) || !vfs.Exists(path)) return false;
            try
            {
                _pictures = new BinkPictures(vfs.OpenRead(path));
                _sound = BinkSound.Open(vfs.OpenRead(path), soundTrack);
                return true;
            }
            catch (Exception e) // a torn file ends in any kind of exception
            {
                Debug.LogWarning($"[Movie] cannot show {path}: {e.Message}");
                Close();
                return false;
            }
        }

        // However the film ends, the screen and the keys are given back.
        private IEnumerator Show(string path, Action onOver)
        {
            yield return GuardedRoutine.Run(Run(path), error => Debug.LogException(error, this));
            Close();
            _canvas.SetActive(false);
            _keys.PopContext(InputContext.Cutscene);
            onOver?.Invoke();
        }

        private IEnumerator Run(string path)
        {
            _clock = 0;
            var texture = new Texture2D(_pictures.Width, _pictures.Height, TextureFormat.RGBA32, false)
            {
                name = path,
                wrapMode = TextureWrapMode.Clamp,
            };
            _image.texture = texture;
            _image.enabled = false;
            _image.rectTransform.sizeDelta = new Vector2(_pictures.Width, _pictures.Height);
            // At its own size on a screen as wide as the original's, and no higher than the screen allows.
            _scaler.referenceResolution = new Vector2(DesignWidth, _pictures.Height);

            while (!_pictures.IsReady && _clock <= 0) yield return null;
            if (_sound != null)
            {
                int samples = (int)((_pictures.Seconds + 1) * _sound.SampleRate);
                _audio.clip = AudioClip.Create(path, samples, _sound.Channels, _sound.SampleRate, true, _sound.Read);
                _audio.Play();
            }

            KeyCode key = KeyCode.None;
            while (_clock < _pictures.Seconds && _pictures.Error == null)
            {
                byte[] picture = _pictures.Take(_clock);
                if (picture != null)
                {
                    texture.LoadRawTextureData(picture);
                    texture.Apply(false);
                    _image.enabled = true;
                }
                yield return null;
                if (IsAskedToEnd(out key)) break;
                float heard = _audio.isPlaying ? _audio.time : 0f;
                _clock = heard > 0f ? Math.Max(heard, _clock) : _clock + Math.Min(Time.unscaledDeltaTime, LongestStep);
            }
            if (_pictures.Error != null) Debug.LogWarning($"[Movie] {path} breaks off: {_pictures.Error.Message}");

            Close();
            while (key != KeyCode.None && _input.KeyHeld(key)) yield return null; // it was meant for the film
            yield return null;
        }

        private bool IsAskedToEnd(out KeyCode key)
        {
            return _input.TryGetKeyDown(out key) || (_input.AnyDown && _input.ActiveDevice != InputDeviceKind.MouseKeyboard);
        }

        private void Close()
        {
            if (_image)
            {
                _image.enabled = false;
                if (_image.texture) Destroy(_image.texture);
                _image.texture = null;
            }
            _audio.Stop();
            if (_audio.clip) Destroy(_audio.clip);
            _audio.clip = null;
            _pictures?.Dispose();
            _sound?.Dispose();
            _pictures = null;
            _sound = null;
        }

        private void OnDestroy() => Close();

        private void BuildUi()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f; // at full volume: the original leaves the films out of its volume settings

            _canvas = new GameObject("MovieCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas.transform.SetParent(transform, false);
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6600; // over the slides, the fade and the loading screen
            _scaler = _canvas.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
            background.transform.SetParent(_canvas.transform, false);
            var rect = (RectTransform)background.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            background.GetComponent<Image>().color = Color.black;

            var picture = new GameObject("Picture", typeof(RectTransform), typeof(RawImage));
            picture.transform.SetParent(_canvas.transform, false);
            _image = picture.GetComponent<RawImage>();
            _image.raycastTarget = false;
            _image.uvRect = new Rect(0f, 1f, 1f, -1f); // the top row of a picture comes first
            _canvas.SetActive(false);
        }
    }
}
