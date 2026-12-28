using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Tiles;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.World;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.World
{
    /// <summary>
    /// Encapsulated terrain/tile generator: turns a sector's terrain grid (<see cref="SectorTerrain"/>) into
    /// rendered Unity geometry, either as a single batched mesh (one draw call per sector) or, as a fallback,
    /// one <see cref="SpriteRenderer"/> per tile.
    /// <para>
    /// Extracted from the game's main world controller so the exact in-game terrain generation can be reused by
    /// standalone test scenes and shipped as a self-contained slice. Depends only on <c>Arcanum.Formats</c>
    /// (pure readers) plus the engine-art primitives in this assembly — no gameplay code.
    /// </para>
    /// </summary>
    public sealed class TileMapRenderer : System.IDisposable
    {
        public sealed class TerrainResources : System.IDisposable
        {
            internal Mesh Mesh;
            internal Texture2D Atlas;
            internal Material Material;

            internal System.Collections.IEnumerator Build;
            internal long Deadline;

            internal TerrainResources() { }

            // The caller advances a single build at a time. Never carry a profiler scope or a borrowed pixel span
            // across frames.
            public bool Advance(long deadline)
            {
                if (Build == null) return false;
                Deadline = deadline;
                try
                {
                    if (Build.MoveNext()) return true;
                    Build = null;
                    return false;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                Build = null;
                Release(Mesh);
                Release(Material);
                Release(Atlas);
                Mesh = null;
                Material = null;
                Atlas = null;
            }
        }

        private static void Release(Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) Object.Destroy(resource);
            else Object.DestroyImmediate(resource);
        }

        /// <summary>A picture of the ground as its file stores it, a byte for a pixel. The colours are looked up when the
        /// atlas of a sector is put together, so the picture needs no texture of its own. Shared by all sectors.</summary>
        internal sealed class TilePicture
        {
            public readonly ArtFrame Frame;
            public readonly ArtPalette Palette;
            public Sprite Sprite; // made where the ground is not batched

            public TilePicture(ArtFrame frame, ArtPalette palette)
            {
                Frame = frame ?? throw new System.ArgumentNullException(nameof(frame));
                Palette = palette ?? throw new System.ArgumentNullException(nameof(palette));
            }

            public int Width => Mathf.Max(Frame.Width, 1);
            public int Height => Mathf.Max(Frame.Height, 1);
        }

        // The pictures outlive every individual mesh, and so do the sprites of the non-batched demo.
        public void Dispose()
        {
            foreach (TilePicture picture in _pictures.Values) ReleaseSprite(picture?.Sprite);
            foreach (TilePicture picture in _facadePictures.Values) ReleaseSprite(picture?.Sprite);
            _tiles.Clear();
            _pictures.Clear();
            _facadePictures.Clear();
            _artCache.Clear();
        }

        private static void ReleaseSprite(Sprite sprite)
        {
            if (!sprite) return;
            Texture2D texture = sprite.texture;
            Release(sprite);
            Release(texture);
        }

        private static readonly ProfilerMarker ResolveTilesMarker = new ProfilerMarker("Arcanum.Sector.ResolveTiles");
        private static readonly ProfilerMarker PackAtlasMarker = new ProfilerMarker("Arcanum.Sector.PackAtlas");
        private static readonly ProfilerMarker AtlasCopyMarker = new ProfilerMarker("Arcanum.Sector.AtlasCopy");
        private static readonly ProfilerMarker AtlasUploadMarker = new ProfilerMarker("Arcanum.Sector.AtlasUpload");
        private static readonly ProfilerMarker AtlasFallbackMarker = new ProfilerMarker("Arcanum.Sector.AtlasFallback");
        private static readonly ProfilerMarker MeshMarker = new ProfilerMarker("Arcanum.Sector.Mesh");

        private const int TerrainAtlasSize = 2048;

        // tile_draw_iso (tile.c:667) lays a picture of the ground around the middle of its tile, where things stand.
        // It does not ask for the hotspot, (39, 39) in most of them.
        private static readonly Vector2 Middle = new Vector2(0.5f, 0.5f);
        private static readonly List<int> FullOrder = BuildOrder(null);
        private readonly int[] _tileIndices = new int[SectorTerrain.TileCount];
        private readonly bool[] _tileMirrors = new bool[SectorTerrain.TileCount];
        private readonly List<Vector3> _vertices = new List<Vector3>(SectorTerrain.TileCount * 4);
        private readonly List<Vector3> _uvs = new List<Vector3>(SectorTerrain.TileCount * 4);
        private readonly List<int> _triangles = new List<int>(SectorTerrain.TileCount * 6);
        private readonly Color32[] _colors = new Color32[SectorTerrain.TileCount * 4];

        // Reuse the exact original sort (including diagonal ties). Partial meshes keep
        // their own sort since removing missing indices can change the tie order.
        private static List<int> BuildOrder(int[] indices)
        {
            const int size = SectorTerrain.Size;
            var order = new List<int>(SectorTerrain.TileCount);
            for (int i = 0; i < SectorTerrain.TileCount; i++)
                if (indices == null || indices[i] >= 0)
                    order.Add(i);
            order.Sort((a, b) => ((a % size) + (a / size)).CompareTo((b % size) + (b / size)));
            return order;
        }

        private readonly DatVirtualFileSystem _vfs;
        private readonly TileArtPathResolver _tileResolver;
        private readonly FacadeArtResolver _facades; // large buildings stored in the tile layer (TIG type 11)
        private readonly float _pixelsPerUnit;

        private readonly Dictionary<string, TilePicture> _pictures = new Dictionary<string, TilePicture>();
        private readonly Dictionary<string, ArtFile> _artCache = new Dictionary<string, ArtFile>();
        private readonly Dictionary<(string, int), TilePicture> _facadePictures = new Dictionary<(string, int), TilePicture>();
        private readonly HashSet<string> _blendMissSamples = new HashSet<string>();
        private readonly Dictionary<uint, (TilePicture Picture, bool MissingBlend)> _tiles = new Dictionary<uint, (TilePicture, bool)>();
        private int _mountVersion;
        private bool _hadLooseArt;
        private int _blendMisses;

        /// <param name="vfs">Mounted archive(s) holding the tile + facade art.</param>
        /// <param name="tileResolver">Tile art-id → path resolver (from <c>art/tile/tilename.mes</c>).</param>
        /// <param name="facades">Optional facade resolver (from <c>art/facade/facadename.mes</c>); may be null.</param>
        /// <param name="pixelsPerUnit">Sprite PPU (the engine art is 100 px/unit).</param>
        public TileMapRenderer(DatVirtualFileSystem vfs, TileArtPathResolver tileResolver, FacadeArtResolver facades, float pixelsPerUnit)
        {
            _vfs = vfs;
            _tileResolver = tileResolver;
            _facades = facades;
            _pixelsPerUnit = pixelsPerUnit;
            for (int i = 0; i < _colors.Length; i++) _colors[i] = new Color32(255, 255, 255, 255);
        }

        /// <summary>Places one terrain tile in the per-tile fallback path. Lets the host own depth/Z ordering.</summary>
        public delegate SpriteRenderer PlaceTileDelegate(string name, Transform parent, Sprite sprite, Vector3 localPos, int sortingOrder);

        /// <summary>Blend tiles whose every variant was missing (fell back to the base tile). Diagnostic only.</summary>
        public int BlendMisses => _blendMisses;

        /// <summary>A capped sample of the missing blends (<c>"name1+name2 e&lt;edge&gt;"</c>), for logging.</summary>
        public IReadOnlyCollection<string> BlendMissSamples => _blendMissSamples;

        /// <summary>Start one batched sector. Advance it to completion before reusing the mesh scratch buffers.</summary>
        public TerrainResources BeginTerrain(SectorTerrain terrain, int offX, int offY, Transform root, Material baseMaterial, int sortingOrder)
        {
            RefreshTileChoices();
            var resources = new TerrainResources();
            resources.Build = BuildTerrainMesh(terrain, offX, offY, root, baseMaterial, sortingOrder, resources);
            return resources;
        }

        /// <summary>
        /// Renders one sector's terrain under <paramref name="root"/>. When <paramref name="batch"/> is true (the
        /// default in-game path) this emits a single packed-atlas mesh; otherwise it places one sprite per tile via
        /// <paramref name="placeTile"/> (required for the fallback). <paramref name="offX"/>/<paramref name="offY"/>
        /// are the sector's global tile origin.
        /// </summary>
        /// <returns>Owned terrain mesh resources. Dispose when removing this sector.</returns>
        public System.IDisposable RenderSector(SectorTerrain terrain, int offX, int offY, Transform root, Material baseMaterial,
                                 int sortingOrder, bool batch, PlaceTileDelegate placeTile = null)
        {
            if (batch)
            {
                TerrainResources build = BeginTerrain(terrain, offX, offY, root, baseMaterial, sortingOrder);
                while (build.Advance(long.MaxValue)) { }
                return build;
            }
            // The sprites are destroyed one by one with their textures, so none of them lies on a page of the shared
            // sprite atlas: they have textures of their own.
            RefreshTileChoices();
            var resources = new TerrainResources();
            try
            {
                BuildTerrainTiles(terrain, offX, offY, root, placeTile);
                return resources;
            }
            catch
            {
                resources.Dispose();
                throw;
            }
        }

        // Read and decode the pictures of the tiles ahead of the atlas build. Keep filler, flags and miss
        // counts in the actual render pass. Mutable loose art is resolved only during that pass.
        public int WarmTiles(SectorTerrain terrain, int cursor, long deadline)
        {
            if (cursor == 0) RefreshTileChoices();
            if (_hadLooseArt) return SectorTerrain.TileCount;
            int misses = _blendMisses;
            try
            {
                while (cursor < SectorTerrain.TileCount)
                {
                    uint id = terrain.TileArtIds[cursor++];
                    if (_tiles.ContainsKey(id)) continue;
                    GetTilePicture(id);
                    if (System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) break;
                }
                return cursor;
            }
            finally
            {
                _blendMisses = misses;
            }
        }

        // Fallback: one GameObject+SpriteRenderer per tile (4096 per sector). Simple but heavy.
        private void BuildTerrainTiles(SectorTerrain terrain, int offX, int offY, Transform root, PlaceTileDelegate placeTile)
        {
            if (placeTile == null)
            {
                Debug.LogWarning("TileMapRenderer: non-batched terrain needs a placeTile delegate; nothing drawn.");
                return;
            }

            Sprite filler = SpriteOf(GetTilePicture(MostCommonArtId(terrain)));
            var parent = NewChild("Tiles", root);
            for (int y = 0; y < SectorTerrain.Size; y++)
            {
                for (int x = 0; x < SectorTerrain.Size; x++)
                {
                    Sprite sprite = SpriteOf(GetTilePicture(terrain.At(x, y)));
                    if (!sprite) sprite = filler;
                    if (!sprite) continue;
                    int gx = offX + x, gy = offY + y;
                    placeTile($"Tile_{x}_{y}", parent, sprite, IsoProjection.TileToWorld(gx, gy, _pixelsPerUnit), (gx + gy) * 2);
                }
            }
        }

        // A regular grid preserves the source texels without running a general rectangle packer.
        // Leave mixed facade sizes and oversized inputs to Unity's scaling policy.
        private const int Gap = 2;

        internal static Texture2D CreateTileGrid(IReadOnlyList<TilePicture> sources, out Rect[] rects, out int columns)
        {
            columns = 0;
            rects = null;
            int count = sources.Count;
            if (count == 0) return null;
            int width = sources[0].Width, height = sources[0].Height;
            int maxColumns = (TerrainAtlasSize + Gap) / (width + Gap);
            int maxRows = (TerrainAtlasSize + Gap) / (height + Gap);
            if (count > maxColumns * maxRows) return null;
            for (int i = 1; i < count; i++)
                if (sources[i].Width != width || sources[i].Height != height) return null;

            columns = Mathf.CeilToInt(Mathf.Sqrt(count * (float)(height + Gap) / (width + Gap)));
            columns = Mathf.Clamp(columns, (count + maxRows - 1) / maxRows, Mathf.Min(count, maxColumns));
            int rows = (count + columns - 1) / columns;
            int stride = columns * (width + Gap) - Gap;
            int lines = rows * (height + Gap) - Gap;
            rects = new Rect[count];
            return new Texture2D(stride, lines, TextureFormat.RGBA32, mipChain: false);
        }

        internal static int CopyTileGrid(IReadOnlyList<TilePicture> sources, Texture2D atlas, Rect[] rects, int columns, int cursor, long deadline)
        {
            using var sample = AtlasCopyMarker.Auto();
            int width = sources[0].Width, height = sources[0].Height;
            int stride = atlas.width, lines = atlas.height;
            var pixels = atlas.GetPixelData<Color32>(0).AsSpan();
            if (cursor == 0) pixels.Clear();
            while (cursor < sources.Count)
            {
                int i = cursor++;
                int x = i % columns * (width + Gap), y = i / columns * (height + Gap);
                ArtTextureFactory.WritePixels(sources[i].Frame, sources[i].Palette, false, pixels.Slice(y * stride + x), stride);
                rects[i] = new Rect((float)x / stride, (float)y / lines, (float)width / stride, (float)height / lines);
                if (deadline != long.MaxValue && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) break;
            }
            return cursor;
        }

        private static Rect[] PackTiles(IReadOnlyList<TilePicture> sources, Texture2D atlas)
        {
            var textures = new Texture2D[sources.Count];
            try
            {
                for (int i = 0; i < textures.Length; i++)
                    textures[i] = ArtTextureFactory.CreateTexture(sources[i].Frame, sources[i].Palette, keepsPixels: true);
                return atlas.PackTextures(textures, Gap, TerrainAtlasSize, makeNoLongerReadable: true);
            }
            finally
            {
                foreach (Texture2D texture in textures) Release(texture);
            }
        }

        // Batched terrain: pack the sector's distinct tile pictures into one atlas, then emit a single mesh of
        // 4096 quads (one draw call) instead of 4096 GameObjects. Quads are ordered back-to-front by iso depth so
        // the diamond edges overlap correctly within the one transparent mesh.
        private System.Collections.IEnumerator BuildTerrainMesh(SectorTerrain terrain, int offX, int offY, Transform root, Material baseMaterial, int sortingOrder, TerrainResources resources)
        {
            const int size = SectorTerrain.Size;
            TilePicture filler = GetTilePicture(MostCommonArtId(terrain));

            var distinct = new List<TilePicture>();
            var indexByPicture = new Dictionary<TilePicture, int>();
            bool complete = true;
            int[] tileTex = _tileIndices;
            bool[] tileFlip = _tileMirrors; // mirrored blend tiles (flip edges) reuse canonical art flipped
            using (ResolveTilesMarker.Auto())
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        uint aid = terrain.At(x, y);
                        TilePicture own = GetTilePicture(aid);
                        TilePicture picture = own ?? filler;
                        if (picture == null)
                        {
                            complete = false;
                            tileTex[y * size + x] = -1;
                            continue;
                        }

                        if (!indexByPicture.TryGetValue(picture, out int idx))
                        {
                            idx = distinct.Count;
                            indexByPicture[picture] = idx;
                            distinct.Add(picture);
                        }

                        tileTex[y * size + x] = idx;
                        tileFlip[y * size + x] = own != null && TileArtId.IsMirrored(aid);
                    }
                }
            }

            if (distinct.Count == 0) yield break;
            if (System.Diagnostics.Stopwatch.GetTimestamp() >= resources.Deadline) yield return null;

            Texture2D atlas;
            Rect[] rects;
            int columns;
            using (PackAtlasMarker.Auto())
            {
                atlas = CreateTileGrid(distinct, out rects, out columns);
                bool grid = atlas;
                if (!grid) atlas = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                resources.Atlas = atlas;
                atlas.filterMode = FilterMode.Point;
                atlas.wrapMode = TextureWrapMode.Clamp;
                atlas.name = "TerrainAtlas";
                if (!grid)
                {
                    using var fallback = AtlasFallbackMarker.Auto();
                    rects = PackTiles(distinct, atlas);
                }
            }
            if (columns > 0)
            {
                int cursor = 0;
                while (cursor < distinct.Count)
                {
                    if (System.Diagnostics.Stopwatch.GetTimestamp() >= resources.Deadline) yield return null;
                    using (PackAtlasMarker.Auto())
                        cursor = CopyTileGrid(distinct, atlas, rects, columns, cursor, resources.Deadline);
                }
                using var upload = AtlasUploadMarker.Auto();
                atlas.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            }
            if (System.Diagnostics.Stopwatch.GetTimestamp() >= resources.Deadline) yield return null;

            using var meshSample = MeshMarker.Auto();
            // All tiles share 78×40.
            float w = distinct[0].Width / _pixelsPerUnit, h = distinct[0].Height / _pixelsPerUnit;

            var order = complete ? FullOrder : BuildOrder(tileTex);
            var verts = _vertices;
            var uvs = _uvs;
            var tris = _triangles;
            verts.Clear();
            uvs.Clear();
            tris.Clear();
            foreach (int i in order)
            {
                int x = i % size, y = i / size;
                Vector3 pos = IsoProjection.TileToWorld(offX + x, offY + y, _pixelsPerUnit);
                Vector3 bl = pos - new Vector3(w * Middle.x, h * Middle.y, 0f);
                int b = verts.Count;
                verts.Add(bl);
                verts.Add(bl + new Vector3(w, 0f, 0f));
                verts.Add(bl + new Vector3(0f, h, 0f));
                verts.Add(bl + new Vector3(w, h, 0f));
                Rect r = rects[tileTex[i]];
                // Mirrored tiles (flip edges 2/9/12/13) reuse the canonical art with horizontally swapped U.
                float u0 = tileFlip[i] ? r.xMax : r.xMin;
                float u1 = tileFlip[i] ? r.xMin : r.xMax;
                float kind = TileArtId.TileType(terrain.At(x, y)); // indoors or outdoors, for the light (Arcanum/WorldTerrain)
                uvs.Add(new Vector3(u0, r.yMin, kind));
                uvs.Add(new Vector3(u1, r.yMin, kind));
                uvs.Add(new Vector3(u0, r.yMax, kind));
                uvs.Add(new Vector3(u1, r.yMax, kind));
                tris.Add(b);
                tris.Add(b + 2);
                tris.Add(b + 3);
                tris.Add(b);
                tris.Add(b + 3);
                tris.Add(b + 1);
            }

            var mesh = new Mesh { name = "TerrainMesh" };
            resources.Mesh = mesh;
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            // White vertex colours: the sprite shaders of the demo scenes multiply by them, and a bare mesh
            // otherwise defaults to black under them.
            mesh.SetColors(_colors, 0, verts.Count);
            mesh.RecalculateBounds();

            var go = new GameObject("TerrainMesh");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            resources.Material = baseMaterial ? new Material(baseMaterial) : new Material(Shader.Find("Sprites/Default"));
            resources.Material.mainTexture = atlas;
            mr.sharedMaterial = resources.Material;
            mr.sortingOrder = sortingOrder;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        /// <summary>
        /// Resolves a terrain tile art-id to its picture: facade tiles (large buildings, TIG type 11) decode to the
        /// facade art's 78×40 frame; everything else routes through the blend/variant resolver with a base fallback.
        /// Returns null when no art file exists. Cached.
        /// </summary>
        private TilePicture GetTilePicture(uint artId)
        {
            if (_tiles.TryGetValue(artId, out var cached))
            {
                if (cached.MissingBlend) _blendMisses++;
                return cached.Picture;
            }

            int before = _blendMisses;
            TilePicture picture = ResolveTilePicture(artId);
            _tiles.Add(artId, (picture, before != _blendMisses));
            return picture;
        }

        private Sprite SpriteOf(TilePicture picture)
        {
            if (picture == null) return null;
            if (!picture.Sprite) picture.Sprite = ArtTextureFactory.CreateSprite(picture.Frame, picture.Palette, _pixelsPerUnit, Middle);
            return picture.Sprite;
        }

        // A loose variant can appear or disappear between sector builds. Keep choices local to
        // the build in that case. The path caches still own the pictures.
        private void RefreshTileChoices()
        {
            bool hasLooseArt = false;
            foreach (string root in _vfs.LooseRoots)
            {
                if (!Directory.Exists(Path.Combine(root, "art"))) continue;
                hasLooseArt = true;
                break;
            }

            if (_mountVersion != _vfs.MountVersion || hasLooseArt || _hadLooseArt) _tiles.Clear();
            _mountVersion = _vfs.MountVersion;
            _hadLooseArt = hasLooseArt;
        }

        private TilePicture ResolveTilePicture(uint artId)
        {
            // Facade tiles (large buildings) live in the tile layer as TIG type 11; resolve them to the facade
            // art's specific 78×40 frame instead of falling back to filler terrain.
            if (ArtId.Type(artId) == ArtId.TypeFacade) return GetFacadePicture(artId);
            string path = _tileResolver.ResolveExisting(artId, _vfs.Exists, OnTileBlendMissing);
            if (path == null)
            {
                path = _tileResolver.BaseFallback(artId);
                if (path == null || !_vfs.Exists(path)) return null;
            }
            return GetPicture(path);
        }

        // A blend whose every variant was absent (after the variant search) — the cases that may still need
        // intermediate-terrain routing. Collected so we can see whether the remaining gap is worth that work.
        private void OnTileBlendMissing(string name1, string name2, int edge)
        {
            _blendMisses++;
            if (_blendMissSamples.Count < 24) _blendMissSamples.Add($"{name1}+{name2} e{edge}");
        }

        // The 78×40 facade frame for a facade tile id. Cached by (path, frame).
        private TilePicture GetFacadePicture(uint artId)
        {
            string path = _facades?.Resolve(artId);
            if (path == null || !_vfs.Exists(path)) return null;
            int frame = FacadeArtResolver.Frame(artId);
            if (_facadePictures.TryGetValue((path, frame), out TilePicture cached)) return cached;

            TilePicture picture = null;
            try
            {
                if (!_artCache.TryGetValue(path, out var art))
                {
                    art = ArtReader.Read(_vfs.ReadAllBytes(path));
                    _artCache[path] = art;
                }

                ArtFrame[] frames = art.Rotations[0].Frames;
                ArtFrame f = frames[Mathf.Clamp(frame, 0, frames.Length - 1)];
                picture = new TilePicture(f, art.PrimaryPalette);
            }
            catch (System.Exception ex) { Debug.LogWarning($"facade decode failed '{path}' frame {frame}: {ex.Message}"); }

            _facadePictures[(path, frame)] = picture;
            return picture;
        }

        private TilePicture GetPicture(string path)
        {
            if (_pictures.TryGetValue(path, out TilePicture cached)) return cached;
            TilePicture picture = null;
            try
            {
                ArtFile art = ArtReader.Read(_vfs.ReadAllBytes(path));
                picture = new TilePicture(art.Rotations[0].Frames[0], art.PrimaryPalette);
            }
            catch (System.Exception ex) { Debug.LogWarning($"decode failed '{path}': {ex.Message}"); }

            _pictures[path] = picture;
            return picture;
        }

        private static Transform NewChild(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static uint MostCommonArtId(SectorTerrain terrain)
        {
            var counts = new Dictionary<uint, int>();
            foreach (uint id in terrain.TileArtIds)
                counts[id] = counts.TryGetValue(id, out int c) ? c + 1 : 1;
            uint best = 0;
            int bestCount = -1;
            foreach (var kvp in counts)
                if (kvp.Value > bestCount)
                {
                    bestCount = kvp.Value;
                    best = kvp.Key;
                }

            return best;
        }
    }
}
