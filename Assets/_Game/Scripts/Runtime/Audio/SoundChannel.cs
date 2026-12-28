using UnityEngine;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// One thing that is heard at a time: its own volume under the volume of its kind, and the fades of the
    /// engine (<c>tig_sound_update</c>, retail 0x532E30). The owner calls <see cref="Update"/> every frame.
    /// </summary>
    internal sealed class SoundChannel
    {
        /// <summary>The 25 steps of 100 ms in which the schemes come and go (gsound.c, GSOUND_SCHEME_FADE_MS),
        /// and in which every sound dies away when a journey or a slide show begins (wmap_ui.c:1696,
        /// slide_ui.c:128). Everything else is cut.</summary>
        public const float LongFade = 2.5f;

        private readonly AudioSource _source;
        private float _own;
        private float _master = 1f;
        private float _fade = 1f;
        private float _fadeSpeed; // per second: above zero the sound rises, below it dies away

        /// <summary>Volume of the kind of sound, 0..1, heard at once in what is being played.</summary>
        public float Master
        {
            set
            {
                _master = value;
                Apply();
            }
        }

        public bool IsPlaying => _source.isPlaying;

        /// <summary>Whether it is this clip that is heard, or was when Unity paused all sound: then nothing plays, but the
        /// place in the clip stays. A sound that is over is back at its beginning.</summary>
        public bool Holds(AudioClip clip) => clip && _source.clip == clip && (_source.isPlaying || _source.time > 0f);

        /// <summary>Seconds into the clip.</summary>
        public float Position => _source.time;

        public SoundChannel(GameObject host)
        {
            _source = host.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f; // engine audio is 2D with its own volume and balance
        }

        public void Play(AudioClip clip, float volume = 1f, float pan = 0f, bool loop = false, float fadeIn = 0f)
        {
            _own = volume;
            _fade = fadeIn > 0f ? 0f : 1f;
            _fadeSpeed = fadeIn > 0f ? 1f / fadeIn : 0f;
            _source.clip = clip;
            _source.panStereo = pan;
            _source.loop = loop;
            Apply();
            _source.Play();
        }

        public void Stop(float fadeOut = 0f)
        {
            if (fadeOut > 0f && _source.isPlaying)
            {
                _fadeSpeed = -1f / fadeOut;
                return;
            }

            _fadeSpeed = 0f;
            _source.Stop();
        }

        /// <summary>Stops the sound and lets go of its clip, which the caller may destroy.</summary>
        public void Release()
        {
            Stop();
            _source.clip = null;
        }

        /// <summary>One frame of a fade. Real time: the engine fades on, whatever holds the game.</summary>
        public void Update()
        {
            if (_fadeSpeed == 0f) return;
            _fade = Mathf.Clamp01(_fade + _fadeSpeed * Time.unscaledDeltaTime);
            Apply();
            if (_fade <= 0f) Stop();
            else if (_fade >= 1f) _fadeSpeed = 0f;
        }

        private void Apply() => _source.volume = _own * _master * _fade;

        /// <summary>File, seconds into it, volume and whether it rises (+) or dies away (-), for the probes.</summary>
        public override string ToString()
            => System.FormattableString.Invariant($"[{(_source.clip ? _source.clip.name : "none")} at={_source.time:0.0} volume={_source.volume:0.000}")
                + (_fadeSpeed > 0f ? " +]" : _fadeSpeed < 0f ? " -]" : "]");
    }
}
