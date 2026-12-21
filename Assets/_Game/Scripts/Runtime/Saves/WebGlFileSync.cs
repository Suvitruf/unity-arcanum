namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// Flushes file writes to the browser's IndexedDB on WebGL (<c>FS.syncfs</c> via
    /// <c>ArcanumFileSync.jslib</c>). Unity populates <c>persistentDataPath</c> FROM IndexedDB once at
    /// startup, but plain <c>File</c> writes stay in the in-memory FS until synced — without this the
    /// JSON save is lost on a page reload. No-op on every other platform.
    /// </summary>
    public static class WebGlFileSync
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void ArcanumSyncFS();

        /// <summary>Kick an async browser-side sync of pending file writes (fire-and-forget).</summary>
        public static void Sync() => ArcanumSyncFS();
#else
        public static void Sync() { }
#endif
    }
}
