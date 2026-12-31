using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Arcanum.Formats.Database;
using Arcanum.Formats.Sound;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// The recordings the schemes name by their file, relative to <c>sound/</c>: songs, surroundings and effects.
    /// Each is read when it is asked for and thrown away a minute after its last use, so that neither a step back
    /// over the border of a sector nor the next fight reads it again. What the <see cref="SoundBank"/> has stays there.
    /// </summary>
    internal sealed class SoundFiles
    {
        /// <summary>Seconds a recording is kept after its last use. No effect of the game is half as long.</summary>
        public const float KeptFor = 60f;

        private sealed class Recording
        {
            public AudioClip Clip; // null: there is none, and it is not looked for again
            public float LastUse;
        }

        private readonly SoundBank _bank;
        private readonly DatVirtualFileSystem _vfs;
        private readonly Dictionary<string, Recording> _recordings = new Dictionary<string, Recording>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _unused = new List<string>();
        private int _copies;

        public SoundFiles(SoundBank bank, DatVirtualFileSystem vfs)
        {
            _bank = bank;
            _vfs = vfs;
        }

        public int Count => _recordings.Count;

        /// <summary>The recording of a file, or null when it has not been read or does not exist.</summary>
        public AudioClip Get(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            return _recordings.TryGetValue(file, out Recording recording) ? recording.Clip : _bank.ClipByPath(SoundTable.BasePath + file);
        }

        /// <summary>Reads a file without holding a frame back: a loop of a sector is over a megabyte.</summary>
        public IEnumerator Read(string file)
        {
            if (string.IsNullOrEmpty(file) || _recordings.ContainsKey(file)) yield break;
            string path = SoundTable.BasePath + file;
            if (_bank.ClipByPath(path)) yield break;
            AudioClip clip = null;
            if (file.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            {
                if (_vfs?.FileOnDisk(path) is string loose) yield return Mp3Clip.Open(loose, path, opened => clip = opened);
                else if (_vfs?.Exists(path) == true) yield return ReadFromArchive(path, loaded => clip = loaded);
            }
            else
            {
                Task<PcmData> decoding = Task.Run(() => SoundBank.Decode(_vfs, path));
                while (!decoding.IsCompleted) yield return null;
                clip = SoundBank.MakeClip(path, decoding.Result);
            }

            Keep(file, clip, Time.unscaledTime);
        }

        // Two songs may be read at a time, and one song twice, so each has a file of the cache folder to itself.
        private IEnumerator ReadFromArchive(string path, Action<AudioClip> done)
        {
            string cacheName = $"sound-{++_copies}.mp3";
            yield return Mp3Clip.Load(_vfs, path, cacheName, done);
            try { File.Delete(Path.Combine(Application.temporaryCachePath, cacheName)); }
            catch (IOException) { } // the next session writes over it
        }

        /// <summary>Takes a recording over. One that was read twice at a time is kept once.</summary>
        internal void Keep(string file, AudioClip clip, float now)
        {
            var recording = new Recording
            {
                Clip = clip,
                LastUse = now,
            };
            if (!_recordings.TryAdd(file, recording)) Destroy(clip);
        }

        /// <summary>Throws away what has not been used for a minute.</summary>
        public void DropUnused(float now, Func<string, AudioClip, bool> isUsed)
        {
            foreach (KeyValuePair<string, Recording> entry in _recordings)
            {
                if (isUsed(entry.Key, entry.Value.Clip)) entry.Value.LastUse = now;
                else if (now - entry.Value.LastUse > KeptFor) _unused.Add(entry.Key);
            }

            foreach (string file in _unused) Drop(file);
            _unused.Clear();
        }

        /// <summary>Throws everything away. No scene holds a clip that was made at run time.</summary>
        public void Clear()
        {
            _unused.AddRange(_recordings.Keys);
            foreach (string file in _unused) Drop(file);
            _unused.Clear();
        }

        private void Drop(string file)
        {
            Destroy(_recordings[file].Clip);
            _recordings.Remove(file);
        }

        private static void Destroy(AudioClip clip)
        {
            if (!clip) return;
            if (Application.isPlaying) Object.Destroy(clip);
            else Object.DestroyImmediate(clip);
        }
    }
}
