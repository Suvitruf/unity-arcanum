using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Android;

namespace Arcanum.World
{
    /// <summary>
    /// Reading the player's own folders on Android. The game's data is the player's copy of the original
    /// game, lying wherever they put it — the device's shared storage or an SD card — and everything
    /// that reads it works on file paths (the archives, the loose files next to them, the music). From
    /// Android 11 on an app sees such folders through paths only with "all files access"
    /// (<c>MANAGE_EXTERNAL_STORAGE</c>), which the player grants on a system settings screen; before
    /// Android 11 the ordinary storage permission does it. The manifest side is
    /// <see cref="AndroidManifestPatch"/>.
    /// <para>All of it compiles on every platform (the Java bridge classes exist everywhere) and does
    /// nothing off Android.</para>
    /// </summary>
    public static class AndroidStorage
    {
        private const int AllFilesAccessSdk = 30; // Android 11
        private const string OwnFolderMark = "/Android/";

        private static bool IsAndroid => Application.platform == RuntimePlatform.Android;

        /// <summary>Whether the game may read the player's folders. Always true off Android.</summary>
        public static bool HasFileAccess()
        {
            if (!IsAndroid) return true;
            if (SdkLevel() < AllFilesAccessSdk) return Permission.HasUserAuthorizedPermission(Permission.ExternalStorageRead);
            using var environment = new AndroidJavaClass("android.os.Environment");
            return environment.CallStatic<bool>("isExternalStorageManager");
        }

        /// <summary>Asks for that access: the permission dialog before Android 11, the system's "all
        /// files access" page for this app from Android 11 on. The player comes back to the game
        /// afterwards; ask <see cref="HasFileAccess"/> again then.</summary>
        public static void RequestFileAccess()
        {
            if (!IsAndroid) return;
            if (SdkLevel() < AllFilesAccessSdk)
            {
                Permission.RequestUserPermission(Permission.ExternalStorageRead);
                return;
            }
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            try
            {
                using var uris = new AndroidJavaClass("android.net.Uri");
                using AndroidJavaObject app = uris.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier);
                using var intent = new AndroidJavaObject("android.content.Intent",
                    "android.settings.MANAGE_APP_ALL_FILES_ACCESS_PERMISSION", app);
                activity.Call("startActivity", intent);
            }
            catch (AndroidJavaException)
            {
                // No page for one app on this device: the list of all apps with that switch.
                using var intent = new AndroidJavaObject("android.content.Intent",
                    "android.settings.MANAGE_ALL_FILES_ACCESS_PERMISSION");
                activity.Call("startActivity", intent);
            }
        }

        /// <summary>The storage volumes a folder browser starts from: the device's shared storage first,
        /// then every card. Empty off Android.</summary>
        public static IReadOnlyList<string> Volumes()
        {
            if (!IsAndroid) return Array.Empty<string>();
            string shared;
            using (var environment = new AndroidJavaClass("android.os.Environment"))
            using (AndroidJavaObject folder = environment.CallStatic<AndroidJavaObject>("getExternalStorageDirectory"))
                shared = folder.Call<string>("getAbsolutePath");
            return Volumes(shared, OwnFolders());
        }

        /// <summary>The same from what the system reports: <paramref name="shared"/> is the shared
        /// storage (<c>/storage/emulated/0</c>), <paramref name="ownFolders"/> the game's own folder on
        /// every mounted volume (<c>/storage/1A2B-3C4D/Android/data/&lt;package&gt;/cache</c>) — the
        /// volume is what stands before <c>/Android/</c>. An app cannot list <c>/storage</c> itself,
        /// so those folders are the one way to learn which cards are in.</summary>
        public static IReadOnlyList<string> Volumes(string shared, IEnumerable<string> ownFolders)
        {
            var volumes = new List<string>();
            if (!string.IsNullOrEmpty(shared)) volumes.Add(shared.TrimEnd('/'));
            foreach (string folder in ownFolders)
            {
                if (string.IsNullOrEmpty(folder)) continue; // a volume that is not mounted now
                int own = folder.IndexOf(OwnFolderMark, StringComparison.Ordinal);
                if (own <= 0) continue;
                string volume = folder.Substring(0, own);
                if (!volumes.Contains(volume)) volumes.Add(volume);
            }
            return volumes;
        }

        // The game's cache folder on every volume, as the system lists them (asking creates them).
        private static List<string> OwnFolders()
        {
            var folders = new List<string>();
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                foreach (AndroidJavaObject folder in activity.Call<AndroidJavaObject[]>("getExternalCacheDirs"))
                {
                    if (folder == null) continue;
                    using (folder) folders.Add(folder.Call<string>("getAbsolutePath"));
                }
            }
            catch (Exception)
            {
                // no list on this device: the shared storage alone
            }
            return folders;
        }

        private static int SdkLevel()
        {
            using var version = new AndroidJavaClass("android.os.Build$VERSION");
            return version.GetStatic<int>("SDK_INT");
        }
    }

    /// <summary>
    /// What the Android manifest needs for <see cref="AndroidStorage"/>, as an edit of the manifest Unity
    /// generates (applied at build time by the editor's <c>AndroidManifestStorageAccess</c>):
    /// <c>MANAGE_EXTERNAL_STORAGE</c> for Android 11+, <c>READ_EXTERNAL_STORAGE</c> for the versions
    /// before (it means nothing from Android 13 on), and <c>requestLegacyExternalStorage</c>, which
    /// Android 10 alone needs to honour the old permission.
    /// </summary>
    public static class AndroidManifestPatch
    {
        private const string Manage = "android.permission.MANAGE_EXTERNAL_STORAGE";
        private const string Read = "android.permission.READ_EXTERNAL_STORAGE";
        private const string Legacy = "android:requestLegacyExternalStorage";
        private const string ApplicationTag = "<application";

        /// <summary>The manifest with the storage permissions added; what is already there is left
        /// alone, so applying it twice changes nothing. A manifest without an
        /// <c>&lt;application&gt;</c> element is returned as it is.</summary>
        public static string AddStorageAccess(string manifest)
        {
            int application = manifest.IndexOf(ApplicationTag, StringComparison.Ordinal);
            if (application < 0) return manifest;

            if (!HasAttributeOnApplication(manifest, application))
                manifest = manifest.Insert(application + ApplicationTag.Length, $" {Legacy}=\"true\"");

            string permissions = "";
            if (!manifest.Contains(Manage)) permissions += $"<uses-permission android:name=\"{Manage}\" />\n  ";
            if (!manifest.Contains(Read)) permissions += $"<uses-permission android:name=\"{Read}\" android:maxSdkVersion=\"32\" />\n  ";
            return permissions.Length > 0 ? manifest.Insert(application, permissions) : manifest;
        }

        private static bool HasAttributeOnApplication(string manifest, int application)
        {
            int end = manifest.IndexOf('>', application);
            int found = manifest.IndexOf(Legacy, application, StringComparison.Ordinal);
            return found >= 0 && end >= 0 && found < end;
        }
    }
}
