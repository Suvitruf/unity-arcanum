using System.Collections.Generic;
using Arcanum.Formats.Sound;
using UnityEngine;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The only Unity-audio owner for SFX: a pool of 2D <see cref="AudioSource"/>s fed by the preloaded
    /// <see cref="SoundBank"/>. Positional playback uses the engine model (gsound.c:862-945): isometric
    /// distance with DOUBLED screen-y, linear volume falloff between the per-size radii from
    /// <c>soundparams.mes</c>, stereo pan from the horizontal offset only. The listener is the player;
    /// distances are engine screen pixels (40 px = one tile).
    /// </summary>
    public sealed class AudioService : MonoBehaviour
    {
        private const int PoolSize = 16;

        private SoundBank _bank;
        private float _pixelsPerUnit = 1f;
        private Vector3 _listener;
        private readonly List<SoundChannel> _pool = new List<SoundChannel>();
        private float _effectsVolume = 1f;

        /// <summary>Effects channel volume 0..1 (the engine's 0–10 scale, of which it plays
        /// <see cref="ClientSettings.Headroom"/>). Setting it re-scales sounds that are ALREADY playing, so the options
        /// slider is heard immediately.</summary>
        public float EffectsVolume
        {
            get => _effectsVolume;
            set
            {
                _effectsVolume = value;
                foreach (SoundChannel channel in _pool) channel.Master = value * ClientSettings.Headroom;
            }
        }

        public SoundBank Bank => _bank;

        /// <summary>No sound begins while a film is shown.</summary>
        public bool IsLocked { get; set; }

        public void Init(SoundBank bank, float pixelsPerUnit)
        {
            _bank = bank;
            _pixelsPerUnit = pixelsPerUnit;
            for (int i = 0; i < PoolSize; i++)
            {
                _pool.Add(new SoundChannel(gameObject) { Master = _effectsVolume * ClientSettings.Headroom });
            }
        }

        /// <summary>The player's world position — positional volume/pan are computed against it.</summary>
        public void SetListener(Vector3 worldPos) => _listener = worldPos;

        /// <summary>A UI/global sound: full volume, centered.</summary>
        public void PlayUi(int soundId) => Play(_bank?.Clip(soundId), SoundParams.VolumeMax, SoundParams.BalanceCenter);

        /// <summary>A positional sound at a world position (gsound_play_sfx_at_loc).</summary>
        public void PlayAt(int soundId, Vector3 worldPos, SoundSize size = SoundSize.Large)
        {
            AudioClip clip = _bank?.Clip(soundId);
            if (clip == null) return;
            (int vol, int bal) = Positional(worldPos, size);
            Play(clip, vol, bal);
        }

        /// <summary>A positional clip by file (scheme ambients), with explicit engine volume/balance.</summary>
        public void PlayClip(AudioClip clip, int volume, int balance) => Play(clip, volume, balance);

        /// <summary>Every effect that is heard dies away (<c>gsound_stop_all</c>).</summary>
        public void StopAll(float fadeOut)
        {
            foreach (SoundChannel channel in _pool) channel.Stop(fadeOut);
        }

        /// <summary>Engine volume (0–127) + balance (0–127) for a source at a world position.</summary>
        public (int volume, int balance) Positional(Vector3 worldPos, SoundSize size)
        {
            if (_bank == null) return (SoundParams.VolumeMax, SoundParams.BalanceCenter);
            float dxPx = (worldPos.x - _listener.x) * _pixelsPerUnit;
            float dyPx = (worldPos.y - _listener.y) * _pixelsPerUnit * 2f; // GSOUND_ISOMETRIC_Y_SCALE
            float dist = Mathf.Sqrt(dxPx * dxPx + dyPx * dyPx);
            return (_bank.Params.Volume(size, dist), _bank.Params.Balance(dxPx));
        }

        private void Update()
        {
            foreach (SoundChannel channel in _pool) channel.Update();
        }

        // All 16 busy — the sound is dropped (engine channel limit behaves the same). The engine divides a volume of
        // up to 127 by 100 (0x41B318).
        private void Play(AudioClip clip, int volume, int balance)
        {
            if (clip == null || volume <= 0 || IsLocked) return;
            foreach (SoundChannel channel in _pool)
            {
                if (channel.IsPlaying) continue;
                channel.Play(clip, volume / 100f, (balance - SoundParams.BalanceCenter) / 63f);
                return;
            }
        }
    }
}
