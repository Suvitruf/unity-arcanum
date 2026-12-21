using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private sealed class SpellVisual
        {
            public MaintainedSpell Run;
            public WorldObject Target;
            public SpellVisualRecord Saved;
            public Action Stop;
            public Action Complete;
            public SpellVfx Playback;
            public bool FireGoal;
        }

        private readonly List<SpellVisual> _spellVisuals = new List<SpellVisual>();
        private readonly List<SpellVisualRecord> _pendingSpellVisuals = new List<SpellVisualRecord>();
        private MesFile _spellLightNames;

        private void ExecuteSpellWorldComponent(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            switch (component.Type)
            {
                case SpellComponentType.Recharge:
                    if (target && IsItem(target.Type) && target.SpellMana < component.Max)
                        target.SpellMana = Math.Min(component.Max, target.SpellMana + component.Value);
                    break;
                case SpellComponentType.AiRedirect:
                    RedirectSpellAnimals(target, component);
                    break;
                case SpellComponentType.Dispel:
                    DispelSpellState(target);
                    break;
                case SpellComponentType.Summon:
                {
                    run.CurrentSummons.Clear();
                    Vector2Int tile = run.CurrentTile ?? run.TargetTile ?? (target ? LiveTileOf(target) :
                        run.Parent ? LiveTileOf(run.Parent) : default);
                    int list = component.SummonList;
                    int basic = component.Proto > 0 ? component.Proto : SelectSpellSummonPrototype(list,
                        run.ParentAptitude, list >= 0 && list < 3 ? Casting.Rng.Next(101) : 0);
                    if (basic <= 0) break;
                    WorldObject summoned = SpawnSpellObject(basic + BasicPrototypeOffset, tile, component.Palette);
                    if (!summoned) break;
                    summoned.IsSummoned = true;
                    summoned.SpellFlags |= 0x4000; // OSF_SUMMONED
                    if (summoned.Type == ObjectType.Npc)
                        InitializeSummonedNpc(summoned, run.Parent, component.ClearFaction);
                    run.SummonedObjects.Add(summoned);
                    run.CurrentSummons.Add(summoned);
                    Casting.Maintenance?.IncludeObject(run, summoned);
                    break;
                }
                case SpellComponentType.Destroy:
                    if (target && (target.IsSummoned || !SpellHasPartialResistance(run, target))) DestroySpellObject(target);
                    break;
                case SpellComponentType.AGoal:
                    if (!target) break;
                    if (component.Goal == 43) KnockSpellTargetBack(run, target);
                    else if (component.Goal == 62) KnockSpellTargetDown(target);
                    else if (component.Goal == 24 && target.EnsureCritter() is NpcCharacter follower) FollowSpellCaster(run, follower);
                    break;
                case SpellComponentType.Movement:
                    MoveSpellTarget(run, component, target);
                    break;
                case SpellComponentType.Trait:
                    if (target && component.TraitField == "art_num") TransformSpellTarget(run, target, component.Value, component.Palette);
                    break;
                case SpellComponentType.Identify:
                    IdentifySpellTarget(run, target);
                    break;
                case SpellComponentType.EyeCandy:
                    PlaySpellEyeCandy(run, component.EyeCandy, target, component.Play, component.Remove);
                    break;
                case SpellComponentType.Damage:
                    if (target && target.EnsureCritter() == null) DamageSpellObject(run, component, target);
                    else if (target) ApplySpellDamageConditions(run, component, target);
                    break;
                case SpellComponentType.Heal:
                    HealSpellTarget(run, component, target);
                    break;
                case SpellComponentType.Use:
                    if (target && target.UseScriptNum > 0)
                    {
                        ScriptFile script = _scriptDb?.Get(target.UseScriptNum);
                        if (script != null) RunScriptCore(script, target, target, Sap.Use, target.UseScriptNum, 0);
                    }
                    break;
                case SpellComponentType.Cast:
                    Spell chained = Casting.SpellResolver?.Invoke(component.SpellId);
                    if (chained != null && run.Caster != null)
                    {
                        if (target) Casting.CastObject(run.Caster, chained, target, options: CastOptions.BypassKnowledge | CastOptions.Free);
                        else if ((run.CurrentTile ?? run.TargetTile) is Vector2Int tile) Casting.CastAt(run.Caster, chained, tile, options: CastOptions.BypassKnowledge | CastOptions.Free);
                    }
                    break;
            }
        }

        // magictech_effect_summon, 0x450E78. Only a new summon receives this setup.
        private void InitializeSummonedNpc(WorldObject npc, WorldObject parent, bool clearFaction)
        {
            if (parent)
            {
                Vector2Int delta = LiveTileOf(parent) - npc.Tile;
                int rotation = IsoProjection.LocationRot(delta.x, delta.y);
                npc.SetArt((npc.ArtId & ~(7u << 11)) | ((uint)rotation << 11));
            }
            SetConcealedAlone(npc, true);
            WriteSpellObjectFlags(npc, "obj_f_flags", npc.ObjectFlags | OfDontDraw);
            npc.CritterFlags2 |= Ocf2NoPickPocket;
            npc.ExperienceWorth = npc.ExperiencePool = 0;
            if (clearFaction) npc.Faction = 0;
            else if (parent)
            {
                npc.SetBaseAlignment(GetStat(parent, 19));
                if (parent.Type == ObjectType.Npc) npc.Faction = parent.Faction;
            }
        }

        // Native built-in summon tables, magictech.c:476-537. These are prototype data rules, not spell-id cases.
        internal static int SelectSpellSummonPrototype(int list, int aptitude, int roll)
        {
            int[][] protos =
            {
                new[] { 28319, 28360, 28329, 28330, 28332, 28334 },
                new[] { 28324, 28333, 28331, 28333, 28335, 28336 },
                new[] { 28343, 28360 }, new[] { 27371, 27372, 27373, 27374 },
                new[] { 28319, 28332, 28334, 28330, 28329, 28360 }, new[] { 28468, 28469, 28470, 28471 },
            };
            int[][] values =
            {
                new[] { 20, 1, 19, 20, 20, 20 }, new[] { 20, 20, 20, 20, 20, 20 }, new[] { 99, 1 },
                new[] { 25, 50, 75, 1000 }, new[] { 20, 40, 55, 70, 95, 1000 }, new[] { 20, 60, 85, 1000 },
            };
            if (list < 0 || list >= protos.Length) return -1;
            for (int i = 0; i < values[list].Length; i++)
            {
                if (list >= 3 ? aptitude <= values[list][i] : roll < values[list][i]) return protos[list][i];
                if (list < 3) roll -= values[list][i];
            }
            return protos[list][0]; // retail's inclusive 0..100 roll may fall off a 100-point table
        }

        /// <summary>Shared dynamic prototype materializer for spell spawns and save restoration.</summary>
        private WorldObject SpawnSpellObject(int protoNum, Vector2Int tile, int palette = 0, SpellObjectRecord saved = null)
        {
            return MaterializeDynamic(protoNum, tile, palette, saved);
        }

        private WorldObject MaterializeDynamic(int protoNum, Vector2Int tile, int palette = 0,
            SpellObjectRecord saved = null, WorldPropRecord placement = null)
        {
            string oid = placement?.Oid ?? saved?.Oid;
            ObjectProtoInfo proto = _protos?.Get(protoNum);
            if (proto == null || _worldState == null) return null;
            WorldObject body;
            if (proto.Type == ObjectType.Npc || proto.Type == ObjectType.Pc) body = SpawnSummon(protoNum, tile, stock: oid == null);
            else if (IsItem(proto.Type)) body = CreateItemFromProto(protoNum, -1, oid ?? $"SPELL_{Guid.NewGuid():N}");
            else
            {
                var go = new GameObject($"DynamicObject_{protoNum}");
                go.transform.SetParent(transform, false);
                body = go.AddComponent<WorldObject>();
                body.Type = proto.Type;
                body.PrototypeNumber = protoNum;
                body.NameIndex = proto.NameIndex ?? 0;
                body.DisplayName = ProtoDisplayName(protoNum);
                body.Material = proto.Material ?? 0;
                body.LockDifficulty = proto.LockDifficulty ?? 0;
                body.KeyId = proto.KeyId ?? 0;
                body.HpPoints = proto.HpPoints ?? 0;
                body.HpAdjustment = proto.HpAdjustment ?? 0;
                body.Resistances = proto.Resistances;
                body.ObjectFlags = (uint)(proto.Flags ?? 0);
                body.SpellFlags = proto.SpellFlags ?? 0;
                body.ArtId = saved?.ArtId ?? proto.CurrentArtId;
            }
            if (!body) return null;
            _worldState.Deregister(body); // the critter/item materializers already index their result
            SetRouteObjectLight(body, null, proto);
            body.SoundEffect = proto.SoundEffect ?? 0;
            body.Oid = oid ?? $"SPELL_{Guid.NewGuid():N}";
            if (body.Type == ObjectType.Npc && oid == null) body.ArtId = (body.ArtId & ~(3u << 4)) | ((uint)(palette & 3) << 4);
            body.Tile = tile;
            body.transform.SetParent(transform, false);
            body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            InitializeScriptAttachments(body, null, proto);
            body.CritterFlags = proto.CritterFlags ?? 0;
            body.CritterFlags2 = (uint)(proto.CritterFlags2 ?? 0);
            body.PortalFlags = (uint)(proto.PortalFlags ?? 0);
            body.ContainerFlags = (uint)(proto.ContainerFlags ?? 0);
            body.SceneryFlags = saved?.SceneryFlags ?? (uint)(proto.SceneryFlags ?? 0);
            body.TrapFlags = (uint)(proto.TrapFlags ?? 0);
            body.NotifyNpc = proto.NotifyNpc ?? 0;
            body.DestroyedArtId = proto.DestroyedArtId ?? uint.MaxValue;
            body.SceneryRespawnDelay = proto.SceneryRespawnDelay ?? 0;
            body.SpellTech = proto.SpellTech;
            body.AuthoredEffects = proto.Effects;
            body.AuthoredEffectCauses = proto.EffectCauses;
            body.ReRender = ReRenderObject;
            if (placement != null)
            {
                body.InventorySource = proto.InventorySource ?? 0;
                body.KeyId = proto.KeyId ?? 0;
                body.Off = (body.ObjectFlags & OF_Off) != 0;
                if (!_worldDeltas.OnMaterialized(body, placement.Map))
                {
                    Destroy(body.gameObject);
                    return null;
                }
                if (body.Type == ObjectType.Portal)
                {
                    body.IsOpen = ((body.ArtId >> 14) & 0x1F) != 0;
                    body.PortalOpenable = PortalFrameCount(ResolveObjectArt(body.ArtId)) > 1;
                }
                tile = body.Tile;
                body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            }
            if (!body.View)
            {
                string path = ResolveObjectArt(body.ArtId);
                if (path != null && _vfs != null && _vfs.Exists(path))
                {
                    body.View = body.gameObject.AddComponent<SpriteRenderer>();
                    body.View.sprite = ArtId.Type(body.ArtId) is ArtId.TypeScenery or ArtId.TypeContainer
                        ? GetStateFrameSprite(path, ArtFrameOf(body))
                        : GetSprite(path);
                    body.View.sortingOrder = (tile.x + tile.y) * 2 + 2;
                    if (_material) body.View.sharedMaterial = _material;
                    if (body.Type != ObjectType.Container) TryAnimateSprite(body.View, path, tile.x, tile.y, body.SceneryFlags);
                }
            }
            else body.SetArt(body.ArtId);
            bool off = body.Off;
            WriteSpellObjectFlags(body, "obj_f_flags", body.ObjectFlags);
            if (placement != null) body.Off = off;
            body.Blocks = SpellObjectBlocks(body);
            body.gameObject.SetActive(!body.Off);
            _worldState.Register(body);
            TrackSceneryFire(body);
            _worldState.RegisterByOid(body);
            if (body.Blocks) _worldState.Block(tile);
            _sim?.Register(body.EnsureCritter());
            if (IsItem(body.Type)) NotifyItemDropped(body, tile);
            return body;
        }

        // 0x451E2F also repairs persistent state with no remaining invocation.
        private void DispelSpellState(WorldObject target)
        {
            if (!target) return;
            if (target.Type == ObjectType.Portal && (target.PortalFlags & 4) != 0)
                WriteSpellObjectFlags(target, "obj_f_portal_flags", target.PortalFlags & ~4u);
            if (target.Type == ObjectType.Container && (target.ContainerFlags & 4) != 0)
                WriteSpellObjectFlags(target, "obj_f_container_flags", target.ContainerFlags & ~4u);
            if (target.Type != ObjectType.Pc && target.Type != ObjectType.Npc) return;
            if ((target.SpellFlags & 0x10000) != 0)
            {
                target.SpellFlags &= ~0x10000u;
                WriteSpellObjectFlags(target, "obj_f_flags", target.ObjectFlags & ~0x80000u);
                ApplyPermanentSpellState(target);
            }
            if ((target.SpellFlags & 0x4000) != 0)
            {
                DestroySpellObject(target);
                return;
            }
            if ((target.CritterFlags2 & 0x400000) == 0) return;
            uint? original = target.OriginalShapeArt;
            if (!original.HasValue && target.Type == ObjectType.Npc) original = _protos?.Get(target.PrototypeNumber)?.CurrentArtId;
            RestoreShape(target, original);
            target.OriginalShapeArt = null;
            target.CritterFlags2 &= ~0x400000u;
            target.Critter?.Effects.RemoveFirstById(156);
        }

        private void RestoreShape(WorldObject target, uint? original)
        {
            if (IsElementalShape(target.ArtId))
            {
                target.CritterFlags2 &= ~2u;
                if (target.View && _material) target.View.sharedMaterial = _material;
            }
            if (original.HasValue) SetSpellArt(target, (original.Value & ~0x3FCFu) | (target.ArtId & 0x3FC0u));
            if (target.Inventory != null)
                for (int slot = 0; slot <= EquipmentSlots.Boots && target && !target.IsDead; slot++) WieldBest(target, null, slot);
        }

        private static bool IsElementalShape(uint art) => ArtId.Type(art) == ArtId.TypeMonster && ((art >> 23) & 31) is >= 26 and <= 29;

        private void ApplyShape(WorldObject target, uint art)
        {
            if (!target) return;
            SetSpellArt(target, art);
            if (!IsElementalShape(art)) return;
            target.CritterFlags2 |= 2;
            if (target.View && _additiveMaterial) target.View.sharedMaterial = _additiveMaterial;
        }

        private void DestroySpellObject(WorldObject target)
        {
            if (!target) return;
            if (IsItem(target.Type)) { NotifyObjectConsumed(target); return; }
            if (target.Inventory != null)
                foreach (WorldObject item in new List<WorldObject>(target.Inventory)) NotifyObjectConsumed(item);
            if (target.ParentOid != null) _worldState?.ByOid(target.ParentOid)?.Inventory?.Remove(target);
            _worldDeltas?.MarkRemoved(target);
            if (target.Blocks) _worldState?.Unblock(target.Tile);
            _sim?.Unregister(target.Critter);
            DespawnSummon(target);
        }

        private static bool SpellHasPartialResistance(MaintainedSpell run, WorldObject target) =>
            run.CurrentReduction > 0 || (target.Critter != null &&
                run.Resistance.TryGetValue(target.Critter, out SpellResistOutcome resistance) && resistance.DamageReductionPercent > 0);

        private void WarpSpellTarget(WorldObject target, Vector2Int tile)
        {
            if (!target) return;
            if (target == _playerObject && _playerCtrl) { WarpPlayer(tile); return; }
            FollowerController follower = target.GetComponent<FollowerController>();
            NpcCombatant combatant = target.GetComponent<NpcCombatant>();
            ScriptedMoveController scripted = target.GetComponent<ScriptedMoveController>();
            _worldState?.Deregister(target);
            if (follower) follower.WarpTo(tile);
            if (combatant) combatant.WarpTo(tile);
            if (scripted) scripted.WarpTo(tile);
            target.Tile = tile;
            target.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            if (target.View) target.View.sortingOrder = (tile.x + tile.y) * 2 + 2;
            _worldState?.Register(target);
            _worldState?.RegisterByOid(target);
        }

        private void KnockSpellTargetBack(MaintainedSpell run, WorldObject target)
        {
            if (!run.Caster?.Body) return;
            Vector2Int tile = LiveTileOf(target), source = LiveTileOf(run.Caster.Body);
            int direction = source == tile ? (CritterArtResolver.RotationOf(target.ArtId) + 4) % 8 :
                IsoProjection.DirFromDelta(tile.x - source.x, tile.y - source.y);
            StartCoroutine(AnimateSpellKnockback(run, target, tile, direction));
        }

        private System.Collections.IEnumerator AnimateSpellKnockback(MaintainedSpell run, WorldObject target,
            Vector2Int start, int direction)
        {
            Vector2Int end = start + IsoProjection.DirDelta[direction] * 4;
            Vector3 from = IsoProjection.TileToWorld(start.x, start.y, PixelsPerUnit);
            Vector3 to = IsoProjection.TileToWorld(end.x, end.y, PixelsPerUnit);
            // AGupdateAnimMoveStraightKnockback advances four raster path points each35ms.
            float pixels = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y)) * PixelsPerUnit;
            float progress = 0f;
            FollowerController follower = target.GetComponent<FollowerController>();
            NpcCombatant brain = target.GetComponent<NpcCombatant>();
            ScriptedMoveController scripted = target.GetComponent<ScriptedMoveController>();
            PlayerController player = target == _playerObject ? _playerCtrl : null;
            bool followerEnabled = follower && follower.enabled, brainEnabled = brain && brain.enabled;
            bool playerEnabled = player && player.enabled;
            if (follower) follower.enabled = false;
            if (brain) brain.enabled = false;
            if (scripted) scripted.WarpTo(start);
            if (player) player.enabled = false;
            Vector2Int tile = start;
            try
            {
                while (target && !target.IsDead && progress < pixels)
                {
                    if (IsUiOpen) { yield return null; continue; }
                    progress = Mathf.Min(pixels, progress + Time.deltaTime * (4f / 0.035f));
                    Vector3 position = Vector3.Lerp(from, to, pixels > 0 ? progress / pixels : 1f);
                    Vector2Int candidate = IsoProjection.WorldToTile(position, PixelsPerUnit);
                    WorldObject collision = null;
                    if (candidate != tile && _worldState != null)
                        foreach (WorldObject other in _worldState.Objects)
                            if (other && other != target && !other.IsDead &&
                                (other.Type == ObjectType.Pc || other.Type == ObjectType.Npc) && LiveTileOf(other) == candidate)
                            { collision = other; break; }
                    if (candidate != tile && (!IsWalkable(candidate.x, candidate.y) || (collision && collision != target)))
                    {
                        int remaining = Math.Max(1, Mathf.CeilToInt(pixels - progress));
                        var damage = new int[Weapon.DamageTypeCount];
                        damage[(int)DamageType.Normal] = Casting.Rng.Next(1, remaining + 1);
                        damage[(int)DamageType.Fatigue] = Casting.Rng.Next(1, remaining + 1);
                        Critter critter = target.EnsureCritter();
                        CombatStats.ApplyDamage(critter, damage, collision ? collision.EnsureCritter() : run.Caster);
                        if (CombatStats.IsDead(critter)) FinalizeSpellDeath(critter, collision ? collision : run.Caster?.Body);
                        break;
                    }
                    if (candidate != tile)
                    {
                        _worldState?.Deregister(target);
                        target.Tile = candidate;
                        _worldState?.Register(target);
                        _worldState?.RegisterByOid(target);
                        tile = candidate;
                    }
                    target.transform.position = position;
                    if (target.View) target.View.sortingOrder = (tile.x + tile.y) * 2 + 2;
                    yield return null;
                }
            }
            finally
            {
                if (target)
                {
                    WarpSpellTarget(target, tile);
                    if (follower) follower.enabled = followerEnabled;
                    if (brain) brain.enabled = brainEnabled && !target.IsDead;
                    if (player) player.enabled = playerEnabled && !target.IsDead;
                }
            }
        }

        private void KnockSpellTargetDown(WorldObject target)
        {
            if (target.IsDead || target.EnsureCritter() == null) return;
            WarpSpellTarget(target, LiveTileOf(target)); // cancel cached movement goals
            uint art = CritterArtResolver.WithAnimRotation(target.ArtId, 7, CritterArtResolver.RotationOf(target.ArtId));
            if (!TryLoadCombatAnim(art, out Sprite[] frames, out float fps) || frames.Length == 0) return;
            SpriteFrameAnimator animator = target.GetComponent<SpriteFrameAnimator>();
            if (!animator) animator = target.gameObject.AddComponent<SpriteFrameAnimator>();
            uint getUp = CritterArtResolver.WithAnimRotation(target.ArtId, 8, CritterArtResolver.RotationOf(target.ArtId));
            TryLoadCombatAnim(getUp, out Sprite[] upFrames, out float upFps);
            float standTime = upFrames != null ? upFrames.Length / Mathf.Max(1, upFps) : 0f;
            target.Critter.Status.Knockdown(frames.Length / Mathf.Max(1, fps) + 0.2f + standTime);
            void Stand()
            {
                if (!target || target.IsDead) return;
                uint stand = CritterArtResolver.WithAnimRotation(target.ArtId, 0, CritterArtResolver.RotationOf(target.ArtId));
                if (TryLoadCombatAnim(stand, out Sprite[] idle, out float idleFps)) animator.SetClip(idle, idleFps);
            }
            void GetUp()
            {
                if (!target || target.IsDead) return;
                if (upFrames != null && upFrames.Length > 0) animator.PlayOnce(upFrames, upFps, null, Stand);
                else Stand();
            }
            animator.PlayOnce(frames, fps, null, () =>
            {
                if (_sim) _sim.Delay(0.2f, GetUp);
                else GetUp();
            }, holdLast: true);
        }

        private void RedirectSpellAnimals(WorldObject source, SpellComponent component)
        {
            if (!source || source.Type != ObjectType.Npc || source.IsDead) return;
            foreach (WorldObject other in new List<WorldObject>(SpellWorldObjects()))
            {
                if (!other || other == source || other.Type != ObjectType.Npc || other.IsDead ||
                    (component.FlagMask != 0 && (other.CritterFlags & component.FlagMask) == 0)) continue;
                Vector3 delta = (other.transform.position - source.transform.position) * PixelsPerUnit;
                if (Mathf.Abs(delta.x) > VicinityHalfWidth || Mathf.Abs(delta.y) > VicinityHalfHeight) continue;
                if (component.MinIntelligence > 0 && other.EnsureCritter().Stats.Effective(Stat.Intelligence) > component.MinIntelligence) continue;
                EngageNpc(source, other);
                RememberCombatFocus(other, source);
                RememberAttack(source, other, false);
            }
        }

        // sub_455350 processes all crossed tile scripts before moving the object.
        private void MoveAlongSpellPath(WorldObject target, Vector2Int tile)
        {
            List<Vector2Int> path = Pathfinding.FindPath(LiveTileOf(target), tile, MovementFor(target, ignoreCritters: true), 8000);
            if (path.Count == 0) return;
            foreach (Vector2Int step in path)
            {
                RunTileScript(PackGlobalLoc(step), target);
                if (!target || target.IsDead || _pendingJump.HasValue) return;
            }
            WarpSpellTarget(target, path[path.Count - 1]);
        }

        private void MoveSpellTarget(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (!target || SpellHasPartialResistance(run, target)) return;
            switch (component.Movement)
            {
                case "Target_Tile":
                    if ((run.CurrentTile ?? run.TargetTile) is Vector2Int tile) MoveAlongSpellPath(target, tile);
                    else if (run.TargetObject) MoveAlongSpellPath(target, LiveTileOf(run.TargetObject));
                    break;
                case "Random_Tile_In_Radius_Self":
                    MoveAlongSpellPath(target, FindDisplacementTile(LiveTileOf(run.TargetObject ? run.TargetObject : target), component.TileRadius));
                    break;
                case "Teleport_Tile":
                    if (run.Caster == LocalCritter) BeginTeleportationCast(run.Spell, run.SourceObject);
                    break;
                case "Teleport_Area_Portal":
                {
                    // sub_452650 (magictech.c:2702): to the anchor of the area the target is in — on the
                    // START map the one it stands in or beside (safe radius), elsewhere the map's own —
                    // and where there is none, or the place forbids it, the game says so (line 10000).
                    bool moved = false;
                    string folder = _mapFolder.StartsWith("maps/") ? _mapFolder.Substring(5) : _mapFolder;
                    if (CanTeleportFrom(target) && EnsureGameAreas() != null && _mapList != null
                        && _mapList.TryGetByName(folder, out Arcanum.Formats.World.MapListEntry map))
                    {
                        int areaId = map.Type == Arcanum.Formats.World.MapType.StartMap
                            ? NearestAreaInRange(GlobalTileOf(target).x, GlobalTileOf(target).y, safe: true)
                            : map.Area;
                        if (areaId > 0 && _gameAreas.TryGet(areaId, out Arcanum.Formats.World.Area area))
                        {
                            QueueTeleport(target, StartMapId, (int)area.TileX, (int)area.TileY, keepUnconscious: true);
                            moved = true;
                        }
                    }
                    if (!moved && target == _playerObject)
                        ShowHudWarning(MesLine(ref _spellMes, "mes/spell.mes", TeleportBlockedHereLine));
                    break;
                }
            }
        }

        private void TransformSpellTarget(MaintainedSpell run, WorldObject target, int species, int palette)
        {
            SpellTraitBinding original = run.Traits.Find(t => t.Target == target && t.Field == "art_num");
            if (species < 0)
            {
                if (original != null) { RestoreSpellTrait(original); run.Traits.Remove(original); }
                return;
            }
            if (original == null) run.Traits.Add(new SpellTraitBinding { Target = target, Field = "art_num", OriginalValue = unchecked((int)target.ArtId) });
            if ((target.CritterFlags2 & 0x400000) != 0) target.OriginalShapeArt ??= target.ArtId;
            UnequipSpellTarget(target);
            // tig_art_monster_id_create(species, armor0, shield0, weapon/current facing/anim, palette).
            target.ArtId = ((uint)ArtId.TypeMonster << 28) | ((uint)(species & 31) << 23) |
                (target.ArtId & 0x3FCFu) | ((uint)(palette & 3) << 4);
            ApplyShape(target, target.ArtId);
        }

        private void UnequipSpellTarget(WorldObject target)
        {
            if (target.Inventory == null) return;
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = WornItem(target, slot);
                if (!item || (item.ItemFlags & 0x20) != 0) continue;
                int location = FreeCellFor(item, target);
                if (location < 0 || !TrySetItemLocation(item, target, location)) DropSpellEquipment(target, slot);
            }
        }

        private void SetSpellArt(WorldObject target, uint art)
        {
            if (!target) return;
            target.SetArt(art);
            if (target == _playerObject && _playerCtrl) _playerCtrl.SetBaseArt(art);
            target.GetComponent<FollowerController>()?.RefreshArt();
            target.GetComponent<NpcCombatant>()?.RefreshArt();
            target.GetComponent<ScriptedMoveController>()?.RefreshArt();
        }

        private void RestoreSpellTrait(SpellTraitBinding trait)
        {
            if (!trait.Target) return;
            if (trait.Field == "art_num") RestoreShape(trait.Target, unchecked((uint)trait.OriginalValue));
        }

        private bool TrySpellUnlock(MaintainedSpell run, WorldObject target)
        {
            bool allowed = !IsCritter(run.Parent) || Casting.IsFateMaximized || target.LockDifficulty < 20 ||
                run.ParentAptitude >= target.LockDifficulty;
            if (!allowed) PlaySpellEyeCandy(target, 643);
            NotifyPropertyGuards(run.Parent, target, false, LoudnessLoud);
            return allowed;
        }

        private static void StopSpellFlight(WorldObject target)
        {
            target.CritterFlags &= ~(WorldObject.OcfFleeing | WorldObject.OcfSurrendered);
            target.FleeingFromOid = null;
        }

        private void OnSpellFlagChanged(MaintainedSpell run, WorldObject target, string field, uint mask, bool on)
        {
            if (!target) return;
            if (field == "obj_f_flags" && (mask & OfDontDraw) != 0 && target.Critter != null)
            {
                if (on) target.CritterFlags |= 0x40;
                else
                {
                    target.CritterFlags &= ~0x40;
                    if ((target.CritterFlags2 & 2) != 0 && !IsConcealed(FindNpcLeader(target)))
                        SetConcealedAlone(target, false);
                }
            }
            if (field == "obj_f_critter_flags")
            {
                if ((mask & WorldObject.OcfUndead) != 0)
                    WriteSpellObjectFlags(target, "obj_f_flags", on ? target.ObjectFlags | 0x20000000u : target.ObjectFlags & ~0x20000000u);
                if ((mask & WorldObject.OcfFleeing) != 0 && target.Type == ObjectType.Npc && !run.Restoring)
                {
                    StopSpellFlight(target);
                    if (on && run.Parent) FleeFrom(target, run.Parent);
                }
            }
            if (field != "obj_f_spell_flags") return;
            uint mirrored = 0;
            if ((mask & 1) != 0) mirrored |= target == _playerObject ? 0x40u : 0x240u;
            if ((mask & 0x80000) != 0) mirrored |= 0x80;
            if ((mask & 0x10000) != 0) mirrored |= 0x80000;
            if (mirrored != 0) WriteSpellObjectFlags(target, "obj_f_flags", on ? target.ObjectFlags | mirrored : target.ObjectFlags & ~mirrored);
            ApplyPermanentSpellState(target);
            if (target == _playerObject && (mask & 0x200) != 0) UpdateSpellVisibility();
            if ((mask & 0x00200000) != 0)
            {
                uint flags = on ? target.ObjectFlags | 0x00040000u : target.ObjectFlags & ~0x00040000u;
                WriteSpellObjectFlags(target, "obj_f_flags", flags);
                if (!on && !run.Restoring)
                    SpellHitRules.WaterWalkingRemoved(target.EnsureCritter(),
                        _worldState != null && _worldState.IsTerrainBlocked(LiveTileOf(target)));
            }
            if ((mask & 0x01010000) != 0 && on) WarpSpellTarget(target, LiveTileOf(target)); // entangle/stone stop movement
            if (target.EnsureCritter() is not NpcCharacter npc) return;
            if ((mask & 0x08000000) != 0)
            {
                if (on)
                {
                    if (!run.Restoring && run.Caster is PlayerCharacter && !target.IsSummoned)
                        AdjustReactionCore(target, run.Parent, -50, beforeControl: true);
                    FollowSpellCaster(run, npc);
                    StopSpellFlight(target);
                    target.CritterFlags |= (int)AiKos.OcfNoFlee;
                }
                else DisbandFollower(npc);
            }
            if ((mask & 0x00800000) != 0)
            {
                bool animal = (target.CritterFlags & WorldObject.OcfAnimal) != 0;
                if (!run.Restoring && run.Caster is PlayerCharacter && !animal) AdjustReaction(target, run.Parent, on ? 30 : -30);
                if (on) target.NpcFlags |= WorldObject.OnfKosOverride; // retail does not clear this bit at END
                if (animal && on && run.Caster?.Body) EndNpcHostility(target, run.Caster.Body);
            }
        }

        // Raw flags survive an invocation's retirement. Derive presentation from the whole mask so
        // removing one overlapping effect cannot reset a different effect's appearance.
        private void ApplyPermanentSpellState(WorldObject target)
        {
            if (!target) return;
            if (target.Critter != null)
            {
                target.Critter.Status.Blind = (target.CritterFlags & 0x80) != 0;
                target.Critter.Status.CrippledArm = (target.CritterFlags & 0x300) != 0;
                target.Critter.Status.CrippledLeg = (target.CritterFlags & 0x400) != 0;
            }
            target.transform.localScale = Vector3.one * ((target.SpellFlags & 0x00080000) != 0 ? 0.5f : 1f);
            RefreshSpellVisibility(target);
        }

        private bool _canSeeInvisible;
        private bool SeesInvisible => _playerObject && ((_playerObject.SpellFlags & 0x200) != 0 ||
            _playerObject.Critter?.Stats.Effective(Stat.Perception) >= 20);

        private void UpdateSpellVisibility()
        {
            bool detects = SeesInvisible;
            if (detects == _canSeeInvisible) return;
            _canSeeInvisible = detects;
            foreach (WorldObject obj in SpellWorldObjects())
                if (obj && ((obj.ObjectFlags & 0x200) != 0 || (obj.SpellFlags & 1) != 0)) RefreshSpellVisibility(obj);
        }

        private void RefreshSpellVisibility(WorldObject target)
        {
            if (!target.View) return;
            bool invisible = (target.ObjectFlags & 0x200) != 0 || (target.SpellFlags & 1) != 0;
            target.View.enabled = !target.Off && (target.ObjectFlags & 0x100) == 0 &&
                (!invisible || target == _playerObject || SeesInvisible);
            Color tint = target.View.color;
            tint.a = (target.ObjectFlags & 0x40) != 0 || (target.SpellFlags & 1) != 0 ? 0.5f : 1f;
            target.View.color = tint;
        }

        private void FollowSpellCaster(MaintainedSpell run, NpcCharacter npc)
        {
            if (!npc.Body || !run.Caster?.Body) return;
            StopAttacking(npc.Body);
            NpcCombatant enemy = npc.Body.GetComponent<NpcCombatant>();
            if (enemy) Destroy(enemy);
            FollowCritter(npc, run.Caster.Body, force: true, restoring: run.Restoring);
            _sim?.Register(npc);
        }

        private void IdentifySpellTarget(MaintainedSpell run, WorldObject target)
        {
            if (!target || run.Caster != LocalCritter) return;
            if (target.EnsureCritter() is Critter critter)
            {
                OpenGameplaySheet(critter, inspect: true);
            }
            else if (target.Type == ObjectType.Container)
            {
                // sub_572640 / inven_ui_create (inven_ui.c:700, :1082): a container that fills on its
                // first opening does so for See Contents too, and its restock is armed.
                if ((target.ContainerFlags & SpawnOnce) != 0) GenerateInventory(target);
                ArmRestock(target);
                UI.InventoryWindow inventory = _windows ? _windows.OpenWindow<UI.InventoryWindow>() : null;
                if (inventory) inventory.OpenInspect(target);
            }
            else
            {
                ScriptFile script = target.ExamineScriptNum > 0 ? _scriptDb?.Get(target.ExamineScriptNum) : null;
                if (script != null && !RunScriptCore(script, run.Caster.Body, target, Sap.Examine, target.ExamineScriptNum, 0)) return;
                if (Hud) Hud.SetRollover(BuildRollover(target));
            }
        }

        private void CorrodeSpellEquipment(MaintainedSpell run, WorldObject target, int amount)
        {
            var damage = new int[Weapon.DamageTypeCount];
            damage[0] = amount;
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = WornItem(target, slot);
                if (item) ApplyObstacleDamage(run.Parent, run.ResponsibleActor, item, damage, true);
            }
        }

        private void DamageSpellObject(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (!target) return;
            bool fullHealth = (component.DamageFlags & 5) != 0;
            int amount = fullHealth ? 0 : component.Scaled && run.Caster != null ?
                SpellRules.ScaledAmount(component.Min, component.Max, run.ParentAptitude) :
                Casting.Rng.Next(component.Min, Math.Max(component.Min, component.Max) + 1);
            var damage = new int[Weapon.DamageTypeCount];
            int reduced = Mathf.Max(0, SpellRules.ReduceDamage(amount, run.CurrentReduction));
            if (component.DamageType == 5) damage[0] = reduced / 3;
            else damage[Mathf.Clamp(component.DamageType, 0, damage.Length - 1)] = reduced;
            // The thrown item's ground location is the spell parent. Its thrower remains the attributed attacker.
            WorldObject parent = run.SourceObject ? run.Parent : null;
            WorldObject responsible = run.ResponsibleActor ? run.ResponsibleActor : parent;
            ApplyObstacleDamage(parent, responsible, target, damage, true, (component.DamageFlags & 0x01000000) != 0, fullHealth);
            if (target && (target.ObjectFlags & 1u) == 0) PlaySpellEyeCandy(run, SpellFxType.Damage, target, null, false);
        }

        private void ApplySpellDamageConditions(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            Critter critter = target.EnsureCritter();
            if (critter == null || target.IsDead || target.Invulnerable) return;
            uint flags = component.DamageFlags;
            if ((flags & 0x2000) != 0) DropSpellEquipment(target, EquipmentSlots.Weapon, nearby: true);
            if ((flags & 0x40) != 0 && (flags & 0x180) == 0) StunSpellTarget(target);
            if ((flags & 0x180) != 0) KnockSpellTargetDown(target);
            if ((flags & 0x100) != 0 && !CombatStats.IsUnconscious(critter))
                critter.Stats.FatigueDamage = critter.Stats.MaxFatigue + Casting.Rng.Next(10, 21);
            WorldObject attacker = run.ResponsibleActor ? run.ResponsibleActor : run.Parent;
            if ((flags & 0x1000) != 0)
            {
                Effect scar = Casting.EffectNumberResolver?.Invoke(50, 0);
                if (scar != null)
                {
                    scar.Id = 50;
                    scar.Cause = EffectCause.Injury;
                    critter.Effects.Add(scar);
                    CombatStatus.Inflict(critter, attacker, InjuryKind.Scar);
                }
            }
            if ((flags & 0x200) != 0) CombatStatus.Inflict(critter, attacker, InjuryKind.Blind);
            if ((flags & 0x400) != 0) CombatStatus.Inflict(critter, attacker, InjuryKind.Arm);
            if ((flags & 0x800) != 0) CombatStatus.Inflict(critter, attacker, InjuryKind.Leg);
        }

        private void DropSpellEquipment(WorldObject holder, int slot, bool nearby = false)
        {
            WorldObject item = holder.Inventory?.Find(candidate => candidate && candidate.InvLocation == EquipmentSlots.LocOf(slot));
            if (!item || (item.ItemFlags & 0x20) != 0) return;
            Vector2Int tile = nearby ? FindDisplacementTile(LiveTileOf(holder), Casting.Rng.Next(2, 5)) : LiveTileOf(holder);
            if (!InventoryOperations.Drop(item, tile, () => item.ObjectFlags &= ~0x100u)) return;
            if (holder.Type == ObjectType.Npc) holder.NpcFlags |= item.Type == ObjectType.Weapon ? 0x02000000 : item.Type == ObjectType.Armor ? 0x04000000 : 0;
            if (holder == _playerObject && _playerCtrl) _playerCtrl.ApplyEquipment(holder);
            holder.GetComponent<FollowerController>()?.RefreshArt();
            holder.GetComponent<NpcCombatant>()?.RefreshArt();
            _events?.Items.RaiseMoved(item, holder, ItemMove.Drop);
        }

        private void StunSpellTarget(WorldObject target)
        {
            Critter critter = target.EnsureCritter();
            if (critter == null || critter.Status.IsStunned) return;
            uint art = CritterArtResolver.WithAnimRotation(target.ArtId, 23, CritterArtResolver.RotationOf(target.ArtId));
            if (!TryLoadCombatAnim(art, out Sprite[] frames, out float fps) || frames.Length == 0) return;
            int cycles = (20 - critter.Stats.Effective(Stat.Constitution)) / 2;
            float cycleSeconds = frames.Length * CombatAnimationRate.FrameMilliseconds(art, (int)fps,
                CombatStats.Speed(critter), target.SpellFlags) / 1000f;
            critter.Status.ApplyStunCycles(cycles, cycleSeconds);
            target.CritterFlags |= 0x20;
            _sim?.Register(critter);
            WarpSpellTarget(target, LiveTileOf(target));
            if (Combat.Mode == CombatMode.TurnBased && Combat.Current == critter) Combat.EndTurn();
            SpriteFrameAnimator animator = target.GetComponent<SpriteFrameAnimator>();
            if (!animator) animator = target.gameObject.AddComponent<SpriteFrameAnimator>();
            void Next()
            {
                if (!target || target.IsDead) return;
                if (critter.Status.IsStunned) animator.PlayOnce(frames, fps, null, Next, artId: art);
                else
                {
                    critter.Status.ClearStun();
                    target.CritterFlags &= ~0x20;
                    SetSpellArt(target, CritterArtResolver.WithAnimRotation(target.ArtId, 0, CritterArtResolver.RotationOf(target.ArtId)));
                }
            }
            animator.PlayOnce(frames, fps, null, Next, artId: art);
        }

        private void HealSpellTarget(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (!target) return;
            Critter critter = target.EnsureCritter();
            uint flags = component.DamageFlags;
            if (critter == null) return; // native combat_heal only accepts critters
            if ((flags & (2 | 0x00400000)) != 0 && (target.IsDead || critter.Stats.Hp <= 0))
            {
                bool reanimate = (flags & 0x00400000) != 0;
                bool blocked = (target.CritterFlags & (reanimate ? 0x00800000 : 0x01000000)) != 0;
                ScriptFile script = target.ResurrectScriptNum > 0 ? _scriptDb?.Get(target.ResurrectScriptNum) : null;
                if ((script != null && !RunScriptCore(script, run.Caster?.Body, target, Sap.Resurrect, target.ResurrectScriptNum, 0)) || blocked)
                {
                    ShowHudWarning(MesLine(ref _spellMes, "mes/spell.mes", 605));
                    if (target) PlaySpellEyeCandy(target, 643);
                    return;
                }
                if (!target) return;
                StopSpellFlight(target);
                target.IsDead = false;
                CancelBodyDecay(target);
                target.ObjectFlags &= ~0x404u; // OF_FLAT | OF_NO_BLOCK
                target.CritterFlags &= ~0x20;
                critter.Stats.FatigueDamage = 10;
                OnCritterLifeChange(target, run);
                critter.Status.ClearStun();
                NpcCombatant brain = target.GetComponent<NpcCombatant>();
                if (brain) brain.enabled = true;
                // combat.c:2170: one raised by a player thinks at least 70 of it — unless it hated it.
                if (critter is NpcCharacter && run.Caster is PlayerCharacter raiser && raiser.Body)
                {
                    int shown = GetReaction(target, raiser.Body);
                    if (shown > 0 && shown < 70) AdjustReaction(target, raiser.Body, 70 - shown);
                }
                critter.Stats.HpDamage = Math.Min(critter.Stats.HpDamage, Math.Max(0, critter.Stats.MaxHp - 1));
                target.HpDamage = critter.Stats.HpDamage;
                target.ArtId = CritterArtResolver.WithAnimRotation(target.ArtId, 0, CritterArtResolver.RotationOf(target.ArtId));
                target.SetArt(target.ArtId);
                RestoreRevivedFollower(target);
                _sim?.Register(critter);
            }
            if ((flags & 0x40) != 0) critter.Status.ClearStun();
            if ((flags & 0x80) != 0) critter.Status.ProneTime = 0;
            if ((flags & (1 | 0x200)) != 0) { target.CritterFlags &= ~0x80; critter.Status.Blind = false; }
            if ((flags & (1 | 0x400)) != 0) { target.CritterFlags &= ~0x300; critter.Status.CrippledArm = false; }
            if ((flags & (1 | 0x800)) != 0) { target.CritterFlags &= ~0x400; critter.Status.CrippledLeg = false; }
            if ((flags & (1 | 0x1000)) != 0)
            {
                var effects = new List<Effect>(critter.Effects.Active);
                int removed = 0;
                foreach (Effect effect in effects)
                    if (effect.Cause == EffectCause.Injury && removed++ < 5) critter.Effects.Remove(effect);
            }
        }

        private sealed class CastAttempt
        {
            public MaintainedSpell Run;
            public SpellVfx Visual;
            public Action Stop;
            public bool Released;
        }

        private readonly Dictionary<Critter, CastAttempt> _castingSpells = new Dictionary<Critter, CastAttempt>();

        private void ClearCastAttempts()
        {
            _waitingSpells.Clear();
            _spellGoals.Clear();
            foreach (CastAttempt attempt in new List<CastAttempt>(_castingSpells.Values))
            {
                attempt.Stop?.Invoke();
                if (!attempt.Released) Casting.Maintenance?.End(attempt.Run);
            }
            _castingSpells.Clear();
        }

        // AG_ATTEMPT_SPELL releases at the casting art's action frame. The actor remains
        // occupied through the last frame even if the invocation finishes immediately.
        private bool BeginCastAttempt(MaintainedSpell run, float elapsed)
        {
            Critter caster = run.Caster;
            WorldObject source = run.Parent;
            SpellFx fx = run.Spell.CastingFx;
            if (!source || _vfx == null || fx == null || !IsCastingSpell(caster) || _castingSpells.ContainsKey(caster)) return false;
            (Sprite[] frames, float fps) = ResolveFx(fx);
            if (frames == null || frames.Length == 0 || fps <= 0) return false;
            int actionFrame = _art.File(fx.ArtPath).ActionFrame;
            (Sprite[] back, float backFps) = ResolveSpellArt(fx.BackArtPath, fx.Palette);
            var attempt = new CastAttempt { Run = run };
            _castingSpells.Add(caster, attempt);
            run.OnEnded += Interrupt;
            attempt.Stop = _vfx.PlayFx(source.transform.position, SpellVfxPlayer.CollegeColor(run.Spell.College),
                fx, frames, fps, back, backFps, source.transform, playSound: false, lightSprite: SpellLightSprite(fx),
                onFinished: Complete, onFrame: frame => { if (frame == actionFrame) Release(); },
                elapsed: elapsed, onStarted: visual => attempt.Visual = visual);
            if (actionFrame == 0) Release();
            return true;

            void Interrupt()
            {
                attempt.Stop?.Invoke();
                _castingSpells.Remove(caster);
                FinishSpellGoal(caster, interrupted: true);
            }

            void Release()
            {
                if (attempt.Released || run.Ended || !run.PendingBegin) return;
                if (!source || !caster.Body || caster.Body.IsDead || CombatStats.IsUnconscious(caster) || run.InterruptDelay > 0)
                {
                    Casting.Maintenance.End(run);
                    return;
                }
                attempt.Released = true;
                run.OnEnded -= Interrupt;
                if (!LaunchSpell(run, false)) Casting.ResumeBegin(run);
            }

            void Complete()
            {
                Release();
                if (_castingSpells.TryGetValue(caster, out CastAttempt current) && current == attempt)
                {
                    _castingSpells.Remove(caster);
                    FinishSpellGoal(caster);
                }
            }
        }

        private bool BeginSpellWorldPresentation(MaintainedSpell run)
        {
            if (run == null || !run.Parent) return false;
            if (run.WorldAction && run.ItemTrigger == 0 && BeginCastAttempt(run, 0f)) return true;
            PlaySpellEyeCandy(run, SpellFxType.Casting, run.Parent, null, false);
            return LaunchSpell(run, false);
        }

        private bool LaunchSpell(MaintainedSpell run, bool restoring)
        {
            WorldObject source = run.Parent;
            if (!source) return false;
            if (!restoring) PlaySpellEyeCandy(run, SpellFxType.SecondaryCasting, source, null, false);
            SpellFx projectile = run.Spell.ProjectileFx;
            if (projectile == null || _vfx == null) return false;
            (Sprite[] frames, float fps) = ResolveFx(projectile);
            (Sprite[] back, float backFps) = ResolveSpellArt(projectile.BackArtPath, projectile.Palette);
            Vector3 to = run.TargetObject ? run.TargetObject.transform.position :
                IsoProjection.TileToWorld(run.TargetTile?.x ?? 0, run.TargetTile?.y ?? 0, PixelsPerUnit);
            Vector2Int destination = run.TargetObject ? LiveTileOf(run.TargetObject) : run.TargetTile ?? LiveTileOf(source);
            Vector2Int delta = destination - LiveTileOf(source);
            int samples = SpellVfx.SpellFlightSamples(delta);
            if (run.ProjectileTicks <= 0)
            {
                if (samples == 0) return false;
                if (samples < 0)
                {
                    Casting.Maintenance.End(run); // failed path, no BEGIN
                    return true;
                }
                run.ProjectileTicks = SpellVfx.SpellFlightTicks(delta, projectile.ProjectileSpeed);
            }
            float duration = SpellVfx.SpellFlightDuration(run.ProjectileTicks, fps);
            Action stop = _vfx.ProjectileFx(source.transform.position, to, SpellVfxPlayer.CollegeColor(run.Spell.College),
                projectile, frames, fps, () => Casting.ResumeBegin(run), back, backFps, SpellLightSprite(projectile), !restoring,
                duration, run.ProjectileElapsed, fraction => { run.ProjectileElapsed = fraction * duration; return false; }, samples);
            run.OnEnded += stop; // cancellation before impact must not execute BEGIN
            return true;
        }

        private Sprite SpellLightSprite(SpellFx fx)
        {
            if (fx.LightArtNumber < 0 || _vfs == null) return null;
            _spellLightNames ??= LoadMesIfExists("art/light/light.mes");
            string name = _spellLightNames?.Get(fx.LightArtNumber)?.Trim();
            string path = string.IsNullOrEmpty(name) ? null : "art/light/" + name + ".art";
            return path != null && _vfs.Exists(path) ? GetSprite(path) : null;
        }

        private void PlaySpellEyeCandy(MaintainedSpell run, int slot, WorldObject target, string play, bool remove,
            bool restoring = false, SpellVisualRecord savedVisual = null)
        {
            if (slot < 0 || slot >= run.Spell.Fx.Length) return;
            if (run.ForcedEnd && !remove)
            {
                if (HasPlayFlag(play, "End_Callback") || HasPlayFlag(play, "Callback")) run.AwaitingCallback = true;
                return;
            }
            SpellFx fx = run.Spell.Fx[slot];
            if (!remove && fx != null && fx.ArtNumber >= 0 && HasPlayFlag(play, "Check_Already"))
                foreach (SpellVisual visual in _spellVisuals)
                    if (visual.Run == run && visual.Target == target && visual.Playback &&
                        run.Spell.Fx[visual.Saved.Slot]?.ArtNumber == fx.ArtNumber) return;

            bool noId = HasPlayFlag(play, "No_ID");
            bool callback = HasPlayFlag(play, "Callback"), endCallback = HasPlayFlag(play, "End_Callback");
            SpellVisual pending = null;
            if (remove || !HasPlayFlag(play, "Stack"))
                foreach (SpellVisual visual in _spellVisuals.ToArray())
                    if ((noId || visual.Run == run) && visual.Target == target &&
                        visual.Saved.Spell == run.Spell.Id && visual.Saved.Slot == slot)
                    {
                        // animfx_add gives CALLBACK and END_CALLBACK independent goals. Replacing
                        // the former loses its reveal and leaves the hidden object untargetable.
                        if (!remove && endCallback && visual.Run == run && HasPlayFlag(visual.Saved.Play, "Callback"))
                        {
                            pending = visual;
                            continue;
                        }
                        visual.Stop?.Invoke();
                        _spellVisuals.Remove(visual);
                    }
            if (remove) return;
            bool destroy = HasPlayFlag(play, "Destroy");
            void Complete()
            {
                // Both players can finish in the same frame, in either Unity update order.
                if (pending != null && _spellVisuals.Remove(pending))
                {
                    pending.Stop?.Invoke();
                    pending.Complete?.Invoke();
                }
                if (callback || endCallback) Casting.Callback(run, endCallback);
                if (destroy) CompleteDestructionGoal(target);
            }
            if (callback || endCallback) run.AwaitingCallback = true;
            if (fx == null || _vfx == null)
            {
                if (callback || endCallback || destroy)
                {
                    if (_sim) _sim.Delay(0, Complete);
                    else Complete();
                }
                return;
            }
            (Sprite[] frames, float fps) = ResolveFx(fx);
            (Sprite[] back, float backFps) = ResolveSpellArt(fx.BackArtPath, fx.Palette);
            bool loop = fx.Loops && !callback && !endCallback && !HasPlayFlag(play, "Reverse");
            bool hazard = IsHazardGoal(play) && fx.Animates && fx.Layer != SpellFxLayer.Background && frames != null;
            var state = new SpellVisual
            {
                Run = run,
                Target = target,
                Complete = Complete,
                FireGoal = hazard,
                Saved = new SpellVisualRecord
                {
                    TargetOid = target ? target.Oid : null,
                    SourceOid = run.SourceObject ? run.SourceObject.Oid : null,
                    Spell = run.Spell.Id,
                    Map = _mapFolder,
                    Slot = slot,
                    Play = play,
                    Loop = loop,
                    GlobalX = run.TargetTile?.x + (_worldDeltas?.RenderOrigin.x ?? 0),
                    GlobalY = run.TargetTile?.y + (_worldDeltas?.RenderOrigin.y ?? 0)
                },
            };
            if (savedVisual != null) state.Saved = savedVisual.Clone();
            _spellVisuals.Add(state);
            Vector3 position = target ? target.transform.position :
                IsoProjection.TileToWorld(run.TargetTile?.x ?? 0, run.TargetTile?.y ?? 0, PixelsPerUnit);
            state.Stop = _vfx.PlayFx(position, SpellVfxPlayer.CollegeColor(run.Spell.College), fx, frames, fps,
                back, backFps, target ? target.transform : null, loop,
                playSound: !restoring && slot != SpellFxType.Casting, lightSprite: SpellLightSprite(fx),
                onFinished: () =>
                {
                    _spellVisuals.Remove(state);
                    Complete();
                }, reverse: HasPlayFlag(play, "Reverse"), randomStart: HasPlayFlag(play, "Random_Start"),
                onFrame: hazard ? frame =>
                    { if (frame % 3 == 1) ApplySpellHazardDamage(state, HasPlayFlag(play, "Ice_Dmg")); }
            : null,
                elapsed: savedVisual?.Elapsed ?? 0f, onStarted: playback => state.Playback = playback,
                stack: HasPlayFlag(play, "Stack") && (savedVisual == null || savedVisual.Elapsed == 0f));
            if (state.Stop == null) _spellVisuals.Remove(state); // full native subgoal stack
            // animfx ownership is independent of the VM lifetime. END removes authored slots; an
            // instant invocation may retire while its impact or permanent corpse overlay still plays.
        }

        private void CompleteDestructionGoal(WorldObject target)
        {
            if (!target || target == _playerObject || (target.ObjectFlags & 1) != 0) return;
            DestroyObject(target);
            if (!target || (target.ObjectFlags & 1) == 0) return; // SAP_DESTROY can veto removal.
            if (target.Blocks) _worldState?.Unblock(target.Tile);
            if (target.Critter == null) return;
            CancelBodyDecay(target);
            Combat?.Leave(target.Critter);
            _party?.Remove(target.Critter);
            _sim?.Unregister(target.Critter);
        }

        // Ice_Dmg (0x240) shares Fire_Dmg's goal bit but selects the normal damage channel.
        internal static bool IsHazardGoal(string play) => (HasPlayFlag(play, "Fire_Dmg") || HasPlayFlag(play, "Ice_Dmg"))
            && !HasPlayFlag(play, "Callback") && !HasPlayFlag(play, "End_Callback") && !HasPlayFlag(play, "Reverse");

        private sealed class SceneryFire
        {
            public WorldObject Body;
            public int Frames, Fps;
        }

        private readonly List<SceneryFire> _sceneryFires = new List<SceneryFire>();

        private void TrackSceneryFire(WorldObject obj)
        {
            if (obj.Type != ObjectType.Scenery || !SceneryHasFireGoal(obj)) return;
            foreach (SceneryFire fire in _sceneryFires) if (fire.Body == obj) return;
            ArtFile art = _art.File(ResolveObjectArt(obj.ArtId));
            if (art == null || art.FramesPerRotation <= 1) return;
            _sceneryFires.Add(new SceneryFire { Body = obj, Frames = art.FramesPerRotation, Fps = art.Fps > 0 ? art.Fps : 8 });
        }

        // AGupdateAnimLoopAnim advances the scenery goal even when the sprite animator is disabled.
        private void TickSceneryFire(float dt)
        {
            for (int i = _sceneryFires.Count - 1; i >= 0; i--)
            {
                SceneryFire fire = _sceneryFires[i];
                WorldObject obj = fire.Body;
                if (!obj || obj.IndexedWorld != _worldState || (obj.SceneryFlags & 0x11) != 0x10)
                {
                    _sceneryFires.RemoveAt(i);
                    continue;
                }
                if (obj.Off || (obj.ObjectFlags & 3) != 0 || (obj.SpellFlags & 0x10000) != 0) continue;
                int before = (int)obj.FireFrame;
                float next = obj.FireFrame + dt * fire.Fps;
                obj.FireFrame = next % fire.Frames;
                for (int frame = before + 1; frame <= (int)next && obj && obj.IndexedWorld == _worldState; frame++)
                    if (frame % fire.Frames % 3 == 1)
                        ApplyHazardDamage(obj, null, false, ref obj.LastFireTurn);
            }
        }

        private void ApplySpellHazardDamage(SpellVisual visual, bool ice)
            => ApplyHazardDamage(visual.Target, visual.Run.Parent, ice, ref visual.Saved.LastDamageTurn);

        // 0x42A720. Scenery loops have a null parent. Eye candy supplies the invocation parent.
        private void ApplyHazardDamage(WorldObject hazard, WorldObject source, bool ice, ref long lastTurn)
        {
            if (!hazard || _worldState == null) return;
            Vector2Int tile = LiveTileOf(hazard);
            var victims = new List<WorldObject>();
            void Include(WorldObject obj)
            {
                if (obj && !obj.Off && !obj.IsDead && (IsCritter(obj) || IsItem(obj.Type)) &&
                    LiveTileOf(obj) == tile && !victims.Contains(obj)) victims.Add(obj);
            }
            List<WorldObject> onTile = _worldState.ObjectsAt(tile);
            if (onTile != null) foreach (WorldObject obj in onTile) Include(obj);
            Include(_playerObject);
            // Moving actors can still be indexed at their previous tile.
            if (_sim) foreach (Critter actor in _sim.Active) Include(actor.Body);
            if (victims.Count == 0) return;
            int aptitude = source ? source.EnsureCritter()?.MagickAptitude ?? 0 : 0;
            int amount = (ice ? 1 : 3) + (aptitude > 0 ? 5 * aptitude / 100 - 1 : 0);
            bool spentTurn = false;
            foreach (WorldObject victim in victims)
            {
                if (!victim || victim.IsDead) continue;
                bool friendly = source == victim || SpellPcLeader(victim) == source;
                int damage = amount;
                if (!friendly)
                {
                    if (source) RespondToAttack(source, victim);
                    if (!Combat.TurnBasedActive || lastTurn == Combat.TurnSequence)
                        continue;
                    damage *= 2;
                    spentTurn = true;
                }
                Critter critter = victim.EnsureCritter();
                var damages = new int[Weapon.DamageTypeCount];
                damages[ice ? (int)DamageType.Normal : (int)DamageType.Fire] = damage;
                if (critter != null)
                {
                    CombatStats.TryApplyDamage(critter, damages, out _, source ? source.EnsureCritter() : null, damageSource: hazard);
                    if (CombatStats.IsDead(critter)) FinalizeSpellDeath(critter, source);
                }
                else ApplyObstacleDamage(hazard, source, victim, damages, true);
            }
            if (spentTurn) lastTurn = Combat.TurnSequence;
        }

        private static bool HasPlayFlag(string play, string flag)
        {
            if (play == null) return false;
            foreach (string value in play.Split('|'))
                if (string.Equals(value.Trim(), flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void CaptureSpellWorldRun(MaintainedSpell run, ActiveSpellRecord record)
        {
            if (run.PendingBegin && run.Caster != null && _castingSpells.TryGetValue(run.Caster, out CastAttempt attempt)
                && attempt.Run == run && !attempt.Released && attempt.Visual)
                record.CastElapsed = attempt.Visual.Elapsed;
            record.Visuals.Clear();
            foreach (SpellVisual visual in _spellVisuals)
                if (visual.Run == run) record.Visuals.Add(CaptureSpellVisual(visual));
        }

        private void RestoreSpellWorldRun(MaintainedSpell run, ActiveSpellRecord record)
        {
            foreach (SpellTraitRecord trait in record.Traits)
                if (trait.Field == "art_num" && trait.AppliedValue.HasValue)
                    ApplyShape(FindSpellObject(trait.TargetOid), unchecked((uint)trait.AppliedValue.Value));
            bool wasRestoring = run.Restoring;
            run.Restoring = true;
            foreach (SpellFlagBinding flag in run.OwnedFlags)
                OnSpellFlagChanged(run, flag.Target, flag.Field, flag.Mask, true);
            run.Restoring = wasRestoring;
            if (run.PendingBegin)
            {
                if (record.CastElapsed.HasValue && run.Caster != null && !IsCastingSpell(run.Caster) && PushSpellGoal(run.Caster))
                {
                    if (BeginCastAttempt(run, record.CastElapsed.Value)) return;
                    PopSpellGoal(run.Caster);
                }
                if (!LaunchSpell(run, restoring: !record.CastElapsed.HasValue)) Casting.ResumeBegin(run);
                return;
            }
            if (record.Visuals.Count > 0)
                foreach (SpellVisualRecord visual in record.Visuals)
                {
                    WorldObject target = visual.TargetOid == _playerObject?.Oid ? _playerObject : _worldState?.ByOid(visual.TargetOid);
                    PlaySpellEyeCandy(run, visual.Slot, target, visual.Play, false, restoring: true, savedVisual: visual);
                }
            else if (run.AwaitingCallback) _sim?.Delay(0, () => Casting.Callback(run, run.Ending));
        }
        private SpellVisualRecord CaptureSpellVisual(SpellVisual visual)
        {
            SpellVisualRecord saved = visual.Saved.Clone();
            if (visual.Playback) saved.Elapsed = visual.Playback.Elapsed;
            if (visual.Target)
            {
                saved.TargetOid = SpellObjectIdentity(visual.Target);
                saved.Map = _mapFolder; // live visuals follow travelling party bodies onto their current map
            }
            if (visual.Run.SourceObject) saved.SourceOid = SpellObjectIdentity(visual.Run.SourceObject);
            return saved;
        }

        private List<SpellVisualRecord> CaptureStandaloneSpellVisuals()
        {
            var saved = new List<SpellVisualRecord>();
            foreach (SpellVisualRecord pending in _pendingSpellVisuals)
                if (!_spellVisuals.Exists(live => live.Run.Ended && live.Target &&
                    live.Target.Oid == pending.TargetOid && live.Saved.Spell == pending.Spell && live.Saved.Slot == pending.Slot))
                    saved.Add(pending.Clone());
            foreach (SpellVisual visual in _spellVisuals)
                if (visual.Run.Ended && visual.Saved.Loop && visual.Target)
                    saved.Add(CaptureSpellVisual(visual));
            return saved;
        }

        private void QueueStandaloneSpellVisuals(List<SpellVisualRecord> saved)
        {
            _pendingSpellVisuals.Clear();
            if (saved != null)
                foreach (SpellVisualRecord visual in saved) _pendingSpellVisuals.Add(visual.Clone());
        }

        private void RestorePendingStandaloneSpellVisuals()
        {
            for (int i = _pendingSpellVisuals.Count - 1; i >= 0; i--)
            {
                SpellVisualRecord saved = _pendingSpellVisuals[i];
                if (saved.Map != _mapFolder) continue;
                WorldObject target = FindSpellObject(saved.TargetOid), source = FindSpellObject(saved.SourceOid);
                Spell spell = FindSpell(saved.Spell);
                if (!target || spell == null) continue;
                bool exists = _spellVisuals.Exists(v => v.Run.Ended && v.Target == target &&
                    v.Saved.Spell == saved.Spell && v.Saved.Slot == saved.Slot);
                if (!exists)
                {
                    var run = new MaintainedSpell
                    {
                        Spell = spell,
                        TargetObject = target,
                        Caster = source ? source.EnsureCritter() : null,
                        SourceObject = source,
                        Ended = true
                    };
                    if (saved.GlobalX.HasValue && saved.GlobalY.HasValue)
                        run.TargetTile = new Vector2Int(saved.GlobalX.Value, saved.GlobalY.Value) - (_worldDeltas?.RenderOrigin ?? default);
                    PlaySpellEyeCandy(run, saved.Slot, target, saved.Play, false, restoring: true, savedVisual: saved);
                }
                _pendingSpellVisuals.RemoveAt(i);
            }
        }
    }
}
