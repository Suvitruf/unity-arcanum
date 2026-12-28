using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Art;
using Arcanum.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Brings the sectors of the map into the scene, each over several frames: the file, the ground, the things of the
    /// sector, the roofs, the lights, what blocks the way, and the things of the <c>.mob</c> files that stand there. A sector
    /// that breaks off is taken out again. Which sectors are wanted, and when one goes, is decided by
    /// <see cref="ISectorWorld">the world</see>. Lives as long as a session.
    /// </summary>
    public sealed partial class SectorLoader : IDisposable
    {
        private const float PixelsPerUnit = ArcanumSectorDemo.PixelsPerUnit;
        private const int SectorTiles = SectorTerrain.Size; // 64
        private const int TerrainSortingOrder = -10000; // batched terrain draws behind all objects/roofs

        private readonly ISectorWorld _world;
        private readonly DatVirtualFileSystem _vfs;
        private readonly SectorFiles _files;
        private readonly ProtoLibrary _protos;
        private readonly GameTables _tables;
        private readonly ObjectArt _pictures;
        private readonly ArtCache _art;
        private readonly WorldMaterials _materials;
        private readonly WorldLight _light;
        private readonly ObjectBuilder _objects;

        private TileMapRenderer _tileMap; // terrain/tile generation (Arcanum.World)
        private ObjectLayer _stagedLayer; // things of the sector being loaded, not under its root yet

        internal SectorLoader(ISectorWorld world, DatVirtualFileSystem vfs, SectorFiles files, ProtoLibrary protos, GameTables tables,
            ObjectArt pictures, ArtCache art, WorldMaterials materials, WorldLight light, ObjectBuilder objects)
        {
            _world = world;
            _vfs = vfs;
            _files = files;
            _protos = protos;
            _tables = tables;
            _pictures = pictures;
            _art = art;
            _materials = materials;
            _light = light;
            _objects = objects;
        }

        /// <summary>A sector is on its way in or out. The world sets it for as long as it waits for one.</summary>
        public bool IsStreaming { get; internal set; }

        // While somebody plays, a step takes no more of a frame than its slice. Under the cover of a change of map it does
        // not matter.
        private bool IsPaced => IsStreaming && !_world.IsBetweenMaps;

        private LoadedMap Map => _world.Map;

        /// <summary>Once the names of the tiles are known.</summary>
        internal void Open() => _tileMap = new TileMapRenderer(_vfs, _pictures.Tiles, _pictures.Facades, PixelsPerUnit);

        public void Dispose()
        {
            ClearForecast();
            _tileMap?.Dispose();
        }

        /// <summary>Tiles whose blend has no picture so far, for the log. Null when there are none.</summary>
        internal string DescribeMissingBlends()
            => _tileMap == null || _tileMap.BlendMisses == 0 ? null
                : $"{_tileMap.BlendMisses} blend tile(s) had no existing variant → base fallback " +
                  $"(would need intermediate-terrain routing). Samples: {string.Join(", ", _tileMap.BlendMissSamples)}";

        // ── which ─────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The map has a sector there, whether it can be read or not.</summary>
        internal bool Exists(int dx, int dy)
        {
            return _files.TryFind(Map.Folder, FileOf(dx, dy), out _);
        }

        /// <summary>The nearest sector of the window that is there and not in yet. Null when it is full.</summary>
        internal Vector2Int? NearestMissing(Vector2Int pc, int r)
        {
            Vector2Int? best = null;
            int bestD2 = int.MaxValue;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var s = new Vector2Int(pc.x + dx, pc.y + dy);
                    if (Map.Sectors.ContainsKey(s) || Map.FailedSectors.Contains(s)) continue;
                    int d2 = dx * dx + dy * dy;
                    if (d2 < bestD2 && Exists(s.x, s.y)) { bestD2 = d2; best = s; }
                }
            return best;
        }

        /// <summary>The loaded sector farthest beyond the window that is kept. Null when there is none.</summary>
        internal Vector2Int? FarthestOutside(Vector2Int pc, int keepR)
        {
            Vector2Int? worst = null;
            int worstD = keepR;
            foreach (Vector2Int s in Map.Sectors.Keys)
            {
                int cheb = Mathf.Max(Mathf.Abs(s.x - pc.x), Mathf.Abs(s.y - pc.y));
                if (cheb > worstD) { worstD = cheb; worst = s; }
            }
            return worst;
        }

        // The number that names its file.
        private long FileOf(int dx, int dy) => (long)(Map.Centre.x + dx) | ((long)(Map.Centre.y + dy) << 26);

        // ── one sector ────────────────────────────────────────────────────────────────────────────────

        /// <summary>Brings a sector in over several frames: ground, things, roofs, creatures. All of it is noted in the
        /// sector's handle, so that it can be taken out again exactly. It can be walked on once all of it stands. One that
        /// breaks off is taken out again, and whoever waits for it goes on without it.</summary>
        /// <param name="forEvent">An event fell due there. It is wanted though the party is not near.</param>
        internal IEnumerator Load(int dx, int dy, bool forEvent = false)
            => GuardedRoutine.Run(Steps(dx, dy, forEvent), error => Abandon(new Vector2Int(dx, dy), error));

        private IEnumerator Steps(int dx, int dy, bool forEvent)
        {
            var sec = new Vector2Int(dx, dy);
            if (Map.Sectors.ContainsKey(sec)) yield break;

            long nid = FileOf(dx, dy);
            if (!_files.TryFind(Map.Folder, nid, out string path)) yield break;

            SectorReader.PreparedSector data = path == null ? FillTerrain() : null;
            ObjectLayer layer = null;
            int tileIndex = 0;
            if (_forecasts.TryGetValue(sec, out Prediction forecast))
            {
                _forecasts.Remove(sec);
                if (path != null && forecast.Path == path && forecast.Version == _vfs.MountVersion && _vfs.ResidentReader(path) != null)
                {
                    while (!forecast.Work.IsCompleted) yield return null;
                    data = forecast.Work.Result;
                    if (data != null)
                    {
                        ForecastHits++;
                        tileIndex = forecast.TileIndex;
                        if (_world.ShowsObjects) layer = _stagedLayer = forecast.Layer;
                    }
                }
                if (layer == null) DiscardLayer(forecast.Layer);
            }

            if (data == null)
            {
                SectorFile file = sec == Vector2Int.zero && _arrivalFile?.Path == path ? _arrivalFile : new SectorFile { Path = path };
                if (file.Data == null) yield return ReadSector(file);
                if (file.Data == null)
                {
                    Map.FailedSectors.Add(sec);
                    Debug.LogWarning($"Cannot read {path}: {file.Error}");
                    yield break;
                }
                data = file.Data;
            }
            if (data.ObjectError != null) Debug.LogWarning($"objects read failed: {data.ObjectError}");
            if (IsPaced)
            {
                while (tileIndex < SectorTerrain.TileCount)
                {
                    tileIndex = WarmTiles(data, tileIndex);
                    yield return null;
                }
            }

            // Cancellation is safe only up to the first world mutation. Once reserved,
            // finish publication and let normal sector retirement reverse it.
            if (IsPaced && (_world.IsChangingMap
                || (!forEvent && !WithinWindow(sec, WorldState.SectorOf(_world.PlayerTile.x, _world.PlayerTile.y), _world.SectorRadius))))
            {
                DiscardLayer(layer);
                _stagedLayer = null;
                yield break;
            }

            var handle = new SectorHandle { Sector = sec, Root = new GameObject($"Sector_{dx}_{dy}") };
            handle.Root.transform.SetParent(_world.Root, false);
            Map.Sectors[sec] = handle;          // reserve so a re-request doesn't double-load
            Map.Arriving = handle;
            Transform root = handle.Root.transform;
            int offX = dx * SectorTiles, offY = dy * SectorTiles;

            handle.LightScheme = data.Sections.LightScheme;
            handle.MusicScheme = data.Sections.MusicScheme;
            handle.AmbientScheme = data.Sections.AmbientScheme;
            handle.AptitudeAdjustment = data.Sections.AptitudeAdjustment;
            _world.RegisterScripts(data, nid, sec); // sector-enter + per-tile scripts (engine sector.c)
            if (_world.JoinsGround && IsPaced)
            {
                // Terrain counts starts. TerrainStep covers subsequent work on the same handle.
                KeepTiles(sec, data.Terrain.TileArtIds);
                TileMapRenderer.TerrainResources build;
                bool pending;
                using (SectorMarkers.Terrain.Auto())
                {
                    long deadline = SliceDeadline();
                    build = _tileMap.BeginTerrain(data.Terrain, offX, offY, root, _materials.Terrain, TerrainSortingOrder);
                    handle.Terrain = build;
                    pending = build.Advance(deadline);
                }
                while (pending)
                {
                    yield return null;
                    using (SectorMarkers.TerrainStep.Auto()) pending = build.Advance(SliceDeadline());
                }
            }
            else RenderTerrain(data.Terrain, offX, offY, root);
            yield return null;
            if (_world.ShowsObjects)
            {
                layer ??= CreateLayer(data, sec, root, IsPaced);
                if (layer.Ready) StagedLayers++;
                layer.Parent.SetParent(root, false);
                _stagedLayer = null;
                while (AdvanceObjects(layer.Build)) yield return null;
                yield return null;
            }
            if (_world.ShowsRoofs) RenderRoofs(data.Roofs, offX, offY, handle);
            AddHouses(handle);
            yield return null;
            KeepLights(data.Lights);

            using (SectorMarkers.Blocking.Auto())
            {
                AddBlocking(data, offX, offY);
                // The opening (gap) tile a door sits on is passable through the wall (above), so a CLOSED door
                // must block it; an OPEN door leaves it clear. Windows sit on window panes, which
                // the wall already blocks — they don't toggle blocking (you don't walk through a window).
                foreach (WorldObject o in handle.Objects)
                    if (o.Type == ObjectType.Portal && !Interaction.IsWindow(o))
                        _world.CloseDoorway(o.Tile, handle);
            }
            yield return null;

            if (_world.ShowsObjects)
            {
                IEnumerator mobiles = RenderSectorMobiles(ObjectBuilder.NewChild("Mobiles", root), dx, dy);
                while (AdvanceMobiles(mobiles)) yield return null;
                yield return null;
            }

            Map.Arriving = null;
            _world.Complete(handle, nid);
        }

        // Takes a sector that broke off half way out of the world. Nothing of it is written down: what the save
        // holds of its things has perhaps not been laid over them yet and would be lost.
        private void Abandon(Vector2Int sec, Exception error)
        {
            Debug.LogError($"Sector ({sec.x},{sec.y}) of '{Map.Folder}' is left out: {error}");
            Map.FailedSectors.Add(sec);
            Map.Arriving = null;
            DiscardLayer(_stagedLayer);
            _stagedLayer = null;
            if (!Map.Sectors.TryGetValue(sec, out SectorHandle handle)) return;
            _world.Drop(handle);
        }

        // ── its file ──────────────────────────────────────────────────────────────────────────────────

        // A sector file on its way from the archive to the world. Either Data or Error is set once it was read.
        private sealed class SectorFile
        {
            public string Path;
            public SectorReader.PreparedSector Data;
            public string Error;
        }

        // The sector in which a change of map ends, read before the old map is given up.
        private SectorFile _arrivalFile;

        /// <summary>Why the place where a change of map ends cannot be entered. Null when it can.</summary>
        internal string ArrivalFault => _arrivalFile?.Error;

        /// <summary>Reads it, before the old map is given up.</summary>
        internal IEnumerator ReadArrival(string folder, long sectorId)
        {
            _arrivalFile = new SectorFile();
            if (!_files.TryFind(folder, sectorId, out string path)) _arrivalFile.Error = $"{folder} has no sector {sectorId}";
            if (path == null) yield break; // nothing to read: refused, or filled with the ground of the terrain
            _arrivalFile.Path = path;
            yield return ReadSector(_arrivalFile);
        }

        internal void ForgetArrival() => _arrivalFile = null;

        // Denied access and a broken archive record are not IOException, so everything is caught.
        private IEnumerator ReadSector(SectorFile file)
        {
            byte[] bytes;
            try
            {
                using (SectorMarkers.Read.Auto()) bytes = _vfs.ReadAllBytes(file.Path);
            }
            catch (Exception ex)
            {
                file.Error = ex.Message;
                yield break;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            try { file.Data = PrepareSector(bytes); }
            catch (Exception ex) { file.Error = ex.Message; }
#else
            var request = Task.Run(() => PrepareSector(bytes));
            while (!request.IsCompleted) yield return null;
            if (request.IsFaulted) file.Error = request.Exception.GetBaseException().Message;
            else file.Data = request.Result;
#endif
        }

        private static SectorReader.PreparedSector PrepareSector(byte[] bytes)
        {
            using var parse = SectorMarkers.ParseObjects.Auto();
            return new SectorReader.PreparedSector(bytes);
        }

        // sub_4EBE90 probes the highest existing variant of the normalized blend.
        private SectorReader.PreparedSector FillTerrain()
        {
            int variants = 1;
            for (int i = 7; i > 0; i--)
            {
                string name = _pictures.Tiles.Resolve(SectorReader.FillTile | ((uint)i << 9));
                if (!_pictures.Has(name)) continue;
                variants = i + 1;
                break;
            }
            return SectorReader.PreparedSector.Fill(variants, UnityEngine.Random.Range);
        }

        // ── ground, lights and roofs ──────────────────────────────────────────────────────────────────

        private void RenderTerrain(SectorTerrain terrain, int offX, int offY, Transform sectorRoot)
        {
            using var sample = SectorMarkers.Terrain.Auto();
            KeepTiles(WorldState.SectorOf(offX, offY), terrain.TileArtIds);
            Map.Arriving.Terrain = _tileMap.RenderSector(terrain, offX, offY, sectorRoot, _materials.Terrain, TerrainSortingOrder, _world.JoinsGround,
                (name, parent, sprite, pos, order) => _objects.Place(name, parent, sprite, pos, order));
        }

        // Retained for footsteps, the reach of the sky and the like, by sector so that it goes with it.
        private void KeepTiles(Vector2Int sector, uint[] tiles)
        {
            Map.Ground[sector] = tiles;
            _light.PublishTileTypes(sector, tiles);
        }

        // The sector's own lights (torches, lamps, the shade under the trees); WorldLight reads them.
        private void KeepLights(List<SectorReader.SectorLight> lights)
        {
            Map.Arriving.Lights = lights;
            Map.Arriving.LightStartTime = Time.time;
            _light.Refresh();
            Map.Counts.Lights += lights.Count;
        }

        private void RenderRoofs(List<SectorReader.RoofCell> cells, int offX, int offY, SectorHandle sector)
        {
            using var sample = SectorMarkers.Roofs.Auto();
            if (cells.Count == 0) return;

            Transform parent = ObjectBuilder.NewChild("Roofs", sector.Root.transform);
            using var profile = SceneryDiagnostics.Measure("Roofs"); // baseline cost of the per-GameObject roof layer

            foreach (SectorReader.RoofCell cell in cells)
            {
                string path = _pictures.FindRoof(cell.ArtId);
                if (!_pictures.Has(path)) continue;

                int frame = RoofPieces.Frame(cell.ArtId);
                Sprite sprite = _art.Roof(path, frame, RoofPieces.IsMirrored(cell.ArtId));
                if (!sprite) continue;

                int gx = offX + cell.CellX * RoofPieces.BlockSize + 2, gy = offY + cell.CellY * RoofPieces.BlockSize + 2;
                Vector2Int block = Roof.BlockOf(new Vector2Int(gx, gy));
                Vector3 position = Roof.PlaceOf(block, PixelsPerUnit);
                position.z = DrawOrder.DepthOf(gx);
                SpriteRenderer view = _objects.Place($"Roof_{cell.CellX}_{cell.CellY}", parent, sprite, position, DrawOrder.RoofLayer + gy);
                view.sharedMaterial = _materials.Roof;
                ArtFrame[] frames = _art.File(path).Rotations[0].Frames;
                sector.Roofs.Add(new Roof(block, cell.ArtId, view, frames[Mathf.Clamp(frame, 0, frames.Length - 1)]));
            }
        }

        private void AddHouses(SectorHandle sector)
        {
            using var sample = SectorMarkers.Houses.Auto();
            Map.Houses.Add(sector.Roofs);
        }

        // ── what blocks the way ───────────────────────────────────────────────────────────────────────

        private void AddBlocking(SectorReader.PreparedSector data, int offX, int offY)
        {
            bool[] blocked = data.Blocked;
            for (int i = 0; i < blocked.Length; i++)
                if (blocked[i]) BlockTerrainTile(new Vector2Int(offX + (i % SectorTiles), offY + (i / SectorTiles)));

            // Terrain blocking beyond the block mask — engine tile_is_blocking (tile.c:166): after the block
            // mask, a FACADE tile blocks unless its walkable bit is set, and any other tile blocks when its
            // terrain name carries TF_BLOCK (a_name_tile_is_blocking, num1/type/flippable1). The TF_BLOCK path is
            // what marks cave rock / interior void as impassable — without it those tiles read as walkable, so the
            // PC spawns inside rock and can path into the black entrance void.
            SectorTerrain terrain = data.Terrain;
            Formats.Tiles.TileNameTable tnt = _tables.TileNames;
            for (int i = 0; i < terrain.TileArtIds.Length; i++)
            {
                uint aid = terrain.TileArtIds[i];
                var t = new Vector2Int(offX + (i % SectorTiles), offY + (i / SectorTiles));
                if (ArtId.Type(aid) == ArtId.TypeFacade)
                {
                    if (!FacadeArtResolver.Walkable(aid)) BlockTerrainTile(t);
                }
                else if (tnt != null && ArtId.Type(aid) == ArtId.TypeTile &&
                         (tnt.FlagsOf(Formats.Tiles.TileArtId.Num1(aid), Formats.Tiles.TileArtId.TileType(aid),
                              Formats.Tiles.TileArtId.Flippable1(aid)) & Formats.Tiles.TileFlags.Block) != 0)
                {
                    BlockTerrainTile(t, isTileArtBlock: true);
                }
            }
            Map.State.ExpandBounds(offX, offY, offX + SectorTiles - 1, offY + SectorTiles - 1);
        }

        private void BlockTerrainTile(Vector2Int tile, bool isTileArtBlock = false)
        {
            Map.State.BlockTerrain(tile, isTileArtBlock);
            Map.Arriving?.Blocked.Add(tile);
        }

        // Records object blockers separately from terrain so water walking cannot bypass walls or doors.
        private void BlockTile(Vector2Int t) { Map.State.Block(t); Map.Arriving?.Blocked.Add(t); }
    }
}
