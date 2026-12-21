#if UNITY_ANDROID
using System.IO;
using Arcanum.World;
using UnityEditor.Android;
using UnityEngine;

namespace Arcanum.Editor
{
    /// <summary>
    /// Adds the storage permissions to the Android manifest Unity generates for a build
    /// (<see cref="AndroidManifestPatch"/>): the game reads the player's own copy of the original data
    /// from a folder they choose, which takes "all files access". Done here, on the generated Gradle
    /// project, so the project carries no hand-kept copy of Unity's manifest. Compiled only while Android
    /// is the build target — the interface comes with the Android build support.
    /// </summary>
    public sealed class AndroidManifestStorageAccess : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 0;

        /// <param name="path">The generated <c>unityLibrary</c> module.</param>
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifest))
            {
                Debug.LogWarning($"AndroidManifestStorageAccess: no manifest at {manifest}; the build will lack file access.");
                return;
            }
            string before = File.ReadAllText(manifest);
            string after = AndroidManifestPatch.AddStorageAccess(before);
            if (after != before) File.WriteAllText(manifest, after);
        }
    }
}
#endif
