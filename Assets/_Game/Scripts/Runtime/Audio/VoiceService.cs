using System.Collections;
using Arcanum.Formats.Database;
using Arcanum.Formats.Dialog;
using UnityEngine;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The voices of the game (<c>dialog_ui_speech_start</c>, retail 0x5688D0, and <c>gsound_play_voice</c>,
    /// 0x41C370). One recording is heard at a time, from no particular place: a new one cuts off the one
    /// before it, and a line that has no recording leaves it alone.
    /// </summary>
    public sealed class VoiceService : MonoBehaviour
    {
        private const string CacheName = "voice.mp3";

        private DatVirtualFileSystem _vfs;
        private SoundChannel _channel;
        private AudioClip _clip;
        private float _voiceVolume = 1f;
        private string _wanted; // the file asked for and not begun to load
        private bool _isLoading;

        /// <summary>Volume of the voices, 0..1, heard at once in what is being said. Unlike the effects and
        /// the music, a voice is not held at 80 % (retail 0x41C930).</summary>
        public float VoiceVolume
        {
            get => _voiceVolume;
            set
            {
                _voiceVolume = value;
                if (_channel != null) _channel.Master = value;
            }
        }

        /// <summary>The recording asked for last, from the moment it is asked for until it is over; null when
        /// nobody is heard.</summary>
        public string Current => _wanted != null || _isLoading || IsPlaying ? _current : null;

        public bool IsPlaying => _channel != null && _channel.IsPlaying;

        /// <summary>Nobody begins to speak while a film is shown.</summary>
        public bool IsLocked { get; set; }

        /// <summary>Seconds of the recording that is played: how far it is, and how long it is.</summary>
        public float Position => IsPlaying ? _channel.Position : 0f;

        public float Length => IsPlaying ? _clip.length : 0f;

        private string _current;

        public void Init(DatVirtualFileSystem vfs)
        {
            _vfs = vfs;
            _channel = new SoundChannel(gameObject) { Master = _voiceVolume };
        }

        /// <summary>Plays the recording of a line as it is said to a man or to a woman. A line that names a
        /// recording the game does not have silences the one before it, as in the engine.</summary>
        public void Say(SpeechId speech, bool listenerIsMale)
        {
            if (speech.IsNone || _vfs == null || IsLocked) return;
            Stop();
            _current = _wanted = speech.FindFile(listenerIsMale, _vfs.Exists);
            if (_wanted != null && !_isLoading) StartCoroutine(Load());
        }

        /// <summary>Whoever speaks breaks off, at once or in so many seconds.</summary>
        public void Stop(float fadeOut = 0f)
        {
            _current = _wanted = null;
            if (fadeOut > 0f && IsPlaying) _channel.Stop(fadeOut);
            else Release();
        }

        // One load at a time: the player may answer faster than a file is read, and only the last line
        // asked for is worth playing.
        private IEnumerator Load()
        {
            _isLoading = true;
            while (_wanted != null)
            {
                string path = _wanted;
                _wanted = null;
                AudioClip clip = null;
                yield return Mp3Clip.Load(_vfs, path, CacheName, loaded => clip = loaded);
                if (!clip) continue;
                if (_current != path || _wanted != null)
                {
                    Destroy(clip);
                    continue;
                }

                Release();
                _clip = clip;
                _channel.Play(clip);
            }

            _isLoading = false;
        }

        private void Release()
        {
            _channel?.Release();
            if (_clip) Destroy(_clip);
            _clip = null;
        }

        private void Update() => _channel?.Update();

        private void OnDestroy() // the source is gone with the object, the clip is not
        {
            if (_clip) Destroy(_clip);
        }
    }
}
