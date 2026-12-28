using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The things of a sector: those of its own file, and those of the map's .mob files that stand in it.
    public sealed partial class SectorLoader
    {
        private const int OF_NoBlock = 0x400;               // OBJ_F_FLAGS bit: object doesn't block movement
        private const int OF_Off = 0x2;                     // OBJ_F_FLAGS bit: object is switched off (hidden)

        // Projectile/combat-effect scenery (saved into the map mid-flight): tesla bolts, fireballs,
        // bullets, thrown weapons. Matched by their art filenames so they can be filtered out.
        private static readonly string[] ProjectileTokens =
            { "proj-", "projectile", "-trav", "fly_arrow", "fly-arrow", "shakram", "fireball", "dagger-rot", "arrow-", "bolt-" };

        // ── of the sector's file ──────────────────────────────────────────────────────────────────────

        private static bool AdvanceObjects(IEnumerator build)
        {
            using var sample = SectorMarkers.Objects.Auto();
            using var profile = SceneryDiagnostics.Measure("Objects");
            return build.MoveNext();
        }

        private struct ObjectTally
        {
            public int Walls, Scenery, Portals, Critters, Containers, GroundItems, Unresolved;
        }

        // One layer is staged under an inactive parent. Do not publish partial collision,
        // AI, inventory or save state between slices. Preserve source ordinals and draw order.
        private IEnumerator RenderObjects(List<ObjectInstance> objects, long sectorId, int offX, int offY, ObjectLayer layer, bool paced)
        {
            var tally = new ObjectTally();
            Transform parent = layer.Parent;
            long deadline = paced ? SliceDeadline() : long.MaxValue;
            var staged = new List<(WorldObject Body, ObjectInstance Record, string Path, bool Blocking)>(objects.Count);

            for (int ordinal = 0; ordinal < objects.Count; ordinal++)
            {
                if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
                {
                    yield return null;
                    deadline = SliceDeadline();
                }
                int placed = parent.childCount;
                try
                {
                    StageObject(objects[ordinal], Saves.WorldDeltas.SectorObjectKey(sectorId, ordinal), offX, offY, parent, staged, ref tally);
                }
                catch (System.Exception e)
                {
                    LeaveOut(objects[ordinal], e);
                    DestroyChildrenFrom(parent, placed);
                }
            }

            layer.Ready = true;
            if (paced) yield return null;
            using var publish = SectorMarkers.Publish.Auto();
            Map.Counts.Walls += tally.Walls;
            Map.Counts.Scenery += tally.Scenery;
            Map.Counts.Portals += tally.Portals;
            Map.Counts.Critters += tally.Critters;
            Map.Counts.Containers += tally.Containers;
            Map.Counts.GroundItems += tally.GroundItems;
            Map.Counts.Unresolved += tally.Unresolved;
            parent.gameObject.SetActive(true);
            foreach (var entry in staged)
            {
                WorldObject body = entry.Body;
                try
                {
                    if (entry.Blocking) BlockTile(body.Tile);
                    TryAnimateLamp(body, entry.Path);
                    _world.Publish(body, entry.Record);
                }
                catch (System.Exception e)
                {
                    if (entry.Blocking && Map.Arriving.Blocked.Remove(body.Tile)) Map.State.Unblock(body.Tile);
                    LeaveOut(entry.Record, e, body);
                }
            }
        }

        // One thing that cannot be placed does not cost its sector. What the save holds of it stays there.
        private void LeaveOut(ObjectInstance record, System.Exception error, WorldObject body = null)
        {
            string place = record.Location.HasValue ? $"tile {(int)(record.Location.Value & 0xFFFFFFFF)},{(int)(record.Location.Value >> 32)}" : "no tile";
            Debug.LogError($"{record.Type} of prototype {record.PrototypeNumber} ({ObjectInstance.OidKey(record.Oid) ?? "no id"}, {place}) of '{Map.Folder}' is left out: {error}");
            if (!body) return;
            _world.Withdraw(body);
            Map.Arriving?.Objects.Remove(body);
            Object.Destroy(body.gameObject);
        }

        private static void DestroyChildrenFrom(Transform parent, int index)
        {
            for (int i = parent.childCount - 1; i >= index; i--) Object.Destroy(parent.GetChild(i).gameObject);
        }

        private void StageObject(ObjectInstance obj, string sectorKey, int offX, int offY, Transform parent,
            List<(WorldObject Body, ObjectInstance Record, string Path, bool Blocking)> staged, ref ObjectTally tally)
        {
            bool blocking = false;
            if (!obj.Location.HasValue) return;
            if (obj.Type != ObjectType.Scenery && obj.Type != ObjectType.Wall && obj.Type != ObjectType.Portal
                && obj.Type != ObjectType.Npc && obj.Type != ObjectType.Pc && obj.Type != ObjectType.Container
                && obj.Type != ObjectType.Trap && !Interaction.IsItemType(obj.Type))
                return;
            // Native sector lists admit every object type, but reject inventory objects. Their
            // stale location must not create a loose second copy beside the actual holder.
            if (obj.IsInInventory || ((obj.Flags ?? _protos.Get(obj.PrototypeNumber)?.Flags ?? 0) & 0x1000) != 0)
                return;

            uint? artIdOpt = obj.CurrentArtId;
            if (!artIdOpt.HasValue)
            {
                var info = _protos.Get(obj.PrototypeNumber);
                if (info != null) artIdOpt = info.CurrentArtId;
            }
            if (!artIdOpt.HasValue) { tally.Unresolved++; return; }

            uint artId = artIdOpt.Value;
            int artType = ArtId.Type(artId);
            string path = _pictures.Find(artId);
            if (!_pictures.Has(path)) { tally.Unresolved++; return; }

            if (_world.HidesMissiles && artType == ArtId.TypeScenery && IsProjectileArt(path)) return;

            Sprite sprite = _objects.SpriteOf(artId, path);
            if (sprite == null) { tally.Unresolved++; return; }

            int gx = offX + obj.TileX, gy = offY + obj.TileY;
            Vector3 pos = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                + IsoProjection.ScreenOffset(obj.OffsetX, obj.OffsetY, PixelsPerUnit);
            var sr = _objects.Place($"{obj.Type}_{obj.TileX}_{obj.TileY}", parent, sprite, pos);
            int objFlags = obj.Flags ?? _protos.Get(obj.PrototypeNumber)?.Flags ?? 0;
            if (obj.Type == ObjectType.Wall)
            {
                tally.Walls++;
                // Walls block movement (the engine blocks per-edge in object_traversal_is_blocked; we
                // approximate per-tile). Only the OPENING centre pieces of a doorway/archway are passable
                // gaps (d*a/d*b/d6* and the doorless p* arch centres) — a closed door re-blocks its own
                // leaf below. Everything else — jambs, corners, solid wall, window panes — blocks.
                if (!ActorTraversal.IsPortalOpeningPiece((int)((artId >> 14) & 0x3F)))
                    blocking = true;
                // Cardinal directions 1 & 3 (rotation/2) are drawn mirrored (engine flag); the
                // hotspot shift is already baked into the sprite, only the mirror remains.
                int cardinal = (int)((artId >> 11) & 7) / 2;
                sr.flipX = (cardinal == 1 || cardinal == 3);
            }
            else if (obj.Type == ObjectType.Portal)
            {
                tally.Portals++;
                // Hotspot shift + cardinal-1/3 mirror are baked into the sprite
                // (engine tig_art_frame_data) — no SpriteRenderer.flipX here.
                if (_world.LogsPortals)
                    Debug.Log($"[Portal] '{_objects.NameOf(obj)}' tile=({gx},{gy}) " +
                              $"{(Interaction.IsWindow(artId) ? "WINDOW" : "door")} num={(int)((artId >> 19) & 0x1FF)} " +
                              $"rot={(int)((artId >> 11) & 7)} frame={(int)((artId >> 14) & 0x1F)} frames={_objects.FrameCount(path)} " +
                              $"aid=0x{artId:X8} off=({obj.OffsetX},{obj.OffsetY}) path={path}");
            }
            else if (obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc) tally.Critters++;
            else if (obj.Type == ObjectType.Container) tally.Containers++;
            else if (Interaction.IsItemType(obj.Type)) tally.GroundItems++;
            else if (obj.Type == ObjectType.Scenery)
            {
                tally.Scenery++;
                int sceneryFlags = obj.SceneryFlags ?? _protos.Get(obj.PrototypeNumber)?.SceneryFlags ?? 0;
                _objects.Animate(sr, path, gx, gy, (uint)sceneryFlags);
                if ((objFlags & OF_Off) != 0) sr.gameObject.SetActive(false);
            }

            // Scenery & containers block their tile unless flagged passable (OF_NO_BLOCK) or disabled
            // (OF_OFF) — engine path.c blocks SCENERY/CONTAINER objects at the destination tile, so
            // fireplaces, bookshelves, chests, etc. stop the player; rugs/debris carry OF_NO_BLOCK.
            // (Walls/portals handled above; critters move, so we don't bake them into the static grid.)
            if (obj.Type == ObjectType.Scenery || obj.Type == ObjectType.Container)
            {
                if ((objFlags & (OF_NoBlock | OF_Off)) == 0)
                    blocking = true;
            }

            var body = _objects.Placed(sr, obj, gx, gy, artId, sectorKey);
            sr.sharedMaterial = _materials.Of(body);
            staged.Add((body, obj, path, blocking));
        }

        private static bool IsProjectileArt(string path)
        {
            foreach (string t in ProjectileTokens)
                if (path.Contains(t)) return true;
            return false;
        }

        // A thing that gives light plays its frames (a flame). Scenery already passed through the animation
        // check at placement, including nocturnal lamps.
        private void TryAnimateLamp(WorldObject body, string artPath)
        {
            if (body.LightArtId == 0) return;
            Map.Counts.Lights++;
            if (body.Type != ObjectType.Scenery && body.Type != ObjectType.Container) _objects.Animate(body.View, artPath, body.Tile.x, body.Tile.y, 0);
        }

        // ── of the map's files ────────────────────────────────────────────────────────────────────────

        // Mobile objects (NPCs, monsters, dynamic items) live in per-map ".mob" files — one object
        // record each, in the same format as the sector object list — NOT in the .sec. Their
        // OBJ_F_LOCATION is an absolute map tile; convert it relative to the centre sector's origin.
        // Pre-parse every .mob once and group the parsed objects by render-sector: located objects by
        // their own sector, inventory items by their holder's sector. Spread over frames (parse is heavy).
        // <paramref name="opensMap"/>: the map is loaded, not only built anew around another place of it.
        internal IEnumerator IndexMobiles(bool opensMap)
        {
            if (opensMap) _world.PatchSavedChanges();
            var all = new List<ObjectInstance>();
            var oidToSector = new Dictionary<string, Vector2Int>();
            int n = 0;
            // By their names, as tig_file_list_create (0x530FD0) gives them: the order in which creatures share a tile.
            foreach (string mobPath in _vfs.EnumerateFiles(Map.Folder + "/").OrderBy(path => path, System.StringComparer.Ordinal))
            {
                if (!mobPath.EndsWith(".mob")) continue;
                ObjectInstance obj;
                try
                {
                    byte[] bytes = _vfs.ReadAllBytes(mobPath);
                    int off = 0;
                    obj = ObjectInstanceReader.Read(bytes, ref off);
                    _world.Correct(mobPath, bytes, obj);
                }
                catch (System.Exception e)
                {
                    ArcanumSectorDemo.ReportUnreadable(mobPath, e);
                    continue;
                }

                try { _world.Patch(obj); }
                catch (System.Exception e) { Debug.LogException(e); } // as the map has it
                all.Add(obj);
                if (obj.Location.HasValue)
                {
                    long loc = obj.Location.Value;
                    var sec = new Vector2Int((int)(loc & 0xFFFFFFFF) / SectorTiles - Map.Centre.x,
                                             (int)((loc >> 32) & 0xFFFFFFFF) / SectorTiles - Map.Centre.y);
                    IndexAdd(sec, obj);
                    string oid = ObjectInstance.OidKey(obj.Oid);
                    if (oid != null) oidToSector[oid] = sec;
                }
                if (++n % 400 == 0) yield return null;
            }
            // obj_find_node_attach (0x4E3D30): each file read goes before the ones read so far, so a sector gets its
            // things from the last name to the first. Of two that lie on one tile the later one is on top.
            foreach (List<ObjectInstance> located in Map.Mobiles.Values) located.Reverse();
            foreach (ObjectInstance obj in all) // inventory items → their holder's sector
            {
                if (!obj.IsInInventory) continue;
                string parent = ObjectInstance.OidKey(obj.ParentOid);
                if (parent != null && oidToSector.TryGetValue(parent, out var sec)) IndexAdd(sec, obj);
            }
            _world.PlaceEvents(oidToSector);
            Debug.Log($"Mobile index: {all.Count} objects across {Map.Mobiles.Count} sectors");
        }

        private void IndexAdd(Vector2Int sec, ObjectInstance obj)
        {
            if (!Map.Mobiles.TryGetValue(sec, out var list)) { list = new List<ObjectInstance>(); Map.Mobiles[sec] = list; }
            list.Add(obj);
        }

        private static bool AdvanceMobiles(IEnumerator build)
        {
            using var sample = SectorMarkers.Mobiles.Auto();
            return build.MoveNext();
        }

        // Renders one render-sector's mobiles (NPCs/monsters, containers, ground items) under the parent, then wires its
        // inventory items to their holders (all in the same sector group).
        private IEnumerator RenderSectorMobiles(Transform parent, int dx, int dy)
        {
            if (!Map.Mobiles.TryGetValue(new Vector2Int(dx, dy), out var list)) yield break;
            bool paced = IsPaced;
            long deadline = paced ? SliceDeadline() : long.MaxValue;
            parent.gameObject.SetActive(false);
            var staged = new List<(WorldObject Body, ObjectInstance Record, string Path)>(list.Count);
            var pendingItems = new List<WorldObject>();

            foreach (ObjectInstance obj in list)
            {
                if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline)
                {
                    yield return null;
                    deadline = SliceDeadline();
                }
                int placed = parent.childCount;
                try
                {
                    StageMobile(obj, parent, staged);
                }
                catch (System.Exception e)
                {
                    LeaveOut(obj, e);
                    DestroyChildrenFrom(parent, placed);
                }
            }
            if (paced && System.Diagnostics.Stopwatch.GetTimestamp() >= deadline) yield return null;
            parent.gameObject.SetActive(true);
            foreach (var entry in staged)
            {
                try
                {
                    PublishMobile(entry.Body, entry.Record, entry.Path, pendingItems);
                }
                catch (System.Exception e)
                {
                    LeaveOut(entry.Record, e, entry.Body);
                }
            }

            foreach (WorldObject item in pendingItems)
            {
                WorldObject holder = Map.State.ByOid(item.ParentOid);
                List<WorldObject> inv = holder?.EnsureInventory();
                // Dedup by OID: an inventory item can be indexed under both its (stale) own location and its
                // holder's sector, so it may be created twice for one sector. Add once; destroy the extra.
                if (inv != null && (item.Oid == null || !inv.Exists(i => i.Oid == item.Oid)))
                {
                    inv.Add(item);
                    item.transform.SetParent(holder.transform, false);
                }
                else
                {
                    // holder == null is a real drop (item lost); the inv.Exists case is the expected dedup of the
                    // double-indexed copy — only worth flagging the former.
                    if (_world.LogsHeartbeats && holder == null)
                        Debug.Log($"[Loot] '{item?.DisplayName}' dropped → holder not loaded (parent {item?.ParentOid})");
                    if (item) { Map.State.Deregister(item); Object.Destroy(item.gameObject); }
                }
            }
            // Now that this sector's authored inventory is grouped under its holders, swap each just-recruited
            // follower's authored gear for his saved overlay (must run AFTER grouping, or the group pass re-adds
            // the authored items over the restored ones).
            _world.RestoreFollowers();
        }

        private void StageMobile(ObjectInstance obj, Transform parent, List<(WorldObject Body, ObjectInstance Record, string Path)> staged)
        {
            uint? artIdOpt = obj.CurrentArtId ?? _protos.Get(obj.PrototypeNumber)?.CurrentArtId;
            if (obj.IsInInventory)
            {
                if (Interaction.IsItemType(obj.Type))
                {
                    if (!_world.MayBePacked(obj)) return;
                    WorldObject it = _objects.Packed(parent, obj, artIdOpt ?? 0);
                    Saves.WorldItemStore.NotePlacement(it, Map.Folder, default);
                    staged.Add((it, obj, null));
                }
                return;
            }
            if (!obj.Location.HasValue || !artIdOpt.HasValue) return;
            long loc = obj.Location.Value;
            int absX = (int)(loc & 0xFFFFFFFF), absY = (int)((loc >> 32) & 0xFFFFFFFF);
            uint artId = artIdOpt.Value;
            int gx = absX - Map.Centre.x * SectorTiles, gy = absY - Map.Centre.y * SectorTiles;
            Vector3 posv = IsoProjection.TileToWorld(gx, gy, PixelsPerUnit)
                + IsoProjection.ScreenOffset(obj.OffsetX, obj.OffsetY, PixelsPerUnit);

            int npcArtType = ArtId.Type(artId);
            if (npcArtType == ArtId.TypeCritter || npcArtType == ArtId.TypeMonster || npcArtType == ArtId.TypeUniqueNpc)
            {
                SpriteRenderer sr = _objects.PlaceCreature($"NPC_{absX}_{absY}", parent, artId, posv);
                if (!sr) return;
                WorldObject creature = _objects.Placed(sr, obj, gx, gy, artId, null);
                sr.sharedMaterial = _materials.Of(creature);
                staged.Add((creature, obj, null));
                Map.Counts.Critters++;
            }
            else
            {
                string path = _pictures.Find(artId);
                if (!_pictures.Has(path)) { Map.Counts.Unresolved++; return; }
                Sprite sprite = _objects.SpriteOf(artId, path);
                if (sprite == null) { Map.Counts.Unresolved++; return; }
                var sr = _objects.Place($"{obj.Type}_{absX}_{absY}", parent, sprite, posv);
                WorldObject body = _objects.Placed(sr, obj, gx, gy, artId, null);
                sr.sharedMaterial = _materials.Of(body);
                if (Interaction.IsItemType(obj.Type)) Saves.WorldItemStore.NotePlacement(body, Map.Folder, new Vector2Int(absX, absY));
                staged.Add((body, obj, path));
                if (obj.Type == ObjectType.Container) Map.Counts.Containers++;
                else if (Interaction.IsItemType(obj.Type)) Map.Counts.GroundItems++;
            }
        }

        private void PublishMobile(WorldObject body, ObjectInstance obj, string path, List<WorldObject> pendingItems)
        {
            if (obj.IsInInventory)
            {
                if (_world.PublishPacked(body)) pendingItems.Add(body);
                return;
            }

            Vector2Int tile = body.Tile;
            _world.Publish(body, obj);
            if (path == null) return;
            if (obj.Type == ObjectType.Scenery)
                _objects.Animate(body.View, path, tile.x, tile.y, body.SceneryFlags);
            TryAnimateLamp(body, path);
        }
    }
}
