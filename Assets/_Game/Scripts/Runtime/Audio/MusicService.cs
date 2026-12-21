using System.Collections;
using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Database;
using Arcanum.Formats.Sound;
using UnityEngine;
using UnityEngine.Networking;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The scheme player (gsound.c:1179-1254 <c>gsound_update</c>): two concurrent slots — 0 music,
    /// 1 ambient — each holding one scheme from <c>schemelist.mes</c>. Every 250 ms tick: looping entries
    /// start/stop as the game hour crosses their <c>/time</c> window; ambient one-shots fire on
    /// d1000 &lt; <c>/freq</c> with randomized volume/pan. Combat music (gsound.c:1718-1786) saves the
    /// schemes, plays a random <c>music/combat N.mp3</c> stinger then loops <c>combatmusic.mp3</c>, and
    /// restores on combat end. A journey over the world map does the same with <c>music/arcanum.mp3</c>
    /// (wmap_ui.c:1697 — every sound is stopped and the theme loops until the journey ends). MP3s stream from the module's loose <c>sound/</c> folder; WAV ambients come
    /// from the preloaded bank.
    /// </summary>
    public sealed class MusicService : MonoBehaviour
    {
        private const float TickInterval = 0.25f; // GSOUND_PING_INTERVAL_MS

        private SoundBank _bank;
        private DatVirtualFileSystem _vfs;
        private System.Func<float> _hour; // game hour 0..24 (WorldSimulation clock)
        private AudioService _sfx;        // ambient one-shots route through the SFX pool

        private float _musicVolume = 0.8f;

        /// <summary>Music channel volume 0..1 — re-scales the PLAYING loops and combat music immediately,
        /// so the options slider is heard without waiting for the next track.</summary>
        public float MusicVolume
        {
            get => _musicVolume;
            set
            {
                _musicVolume = value;
                foreach (Slot slot in _slots)
                    if (slot.Source != null && slot.ActiveLoop != null)
                        slot.Source.volume = slot.ActiveLoop.VolMax / 100f * value;
                if (_combatSource != null && _combatSource.isPlaying) _combatSource.volume = value;
            }
        }

        private sealed class Slot
        {
            public SoundScheme Scheme;
            public SchemeEntry ActiveLoop;
            public AudioSource Source;
        }

        private readonly Slot[] _slots = { new Slot(), new Slot() };
        private readonly Dictionary<string, AudioClip> _streamed = new Dictionary<string, AudioClip>();
        private float _nextTick;
        private int _musicIdx, _ambientIdx; // active scheme indices (to restore after combat)
        private bool _combatMusic;
        private bool _travelMusic;
        private AudioSource _combatSource;

        // Either override is on: the schemes are silent and a change of scheme waits.
        private bool Overridden => _combatMusic || _travelMusic;

        public void Init(SoundBank bank, DatVirtualFileSystem vfs, AudioService sfx, System.Func<float> gameHour)
        {
            _bank = bank;
            _vfs = vfs;
            _sfx = sfx;
            _hour = gameHour;
            foreach (Slot s in _slots)
            {
                s.Source = gameObject.AddComponent<AudioSource>();
                s.Source.playOnAwake = false;
                s.Source.spatialBlend = 0f;
            }

            _combatSource = gameObject.AddComponent<AudioSource>();
            _combatSource.playOnAwake = false;
            _combatSource.spatialBlend = 0f;
        }

        /// <summary>Swap the scheme slots (map load / sector override / script). 0 = keep silence.</summary>
        public void PlayScheme(int musicIdx, int ambientIdx)
        {
            _musicIdx = musicIdx;
            _ambientIdx = ambientIdx;
            if (Overridden) return; // deferred — restored when combat music ends (gsound.c:1319)
            Apply(0, musicIdx);
            Apply(1, ambientIdx);
        }

        /// <summary>Combat music on/off — save schemes → stinger → loop; restore on end.</summary>
        public void SetCombat(bool active)
        {
            if (active == _combatMusic) return;
            _combatMusic = active;
            if (active)
            {
                StopSlot(_slots[0]);
                StopSlot(_slots[1]);
                StartCoroutine(PlayCombat());
            }
            else
            {
                StopAllCoroutines();
                _combatSource.Stop();
                if (_travelMusic)
                {
                    StartCoroutine(PlayTravel());
                    return;
                }
                Apply(0, _musicIdx); // restore the pre-combat schemes
                Apply(1, _ambientIdx);
            }
        }

        /// <summary>The world map's travel music on/off (<c>wmap_ui_state_set</c>, wmap_ui.c:1696-1697 and
        /// :1715): the schemes stop and <c>sound\music\arcanum.mp3</c> loops; the journey over, it is
        /// cut and the schemes come back.</summary>
        public void SetTravel(bool active)
        {
            if (active == _travelMusic) return;
            _travelMusic = active;
            if (_combatMusic) return; // a fight's music stays; the schemes are off already
            if (active)
            {
                StopSlot(_slots[0]);
                StopSlot(_slots[1]);
                StartCoroutine(PlayTravel());
            }
            else
            {
                StopAllCoroutines();
                _combatSource.Stop();
                Apply(0, _musicIdx);
                Apply(1, _ambientIdx);
            }
        }

        private IEnumerator PlayTravel()
        {
            AudioClip theme = null;
            yield return StreamMp3(SoundTable.BasePath + "music/arcanum.mp3", c => theme = c);
            if (!_travelMusic || _combatMusic || theme == null) yield break;
            _combatSource.clip = theme;
            _combatSource.loop = true;
            _combatSource.volume = _musicVolume;
            _combatSource.Play();
        }

        private void Apply(int slotIdx, int schemeIdx)
        {
            Slot slot = _slots[slotIdx];
            StopSlot(slot);
            slot.Scheme = _bank?.Schemes.Get(schemeIdx);
        }

        private void StopSlot(Slot slot)
        {
            slot.Source.Stop();
            slot.ActiveLoop = null;
        }

        private void Update()
        {
            if (Time.time < _nextTick) return;
            _nextTick = Time.time + TickInterval;
            if (Overridden || _bank == null) return;

            int hour = _hour != null ? Mathf.FloorToInt(_hour()) : 12;
            foreach (Slot slot in _slots)
            {
                if (slot.Scheme == null) continue;
                foreach (SchemeEntry e in slot.Scheme.Entries)
                {
                    bool inWindow = e.InHourWindow(hour);
                    if (e.IsLoop)
                    {
                        if (inWindow && slot.ActiveLoop != e) StartCoroutine(StartLoop(slot, e));
                        else if (!inWindow && slot.ActiveLoop == e) StopSlot(slot);
                    }
                    else if (!e.IsMusic && e.Frequency > 0 && inWindow && Random.Range(0, 1000) < e.Frequency)
                    {
                        PlayAmbientOneShot(e);
                    }
                }
            }
        }

        // An ambient one-shot with the entry's randomized volume/pan (gsound.c:1493-1507): /bal picks a
        // random stereo position, /scatter approximates the engine's derived spread.
        private void PlayAmbientOneShot(SchemeEntry e)
        {
            AudioClip clip = e.SoundId >= 0
                ? _bank.Clip(e.SoundId)
                : _bank.ClipByPath(_vfs, SoundTable.BasePath + e.File);
            if (clip == null || _sfx == null) return;
            int vol = Random.Range(e.VolMin, e.VolMax + 1) * 127 / 100;
            int bal = e.BalMin >= 0 ? Random.Range(e.BalMin, e.BalMax + 1) * 127 / 100
                : e.Scatter > 0 ? Random.Range(0, 128)
                : SoundParams.BalanceCenter;
            _sfx.PlayClip(clip, vol, bal);
        }

        private IEnumerator StartLoop(Slot slot, SchemeEntry e)
        {
            slot.ActiveLoop = e; // claim before the async load so the tick doesn't double-start
            AudioClip clip = null;
            if (e.File != null && e.File.EndsWith(".mp3", System.StringComparison.OrdinalIgnoreCase))
            {
                yield return StreamMp3(SoundTable.BasePath + e.File, c => clip = c);
            }
            else
            {
                clip = e.SoundId >= 0
                    ? _bank.Clip(e.SoundId)
                    : _bank.ClipByPath(_vfs, SoundTable.BasePath + e.File);
            }

            if (clip == null || slot.ActiveLoop != e) yield break; // scheme changed while loading
            slot.Source.clip = clip;
            slot.Source.loop = true;
            slot.Source.volume = e.VolMax / 100f * _musicVolume;
            slot.Source.Play();
        }

        private IEnumerator PlayCombat()
        {
            // A random tension stinger, then the combat loop (gsound.c:1750-1752).
            AudioClip stinger = null, loop = null;
            yield return StreamMp3($"{SoundTable.BasePath}music/combat {Random.Range(1, 7)}.mp3", c => stinger = c);
            if (!_combatMusic) yield break;
            if (stinger != null)
            {
                _combatSource.clip = stinger;
                _combatSource.loop = false;
                _combatSource.volume = _musicVolume;
                _combatSource.Play();
                yield return new WaitForSeconds(stinger.length);
            }

            if (!_combatMusic) yield break;
            yield return StreamMp3(SoundTable.BasePath + "music/combatmusic.mp3", c => loop = c);
            if (!_combatMusic || loop == null) yield break;
            _combatSource.clip = loop;
            _combatSource.loop = true;
            _combatSource.volume = _musicVolume;
            _combatSource.Play();
        }

        // MP3s are loose files (modules/<module>/sound/music/*.mp3) — stream via UnityWebRequest; cached.
        private IEnumerator StreamMp3(string virtualPath, System.Action<AudioClip> done)
        {
            if (_streamed.TryGetValue(virtualPath, out AudioClip cached))
            {
                done(cached);
                yield break;
            }

            string file = LoosePath(virtualPath);
            if (file == null)
            {
                _streamed[virtualPath] = null;
                done(null);
                yield break;
            }

            using UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip("file://" + file, AudioType.MPEG);
            yield return req.SendWebRequest();
            AudioClip clip = req.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(req) : null;
            if (clip == null) Debug.LogWarning($"[Audio] music stream failed: {virtualPath}");
            _streamed[virtualPath] = clip;
            done(clip);
        }

        private string LoosePath(string virtualPath)
        {
            if (_vfs == null) return null;
            foreach (string root in _vfs.LooseRoots)
            {
                string candidate = Path.Combine(root, virtualPath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }
    }
}
