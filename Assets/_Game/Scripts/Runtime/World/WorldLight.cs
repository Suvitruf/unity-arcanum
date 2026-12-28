using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.Tiles;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;
using Unity.Profiling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.World
{
    /// <summary>What the light and the shadows need of the world.</summary>
    internal interface ILitWorld
    {
        LoadedMap Map { get; }

        /// <summary>Null before the first map.</summary>
        TimeOfDay Clock { get; }

        Vector2Int PlayerTile { get; }
        Saves.GameplaySettings Gameplay { get; }

        /// <summary>The layer the world is drawn on: a camera that shows it is one of the world's.</summary>
        int Layer { get; }

        bool IsOutdoors(Vector2Int tile);
    }

    /// <summary>The light of the world as the original lays it (light.c, light_scheme.c, tile.c, object.c): the ambient
    /// colour of the hour and the masks of the lights that burn. The picture has it in one map, read by the shaders of
    /// the world; the rules ask for it tile by tile. Lives as long as a session. See <c>documentation_unity/lighting.md</c>.</summary>
    public sealed class WorldLight : IDisposable
    {
        private const float PixelsPerUnit = ArcanumSectorDemo.PixelsPerUnit;
        private const int TileTypesSize = 512;     // tiles a side, a power of two: the shader wraps around

        // How far beyond the view a picture may stand and still reach into it, in points of the map: a tall
        // one hangs up from its feet. A new map is laid with some more, so that a walk does not need one at
        // every step.
        private const int MarginSide = 7, MarginAbove = 2, MarginBelow = 24, SpareColumns = 8, SpareRows = 16;
        private const int MostCells = 256;

        private static readonly int LightMapId = Shader.PropertyToID("_ArcLightMap"), LightGridId = Shader.PropertyToID("_ArcLightGrid");
        private static readonly int LightTexelId = Shader.PropertyToID("_ArcLightTexel"), TileTypesId = Shader.PropertyToID("_ArcTileTypes");
        private static readonly int IndoorColorId = Shader.PropertyToID("_ArcIndoorColor"), OutdoorColorId = Shader.PropertyToID("_ArcOutdoorColor");
        private static readonly int PixelsPerUnitId = Shader.PropertyToID("_ArcPixelsPerUnit");
        private static readonly ProfilerMarker LightMapMarker = new ProfilerMarker("Arcanum.Sector.LightMap");

        private readonly ILitWorld _world;
        private readonly DatVirtualFileSystem _vfs;
        private readonly ArtCache _art;
        private readonly SpellVfxPlayer _effects;

        private readonly Dictionary<int, Color32[,]> _schemes = new Dictionary<int, Color32[,]>();
        private MesFile _schemeNames;

        private readonly Dictionary<uint, ArtFile> _lightArt = new Dictionary<uint, ArtFile>();
        private MesFile _lightNames;
        private LightArtResolver _lightArtNames;
        private readonly LightSourceList _lights = new LightSourceList();
        private int _lightFrame = -1, _worldLightRevision, _spellLightRevision;
        private int _routeLightFrame = -1, _routeLightVersion;
        private RouteLighting _routeLighting;

        private readonly WorldLightMap _lightMap = new WorldLightMap();
        private readonly List<RectInt> _views = new List<RectInt> { default };
        private Camera[] _worldCameras = new Camera[8];
        private Texture2D _tileTypes;
        private Color32 _indoor, _outdoor;
        private int _lightMapVersion = -1, _lightMapSignature;
        private bool _tileTypesChanged;

        internal WorldLight(ILitWorld world, DatVirtualFileSystem vfs, ArtCache art, SpellVfxPlayer effects)
        {
            _world = world;
            _vfs = vfs;
            _art = art;
            _effects = effects;
        }

        /// <summary>The scheme of the map (<c>mapinfo.txt</c>), for the sectors without one of their own. A map that names
        /// none keeps the last (map.c:1623).</summary>
        public int MapScheme { get; set; } = 1;

        /// <summary>The ambient colours laid down last.</summary>
        public Color32 Indoor => _indoor;

        public Color32 Outdoor => _outdoor;

        /// <summary>How many lights burn now.</summary>
        public int LightCount => GatherLights().Count;

        /// <summary>False until <see cref="Prepare"/>: nothing is laid before.</summary>
        internal bool IsReady => _tileTypes;

        /// <summary>What the cameras of the world see, in pixels of the original: the screen first, then the local map.</summary>
        internal IReadOnlyList<RectInt> Views => _views;

        /// <summary>What the shaders read, made once the game starts.</summary>
        public void Prepare()
        {
            _tileTypes = new Texture2D(TileTypesSize, TileTypesSize, TextureFormat.R8, mipChain: false, linear: true)
            {
                name = "WorldTileTypes",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            _tileTypesChanged = true;
            Shader.SetGlobalTexture(TileTypesId, _tileTypes);
            Shader.SetGlobalFloat(PixelsPerUnitId, PixelsPerUnit);
        }

        public void Dispose()
        {
            _lightMap.Dispose();
            if (_tileTypes) Object.Destroy(_tileTypes);
        }

        // ── the ambient colour of the hour ────────────────────────────────────────────────────────────

        // The local PC's sector selects one scheme for the world. The sampled tile's ART selects indoor/outdoor.
        private void RouteAmbient(Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool outdoorTile)
        {
            outdoorTile = _world.IsOutdoors(tile);
            AmbientColors(false, out indoor, out outdoor);
        }

        /// <summary>The scheme of the player's sector, else of the map (objlist_notify_sector_changed,
        /// light_scheme_set): by the hour, outdoors and indoors. Null when the data has no such file.</summary>
        internal Color32[,] SchemeNow()
        {
            Vector2Int player = _world.PlayerTile;
            int id = _world.Map.Sectors.TryGetValue(WorldState.SectorOf(player.x, player.y), out SectorHandle active)
                && active.LightScheme > 0 ? active.LightScheme : MapScheme;
            if (_schemes.TryGetValue(id, out Color32[,] scheme) || _vfs == null) return scheme;
            _schemeNames ??= ReadMes("rules/lighting schemes.mes");
            string name = _schemeNames?.Get(id);
            scheme = ParseScheme(name != null ? ReadMes("rules/" + name + ".mes") : null);
            return _schemes[id] = scheme;
        }

        /// <summary>The ambient colours of the hour. The engine changes them once a game hour.
        /// <paramref name="smoothly"/> goes from the colour of this hour to the next one's by the minutes.</summary>
        private void AmbientColors(bool smoothly, out Color32 indoor, out Color32 outdoor)
        {
            Color32[,] scheme = SchemeNow();
            indoor = outdoor = Color.white;
            if (scheme == null) return;
            float time = _world.Clock ? _world.Clock.Hour : 12f;
            int hour = (int)time;
            outdoor = scheme[hour, 0];
            indoor = scheme[hour, 1];
            if (!smoothly) return;
            int next = (hour + 1) % 24;
            outdoor = Color32.Lerp(outdoor, scheme[next, 0], time - hour);
            indoor = Color32.Lerp(indoor, scheme[next, 1], time - hour);
        }

        // light_scheme_parse uses an integer increment per channel. Discarded remainders carry into
        // subsequent interpolated intervals because the engine reuses the running color at each anchor.
        internal static Color32[,] ParseScheme(MesFile table)
        {
            if (table == null) return null;
            var colors = new Color32[24, 2];
            int[] running = new int[6], target = new int[6];
            int previous = 0;
            for (int hour = 0; hour < 24; hour++)
            {
                string row = table.Get(hour);
                if (string.IsNullOrWhiteSpace(row)) continue;
                string[] fields = row.Split(',');
                if (fields.Length != 6) return null;
                for (int channel = 0; channel < 6; channel++)
                    if (!int.TryParse(fields[channel], out target[channel])) return null;
                for (int channel = 0; channel < 6; channel++)
                {
                    if (hour - previous > 1)
                    {
                        int delta = (target[channel] - running[channel]) / (hour - previous);
                        for (int t = previous; t < hour; t++)
                        {
                            SetChannel(t, channel, running[channel]);
                            running[channel] += delta;
                        }
                    }
                    else running[channel] = target[channel];
                    SetChannel(hour, channel, target[channel]);
                }
                previous = hour;
            }
            return colors;

            void SetChannel(int hour, int channel, int value)
            {
                ref Color32 color = ref colors[hour, channel / 3];
                color[channel % 3] = (byte)value;
                color.a = 255;
            }
        }

        // ── the lights ────────────────────────────────────────────────────────────────────────────────

        /// <summary>One came or went: they are gathered anew, this frame too.</summary>
        public void Refresh() => _lightFrame = -1;

        // object_flags_set and object_flags_unset (object.c): OF_OFF takes the light of the object with it.
        public void Switch(WorldObject body)
        {
            if (body.Off) body.LightFlags |= LightSource.SwitchedOff;
            else body.LightFlags &= ~LightSource.SwitchedOff;
            _lightFrame = -1;
        }

        private ArtFile LightArt(uint aid)
        {
            // Frame and rotation within a file do not enter a_name_light_aid_to_fname.
            uint key = aid & ~0x7FE00u;
            if (_lightArt.TryGetValue(key, out ArtFile art)) return art;
            if (_art == null || _vfs == null || ArtId.Type(aid) != ArtId.TypeLight) return null;
            string path = LightArtPath(aid);
            return _lightArt[key] = path != null ? _art.File(path) : null;
        }

        private string LightArtPath(uint aid)
        {
            _lightNames ??= ReadMes("art/light/light.mes");
            if (_lightNames == null) return null;
            _lightArtNames ??= new LightArtResolver(_lightNames);
            return _lightArtNames.Resolve(aid);
        }

        /// <summary>Samples the loaded sector, object and overlay light masks at their current frames.
        /// A route reuses the same source index and tile samples for every step in its search.</summary>
        public RouteLighting Capture()
        {
            List<LightSource> sources = GatherLights();
            if (_routeLighting != null && _routeLightFrame == Time.frameCount && _routeLightVersion == _lights.Version) return _routeLighting;
            _routeLighting = new RouteLighting(RouteAmbient);
            foreach (LightSource source in sources) _routeLighting.Add(source);
            _routeLightFrame = Time.frameCount;
            _routeLightVersion = _lights.Version;
            return _routeLighting;
        }

        /// <summary>Every light that burns now — of the sectors, of the objects and of the spells — in the
        /// order the engine goes through them. Looked up once a frame, again when one came or went.</summary>
        private List<LightSource> GatherLights()
        {
            int worldRevision = _world.Map.State?.LightRevision ?? 0, spellRevision = _effects?.LightRevision ?? 0;
            if (_lightFrame == Time.frameCount && worldRevision == _worldLightRevision && spellRevision == _spellLightRevision)
                return _lights.Sources;
            _lightFrame = Time.frameCount;
            _worldLightRevision = worldRevision;
            _spellLightRevision = spellRevision;

            _lights.Begin();
            float now = Time.time;
            foreach (SectorHandle handle in _world.Map.Sectors.Values)
            {
                if (handle.Lights == null) continue;
                foreach (SectorReader.SectorLight light in handle.Lights)
                {
                    var tile = new Vector2Int(handle.Sector.x * WorldState.SectorSize + light.TileX, handle.Sector.y * WorldState.SectorSize + light.TileY);
                    AddLight(tile, light.ArtId, 40 * (tile.y - tile.x) + light.OffsetX, 20 * (tile.y + tile.x) + light.OffsetY,
                        new Color32(light.R, light.G, light.B, 255), light.Flags, now - handle.LightStartTime, 0);
                }
            }

            if (_world.Map.State != null)
            {
                for (int i = 0; i < _world.Map.State.LightEmitters.Count; i++)
                {
                    WorldObject obj = _world.Map.State.LightEmitters[i];
                    if (!obj || obj.Off || (obj.ObjectFlags & 3) != 0 || (obj.LightFlags & LightSource.SwitchedOff) != 0) continue;
                    // A creature that walks keeps the tile it was placed on in Tile.
                    Vector3 at = obj.transform.position;
                    Vector2Int tile = obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc ? IsoProjection.WorldToTile(at, PixelsPerUnit) : obj.Tile;
                    AddLight(tile, at, obj.LightArtId, obj.LightColor, obj.LightFlags, now - obj.LightStartTime, 0);
                }
            }

            if (_effects != null)
            {
                for (int i = 0; i < _effects.Lights.Count; i++)
                {
                    var (source, effect) = _effects.Lights[i];
                    if (!source || !source.isActiveAndEnabled) continue;
                    Vector3 at = source.transform.position;
                    uint aid = ((uint)ArtId.TypeLight << 28) | ((uint)effect.LightArtNumber << 19);
                    AddLight(IsoProjection.WorldToTile(at, PixelsPerUnit), at, aid, effect.LightColor, LightSource.NoAnimation, 0f, source.AnimationFrame);
                }
            }

            _lights.End();
            return _lights.Sources;
        }

        private void AddLight(Vector2Int tile, Vector3 at, uint aid, int color, uint flags, float seconds, int frame)
        {
            Vector2Int pixel = ScreenPixel(at);
            AddLight(tile, aid, pixel.x, pixel.y, new Color32((byte)(color >> 16), (byte)(color >> 8), (byte)color, 255), flags, seconds, frame);
        }

        private void AddLight(Vector2Int tile, uint aid, int x, int y, Color32 tint, uint flags, float seconds, int frame)
        {
            if ((flags & LightSource.SwitchedOff) != 0) return;
            ArtFile art = LightArt(aid);
            if (art == null) return;
            if ((flags & LightSource.NoAnimation) == 0 && art.FramesPerRotation > 1 && art.Fps > 0)
                frame = Mathf.FloorToInt(Mathf.Max(0f, seconds) * 1000f / Mathf.Max(1, 1000 / art.Fps));
            if (LightSource.TryCreate(art, aid, x, y, tint, flags, frame, tile, out LightSource source))
                _lights.Add(WorldState.SectorOf(tile.x, tile.y), source);
        }

        // The original's pixels, with the centre of tile (0, 0) at zero (TileToWorld gives the left corner).
        internal static Vector2Int ScreenPixel(Vector3 world)
            => new Vector2Int(Mathf.RoundToInt(world.x * PixelsPerUnit) + 40, Mathf.RoundToInt(-world.y * PixelsPerUnit));

        /// <summary>The nearest lamp that burns, for the option of projected shadows
        /// (<see cref="CritterShadow"/>).</summary>
        public bool TryNearestLamp(Vector2 from, out Vector2 lamp, out float radius)
        {
            lamp = Vector2.zero;
            radius = 0f;
            float best = float.MaxValue;
            foreach (LightSource light in GatherLights())
            {
                if (light.IsDark) continue;
                Vector2Int pixel = light.Anchor;
                var at = new Vector2((pixel.x - 40) / PixelsPerUnit, -pixel.y / PixelsPerUnit);
                float distance = (at - from).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                lamp = at;
                radius = light.Frame.Width * 0.5f / PixelsPerUnit;
            }
            return radius > 0f;
        }

        /// <summary>The shadow a creature has whatever the hour (shadow_apply: turned by 2 of 32, the first
        /// frame). Null for a creature without one.</summary>
        public Sprite ShadowSprite(uint aid)
        {
            if (_art == null || ArtId.Type(aid) != ArtId.TypeLight) return null;
            const int turn = 2;
            aid = aid & ~0xFF0u | turn << 9 | turn << 4; // sub_504730
            string path = LightArtPath(aid);
            return path != null ? _art.Critter(path, turn, 0) : null;
        }

        /// <summary>How brightly the feet of a thing on <paramref name="tile"/> are lit, for the rolls of skills. Null for
        /// what is not asked so.</summary>
        public int? LuminanceOf(WorldObject target, Vector2Int tile)
        {
            // Walls use a per-column wall-face blend in object.c:sub_442520, separate from the
            // point sample used by critters, items and portals targeted by skill rolls.
            if (target.Type == ObjectType.Wall) return null;
            Vector2Int feet = ScreenPixel(target.transform.position);
            int x = feet.x, y = feet.y;
            if (target.Type == ObjectType.Portal)
            {
                int rotation = (int)(target.ArtId >> 11) & 7 | 1;
                if (rotation == 3 || rotation == 5) tile += IsoProjection.DirDelta[rotation];
                x = 40 * (tile.y - tile.x) + (rotation == 1 || rotation == 5 ? 20 : -20);
                y = 20 * (tile.y + tile.x) - 10;
            }
            Color32 color = Capture().ColorAt(tile, x, y);
            if ((target.ObjectFlags & 0x10000000) != 0) color = new Color32(0, (byte)(color.g * 128 / 255), color.b, 255);
            else if ((target.ObjectFlags & 0x20000000) != 0) color = new Color32(0, color.g, 0, 255);
            return RouteLighting.Grayscale(color);
        }

        // ── the light on the picture ──────────────────────────────────────────────────────────────────

        /// <summary>The shaders ask the kind of a tile, indoors or outdoors, for whatever moves over it.</summary>
        public void PublishTileTypes(Vector2Int sector, uint[] tiles)
        {
            if (!_tileTypes) return;
            Unity.Collections.NativeArray<byte> kinds = _tileTypes.GetPixelData<byte>(0);
            for (int y = 0; y < WorldState.SectorSize; y++)
            {
                int row = ((sector.y * WorldState.SectorSize + y) & (TileTypesSize - 1)) * TileTypesSize;
                for (int x = 0; x < WorldState.SectorSize; x++)
                    kinds[row + ((sector.x * WorldState.SectorSize + x) & (TileTypesSize - 1))] = TileArtId.TileType(tiles[y * WorldState.SectorSize + x]) != 0 ? (byte)255 : (byte)0;
            }
            _tileTypesChanged = true;
        }

        /// <summary>Lays the light for what the cameras see now, once everything has moved.</summary>
        public void Lay()
        {
            FindViews();
            if (!_tileTypes) return;
            if (_tileTypesChanged)
            {
                _tileTypesChanged = false;
                _tileTypes.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }

            RectInt view = CellsInView();
            if (view.width <= 0) return;
            AmbientColors(_world.Gameplay.SmoothDaylight, out Color32 indoor, out Color32 outdoor);
            List<LightSource> lights = GatherLights();
            RectInt covered = _lightMap.Cells;
            bool isCovered = view.xMin >= covered.xMin && view.yMin >= covered.yMin && view.xMax <= covered.xMax && view.yMax <= covered.yMax
                && covered.width <= view.width + 4 * SpareColumns && covered.height <= view.height + 4 * SpareRows;
            bool isRecolored = !SameColor(indoor, _indoor) || !SameColor(outdoor, _outdoor);
            if (_lightMap.Texture && isCovered && !isRecolored)
            {
                if (_lightMapVersion == _lights.Version) return;
                _lightMapVersion = _lights.Version;
                if (_lightMapSignature == _lightMap.SignatureOf(lights)) return;
            }

            using ProfilerMarker.AutoScope sample = LightMapMarker.Auto();
            _lightMapVersion = _lights.Version;
            _indoor = indoor;
            _outdoor = outdoor;
            if (!isCovered)
                covered = new RectInt(view.xMin - SpareColumns, view.yMin - SpareRows, view.width + 2 * SpareColumns, view.height + 2 * SpareRows);
            _lightMap.Build(covered, lights, indoor, outdoor);
            _lightMapSignature = _lightMap.SignatureOf(lights);
            _lightMap.Upload();

            Shader.SetGlobalTexture(LightMapId, _lightMap.Texture);
            Shader.SetGlobalVector(LightGridId, new Vector4(covered.xMin * WorldLightMap.CellWidth, covered.yMin * WorldLightMap.CellHeight, covered.width, covered.height));
            Shader.SetGlobalVector(LightTexelId, new Vector4(1f / covered.width, 1f / (covered.height * WorldLightMap.Layers), 0f, 0f));
            Shader.SetGlobalVector(IndoorColorId, new Vector4(indoor.r / 255f, indoor.g / 255f, indoor.b / 255f, 1f));
            Shader.SetGlobalVector(OutdoorColorId, new Vector4(outdoor.r / 255f, outdoor.g / 255f, outdoor.b / 255f, 1f));
        }

        private static bool SameColor(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;

        // The parts of the picture that the cameras of the world see, in pixels of the original: all of the screen
        // first, then the local map's own camera.
        private void FindViews()
        {
            _views.Clear();
            _views.Add(default);
            if (_worldCameras.Length < Camera.allCamerasCount) _worldCameras = new Camera[Camera.allCamerasCount];
            int count = Camera.GetAllCameras(_worldCameras);
            for (int i = 0; i < count; i++)
            {
                Camera camera = _worldCameras[i];
                _worldCameras[i] = null;
                if (!IsWorldCamera(camera)) continue;
                if (camera.targetTexture) _views.Add(ViewOf(camera));
                else _views[0] = Join(_views[0], ViewOf(camera));
            }
        }

        // The points of the light in view, with the margins: of the screen, and of the local map if both fit in one map.
        private RectInt CellsInView()
        {
            RectInt cells = _views[0].width > 0 ? CellsOf(_views[0]) : default;
            for (int i = 1; i < _views.Count; i++)
            {
                RectInt both = Join(cells, CellsOf(_views[i]));
                if (both.width <= MostCells && both.height <= MostCells) cells = both;
            }

            return cells;
        }

        private bool IsWorldCamera(Camera camera) => camera.orthographic && (camera.cullingMask & (1 << _world.Layer)) != 0;

        internal static RectInt Join(RectInt a, RectInt b)
        {
            if (a.width == 0) return b;
            a.SetMinMax(Vector2Int.Min(a.min, b.min), Vector2Int.Max(a.max, b.max));
            return a;
        }

        private static RectInt ViewOf(Camera camera)
        {
            float halfHeight = camera.orthographicSize, halfWidth = halfHeight * camera.aspect;
            Vector3 centre = camera.transform.position;
            var view = new RectInt();
            view.SetMinMax(ScreenPixel(new Vector3(centre.x - halfWidth, centre.y + halfHeight)), ScreenPixel(new Vector3(centre.x + halfWidth, centre.y - halfHeight)));
            return view;
        }

        private static RectInt CellsOf(RectInt view)
        {
            var cells = new RectInt();
            cells.SetMinMax(
                new Vector2Int(WorldLightMap.FloorDiv(view.xMin, WorldLightMap.CellWidth) - MarginSide, WorldLightMap.FloorDiv(view.yMin, WorldLightMap.CellHeight) - MarginAbove),
                new Vector2Int(WorldLightMap.CeilDiv(view.xMax, WorldLightMap.CellWidth) + MarginSide + 1, WorldLightMap.CeilDiv(view.yMax, WorldLightMap.CellHeight) + MarginBelow + 1));
            return cells;
        }

        private MesFile ReadMes(string path) => _vfs != null && _vfs.Exists(path) ? MesReader.Read(_vfs.ReadAllBytes(path)) : null;
    }
}
