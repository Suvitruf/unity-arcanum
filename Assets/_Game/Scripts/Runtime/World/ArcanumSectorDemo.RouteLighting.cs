using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private readonly Dictionary<uint, ArtFile> _routeLightArt = new Dictionary<uint, ArtFile>();
        private LightArtResolver _routeLightNames;
        private int _lightFrame = -1, _worldLightRevision, _spellLightRevision;
        private RouteLighting _frameLighting;

        private int? ObjectSkillLuminance(WorldObject target)
        {
            // Walls use a per-column wall-face blend in object.c:sub_442520, separate from the
            // point sample used by critters, items and portals targeted by skill rolls.
            if (!target || target.Type == ObjectType.Wall || _vfs == null) return null;
            Vector2Int tile = target.Tile;
            Vector3 position = target.transform.position;
            int x = Mathf.RoundToInt(position.x * PixelsPerUnit) + 40, y = Mathf.RoundToInt(-position.y * PixelsPerUnit);
            if (target.Type == ObjectType.Portal)
            {
                int rotation = (int)(target.ArtId >> 11) & 7 | 1;
                if (rotation == 3 || rotation == 5) tile += IsoProjection.DirDelta[rotation];
                x = 40 * (tile.y - tile.x) + (rotation == 1 || rotation == 5 ? 20 : -20);
                y = 20 * (tile.y + tile.x) - 10;
            }
            Color32 color = CaptureRouteLighting().ColorAt(tile, x, y);
            if ((target.ObjectFlags & 0x10000000) != 0) color = new Color32(0, (byte)(color.g * 128 / 255), color.b, 255);
            else if ((target.ObjectFlags & 0x20000000) != 0) color = new Color32(0, color.g, 0, 255);
            return RouteLighting.Grayscale(color);
        }

        private ArtFile RouteLightArt(uint aid)
        {
            // Frame and rotation within a file do not enter a_name_light_aid_to_fname.
            uint key = aid & ~0x7FE00u;
            if (_routeLightArt.TryGetValue(key, out ArtFile art)) return art;
            if (_art == null || _vfs == null || ArtId.Type(aid) != ArtId.TypeLight) return null;
            _spellLightNames ??= LoadMesIfExists("art/light/light.mes");
            if (_spellLightNames == null) return null;
            _routeLightNames ??= new LightArtResolver(_spellLightNames);
            string path = _routeLightNames.Resolve(aid);
            return _routeLightArt[key] = path != null ? _art.File(path) : null;
        }

        /// <summary>Samples the loaded sector, object and overlay light masks at their current frames.
        /// A route reuses the same source index and tile samples for every step in its search.</summary>
        public RouteLighting CaptureRouteLighting()
        {
            int worldRevision = _worldState?.LightRevision ?? 0, spellRevision = _vfx?.LightRevision ?? 0;
            if (_lightFrame == Time.frameCount && worldRevision == _worldLightRevision && spellRevision == _spellLightRevision)
                return _frameLighting;
            _frameLighting = BuildRouteLighting();
            _lightFrame = Time.frameCount;
            _worldLightRevision = worldRevision;
            _spellLightRevision = spellRevision;
            return _frameLighting;
        }

        private RouteLighting BuildRouteLighting()
        {
            var lighting = new RouteLighting(RouteAmbient);
            var sources = new List<(Vector2Int sector, int order, ArtFile art, uint aid, int x, int y, Color32 tint, uint flags, int frame)>();
            float now = Time.time;
            foreach (SectorHandle handle in _sectors.Values)
            {
                if (handle.Lights == null) continue;
                foreach (SectorReader.SectorLight light in handle.Lights)
                {
                    int x = handle.Sector.x * SectorTiles + light.TileX, y = handle.Sector.y * SectorTiles + light.TileY;
                    Add(handle.Sector, light.ArtId, 40 * (y - x) + light.OffsetX, 20 * (y + x) + light.OffsetY,
                        new Color32(light.R, light.G, light.B, 255), light.Flags, handle.LightStartTime, 0);
                }
            }
            if (_worldState != null)
            {
                foreach (WorldObject obj in _worldState.LightEmitters)
                {
                    if (!obj || (obj.ObjectFlags & 1) != 0) continue;
                    bool nocturnal = obj.Type == ObjectType.Scenery && (obj.SceneryFlags & 0x404) == 4;
                    uint flags = obj.LightFlags;
                    if (nocturnal)
                    {
                        RouteAmbient(obj.Tile, out _, out _, out bool outdoor);
                        if (outdoor && IsDaytime()) continue;
                        if (obj.Off || (obj.ObjectFlags & 2) != 0) flags &= ~1u;
                    }
                    else if (obj.Off || (obj.ObjectFlags & 2) != 0) continue;
                    AddAt(obj.transform.position, obj.Tile, obj.LightArtId, obj.LightColor, flags, obj.LightStartTime, 0);
                }
            }
            if (_vfx != null)
            {
                foreach (var (source, effect) in _vfx.Lights)
                {
                    if (!source || !source.isActiveAndEnabled) continue;
                    Vector3 pos = source.transform.position;
                    uint aid = ((uint)ArtId.TypeLight << 28) | ((uint)effect.LightArtNumber << 19);
                    AddAt(pos, WorldToTileRender(pos), aid, effect.LightColor, 0x20, now, source.AnimationFrame);
                }
            }

            // sector_list_create and sector_light_list_node_attach both prepend. Order matters when
            // an additive and a subtractive light overlap a channel near saturation.
            sources.Sort((a, b) =>
            {
                int order = b.sector.y.CompareTo(a.sector.y);
                if (order == 0) order = b.sector.x.CompareTo(a.sector.x);
                return order != 0 ? order : b.order.CompareTo(a.order);
            });
            foreach (var source in sources)
                lighting.Add(source.art, source.aid, source.x, source.y, source.tint, source.flags, source.frame);
            return lighting;

            void AddAt(Vector3 pos, Vector2Int tile, uint aid, int color, uint flags, float start, int frame)
            {
                var tint = new Color32((byte)(color >> 16), (byte)(color >> 8), (byte)color, 255);
                Add(WorldState.SectorOf(tile.x, tile.y), aid, Mathf.RoundToInt(pos.x * PixelsPerUnit) + 40,
                    Mathf.RoundToInt(-pos.y * PixelsPerUnit), tint, flags, start, frame);
            }

            void Add(Vector2Int sector, uint aid, int x, int y, Color32 tint, uint flags, float start, int frame)
            {
                if ((flags & 1) != 0) return;
                ArtFile art = RouteLightArt(aid);
                if (art == null) return;
                if ((flags & 0x20) == 0 && art.FramesPerRotation > 1 && art.Fps > 0)
                    frame = Mathf.FloorToInt(Mathf.Max(0f, now - start) * 1000f / Mathf.Max(1, 1000 / art.Fps));
                sources.Add((sector, sources.Count, art, aid, x, y, tint, flags, frame));
            }
        }
    }
}
