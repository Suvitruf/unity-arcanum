using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private readonly Dictionary<string, WorldActorRecord> _worldActors = new Dictionary<string, WorldActorRecord>();

        private static bool IsTemporaryEncounter(WorldObject body)
            => body.Type == Formats.Objects.ObjectType.Npc && (body.CritterFlags & WorldObject.OcfEncounter) != 0;

        // ai_timeevent_process (ai.c:2914). The sector must actually have left the cache.
        // A live follower that can catch up gets its normal movement tick first.
        internal bool ShouldExpireEncounter(WorldObject body, Vector2Int playerTile)
        {
            if (!IsTemporaryEncounter(body) || Combat.TurnBasedActive || body.EncounterDestroyVetoed) return false;
            Vector2Int tile = LiveTileOf(body);
            if (_worldState.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y))) return false;
            if (body.IsDead) return true;
            return CombatGeometry.TileDistance(playerTile, tile) > 30 && !CatchUpLeader(body);
        }

        private WorldObject CatchUpLeader(WorldObject body)
        {
            if (!body.IsFollower || !body.FollowerMovement || !body.FollowerMovement.enabled
                || (body.NpcFlags & WorldObject.OnfAiWaitHere) != 0 || !CombatStats.CanAct(body.Critter)) return null;
            WorldObject leader = CombatPcLeader(body);
            return leader && CombatGeometry.TileDistance(LiveTileOf(leader), LiveTileOf(body)) > 30 ? leader : null;
        }

        // A same-map teleport rebuilds our streaming window, but does not cancel the original
        // map's AI events. Keep only the identities of bodies that were actually ticking.
        private HashSet<string> ActiveEncounterIds()
        {
            HashSet<string> ids = null;
            foreach (WorldObject body in _worldState.Objects)
                if (body && IsTemporaryEncounter(body) && !TravelsWithParty(body)
                    && !string.IsNullOrEmpty(body.Oid) && _worldActors.ContainsKey(body.Oid))
                    (ids ??= new HashSet<string>()).Add(body.Oid);
            return ids;
        }

        private WorldObject SpawnWorldActor(int proto, Vector2Int tile, bool encounter = false,
            Vector2Int? createdAt = null, EncounterDeparture departure = null)
        {
            WorldObject body = SpawnSummon(proto, tile, stock: false);
            if (!body) return null;
            body.Oid = "NPC_" + System.Guid.NewGuid().ToString("N");
            // obj_create_inst runs before wmap_rnd moves a creature off blocked terrain.
            Vector2Int home = createdAt ?? tile;
            body.StandpointDay = body.StandpointNight = PackGlobalLoc(home);
            body.NpcFlags |= WorldObject.OnfWaypointsDay;
            body.StandpointSnapDone = true;
            _worldState.RegisterByOid(body);
            InitializeScriptAttachments(body, null, _protos.Get(proto));
            if (encounter) body.CritterFlags |= WorldObject.OcfEncounter;
            // object.c:4286 schedules an ordinary AI event. FIRST_HEARTBEAT belongs to sector activation.
            body.FirstHeartbeatDone = true;
            Vector2Int player = departure == null ? PlayerTile : GlobalToRenderTile(departure.Player);
            body.NextHeartbeat = body.NextKosTick = body.NextStandpointTick =
                Time.time + AiTickSeconds(CombatGeometry.TileDistance(player, home));
            ConsiderRestock(body);
            _sim?.Register(body.EnsureCritter());
            TrackWorldActor(body);
            AttachWorldObject(body, tile);
            if (body.Off) body.gameObject.SetActive(false);
            return body;
        }

        /// <summary>Makes a creature of a prototype on a free tile within <paramref name="distance"/>
        /// tiles of the player (the developer console's <c>/spawn</c>); null when the prototype is not a
        /// creature's or no tile is free.</summary>
        public WorldObject SpawnCreatureNearPlayer(int proto, int distance = 4)
        {
            if (!_playerCtrl || _protos == null) return null;
            var data = _protos.Get(proto);
            if (data == null || data.Type != Formats.Objects.ObjectType.Npc) return null;
            Vector2Int tile = FindDisplacementTile(_playerCtrl.Tile, distance);
            return tile == _playerCtrl.Tile ? null : SpawnWorldActor(proto, tile);
        }

        private void AttachWorldObject(WorldObject body, Vector2Int tile)
        {
            Vector2Int sector = WorldState.SectorOf(tile.x, tile.y);
            if (_worldState != null && _worldState.IsSectorLoaded(sector)
                && _sectors.TryGetValue(sector, out SectorHandle handle) && handle.Root)
                AttachSpellPinToSector(body, handle, tile);
            else _pinnedSpellObjects.Add(body);
        }

        private void TrackWorldActor(WorldObject body)
        {
            if (string.IsNullOrEmpty(body.Oid)) body.Oid = "NPC_" + System.Guid.NewGuid().ToString("N");
            _worldState?.RegisterByOid(body);
            _worldActors[body.Oid] = CaptureWorldActor(body);
        }

        private WorldActorRecord CaptureWorldActor(WorldObject body)
        {
            Vector2Int tile = GlobalTileOf(body);
            Critter actor = body.EnsureCritter();
            return new WorldActorRecord
            {
                Oid = body.Oid,
                Actor = CaptureActor(body, actor),
                Map = _mapFolder,
                X = tile.x,
                Y = tile.y,
                Met = actor is NpcCharacter npc && npc.Met,
                Dead = body.IsDead,
                Off = body.Off,
                WaitUntilMs = body.WaitUntilMs,
                DecayAtMs = body.DecayAtMs,
                RestockAtMs = body.RestockAtMs,
                InventorySource = body.InventorySource,
                NpcWait = body.NpcWait,
                StandpointDay = body.StandpointDay,
                StandpointNight = body.StandpointNight,
                TeleportMap = body.TeleportMap,
                Faction = body.Faction,
                Origin = body.Origin,
                SocialClass = body.SocialClass,
                AiPacket = body.AiPacket,
                FleeingFromOid = body.FleeingFromOid,
                SubstituteInventoryOid = body.SubstituteInventoryOid,
                HpAdjustment = body.HpAdjustment,
                FatigueAdjustment = body.FatigueAdjustment,
                Resistances = (int[])body.Resistances?.Clone(),
            };
        }

        private (WorldObject Actor, int Map, Vector2Int Destination, bool KeepUnconscious) _pendingNpcTeleport;

        // teleport_do keeps the last request until the next tick. A queued PC transition takes priority.
        // A script can still assign standpoints and attachments to its subject after SAT_TELEPORT.
        public void Teleport(object obj, int mapId, int x, int y)
        {
            if (obj is WorldObject body) QueueTeleport(body, mapId, x, y, false);
        }

        // TELEPORT_SKIP_FOLLOWERS (0x100) skips the forced wait, not the recursive move.
        private void QueueTeleport(WorldObject body, int mapId, int x, int y, bool keepUnconscious)
        {
            if (!body || _transitioning || _pendingJump.HasValue) return;
            if (mapId == -1) mapId = CurrentMapId;
            if (body == _playerObject) QueuePlayerTeleport(mapId, x, y, keepUnconscious);
            else if (body.Type == Formats.Objects.ObjectType.Npc)
                _pendingNpcTeleport = (body, mapId, new Vector2Int(x, y), keepUnconscious);
        }

        // teleport.c sub_4D3D60. A relocated NPC loses its old goal even on the same map.
        private void ResetTravellingNpc(WorldObject body)
        {
            if (!body || body.Type != Formats.Objects.ObjectType.Npc) return;
            if (body.TeleportMap == 0) body.TeleportMap = CurrentMapId;
            var brain = body.ActiveCombatant;
            if (brain)
            {
                brain.StopFighting();
                if (!body || (body.ObjectFlags & 1u) != 0) return;
                brain.enabled = false;
                Destroy(brain);
                Combat.Leave(body.Critter);
            }
            body.CombatMemory = null;
            body.FleeingFromOid = null;
            body.SubstituteInventoryOid = null;
            body.CritterFlags &= ~(WorldObject.OcfFleeing | WorldObject.OcfSurrendered);
            body.CritterFlags2 &= ~WorldObject.Ocf2TargetLock;
        }

        private void CompleteNpcTeleport()
        {
            var (actor, mapId, destination, keepUnconscious) = _pendingNpcTeleport;
            _pendingNpcTeleport = default;
            if (!MapTileExists(mapId, destination)) return;
            var tile = destination - _worldDeltas.RenderOrigin;
            bool local = mapId == CurrentMapId && _worldState.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y));
            var seen = new HashSet<WorldObject>();
            MoveGroup(actor);

            void MoveGroup(WorldObject body)
            {
                if (!body || !seen.Add(body)) return;
                foreach (WorldObject child in new List<WorldObject>(DirectFollowersOf(body)))
                {
                    if (!child || (child.NpcFlags & WorldObject.OnfAiWaitHere) != 0) continue;
                    // teleport.c:196 checks only the initiator's direct followers before moving the tree.
                    if (!keepUnconscious && body == actor && child.EnsureCritter() is NpcCharacter npc && CombatStats.IsUnconscious(npc)) WaitFollower(npc);
                    else MoveGroup(child);
                }

                ResetTravellingNpc(body);
                if (!body || (body.ObjectFlags & 1u) != 0) return;
                if (local)
                {
                    WarpSpellTarget(body, tile);
                    if (!body.IsFollower)
                    {
                        DetachFromSector(body);
                        TrackWorldActor(body);
                        AttachWorldObject(body, tile);
                    }
                    return;
                }

                if (mapId != CurrentMapId) body.FirstHeartbeatDone = false;
                if (body.Critter != null)
                {
                    Combat?.Leave(body.Critter);
                    _party?.Remove(body.Critter);
                }
                MoveActorToMap(body, mapId, destination);
            }
        }

        private void MoveScheduledActor(WorldObject body, Vector2Int destination)
        {
            if (!MapTileExists(body.TeleportMap, destination)) return;
            MoveActorToMap(body, body.TeleportMap, destination);
        }

        // The actor record suppresses the source. Relocation fires no destruction or pickup scripts.
        private void MoveActorToMap(WorldObject body, int mapId, Vector2Int destination)
        {
            string folder = ("maps/" + _mapList.GetName(mapId)).ToLowerInvariant();
            if (string.IsNullOrEmpty(body.Oid)) body.Oid = "NPC_" + System.Guid.NewGuid().ToString("N");
            body.CombatMemory = null;
            body.FleeingFromOid = null;
            body.CritterFlags &= ~WorldObject.OcfFleeing;
            body.SubstituteInventoryOid = null;
            WorldActorRecord record = CaptureWorldActor(body);
            record.Map = folder;
            record.X = destination.x;
            record.Y = destination.y;
            _worldActors[body.Oid] = record;

            var moved = new HashSet<WorldObject> { body };
            RemoveFromSource(body);
            _sim?.Unregister(body.Critter);
            body.gameObject.SetActive(false);
            Destroy(body.gameObject);

            void RemoveFromSource(WorldObject holder)
            {
                foreach (SectorHandle handle in _sectors.Values) handle.Objects.Remove(holder);
                _loadingHandle?.Objects.Remove(holder);
                _pinnedSpellObjects.Remove(holder);
                _worldState.Deregister(holder);
                _worldDeltas.Release(holder);
                if (holder.Inventory == null) return;
                foreach (WorldObject item in holder.Inventory)
                {
                    if (!item || !moved.Add(item)) continue;
                    item.ParentOid = holder.Oid;
                    item.transform.SetParent(holder.transform, false);
                    _worldItems.Capture(item, folder, holder.Oid, destination, carried: false);
                    RemoveFromSource(item);
                }
            }
        }

        private void RestoreSectorActors(SectorHandle handle, HashSet<string> pendingEncounters = null)
        {
            foreach (WorldActorRecord record in _worldActors.Values)
            {
                if (record.Map != _mapFolder || record.Removed || record.Actor == null) continue;
                Vector2Int tile = new Vector2Int(record.X, record.Y) - _worldDeltas.RenderOrigin;
                if (pendingEncounters != null ? !pendingEncounters.Contains(record.Oid) : WorldState.SectorOf(tile.x, tile.y) != handle.Sector) continue;
                if (_worldState.ByOid(record.Oid)) continue;
                FollowerRecord saved = record.Actor;
                WorldObject body = SpawnSummon(saved.Proto, tile, stock: false);
                if (!body) continue;
                body.Oid = record.Oid;
                _worldState.RegisterByOid(body);
                body.NameIndex = saved.NameIndex;
                body.DisplayName = saved.DisplayName;
                body.Portrait = saved.Portrait;
                body.Off = record.Off;
                body.IsDead = record.Dead;
                body.RefreshSortBand();
                body.WaitUntilMs = record.WaitUntilMs;
                body.DecayAtMs = record.DecayAtMs;
                body.RestockAtMs = record.RestockAtMs;
                body.InventorySource = record.InventorySource;
                body.NpcWait = record.NpcWait;
                body.StandpointDay = record.StandpointDay;
                body.StandpointNight = record.StandpointNight;
                body.TeleportMap = record.TeleportMap;
                body.StandpointSnapDone = record.TeleportMap == 0 || record.TeleportMap == CurrentMapId;
                body.Faction = record.Faction;
                body.Origin = record.Origin;
                body.SocialClass = record.SocialClass;
                body.AiPacket = record.AiPacket;
                body.FleeingFromOid = record.FleeingFromOid;
                body.SubstituteInventoryOid = record.SubstituteInventoryOid;
                body.HpAdjustment = record.HpAdjustment;
                body.FatigueAdjustment = record.FatigueAdjustment;
                body.Resistances = (int[])record.Resistances?.Clone();
                var npc = (NpcCharacter)RestoreActor(body, saved);
                npc.Met = record.Met;
                npc.Gold = saved.Gold;
                npc.Stats.HpDamage = body.HpDamage = saved.HpDamage;
                npc.Stats.FatigueDamage = saved.FatigueDamage ?? 0;
                if (handle != null) AttachSpellPinToSector(body, handle, tile);
                else
                {
                    body.FirstHeartbeatDone = true;
                    _pinnedSpellObjects.Add(body);
                }
                TrackDecay(body);
                TrackRestock(body);
                if (!body.IsDead) _sim?.Register(npc);
                else
                {
                    var animator = body.GetComponent<SpriteFrameAnimator>() ?? body.gameObject.AddComponent<SpriteFrameAnimator>();
                    CombatAnim.SetCorpse(animator, this, body.ArtId, CritterArtResolver.RotationOf(body.ArtId));
                }
                if (body.Off) body.gameObject.SetActive(false);
            }
        }

        private static FollowerRecord CaptureActor(WorldObject body, Critter m)
        {
            var rec = new FollowerRecord
            {
                Oid = body.Oid,
                Proto = body.PrototypeNumber,
                NameIndex = body.NameIndex,
                DisplayName = body.DisplayName,
                ArtId = body.ArtId,
                Portrait = body.Portrait,
                DialogNum = body.DialogNum,
                HpDamage = m.Stats.HpDamage,
                FatigueDamage = m.Stats.FatigueDamage,
                Reaction = m is NpcCharacter npc ? npc.Reaction : body.ReactionBase,
                Gold = m.Gold,
                MagickPointsBase = m.MagickPointsBaseOverride,
                TechPointsBase = m.TechPointsBaseOverride,
                ObjectFlags = body.ObjectFlags,
                SpellFlags = body.SpellFlags,
                CritterFlags = body.CritterFlags,
                OriginalShapeArt = body.OriginalShapeArt,
                CritterFlags2 = body.CritterFlags2,
                NpcFlags = body.NpcFlags,
                StandpointDay = body.StandpointDay,
                StandpointNight = body.StandpointNight,
                TeleportMap = body.TeleportMap,
                Waypoints = (long[])body.Waypoints?.Clone(),
                WaypointCurrent = body.WaypointCurrent,
                NaturalDamage = (int[])body.NaturalDamage?.Clone(),
                PortalFlags = body.PortalFlags,
                ContainerFlags = body.ContainerFlags,
                SceneryFlags = body.SceneryFlags,
                ActiveEffects = SpellSaveMapper.CaptureEffects(m),
                Status = SpellSaveMapper.CaptureStatus(m),
                PoisonLevel = m.Stats.PoisonLevel,
                PoisonDamageSeconds = m.Stats.PoisonDamageSeconds,
                PoisonRecoverySeconds = m.Stats.PoisonRecoverySeconds,
                ExperienceWorth = body.ExperienceWorth,
                ExperiencePool = body.ExperiencePool,
                AutoLevelScheme = body.AutoLevelScheme,
                // Always: a follower rebuilt on another map starts from his prototype, not his mob.
                Growth = CritterGrowthRecord.Capture(body, always: true),
            };
            CaptureFollowerScripts(body, rec);
            return rec;
        }

        private Critter RestoreActor(WorldObject body, FollowerRecord record)
        {
            RestoreFollowerScripts(body, record);
            body.StandpointDay = record.StandpointDay ?? body.StandpointDay;
            body.StandpointNight = record.StandpointNight ?? body.StandpointNight;
            body.TeleportMap = record.TeleportMap ?? body.TeleportMap;
            body.WaypointCurrent = record.WaypointCurrent ?? body.WaypointCurrent;
            if (record.Waypoints != null) body.Waypoints = (long[])record.Waypoints.Clone();
            if (record.ExperienceWorth.HasValue) body.ExperienceWorth = record.ExperienceWorth.Value;
            if (record.ExperiencePool.HasValue) body.ExperiencePool = record.ExperiencePool.Value;
            if (record.ObjectFlags.HasValue) WriteSpellObjectFlags(body, "obj_f_flags", record.ObjectFlags.Value);
            if (record.SpellFlags.HasValue) body.SpellFlags = record.SpellFlags.Value;
            if (record.CritterFlags.HasValue) body.CritterFlags = record.CritterFlags.Value;
            body.OriginalShapeArt = record.OriginalShapeArt;
            if (record.CritterFlags2.HasValue) body.CritterFlags2 = record.CritterFlags2.Value;
            if (record.NpcFlags.HasValue) body.NpcFlags = record.NpcFlags.Value;
            if (record.NaturalDamage != null) body.NaturalDamage = (int[])record.NaturalDamage.Clone();
            QueueStoredCombatFocus(body);
            if (record.PortalFlags.HasValue) body.PortalFlags = record.PortalFlags.Value;
            if (record.ContainerFlags.HasValue) body.ContainerFlags = record.ContainerFlags.Value;
            if (record.SceneryFlags.HasValue) body.SceneryFlags = record.SceneryFlags.Value;
            ApplyPermanentSpellState(body);
            if (record.AutoLevelScheme.HasValue) body.AutoLevelScheme = record.AutoLevelScheme.Value;
            record.Growth?.Restore(body);
            Critter restored = body.EnsureCritter();
            restored?.RestoreAptitudePoints(record.MagickPointsBase, record.TechPointsBase);
            body.ReactionBase = record.Reaction;
            if (record.ArtId != 0) SetSpellArt(body, record.ArtId);
            if (restored is NpcCharacter restoredNpc) restoredNpc.Reaction = record.Reaction;
            SpellSaveMapper.RestoreEffects(record.ActiveEffects, restored, FindSpell);
            SpellSaveMapper.RestoreStatus(record.Status, restored);
            if (restored != null && record.PoisonLevel.HasValue)
            {
                restored.Stats.PoisonLevel = record.PoisonLevel.Value;
                restored.Stats.PoisonDamageSeconds = record.PoisonDamageSeconds ?? -1f;
                restored.Stats.PoisonRecoverySeconds = record.PoisonRecoverySeconds ?? -1f;
            }
            return restored;
        }
    }
}
