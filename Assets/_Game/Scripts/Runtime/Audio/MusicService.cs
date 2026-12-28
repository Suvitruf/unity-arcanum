using System.Collections;
using System.Collections.Generic;
using System.Text;
using Arcanum.Formats.Database;
using Arcanum.Formats.Sound;
using UnityEngine;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The scheme player (<c>gsound_update</c>, retail 0x41BAF0): two slots, as a rule the music and the
    /// surroundings, each with one scheme of <c>schemelist.mes</c>. Every 250 ms a loop starts or dies away as
    /// the hour enters or leaves its window, and an effect is thrown in at random with its own volume and
    /// balance. A fight has its own music (0x41C4D0), and so has a journey over the world map
    /// (wmap_ui.c:1696); the schemes are silent then and come back afterwards. Songs and effects are read when they are
    /// asked for, and kept by <see cref="SoundFiles"/> while there is a use for them.
    /// </summary>
    public sealed class MusicService : MonoBehaviour
    {
        private const float TickInterval = 0.25f; // GSOUND_PING_INTERVAL_MS
        private const int CombatStingers = 6;     // GSOUND_COMBAT_MUSIC_TRACKS
        private const string CombatSong = "music/combatmusic.mp3";
        private const string TravelSong = "music/arcanum.mp3";

        private SoundBank _bank;
        private SoundFiles _files;
        private System.Func<string, AudioClip, bool> _isUsed;
        private System.Func<float> _hour; // game hour 0..24 (WorldSimulation clock)
        private AudioService _sfx;        // ambient one-shots route through the SFX pool

        private float _musicVolume = 1f;

        /// <summary>Music channel volume 0..1, of which the engine plays <see cref="ClientSettings.Headroom"/> —
        /// re-scales whatever is PLAYING immediately, so the options slider is heard without waiting for the
        /// next track.</summary>
        public float MusicVolume
        {
            get => _musicVolume;
            set
            {
                _musicVolume = value;
                foreach (SoundChannel channel in _channels) channel.Master = value * ClientSettings.Headroom;
            }
        }

        private sealed class Slot
        {
            public SoundScheme Scheme;

            /// <summary>The songs that were started; null while the recording is being read, and for good when
            /// there is none.</summary>
            public readonly Dictionary<SchemeEntry, SoundChannel> Songs = new Dictionary<SchemeEntry, SoundChannel>();

            public int Index => Scheme?.Index ?? 0;
        }

        private readonly Slot[] _slots = { new Slot(), new Slot() };
        private readonly List<SoundChannel> _channels = new List<SoundChannel>(); // a song that dies away keeps its own
        private float _nextTick;
        private int _musicIdx, _ambientIdx; // what was asked for last
        private (int music, int ambient)? _afterTransition;
        private bool _combatMusic;
        private bool _travelMusic;
        private bool _slides;
        private bool _movie;
        private SoundChannel _theme; // a fight's music, or a journey's
        private SoundChannel _stinger;

        // Something else is heard: the schemes are silent and a change of scheme waits.
        private bool Overridden => _combatMusic || _travelMusic || _slides || _movie;

        public void Init(SoundBank bank, DatVirtualFileSystem vfs, AudioService sfx, System.Func<float> gameHour)
        {
            _bank = bank;
            _files = new SoundFiles(bank, vfs);
            _isUsed = IsUsed;
            _sfx = sfx;
            _hour = gameHour;
        }

        /// <summary>Takes up a pair of schemes (<c>gsound_play_scheme</c>, retail 0x41BD50), named by the map, a
        /// sector or a script. One that is heard already goes on, so a new sector with the same music does not
        /// begin it again; 0 is silence.</summary>
        public void PlayScheme(int musicIdx, int ambientIdx)
        {
            _musicIdx = musicIdx;
            _ambientIdx = ambientIdx == musicIdx ? 0 : ambientIdx;
            if (!Overridden) ApplySchemes(); // otherwise it waits (gsound.c:1319)
        }

        private void ApplySchemes()
        {
            Slot music = Playing(_musicIdx), ambient = Playing(_ambientIdx);
            if (music != null && ambient != null) return;

            (int, int) before = (_slots[0].Index, _slots[1].Index);
            if (music == null && ambient == null)
            {
                StopSchemes(SoundChannel.LongFade);
                TakeUp(_slots[0], _musicIdx);
                TakeUp(_slots[1], _ambientIdx);
            }
            else
            {
                Slot other = (music ?? ambient) == _slots[0] ? _slots[1] : _slots[0];
                StopSlot(other, SoundChannel.LongFade);
                TakeUp(other, music == null ? _musicIdx : _ambientIdx);
            }

            _afterTransition = HasTransition(_slots[0]) || HasTransition(_slots[1]) ? _afterTransition ?? before : ((int, int)?)null;
        }

        private Slot Playing(int schemeIdx)
        {
            if (schemeIdx == 0) return null;
            foreach (Slot slot in _slots)
                if (slot.Index == schemeIdx) return slot;
            return null;
        }

        private static bool HasTransition(Slot slot) => slot.Scheme != null && slot.Scheme.Entries.Exists(e => e.IsTransition);

        // gsound_scheme_load, retail 0x41BE20: a song that does not loop begins at once, whatever the hour.
        private void TakeUp(Slot slot, int schemeIdx)
        {
            slot.Scheme = _bank?.Schemes.Get(schemeIdx);
            if (slot.Scheme == null) return;
            StartCoroutine(Prepare(slot.Scheme));
            foreach (SchemeEntry e in slot.Scheme.Entries)
                if (e.IsMusic && !e.IsLoop) StartCoroutine(StartSong(slot, e));
        }

        // The effects of the scheme, so that none is decoded in the frame it is thrown in.
        private IEnumerator Prepare(SoundScheme scheme)
        {
            foreach (SchemeEntry e in scheme.Entries)
                if (!e.IsMusic) yield return _files.Read(e.File);
        }

        private void StopSchemes(float fadeOut)
        {
            foreach (Slot slot in _slots) StopSlot(slot, fadeOut);
        }

        // gsound_scheme_stop: a song that plays once plays to its end.
        private static void StopSlot(Slot slot, float fadeOut)
        {
            foreach (KeyValuePair<SchemeEntry, SoundChannel> song in slot.Songs)
                if (fadeOut <= 0f || song.Key.IsLoop) song.Value?.Stop(fadeOut);
            slot.Songs.Clear();
            slot.Scheme = null;
        }

        /// <summary>Everything is cut before another map opens (<c>gsound_stop_all(0)</c>, map.c:826). A fight or
        /// a journey keeps its theme until it is over.</summary>
        public void Cut()
        {
            _afterTransition = null;
            StopSchemes(0f);
            foreach (SoundChannel channel in _channels)
                if (channel != _theme && channel != _stinger) channel.Stop();
        }

        /// <summary>The music of a fight on or off: the schemes die away and come back.</summary>
        public void SetCombat(bool active)
        {
            if (active == _combatMusic) return;
            _combatMusic = active;
            if (_slides || _movie) return;
            if (active)
            {
                StopSchemes(SoundChannel.LongFade);
                StartCoroutine(PlayCombat());
            }
            else Resume();
        }

        /// <summary>A slide show on/off (<c>slide_ui_start</c>, retail 0x569600): everything dies away, for the
        /// show plays its own music. The engine brings nothing back after it, and only a scheme set
        /// meanwhile is heard then.</summary>
        public void SetSlides(bool active)
        {
            if (active == _slides) return;
            _slides = active;
            if (active)
            {
                StopAllCoroutines();
                _musicIdx = _ambientIdx = 0;
                _afterTransition = null;
                StopSchemes(SoundChannel.LongFade);
                foreach (SoundChannel channel in _channels) channel.Stop(SoundChannel.LongFade);
            }
            else if (!Overridden) ApplySchemes();
        }

        /// <summary>A film on/off (<c>gsound_lock</c>, retail 0x41C610): the schemes are cut, and what was heard before, or
        /// was asked for meanwhile, begins again after it. The music of a fight goes on under the film.</summary>
        public void SetMovie(bool active)
        {
            if (active == _movie) return;
            _movie = active;
            if (_combatMusic && (active || (_theme != null && _theme.IsPlaying))) return;
            if (active)
            {
                StopAllCoroutines();
                StopSchemes(0f);
                foreach (SoundChannel channel in _channels) channel.Stop();
            }
            else Resume();
        }

        // What is to be heard now that something else has ended.
        private void Resume()
        {
            StopAllCoroutines();
            _theme?.Stop();
            _stinger?.Stop();
            if (_slides || _movie) return;
            if (_combatMusic) StartCoroutine(PlayCombat());
            else if (_travelMusic) StartCoroutine(PlayTravel());
            else ApplySchemes();
        }

        /// <summary>The world map's travel music on/off (<c>wmap_ui_state_set</c>, wmap_ui.c:1696-1697 and
        /// :1715): the schemes die away while <c>sound\music\arcanum.mp3</c> rises and loops; the journey
        /// over, it is cut. What was heard before is forgotten (retail 0x5616E2, <c>gsound_stop_all</c>): the next
        /// sector or map with sounds of its own is heard, until then nothing.</summary>
        public void SetTravel(bool active)
        {
            if (active == _travelMusic) return;
            _travelMusic = active;
            if (active)
            {
                _musicIdx = _ambientIdx = 0;
                _afterTransition = null;
            }
            if (_combatMusic || _slides || _movie) return; // a fight's music stays; the schemes are off already
            if (active)
            {
                StopAllCoroutines();
                StopSchemes(SoundChannel.LongFade);
                foreach (SoundChannel channel in _channels) channel.Stop(SoundChannel.LongFade);
                StartCoroutine(PlayTravel());
            }
            else Resume();
        }

        private IEnumerator PlayTravel()
        {
            yield return _files.Read(TravelSong);
            AudioClip theme = _files.Get(TravelSong);
            if (!_travelMusic || _combatMusic || theme == null) yield break;
            _theme ??= NewChannel();
            _theme.Play(theme, loop: true, fadeIn: SoundChannel.LongFade);
        }

        // gsound_start_combat_music, retail 0x41C4D0: one of the stingers over the first bars of the loop.
        private IEnumerator PlayCombat()
        {
            string first = $"music/combat {Random.Range(1, CombatStingers + 1)}.mp3";
            yield return _files.Read(first);
            yield return _files.Read(CombatSong);
            if (!_combatMusic) yield break;
            AudioClip stinger = _files.Get(first), loop = _files.Get(CombatSong);
            _stinger ??= NewChannel();
            _theme ??= NewChannel();
            if (stinger != null) _stinger.Play(stinger);
            if (loop != null) _theme.Play(loop, loop: true);
        }

        private void Update()
        {
            foreach (SoundChannel channel in _channels) channel.Update();
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + TickInterval;
            if (_files == null) return;
            _files.DropUnused(Time.unscaledTime, _isUsed);
            if (Overridden) return;

            int hour = _hour != null ? Mathf.FloorToInt(_hour()) : 12;
            foreach (Slot slot in _slots)
            {
                if (slot.Scheme == null) continue;
                foreach (SchemeEntry e in slot.Scheme.Entries)
                {
                    if (e.IsTransition)
                    {
                        if (!_afterTransition.HasValue || !slot.Songs.TryGetValue(e, out SoundChannel channel)
                            || channel == null || channel.IsPlaying) continue;
                        EndTransition();
                        return; // the slots hold other schemes now
                    }
                    if (e.IsLoop) TickLoop(slot, e, e.InHourWindow(hour));
                    else if (!e.IsMusic && e.InHourWindow(hour) && Random.Range(0, 1000) < e.Frequency)
                    {
                        PlayEffect(e);
                        break; // one effect of a scheme at a time (0x41BCAE; arcanum-ce goes on)
                    }
                }
            }
        }

        private void EndTransition()
        {
            (int music, int ambient) = _afterTransition ?? (_musicIdx, _ambientIdx);
            _afterTransition = null;
            PlayScheme(music, ambient);
        }

        private void TickLoop(Slot slot, SchemeEntry e, bool wanted)
        {
            bool started = slot.Songs.TryGetValue(e, out SoundChannel channel);
            if (wanted && !started) StartCoroutine(StartSong(slot, e));
            else if (!wanted && started)
            {
                channel?.Stop(SoundChannel.LongFade);
                slot.Songs.Remove(e);
            }
        }

        private void PlayEffect(SchemeEntry e)
        {
            AudioClip clip = Clip(e);
            if (clip == null || _sfx == null) return;
            _sfx.PlayClip(clip, SchemeEntry.Raw(e.VolMin, e.VolMax, Roll), SchemeEntry.Raw(e.BalMin, e.BalMax, Roll));
        }

        private static int Roll(int from, int to) => Random.Range(from, to + 1);

        // An effect that is not read yet is left out.
        private AudioClip Clip(SchemeEntry e) => e.SoundId >= 0 ? _bank.Clip(e.SoundId) : _files.Get(e.File);

        // An effect plays in the channels of the other sounds and is over long before its recording goes.
        private bool IsUsed(string file, AudioClip clip)
        {
            foreach (Slot slot in _slots)
            {
                if (slot.Scheme == null) continue;
                foreach (SchemeEntry e in slot.Scheme.Entries)
                    if (string.Equals(e.File, file, System.StringComparison.OrdinalIgnoreCase)) return true;
            }

            foreach (SoundChannel channel in _channels)
                if (channel.Holds(clip)) return true;
            return false;
        }

        private IEnumerator StartSong(Slot slot, SchemeEntry e)
        {
            slot.Songs[e] = null; // claimed before the recording is read, or the next tick would start it again
            yield return _files.Read(e.File);
            AudioClip clip = Clip(e);

            // Meanwhile the scheme may have been dropped, or dropped and taken up again and the song started.
            if (!slot.Songs.TryGetValue(e, out SoundChannel started) || started != null) yield break;
            if (clip == null)
            {
                if (e.IsTransition) EndTransition(); // nothing to wait for
                yield break;
            }
            SoundChannel channel = FreeChannel();
            channel.Play(clip, SchemeEntry.Raw(e.VolMin, e.VolMin, Roll) / 100f, loop: e.IsLoop, fadeIn: SoundChannel.LongFade);
            slot.Songs[e] = channel;
        }

        private SoundChannel FreeChannel()
        {
            foreach (SoundChannel channel in _channels)
                if (channel != _theme && channel != _stinger && !channel.IsPlaying && !IsHeld(channel)) return channel;
            return NewChannel();
        }

        // A loop that Unity paused with the application is not playing, and still has its channel.
        private bool IsHeld(SoundChannel channel)
        {
            foreach (Slot slot in _slots)
                if (slot.Songs.ContainsValue(channel)) return true;
            return false;
        }

        private SoundChannel NewChannel()
        {
            var channel = new SoundChannel(gameObject) { Master = _musicVolume * ClientSettings.Headroom };
            _channels.Add(channel);
            return channel;
        }

        private void OnDestroy() => _files?.Clear(); // the sources are gone with the object, the recordings are not

        /// <summary>What is heard, for the probes: the two schemes, how many files are read and every channel that plays.</summary>
        public string Describe()
        {
            var text = new StringBuilder($"schemes={_slots[0].Index},{_slots[1].Index} asked={_musicIdx},{_ambientIdx} files={_files?.Count ?? 0}");
            foreach (SoundChannel channel in _channels)
                if (channel.IsPlaying) text.Append(' ').Append(channel);
            return text.ToString();
        }
    }
}
