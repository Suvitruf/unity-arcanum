using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using Arcanum.Formats.Database;
using UnityEngine;
using UnityEngine.Networking;

namespace Arcanum.Runtime.Audio
{
    /// <summary>
    /// Makes a clip of an MP3 that may lie inside a <c>.dat</c>. Unity decodes MP3 only through a web request,
    /// so the bytes go through a file of the cache folder. The archive is read and the file written off the main
    /// thread, and the clip stays compressed until it is played: unpacking half a minute of speech at once
    /// would hold a frame back.
    /// </summary>
    internal static class Mp3Clip
    {
        /// <summary>Loads <paramref name="virtualPath"/> and hands over the clip, or null when it cannot be
        /// played. <paramref name="cacheName"/> names the caller's file in the cache folder; a caller has one
        /// load under way at a time.</summary>
        public static IEnumerator Load(DatVirtualFileSystem vfs, string virtualPath, string cacheName, Action<AudioClip> done)
        {
            string file = Path.Combine(Application.temporaryCachePath, cacheName);
            Task copy = Task.Run(() => File.WriteAllBytes(file, vfs.ReadAllBytes(virtualPath)));
            while (!copy.IsCompleted) yield return null;
            if (copy.IsFaulted)
            {
                Debug.LogWarning($"[Audio] cannot read {virtualPath}: {copy.Exception.InnerException?.Message}");
                done(null);
                yield break;
            }

            yield return Open(file, virtualPath, done);
        }

        /// <summary>The same for a file that lies loose on the disk.</summary>
        public static IEnumerator Open(string file, string virtualPath, Action<AudioClip> done)
        {
            using var request = new UnityWebRequest(new Uri(file).AbsoluteUri, UnityWebRequest.kHttpVerbGET);
            var handler = new DownloadHandlerAudioClip(request.uri, AudioType.MPEG) { compressed = true };
            request.downloadHandler = handler;
            yield return request.SendWebRequest();
            AudioClip clip = request.result == UnityWebRequest.Result.Success ? handler.audioClip : null;
            if (clip) clip.name = virtualPath;
            else Debug.LogWarning($"[Audio] cannot play {virtualPath}: {request.error}");
            done(clip);
        }
    }
}
