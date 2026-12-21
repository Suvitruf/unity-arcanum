// WebGL filesystem sync for Arcanum saves.
//
// Unity's WebGL player mounts Application.persistentDataPath on an IDBFS (IndexedDB-backed) mount and
// populates it once at startup — but WRITES only reach IndexedDB when FS.syncfs(false, ...) runs.
// PlayerPrefs syncs itself; plain File.WriteAllText (the JSON save) does NOT. The SaveSystem calls
// this after every write so the save survives a page reload.
mergeInto(LibraryManager.library, {
  ArcanumSyncFS: function () {
    if (typeof FS === 'undefined' || !FS.syncfs) return;
    FS.syncfs(false, function (err) {
      if (err) console.error('ArcanumFileSync: FS.syncfs failed: ' + err);
    });
  }
});
