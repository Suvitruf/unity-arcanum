using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Tiles;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private int _lastWillpowerAdjustment;

        // stat_level_get (0x4B0490). Backgrounds affect the value before the effects and caps.
        private int EnvironmentStatAdjustment(WorldObject body, int stat)
        {
            if (stat == 16)
            {
                Vector2Int tile = LiveTile(body);
                return _map.Sectors.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out SectorHandle sector)
                    ? sector.AptitudeAdjustment : 0;
            }
            if (body != _playerObject) return 0;
            int background = _hero.BackgroundNumber;
            if (stat == 22)
            {
                if (background == 62 || background == 63) return (!_timeOfDay || _timeOfDay.IsDay) == (background == 62) ? 4 : -4;
                if (background != 64 && background != 65) return 0;
            }
            else if (background < 66 || background > 68 || (stat != 0 && stat != 1 && stat != 4 && stat != 6)) return 0;
            if (background == 68)
                return (SkillLuminance?.Invoke(body) ?? ObjectSkillLuminance(body)) < 128 ? stat == 0 ? 2 : -2 : 0;

            Vector2Int position = LiveTile(body);
            if (!_map.Ground.TryGetValue(WorldState.SectorOf(position.x, position.y), out uint[] tiles)) return 0;
            Vector2Int local = WorldState.OffsetInSector(position.x, position.y);
            uint aid = tiles[local.y * WorldState.SectorSize + local.x];
            int type = TileArtId.TileType(aid);
            if (background == 64) return type == 0 ? -4 : 4;
            if (background == 66 && type == 0) return stat == 4 ? 2 : 0;
            if (background == 65 || background == 67)
            {
                if (_tables.TileNames == null) return 0;
                TileFlags flags = _tables.TileNames.FlagsOf(TileArtId.Num1(aid), type, TileArtId.Flippable1(aid));
                if (background == 65) return (flags & TileFlags.Natural) != 0 ? 4 : -4;
                if ((flags & TileFlags.Sinkable) == 0) return 0;
            }
            return stat == 0 ? 2 : -2;
        }

        private readonly List<ActiveSpellRecord> _pendingSpellRuns = new List<ActiveSpellRecord>();

        private readonly List<WorldObject> _permanentSpellObjects = new List<WorldObject>();
        private readonly List<SpellObjectRecord> _unloadedSpellObjects = new List<SpellObjectRecord>();

        // What was made at run time is in no sector's list. When its sector has gone it becomes a record, as it does
        // when the map is left, and it stands again when the sector does. A creature stays as it is: its generator
        // allows only so many of them, and the record does not hold all there is to one, such as its home.
        private void PutAwayMadeObjects()
        {
            for (int i = _permanentSpellObjects.Count - 1; i >= 0; i--)
            {
                WorldObject obj = _permanentSpellObjects[i];
                if (!obj)
                {
                    _permanentSpellObjects.RemoveAt(i);
                    continue;
                }

                if (Interaction.IsCreature(obj) || _map.Sectors.ContainsKey(WorldState.SectorOf(obj.Tile.x, obj.Tile.y))) continue;
                if (IsActiveSpellObject(obj) || KeepForEvent(obj) || TravelsWithParty(obj)) continue;
                PutAway(i);
            }
        }

        private void PutAway(int index)
        {
            WorldObject obj = _permanentSpellObjects[index];
            try { FlushWithInventory(obj); }
            catch (Exception e) { _faults.Report("What is left behind could not be written down", e, this); } // its things keep the records they had
            DeregisterInventoryItems(obj);
            _unloadedSpellObjects.Add(SpellSaveMapper.CaptureObject(obj, _map.Folder,
                _worldDeltas.RenderOrigin, PixelsPerUnit, SpellObjectIdentity));
            _map.State.Deregister(obj);
            if (obj.Blocks) RefreshSpellObjectBlocking(obj.Tile, null);
            _sim?.Unregister(obj.Critter);
            Destroy(obj.gameObject);
            _permanentSpellObjects.RemoveAt(index);
        }

        // A thing waits for its sector. What is with somebody comes at once, and so does a creature, which may have
        // walked out of the sector it was made in.
        private bool WaitsForSector(SpellObjectRecord saved)
        {
            if (saved.Follower || !string.IsNullOrEmpty(saved.ParentOid) || (ObjectType)saved.Type is ObjectType.Npc or ObjectType.Pc) return false;
            Vector2Int tile = new Vector2Int(saved.GlobalX, saved.GlobalY) - _worldDeltas.RenderOrigin;
            return !_map.State.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y));
        }

        // An event of the engine comes at its hour wherever its object lies (0x45B370): a pool of blood nobody came back
        // to has gone. A body has things to leave behind and waits for its sector.
        private static bool HasDecayed(SpellObjectRecord saved, long gameMs)
            => (ObjectType)saved.Type == ObjectType.Scenery && saved.DecayAtMs > 0 && saved.DecayAtMs <= gameMs;

        /// <summary>Puts the things made at run time back where they stood, as far as their sectors are there.</summary>
        /// <returns>True if there was one.</returns>
        private bool RestoreMadeObjects()
        {
            long now = _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;
            bool restoredAny = false;
            for (int i = _unloadedSpellObjects.Count - 1; i >= 0; i--)
            {
                SpellObjectRecord saved = _unloadedSpellObjects[i];
                if (_worldItems.IsRemoved(saved.Oid) || HasDecayed(saved, now))
                {
                    _unloadedSpellObjects.RemoveAt(i);
                    continue;
                }

                if (saved.Map != _map.Folder || WaitsForSector(saved)) continue;
                if (!FindSpellObject(saved.Oid)) TryRestoreSpellObject(saved);
                WorldObject restored = FindSpellObject(saved.Oid);
                if (!restored) continue;
                if (!Interaction.IsItemType(restored.Type) && !_permanentSpellObjects.Contains(restored)) _permanentSpellObjects.Add(restored);
                if (restored.IsFollower && restored.EnsureCritter() is NpcCharacter follower) RecruitFollower(follower, restoring: true);
                _unloadedSpellObjects.RemoveAt(i);
                restoredAny = true;
            }

            return restoredAny;
        }

        private void RetainSpellObjects(MaintainedSpell run)
        {
            foreach (WorldObject obj in run.SummonedObjects)
            {
                if (!obj) continue;
                if (Interaction.IsItemType(obj.Type)) CaptureItemLocation(obj, FindSpellObject(obj.ParentOid));
                // Destroy is deferred to frame end, but deregistration already happened.
                else if (obj.IndexedWorld != null && !_permanentSpellObjects.Contains(obj)) _permanentSpellObjects.Add(obj);
            }
        }

        private readonly HashSet<WorldObject> _pinnedSpellObjects = new HashSet<WorldObject>();

        private bool IsActiveSpellObject(WorldObject obj)
        {
            if (!obj || Casting.Maintenance == null) return false;
            foreach (MaintainedSpell run in Casting.Maintenance.Active)
                if (run.Includes(obj) || run.Caster?.Body == obj || run.SourceObject == obj) return true;
            return false;
        }

        private void RebindPinnedSpellObject(WorldObject obj, SectorHandle handle, Vector2Int authoredTile)
        {
            if (!obj || handle == null || !handle.Root) return;
            // RenderObjects already inserted authored blockers before discovering the retained OID.
            // Recompute from live objects so removed passwalls/off objects cannot regain that blocker.
            RefreshSpellObjectBlocking(authoredTile, handle);
            WorldObject parent = FindSpellObject(obj.ParentOid);
            if (TravelsWithParty(obj) || obj.IsFollower || _permanentSpellObjects.Contains(obj) || _controllers.FighterOf(obj) || obj.IsInCombat
                || (parent && parent.Inventory != null && parent.Inventory.Contains(obj))) return;
            Vector2Int tile = LiveTileOf(obj);
            if (WorldState.SectorOf(tile.x, tile.y) != handle.Sector) return;
            AttachSpellPinToSector(obj, handle, tile);
        }

        private void AttachSpellPinToSector(WorldObject obj, SectorHandle handle, Vector2Int tile)
        {
            if (obj.Tile != tile)
            {
                _map.State.Deregister(obj);
                obj.Tile = tile;
                _map.State.Register(obj);
                _map.State.RegisterByOid(obj);
            }
            obj.transform.SetParent(handle.Root.transform, true);
            if (!handle.Objects.Contains(obj)) handle.Objects.Add(obj);
            obj.EncounterDestroyVetoed = false;
            _pinnedSpellObjects.Remove(obj);
            RefreshSpellObjectBlocking(tile, handle);
        }

        private void RefreshSpellObjectBlocking(Vector2Int tile, SectorHandle handle)
        {
            if (_map.State == null) return;
            bool blocked = false;
            List<WorldObject> objects = _map.State.ObjectsAt(tile);
            if (objects != null)
                foreach (WorldObject obj in objects)
                    if (SpellObjectBlocks(obj)) { blocked = true; break; }
            if (blocked)
            {
                _map.State.Block(tile);
                if (handle != null && !handle.Blocked.Contains(tile)) handle.Blocked.Add(tile);
            }
            else _map.State.Unblock(tile); // terrain uses its separate blocking sets
        }

        private static bool SpellObjectBlocks(WorldObject obj)
        {
            if (!obj || obj.Off || (obj.ObjectFlags & (OF_NoBlock | OF_Off)) != 0) return false;
            if (obj.Type == ObjectType.Wall) return !ActorTraversal.IsPortalOpeningPiece((int)((obj.ArtId >> 14) & 0x3F));
            if (obj.Type == ObjectType.Scenery || obj.Type == ObjectType.Container) return true;
            return obj.Type == ObjectType.Portal && !Interaction.IsWindow(obj) && !obj.IsOpen;
        }

        private void ReleaseInactiveSpellPins()
        {
            if (_transitioning || _map.State == null || _worldDeltas == null || _pinnedSpellObjects.Count == 0) return;
            int released = 0;
            foreach (WorldObject obj in new List<WorldObject>(_pinnedSpellObjects))
            {
                if (!obj) { _pinnedSpellObjects.Remove(obj); continue; }
                if (IsActiveSpellObject(obj) || _controllers.FighterOf(obj) || obj.IsInCombat) continue;
                // Party and permanent summons already have owners independent of streamed sectors.
                if (TravelsWithParty(obj) || obj.IsFollower || _permanentSpellObjects.Contains(obj))
                { _pinnedSpellObjects.Remove(obj); continue; }
                WorldObject parent = FindSpellObject(obj.ParentOid);
                if (parent && parent.Inventory != null && parent.Inventory.Contains(obj))
                {
                    obj.transform.SetParent(parent.transform, true);
                    _pinnedSpellObjects.Remove(obj);
                    continue;
                }
                Vector2Int tile = LiveTileOf(obj);
                Vector2Int sector = WorldState.SectorOf(tile.x, tile.y);
                if (_map.Sectors.TryGetValue(sector, out SectorHandle handle) && handle.Root)
                {
                    if (!_map.State.IsSectorLoaded(sector)) continue; // its asynchronous load still owns the grid
                    // A retained actor can leave its original sector after that sector has unloaded.
                    // Suppress its old placement before removing the pin that protected its identity.
                    if (obj.Type == ObjectType.Npc && !string.IsNullOrEmpty(obj.Oid)
                        && !_worldActors.ContainsKey(obj.Oid) && NeedsActorRecord(obj)) TrackWorldActor(obj);
                    AttachSpellPinToSector(obj, handle, tile);
                }
                else
                {
                    // An unloaded temporary NPC still owns its inventory until the AI event runs.
                    if ((IsTemporaryEncounter(obj) && !obj.EncounterDestroyVetoed) || KeepForEvent(obj)) continue;
                    FlushWithInventory(obj);
                    _worldDeltas.Release(obj);
                    DeregisterInventoryItems(obj);
                    _map.State.Deregister(obj);
                    _sim?.Unregister(obj.Critter);
                    Destroy(obj.gameObject);
                }
                _pinnedSpellObjects.Remove(obj);
                if (++released >= 32) break; // spread large expired area spells across periodic cleanup passes
            }
        }

        private bool TravelsWithParty(WorldObject obj)
        {
            if (!obj) return true;
            if (obj == _playerObject || (_party != null && obj.Critter != null && _party.Contains(obj.Critter))) return true;
            WorldObject parent = FindSpellObject(obj.ParentOid);
            return parent && parent != obj && TravelsWithParty(parent);
        }

        private void PrepareSpellsForMapTransition()
        {
            _casts.Clear();
            _spellPictures.QueueStandalone(_spellPictures.CaptureStandalone());
            // magictech_break_nodes_to_map: a graph with any non-travelling member ends before teleport.
            if (Casting.Maintenance != null)
                foreach (MaintainedSpell run in new List<MaintainedSpell>(Casting.Maintenance.Active))
                {
                    bool travels = TravelsWithParty(run.Parent) && TravelsWithParty(run.SourceObject)
                        && TravelsWithParty(run.TargetObject);
                    foreach (WorldObject obj in run.Objects) travels &= TravelsWithParty(obj);
                    foreach (WorldObject obj in run.SummonedObjects) travels &= TravelsWithParty(obj);
                    foreach (WorldObject obj in run.SavedTargets) travels &= TravelsWithParty(obj);
                    if (!travels) Casting.Maintenance.EndForMapChange(run);
                    else if (run.TargetTile.HasValue) run.TargetTile = null;
                }
            bool Travels(string oid)
            {
                if (string.IsNullOrEmpty(oid)) return true;
                WorldObject obj = FindSpellObject(oid);
                return obj && TravelsWithParty(obj);
            }
            foreach (ActiveSpellRecord pending in _pendingSpellRuns)
            {
                if (!Travels(pending.ParentObjectOid ?? pending.CasterOid) || !Travels(pending.SourceObjectOid) ||
                    !Travels(pending.TargetOid) || !pending.ObjectOids.TrueForAll(Travels) ||
                    !pending.SavedTargetOids.TrueForAll(Travels) || pending.SpawnedObjects.Exists(obj => !Travels(obj.Oid)))
                    pending.EndOnBind = true;
                else pending.TargetX = pending.TargetY = null;
            }
            for (int i = _permanentSpellObjects.Count - 1; i >= 0; i--)
            {
                WorldObject obj = _permanentSpellObjects[i];
                if (!obj) { _permanentSpellObjects.RemoveAt(i); continue; }
                if (!TravelsWithParty(obj)) PutAway(i);
            }
            foreach (WorldObject obj in _pinnedSpellObjects)
                if (obj && !TravelsWithParty(obj))
                {
                    FlushWithInventory(obj);
                    _worldDeltas.Release(obj);
                    DeregisterInventoryItems(obj);
                    _map.State.Deregister(obj);
                    _sim?.Unregister(obj.Critter);
                    Destroy(obj.gameObject);
                }
            _pinnedSpellObjects.Clear();
        }

        private void FinalizeSpellDeath(Critter target, WorldObject attacker)
        {
            if (target == null || !target.Body) return;
            KillCritter(target.Body, attacker, true);
        }

        private void ClearMagickRuntime()
        {
            _casts.Clear();
            _hazards.Clear();
            Array.Clear(_magicChoices, 0, _magicChoices.Length);
            _nextMagicChoice = 0;
            _magickMemory.Maintenance = null;
        }

        public bool IsCastingSpell(Critter caster) => _casts.IsCasting(caster);

        private CastOutcome DispatchSpell(Critter caster, Spell spell, WorldObject target,
            Vector2Int? tile = null, WorldObject sourceItem = null, CastOptions options = CastOptions.None,
            bool consumeItem = true, uint itemTrigger = 0, SpellOrigin origin = default, Action admitted = null)
        {
            bool ordinary = caster != null && itemTrigger == 0;
            return ordinary ? _casts.Order(caster, Start) : Start();

            CastOutcome Start()
            {
                if ((!ReferenceEquals(target, null) && !target) ||
                    (!ReferenceEquals(sourceItem, null) && (!sourceItem || (sourceItem.ObjectFlags & 1) != 0)))
                    return new CastOutcome { Result = CastResult.Disallowed };
                CastOutcome outcome = ApplySpellOrder(caster, spell, target, tile, sourceItem, options, consumeItem, itemTrigger, origin);
                if (outcome.Ok || outcome.Result == CastResult.Resisted) admitted?.Invoke();
                return outcome;
            }
        }

        private CastOutcome ApplySpellOrder(Critter caster, Spell spell, WorldObject target,
            Vector2Int? tile, WorldObject sourceItem, CastOptions options, bool consumeItem, uint itemTrigger, SpellOrigin origin)
        {
            if (sourceItem && caster != null && caster.MagickAptitude < 0 && sourceItem.ItemComplexity > 0
                && ItemPower.EffectivePowerRatio(sourceItem.ItemComplexity, caster.MagickAptitude) <= 0)
            {
                ReportCast(CastResult.Disallowed, spell, target);
                return new CastOutcome { Result = CastResult.Disallowed };
            }
            options |= CastOptions.WorldAction;
            CastOutcome outcome = tile.HasValue
                ? Casting.CastAt(caster, spell, tile.Value, sourceItem: sourceItem, options: options, itemTrigger: itemTrigger, origin: origin)
                : Casting.CastObject(caster, spell, target, sourceItem: sourceItem, options: options, itemTrigger: itemTrigger, origin: origin);
            if (outcome.Ok || outcome.Result == CastResult.Resisted)
            {
                RecordCombatAction(caster?.Body, "cast", target, tile ?? (target ? LiveTileOf(target) : default), spell.Id);
                _events?.Magick.RaiseSpellCast(spell, caster?.Body, target);
            }
            if (consumeItem && sourceItem && (outcome.Ok || outcome.Result == CastResult.Resisted))
                ConsumeItemCastCharge(sourceItem);
            if (caster == LocalCritter && (outcome.Result == CastResult.NotEnoughFatigue || outcome.Result == CastResult.NoSight))
                _messages.Warn(_texts.Spell(outcome.Result == CastResult.NoSight ? 604 : 600));
            else ReportCast(outcome.Result, spell, target);
            return outcome;
        }

        public void CastSpellWithOptions(object source, int spell, object target, bool free, bool unresistable)
        {
            if (!(target is WorldObject obj) || !obj) return;
            Spell definition = _tables.FindSpell(spell);
            if (definition == null) return;
            WorldObject actual = source as WorldObject;
            WorldObject item = actual && Interaction.IsItemType(actual.Type) ? actual : null;
            WorldObject parent = item && !string.IsNullOrEmpty(item.ParentOid) ? FindSpellObject(item.ParentOid) : actual;
            Critter caster = parent ? parent.EnsureCritter() : null;
            CastOptions options = CastOptions.BypassKnowledge;
            if (free || caster == null) options |= CastOptions.Free;
            if (unresistable) options |= CastOptions.Unresistable;
            DispatchSpell(caster, definition, obj, sourceItem: item, options: options,
                consumeItem: false, origin: new SpellOrigin(parent, actual));
        }

        internal void WriteSpellObjectFlags(WorldObject obj, string field, uint flags)
        {
            if (!obj) return;
            switch (field)
            {
                case "obj_f_spell_flags": obj.SpellFlags = flags; break;
                case "obj_f_critter_flags": obj.CritterFlags = unchecked((int)flags); break;
                case "obj_f_critter_flags2": obj.CritterFlags2 = flags; break;
                case "obj_f_npc_flags": obj.NpcFlags = unchecked((int)flags); break;
                case "obj_f_item_flags": obj.ItemFlags = unchecked((int)flags); break;
                case "obj_f_portal_flags": obj.PortalFlags = flags; obj.Locked = (flags & 1) != 0; break;
                case "obj_f_container_flags": obj.ContainerFlags = flags; obj.Locked = (flags & 1) != 0; break;
                case "obj_f_scenery_flags": obj.SceneryFlags = flags; _hazards.Track(obj); break;
                case "obj_f_flags":
                    uint previous = obj.ObjectFlags;
                    obj.ObjectFlags = flags;
                    obj.Off = (flags & OF_Off) != 0;
                    obj.Invulnerable = (flags & OF_Invulnerable) != 0;
                    obj.ClickThrough = (flags & OF_ClickThrough) != 0;
                    _look.ShowVisibility(obj);
                    if (((previous ^ flags) & WorldObject.Flat) != 0) Relist(obj);
                    if (((previous ^ flags) & (OF_NoBlock | OF_Off)) != 0)
                    {
                        obj.Blocks = SpellObjectBlocks(obj);
                        _map.Sectors.TryGetValue(WorldState.SectorOf(obj.Tile.x, obj.Tile.y), out SectorHandle handle);
                        RefreshSpellObjectBlocking(obj.Tile, handle);
                    }
                    break;
            }
        }

        internal string SpellObjectIdentity(WorldObject obj)
        {
            if (!obj) return null;
            if (string.IsNullOrEmpty(obj.Oid)) obj.Oid = "SPELL:" + Guid.NewGuid().ToString("N");
            _map.State?.RegisterByOid(obj);
            return obj.Oid;
        }

        private WorldObject FindSpellObject(string oid)
        {
            if (string.IsNullOrEmpty(oid)) return null;
            if (_playerObject && _playerObject.Oid == oid) return _playerObject;
            return _map.State?.ByOid(oid);
        }

        private void ReindexTravelingSpellObjects()
        {
            var seen = new HashSet<WorldObject>();
            void Register(WorldObject obj)
            {
                if (!obj || !seen.Add(obj)) return;
                SpellObjectIdentity(obj);
                if (obj.Inventory != null) foreach (WorldObject item in obj.Inventory) Register(item);
            }
            Register(_playerObject);
            if (_party != null) foreach (Critter member in _party.Members) Register(member?.Body);
        }

        private void CaptureSpellGraph(WorldSaveData save)
        {
            save.SelectedSpellCollege = Casting.Maintenance?.SelectedCollege ?? 0;
            save.SpellVisuals = _spellPictures.CaptureStandalone();
            save.SpellObjects = new List<SpellObjectRecord>();
            foreach (WorldObject obj in _permanentSpellObjects)
                if (obj) save.SpellObjects.Add(SpellSaveMapper.CaptureObject(obj, _map.Folder,
                    _worldDeltas.RenderOrigin, PixelsPerUnit, SpellObjectIdentity));
            foreach (SpellObjectRecord unloaded in _unloadedSpellObjects) save.SpellObjects.Add(unloaded.Clone());
            save.ActiveSpells = SpellSaveMapper.CaptureRuns(Casting.Maintenance, _map.Folder,
                _worldDeltas.RenderOrigin, PixelsPerUnit, SpellObjectIdentity);
            foreach (ActiveSpellRecord record in save.ActiveSpells)
                foreach (MaintainedSpell run in Casting.Maintenance.Active)
                    if (run.Id == record.Id) { _casts.Capture(run, record); break; }
            foreach (ActiveSpellRecord pending in _pendingSpellRuns)
                if (!save.ActiveSpells.Exists(run => run.Id == pending.Id)) save.ActiveSpells.Add(pending.Clone());
            foreach (ActiveSpellRecord record in save.ActiveSpells)
                SpellSaveMapper.RemoveDeletedReferences(record, _worldItems.IsRemoved);
            save.SpellObjects.RemoveAll(obj => _worldItems.IsRemoved(obj.Oid));
        }

        private void QueueSpellGraph(WorldSaveData save, Action afterBindings = null)
        {
            _pendingSpellRuns.Clear();
            if (Casting.Maintenance != null)
            {
                Casting.Maintenance.SelectedCollege = Math.Clamp(save.SelectedSpellCollege, 0, 15);
                Casting.Maintenance.PendingTime = AdvancePendingSpells;
            }
            _spellPictures.QueueStandalone(save.SpellVisuals);
            _unloadedSpellObjects.Clear();
            if (save.SpellObjects != null)
                foreach (SpellObjectRecord obj in save.SpellObjects) _unloadedSpellObjects.Add(obj.Clone());
            if (save.ActiveSpells == null) { RestorePendingSpellGraphCore(afterBindings); return; }
            foreach (ActiveSpellRecord record in save.ActiveSpells)
            {
                ActiveSpellRecord copy = record.Clone();
                copy.Slot = Casting.Maintenance?.ReserveSlot(record.Id, record.Slot, record.HudSlot);
                _pendingSpellRuns.Add(copy);
            }
            RestorePendingSpellGraphCore(afterBindings);
        }

        private void AdvancePendingSpells(float dt)
        {
            foreach (ActiveSpellRecord record in _pendingSpellRuns)
            {
                if (record.InterruptDelay > SpellMaintenance.InterruptSeconds)
                {
                    record.InterruptDelay = Math.Max(SpellMaintenance.InterruptSeconds, record.InterruptDelay - dt);
                }
                if (!record.PendingBegin && !record.Ending) record.Timer = Math.Max(0, record.Timer - dt);
                if (record.PendingBegin) record.ProjectileElapsed += dt;
            }
        }

        private void RestorePendingSpellGraph() => RestorePendingSpellGraphCore(null);

        private void RestorePendingSpellGraphCore(Action afterBindings)
        {
            if (!_playerObject || _map.State == null || Casting.Maintenance == null) return;
            ReleaseInactiveSpellPins();
            if (!_transitioning) PutAwayMadeObjects();
            bool restoredAny = RestoreMadeObjects();
            var restoredRuns = new List<(MaintainedSpell Run, ActiveSpellRecord Record)>();
            for (int i = 0; i < _pendingSpellRuns.Count;)
            {
                ActiveSpellRecord record = _pendingSpellRuns[i];
                SpellSaveMapper.RemoveDeletedReferences(record, _worldItems.IsRemoved);
                foreach (SpellObjectRecord spawned in record.SpawnedObjects)
                    if (!FindSpellObject(spawned.Oid) && (string.IsNullOrEmpty(spawned.Map) || spawned.Map == _map.Folder))
                        TryRestoreSpellObject(spawned);
                MaintainedSpell run = TryRestoreRun(record);
                if (run == null) { i++; continue; }
                restoredRuns.Add((run, record));
                foreach (Critter target in run.Targets) _sim?.Register(target);
                if (run.Caster != null) _sim?.Register(run.Caster);
                _pendingSpellRuns.RemoveAt(i);
            }
            // Relink every effect before restoring pools. Presentation can resume BEGIN immediately,
            // so no saved health may overwrite gameplay damage after this point.
            foreach (var restoredRun in restoredRuns)
                foreach (SpellObjectRecord spawned in restoredRun.Record.SpawnedObjects)
                {
                    Critter restored = FindSpellObject(spawned.Oid)?.Critter;
                    if (restored == null) continue;
                    restored.Stats.HpDamage = spawned.HpDamage;
                    restored.Stats.FatigueDamage = spawned.FatigueDamage;
                }
            afterBindings?.Invoke();
            foreach (var restoredRun in restoredRuns)
                try
                {
                    if (restoredRun.Record.EndOnBind) Casting.Maintenance.EndForMapChange(restoredRun.Run);
                    else _casts.Restore(restoredRun.Run, restoredRun.Record);
                }
                catch (Exception e)
                {
                    _faults.Report($"The spell {restoredRun.Run.Spell?.Name} could not go on after the load", e, this);
                }
            if (restoredRuns.Count > 0 || restoredAny) RebindFollowerControllers();
            _spellPictures.ShowPending();
        }

        private void TryRestoreSpellObject(SpellObjectRecord record)
        {
            if (_leftOut.Contains(record.Oid)) return;
            try
            {
                RestoreSpellObject(record);
            }
            catch (Exception e)
            {
                _leftOut.Add(record.Oid);
                LeaveOutSaved(record.Oid, e);
            }
        }

        private MaintainedSpell TryRestoreRun(ActiveSpellRecord record)
        {
            string key = $"spell {record.Id}";
            if (_leftOut.Contains(key)) return null;
            try
            {
                return SpellSaveMapper.RestoreRun(record, Casting.Maintenance, _tables.FindSpell, FindSpellObject, _worldDeltas.RenderOrigin);
            }
            catch (Exception e)
            {
                _leftOut.Add(key);
                Casting.Maintenance.Withdraw(record.Id);
                Debug.LogError($"The {key} cannot be brought back from the save and is left out: {e}", this);
                return null;
            }
        }

        private void RestoreSpellObject(SpellObjectRecord record)
        {
            // General item ownership supersedes older spell-object snapshots, including tombstones.
            if (_worldItems.Owns(record.Oid)) return;
            Vector2Int tile = new Vector2Int(record.GlobalX, record.GlobalY) - _worldDeltas.RenderOrigin;
            // A generator's copy is made of the generator again — it has its name, scripts and trade — and
            // waits until the generator's sector is there.
            WorldObject obj = record.ClonedFromOid != null
                ? CloneGenerator(_map.State.ByOid(record.ClonedFromOid), tile, record.Oid, withInventory: false)
                : SpawnSpellObject(record.Proto, tile, saved: record);
            if (!obj) return;
            obj.Oid = record.Oid;
            obj.ParentOid = record.ParentOid;
            obj.DisplayName = record.DisplayName;
            obj.InvLocation = record.InvLocation;
            obj.ObjectFlags = record.ObjectFlags;
            obj.SpellFlags = record.SpellFlags;
            obj.CritterFlags = record.CritterFlags;
            obj.OriginalShapeArt = record.OriginalShapeArt;
            obj.CritterFlags2 = record.CritterFlags2;
            obj.PortalFlags = record.PortalFlags;
            obj.ContainerFlags = record.ContainerFlags;
            obj.LastFireTurn = record.LastFireTurn;
            obj.FireFrame = record.FireFrame;
            obj.SceneryFlags = record.SceneryFlags;
            _hazards.Track(obj);
            if (record.TrapFlags.HasValue) obj.TrapFlags = record.TrapFlags.Value;
            if (record.UseScript.HasValue)
            {
                SetScriptSlot(obj, Formats.Script.Sap.Use, record.UseScript.Value);
                WorldObject.ScriptSlotState slot = obj.ScriptSlot((int)Formats.Script.Sap.Use);
                slot.Counters = record.UseScriptCounters ?? slot.Counters;
                slot.Flags = record.UseScriptFlags ?? slot.Flags;
            }
            obj.NpcFlags = record.NpcFlags;
            if (record.CombatMemory != null) obj.CombatMemory = record.CombatMemory.Clone();
            RestoreFollowerMembership(obj, record.LeaderOid, record.FollowerOids);
            obj.ItemFlags = record.ItemFlags;
            obj.ItemComplexity = record.ItemComplexity;
            obj.HpDamage = record.HpDamage;
            obj.ExperienceWorth = record.ExperienceWorth;
            obj.ExperiencePool = record.ExperiencePool;
            obj.ReactionBase = record.Reaction;
            obj.SpellMana = record.SpellMana;
            obj.ManaStore = record.ManaStore;
            obj.ManaRechargeDebt = record.ManaRechargeDebt;
            obj.ManaRechargeElapsed = record.ManaRechargeElapsed;
            obj.IsDead = record.Dead;
            obj.IsSummoned = record.IsSummoned;
            if (record.Faction.HasValue) obj.Faction = record.Faction.Value;
            if (record.BaseAlignment.HasValue) obj.SetBaseAlignment(record.BaseAlignment.Value);
            obj.IsFollower = record.Follower;
            QueueStoredCombatFocus(obj);
            obj.Off = record.Off;
            obj.RespawnAtMs = record.RespawnAtMs;
            obj.DecayAtMs = record.DecayAtMs;
            TrackSceneryRespawn(obj);
            TrackDecay(obj);
            WriteSpellObjectFlags(obj, "obj_f_flags", record.ObjectFlags);
            Relist(obj); // it has had these flags since above, so nothing has changed for the line before
            obj.Invulnerable = (record.ObjectFlags & OF_Invulnerable) != 0;
            obj.ClickThrough = (record.ObjectFlags & OF_ClickThrough) != 0;
            if ((record.ObjectFlags & OF_NoBlock) != 0) obj.Blocks = false;
            obj.Locked = ((obj.Type == ObjectType.Portal ? obj.PortalFlags : obj.ContainerFlags) & 1) != 0;
            obj.SetArt(record.ArtId);
            // Older saves stored frame zero while the renderer looped independently.
            if (obj.PrototypeNumber == PoolOfBloodPrototype && ArtFrameOf(obj) == 0)
                ShowPoolOfBlood(obj, animate: false);
            _look.ShowFlags(obj);
            _map.State.RegisterByOid(obj);
            SpellResources.Track(obj);
            Critter critter = obj.EnsureCritter();
            if (critter != null)
            {
                critter.RestoreAptitudePoints(record.MagickPointsBase, record.TechPointsBase);
                critter.Stats.HpDamage = record.HpDamage;
                critter.Stats.FatigueDamage = record.FatigueDamage;
                critter.Stats.PoisonLevel = record.PoisonLevel;
                critter.Stats.PoisonDamageSeconds = record.PoisonDamageSeconds;
                critter.Stats.PoisonRecoverySeconds = record.PoisonRecoverySeconds;
                critter.Gold = record.Gold;
                if (critter is NpcCharacter npc) npc.Reaction = record.Reaction;
                SpellSaveMapper.RestoreEffects(record.ActiveEffects, critter, _tables.FindSpell);
                SpellSaveMapper.RestoreStatus(record.Status, critter);
                critter.Stats.HpDamage = record.HpDamage;
                critter.Stats.FatigueDamage = record.FatigueDamage;
                if (obj.IsDead) LayCorpse(obj);
                else _sim?.Register(critter);
            }
            ClearInventory(obj);
            RestoreInventoryItems(obj, record.Items);
            if (Interaction.IsItemType(obj.Type))
            {
                WorldObject holder = FindSpellObject(record.ParentOid);
                if (holder) NotifyItemMoved(obj, holder);
                else NotifyItemDropped(obj, tile);
            }
            if (obj.View) obj.View.enabled = !obj.Off && (obj.ObjectFlags & 0x100) == 0;
        }
    }
}
