using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using UnityEngine;

namespace Arcanum.Runtime.Art
{
    /// <summary>
    /// The world's art cache: decoded <c>.art</c> files and the sprites built from them, keyed by art path
    /// (plus whatever varies the pixels — rotation, frame, palette, mirror, pivot). Art is map-independent, so
    /// this deliberately survives sector streaming and map transitions: walking back into a town you have
    /// already visited costs no decode.
    ///
    /// Two sibling caches are still separate, deliberately: <c>TileMapRenderer</c> keeps its own (terrain
    /// packs into a dedicated atlas with different sizing rules) and <c>UiSpriteProvider</c> keeps its own
    /// (interface art is 9-sliced and never atlased). Folding them in is a later call, not a given.
    ///
    /// It lives here rather than on the world component for three reasons: the world component is not the
    /// owner of a *global* resource, the cache is now measurable in one place (<see cref="Stats"/>), and
    /// eviction — the thing this still lacks — has somewhere to go.
    ///
    /// <b>Known limit:</b> nothing is evicted while the game runs. The ceiling is every piece of art the
    /// player's session touches, which for a long play-through approaches the whole install. Sprites are
    /// packed into a shared <see cref="RuntimeSpriteAtlas"/> (batching) where they fit, so the cost is mostly
    /// 4 MB atlas pages rather than one texture per frame.
    /// </summary>
    public sealed class ArtCache : IDisposable
    {
        private readonly DatVirtualFileSystem _vfs;
        private readonly float _ppu;

        // Decoded .art files — shared by every sprite getter below, since one file backs many sprites
        // (8 rotations × N frames × M palettes).
        private readonly Dictionary<string, ArtFile> _files = new Dictionary<string, ArtFile>();

        // Built sprites. Each key carries everything that changes the PIXELS, so two callers wanting the
        // same art in different poses can't collide.
        private readonly Dictionary<(string, Vector2?), Sprite> _simple = new Dictionary<(string, Vector2?), Sprite>();
        private readonly Dictionary<(string, int, bool), Sprite> _roof = new Dictionary<(string, int, bool), Sprite>();
        private readonly Dictionary<(string, int, int, int), Sprite> _critter = new Dictionary<(string, int, int, int), Sprite>();
        private readonly Dictionary<(string, int), Sprite> _wall = new Dictionary<(string, int), Sprite>();
        private readonly Dictionary<(string, int, bool), Sprite> _portal = new Dictionary<(string, int, bool), Sprite>();
        private readonly Dictionary<(string, int, int), Sprite[]> _animations = new Dictionary<(string, int, int), Sprite[]>();
        private readonly HashSet<string> _stillImages = new HashSet<string>();
        private readonly Dictionary<string, Sprite> _bmp = new Dictionary<string, Sprite>();

        /// <summary>The shared packing atlas, or null when atlasing is off (one texture per sprite).</summary>
        public RuntimeSpriteAtlas Atlas { get; }

        public ArtCache(DatVirtualFileSystem vfs, float pixelsPerUnit, bool useAtlas)
        {
            _vfs = vfs;
            _ppu = pixelsPerUnit;
            Atlas = useAtlas ? new RuntimeSpriteAtlas() : null;
            ArtTextureFactory.ActiveAtlas = Atlas; // the factory packs through whatever is active
        }

        /// <summary>Uploads any atlas page written since the last call — cheap when nothing changed. Drive
        /// this once per frame from the world's LateUpdate, before rendering.</summary>
        public void ApplyDirty() => Atlas?.ApplyDirty();

        /// <summary>A one-line summary for diagnostics overlays: what the cache is actually holding.</summary>
        public string Stats()
        {
            int sprites = _simple.Count + _roof.Count + _critter.Count + _wall.Count + _portal.Count + _bmp.Count;
            long atlasMb = Atlas != null ? Atlas.ApproxBytes / (1024 * 1024) : 0;
            return $"ArtCache: {_files.Count} .art files, {sprites} sprites, " +
                   $"{(Atlas != null ? $"{Atlas.PageCount} atlas page(s) ≈ {atlasMb} MB" : "no atlas")}";
        }

        // ---- decoded files -------------------------------------------------------------------------

        /// <summary>The decoded <c>.art</c> at a path, cached. Null when it is missing or fails to decode
        /// (the failure is cached too, so a bad path isn't retried every frame).</summary>
        public ArtFile File(string path) => Decode(path, retain: true);

        // An ArtFile holds every rotation's every frame's raw index bytes plus all palettes — far more than
        // the sprites built from it. Retaining is right for art we come back to frame by frame (critters,
        // roofs, portals, walls: 8 rotations × N frames, requested one at a time). It is wrong for art we
        // read exactly once — every static scenery piece and every inventory icon — where the sprite is the
        // only thing worth keeping and the decoded file is pure overhead. Hence the flag.
        private ArtFile Decode(string path, bool retain)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_files.TryGetValue(path, out ArtFile cached))
            {
                if (cached == null || cached.PrimaryPalette != null) return cached;
                // Repair the retained file before a sprite getter can cache a failed build.
                Debug.LogWarning($"[ArtCache] missing cached palette for '{path}', reloading from disk.");
                retain = true;
            }

            ArtFile art = null;
            // No Exists() pre-check: a missing path throws out of ReadAllBytes and is reported here, exactly
            // as before the extraction.
            try
            {
                if (_vfs != null) art = ArtReader.Read(_vfs.ReadAllBytes(path));
                if (art != null && art.PrimaryPalette == null)
                {
                    Debug.LogWarning($"[ArtCache] no usable palette in '{path}'.");
                    art = null;
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] decode failed '{path}': {ex.Message}"); }
            // A failure is always retained, so a bad path is decoded (and reported) once either way — the
            // caller's own sprite entry would cache the null too, but File() has no such backstop.
            if (retain || art == null) _files[path] = art;
            return art;
        }

        /// <summary>Frames in rotation 0 — a portal with one frame is "Non Opening" (engine <c>portal_open</c>
        /// bails when <c>num_frames == 1</c>). 0 when the art is unavailable. Probes the VFS first: portal art
        /// is asked for speculatively, and a miss here is normal, not a fault worth logging.</summary>
        public int FrameCount(string path)
        {
            if (string.IsNullOrEmpty(path) || _vfs == null || !_vfs.Exists(path)) return 0;
            ArtFile art = File(path);
            return art != null && art.Rotations.Count > 0 ? art.Rotations[0].Frames.Length : 0;
        }

        // ---- sprites -------------------------------------------------------------------------------

        /// <summary>Rotation 0, frame 0 — plain scenery/items. <paramref name="pivotOverride"/> is part of the
        /// key: the same art is asked for both hotspot-anchored (in the world) and centred (as an inventory
        /// icon), and one cache entry cannot serve both.</summary>
        public Sprite Simple(string path, Vector2? pivotOverride = null)
        {
            var key = (path, pivotOverride);
            if (_simple.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            // retain: false — this is the highest-cardinality path (every scenery/item art in every sector)
            // and it only ever wants frame 0, so keeping the decoded file would balloon the cache for
            // nothing. A repeat call hits the sprite entry above and never decodes again.
            ArtFile art = Decode(path, retain: false);
            if (art != null && art.Rotations.Count > 0 && art.Rotations[0].Frames.Length <= 1)
                _stillImages.Add(path);
            try
            {
                if (art != null)
                    sprite = ArtTextureFactory.CreateSprite(art.Rotations[0].Frames[0], art.PrimaryPalette, _ppu, pivotOverride);
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] sprite build failed '{path}': {ex.Message}"); }
            _simple[key] = sprite;
            return sprite;
        }

        // Avoid decoding a static sprite again just to discover there is no animation.
        public bool CanAnimate(string path) => !_stillImages.Contains(path)
            && (!_files.TryGetValue(path, out var file)
                || (file != null && file.Rotations.Count > 0 && file.Rotations[0].Frames.Length > 1));

        /// <summary>A specific frame of rotation 0, optionally mirrored. Roofs and state-framed scenery.
        /// The mirror flips the PIXELS in place (engine roof flip), not <c>SpriteRenderer.flipX</c>.</summary>
        public Sprite Roof(string path, int frameIndex, bool flip)
        {
            var key = (path, frameIndex, flip);
            if (_roof.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            ArtFile art = File(path);
            try
            {
                if (art != null)
                {
                    ArtFrame[] frames = art.Rotations[0].Frames;
                    ArtFrame frame = frames[Mathf.Clamp(frameIndex, 0, frames.Length - 1)];
                    sprite = ArtTextureFactory.CreateSprite(frame, art.PrimaryPalette, _ppu, null, mirrorX: flip);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] roof build failed '{path}' frame {frameIndex}: {ex.Message}"); }
            _roof[key] = sprite;
            return sprite;
        }

        /// <summary>Critter art is multi-rotation (8 facings) and animated; pick rotation+frame. The art-id
        /// palette index (bits 4–5) selects the recolour (e.g. Virgil's brown robe = palette 2).</summary>
        public Sprite Critter(string path, int rotation, int frame, int palette = 0)
        {
            var key = (path, rotation, frame, palette);
            if (_critter.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            ArtFile art = File(path);
            try
            {
                if (art != null)
                {
                    ArtFrame[] frames = art.Rotations[Mathf.Clamp(rotation, 0, art.Rotations.Count - 1)].Frames;
                    ArtFrame f = frames[Mathf.Clamp(frame, 0, frames.Length - 1)];
                    sprite = ArtTextureFactory.CreateSprite(f, art.PaletteAt(palette), _ppu);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] critter build failed '{path}' rot {rotation}: {ex.Message}"); }
            _critter[key] = sprite;
            return sprite;
        }

        /// <summary>Every frame of one critter animation (one <c>.art</c> file = one anim) at a facing, plus
        /// the file's frame rate. Empty array + 0 fps when the art is unavailable.</summary>
        public (Sprite[] frames, float fps) CritterAnimation(string path, int rotation, int palette = 0)
        {
            ArtFile art = File(path);
            if (art == null || art.Rotations.Count == 0) return (Array.Empty<Sprite>(), 0f);

            int rot = Mathf.Clamp(rotation, 0, art.Rotations.Count - 1);
            int count = art.Rotations[rot].Frames.Length;
            var key = (path, rot, palette);
            if (_animations.TryGetValue(key, out var cached)) return (cached, art.Fps);
            var sprites = new Sprite[count];
            for (int i = 0; i < count; i++) sprites[i] = Critter(path, rot, i, palette);
            _animations[key] = sprites;
            return (sprites, art.Fps);
        }

        /// <summary>Portal frame anchored EXACTLY like the engine (<c>tig_art_frame_data</c> for walls and
        /// portals): rotations {0,1,6,7} shift the hotspot by (-40,+20); the cardinal-1/3 mirror flips the
        /// pixels in place and remaps <c>hot_x → width - hot_x - 2</c>.</summary>
        public Sprite Portal(string path, int rotation, int frame, bool flip)
        {
            var key = (path, frame, flip);
            if (_portal.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            ArtFile art = File(path);
            try
            {
                if (art != null)
                {
                    ArtFrame[] frames = art.Rotations[0].Frames;
                    ArtFrame f = frames[Mathf.Clamp(frame, 0, frames.Length - 1)];
                    int w = Mathf.Max(f.Width, 1), h = Mathf.Max(f.Height, 1);
                    int hotX = f.HotX, hotY = f.HotY;
                    if (rotation < 2 || rotation > 5) { hotX -= 40; hotY += 20; } // engine wall/portal hotspot shift
                    if (flip) hotX = w - hotX - 2;                               // engine mirrored-hotspot remap
                    var pivot = new Vector2(hotX / (float)w, (h - hotY) / (float)h);
                    sprite = ArtTextureFactory.CreateSprite(f, art.PrimaryPalette, _ppu, pivot, mirrorX: flip);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] portal build failed '{path}' rot {rotation} frame {frame}: {ex.Message}"); }
            _portal[key] = sprite;
            return sprite;
        }

        /// <summary>Wall sprite with the engine's per-rotation hotspot shift baked into the pivot. The
        /// cardinal-1/3 mirror is left to <c>SpriteRenderer.flipX</c> at the call site (the in-place mirror
        /// regressed the village walls), so this returns the un-mirrored sprite.</summary>
        public Sprite Wall(string path, int rotation)
        {
            var key = (path, rotation);
            if (_wall.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            ArtFile art = File(path);
            try
            {
                if (art != null)
                {
                    ArtFrame frame = art.Rotations[0].Frames[0];
                    int w = Mathf.Max(frame.Width, 1), h = Mathf.Max(frame.Height, 1);
                    int hotX = frame.HotX, hotY = frame.HotY;
                    if (rotation < 2 || rotation > 5) { hotX -= 40; hotY += 20; } // engine wall/portal hotspot shift
                    var pivot = new Vector2(hotX / (float)w, (h - hotY) / (float)h);
                    sprite = ArtTextureFactory.CreateSprite(frame, art.PrimaryPalette, _ppu, pivot);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] wall build failed '{path}' rot {rotation}: {ex.Message}"); }
            _wall[key] = sprite;
            return sprite;
        }

        /// <summary>A <c>.bmp</c> (portraits) as a centred sprite, cached by path — so the 64×64 party-UI
        /// portrait and the 128×128 chargen variant are each decoded once for the whole session, whichever
        /// screen asks first.</summary>
        public Sprite Bmp(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_bmp.TryGetValue(path, out Sprite cached)) return cached;

            Sprite sprite = null;
            try
            {
                if (_vfs != null && _vfs.Exists(path))
                {
                    BmpImage bmp = BmpReader.Read(_vfs.ReadAllBytes(path));
                    var tex = new Texture2D(bmp.Width, bmp.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                    tex.LoadRawTextureData(bmp.Rgba); // BMP rows are bottom-up — Texture2D's native order
                    tex.Apply(false, true);
                    sprite = Sprite.Create(tex, new Rect(0, 0, bmp.Width, bmp.Height), new Vector2(0.5f, 0.5f));
                }
            }
            catch (Exception ex) { Debug.LogWarning($"[ArtCache] bmp decode failed '{path}': {ex.Message}"); }
            _bmp[path] = sprite;
            return sprite;
        }

        // ---- teardown ------------------------------------------------------------------------------

        /// <summary>Releases every texture the cache created and clears the static the factory packs through.
        /// Called at shutdown — NOT on a map transition, where the whole point is that the art survives.
        /// Without this the atlas pages outlived Play mode (a <c>static</c> holding live textures), so editor
        /// Play→Stop→Play accumulated them.</summary>
        public void Dispose()
        {
            if (ReferenceEquals(ArtTextureFactory.ActiveAtlas, Atlas)) ArtTextureFactory.ActiveAtlas = null;

            Release(_simple);
            Release(_roof);
            Release(_critter);
            Release(_wall);
            Release(_portal);
            Release(_bmp);
            _animations.Clear();
            _stillImages.Clear();
            _files.Clear();
            Atlas?.Dispose(); // the pages last, so Owns() above still answers correctly
        }

        // Destroys each sprite and its backing texture, then empties the map. Null entries are the cached
        // decode failures. Atlas pages are skipped — many sprites share one and the atlas frees them itself.
        private void Release<TKey>(Dictionary<TKey, Sprite> map)
        {
            foreach (Sprite sprite in map.Values)
            {
                if (!sprite) continue;
                Texture2D tex = sprite.texture;
                Kill(sprite);
                if (tex && (Atlas == null || !Atlas.Owns(tex))) Kill(tex);
            }
            map.Clear();
        }

        private static void Kill(UnityEngine.Object o)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
