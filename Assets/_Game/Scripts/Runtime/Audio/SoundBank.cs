using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Sound;
using Arcanum.Formats.Text;
using UnityEngine;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The preloaded sound bank: at boot it walks every id of every loaded <c>snd_*.mes</c> table, decodes
    /// the WAV from the VFS (<see cref="WavPcm"/>) and bakes the <see cref="AudioClip"/> — runtime playback
    /// is a pure dictionary hit, zero I/O or decoding on the hot path. Missing/undecodable files are
    /// counted once at boot instead of surfacing mid-fight. The songs and the sounds of the schemes are not here, see
    /// <see cref="SoundFiles"/>. Also holds the parsed positional params and schemes.
    /// </summary>
    public sealed class SoundBank
    {
        private readonly Dictionary<int, AudioClip> _clips = new Dictionary<int, AudioClip>();
        private readonly Dictionary<string, AudioClip> _byPath = new Dictionary<string, AudioClip>();

        public SoundTable Table { get; private set; }
        public SoundParams Params { get; private set; }
        public SoundSchemeTable Schemes { get; private set; }

        public static SoundBank Load(DatVirtualFileSystem vfs)
        {
            var bank = new SoundBank();
            float started = Time.realtimeSinceStartup;

            MesFile LoadMes(string path) => vfs != null && vfs.Exists(path)
                ? RetailTextCorrections.Apply(path, MesReader.Read(vfs.ReadAllBytes(path)))
                : null;

            bank.Table = SoundTable.Load(LoadMes);
            bank.Params = SoundParams.Read(LoadMes("sound/soundparams.mes"));
            bank.Schemes = SoundSchemeTable.Read(LoadMes("sound/schemeindex.mes"), LoadMes("sound/schemelist.mes"));

            int missing = 0, bad = 0;
            foreach (KeyValuePair<int, string> entry in bank.Table.All())
            {
                AudioClip clip = bank.LoadClip(vfs, entry.Value);
                if (clip != null) bank._clips[entry.Key] = clip;
                else if (vfs != null && vfs.Exists(entry.Value)) bad++;
                else missing++;
            }

            Debug.Log($"[Audio] sound bank: {bank._clips.Count} clips preloaded " +
                      $"({missing} unmapped files, {bad} undecodable) in {Time.realtimeSinceStartup - started:0.00}s; " +
                      $"{bank.Schemes.All.Count} schemes.");
            return bank;
        }

        /// <summary>The preloaded clip for a sound id, or null when the id is unmapped.</summary>
        public AudioClip Clip(int soundId) => _clips.GetValueOrDefault(soundId);

        /// <summary>The preloaded clip of a file, or null when no sound id names it.</summary>
        public AudioClip ClipByPath(string path) => _byPath.GetValueOrDefault(path);

        // Several ids may name one file.
        private AudioClip LoadClip(DatVirtualFileSystem vfs, string path)
        {
            if (_byPath.TryGetValue(path, out AudioClip clip)) return clip;
            clip = MakeClip(path, Decode(vfs, path));
            if (clip) _byPath[path] = clip;
            return clip;
        }

        internal static PcmData Decode(DatVirtualFileSystem vfs, string path)
        {
            if (vfs == null || !vfs.Exists(path)) return null;
            try { return WavPcm.Decode(vfs.ReadAllBytes(path)); }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[Audio] '{path}' failed to decode: {ex.Message}");
                return null;
            }
        }

        internal static AudioClip MakeClip(string path, PcmData pcm)
        {
            if (pcm == null || pcm.FrameCount == 0) return null;
            var clip = AudioClip.Create(path, pcm.FrameCount, pcm.Channels, pcm.SampleRate, false);
            clip.SetData(pcm.Samples, 0);
            return clip;
        }
    }
}
