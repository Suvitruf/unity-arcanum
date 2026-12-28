using System;
using System.Collections;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What the spells ask of the world (SpellTargets, SpellCasts, SpellPictures, SpellEffects, SpellLook, Hazards), and what is
    // made at run time.
    public sealed partial class ArcanumSectorDemo : ISpellWorld
    {
        LoadedMap ISpellWorld.Map => _map;

        Vector2Int ISpellWorld.RenderOrigin => _worldDeltas?.RenderOrigin ?? default;

        bool ISpellWorld.IsLeaving => _pendingJump.HasValue;

        ICombatConditionHost ISpellWorld.Conditions => this;

        WorldSimulation ISpellWorld.Simulation => _sim;

        PlayerController ISpellWorld.Walker => _playerCtrl;

        WorldObject ISpellWorld.Find(string oid) => FindSpellObject(oid);

        string ISpellWorld.IdentityOf(WorldObject obj) => SpellObjectIdentity(obj);

        Vector2Int ISpellWorld.LiveTileOf(WorldObject obj) => LiveTileOf(obj);

        int ISpellWorld.FacingOf(WorldObject critter) => FacingOf(critter);

        WorldObject ISpellWorld.LeaderOf(WorldObject npc) => FindNpcLeader(npc);

        Vector2Int ISpellWorld.FindDisplacementTile(Vector2Int anchor, int maxDistance) => FindDisplacementTile(anchor, maxDistance);

        WorldObject ISpellWorld.Spawn(int prototype, Vector2Int tile, int palette) => SpawnSpellObject(prototype, tile, palette);

        void ISpellWorld.WriteFlags(WorldObject obj, string field, uint flags) => WriteSpellObjectFlags(obj, field, flags);

        void ISpellWorld.DamageThing(WorldObject attacker, WorldObject responsible, WorldObject target, int[] damage, bool ranged,
            bool ignoresResistance, bool fullHealth)
            => ApplyObstacleDamage(attacker, responsible, target, damage, ranged, ignoresResistance, fullHealth);

        void ISpellWorld.AlarmOwners(WorldObject offender, WorldObject property) => NotifyPropertyGuards(offender, property, false, LoudnessLoud);

        void ISpellWorld.ShowArt(WorldObject obj, uint art) => SetSpellArt(obj, art);

        void ISpellWorld.PutMissile(SpriteRenderer picture, Vector3 at) => PutMissile(picture, at);

        WorldObject ISpellWorld.WornItem(WorldObject holder, int slot) => WornItem(holder, slot);

        void ISpellWorld.WieldBest(WorldObject holder, int slot) => WieldBest(holder, null, slot);

        void ISpellWorld.RefreshEquipment(WorldObject holder) => RefreshWornGear(holder);

        void ISpellWorld.Warp(WorldObject obj, Vector2Int tile) => WarpSpellTarget(obj, tile);

        void ISpellWorld.KnockDown(WorldObject critter) => KnockDown(critter);

        void ISpellWorld.SetConcealed(WorldObject critter, bool isConcealed) => SetConcealedAlone(critter, isConcealed);

        void ISpellWorld.Kill(Critter target, WorldObject killer) => FinalizeSpellDeath(target, killer);

        void ISpellWorld.CancelDecay(WorldObject body) => CancelBodyDecay(body);

        void ISpellWorld.Relist(WorldObject body) => Relist(body);

        void ISpellWorld.TellLifeChanged(WorldObject body, MaintainedSpell cause) => OnCritterLifeChange(body, cause);

        void ISpellWorld.RestoreRevivedFollower(WorldObject body) => RestoreRevivedFollower(body);

        void ISpellWorld.FloatOver(WorldObject over, string text, Color color) => FloatOver(over, text, color);

        void ISpellWorld.AdjustReaction(WorldObject npc, WorldObject pc, int delta, bool beforeControl)
            => AdjustReactionCore(npc, pc, delta, beforeControl);

        void ISpellWorld.RespondToAttack(WorldObject attacker, WorldObject victim) => RespondToAttack(attacker, victim);

        void ISpellWorld.Engage(WorldObject npc, WorldObject attacker) => EngageNpc(npc, attacker);

        void ISpellWorld.RememberCombatFocus(WorldObject actor, WorldObject target) => RememberCombatFocus(actor, target);

        void ISpellWorld.RememberAttack(WorldObject attacker, WorldObject victim, bool isAccidental) => RememberAttack(attacker, victim, isAccidental);

        void ISpellWorld.EndHostility(WorldObject actor, WorldObject opponent) => EndNpcHostility(actor, opponent);

        void ISpellWorld.FleeFrom(WorldObject npc, WorldObject danger) => FleeFrom(npc, danger);

        bool ISpellWorld.CanTeleportFrom(WorldObject obj) => CanTeleportFrom(obj);

        void ISpellWorld.PickTeleport(Spell spell, WorldObject source) => BeginTeleportationCast(spell, source);

        void ISpellWorld.QueueTeleport(WorldObject obj, int mapId, int x, int y) => QueueTeleport(obj, mapId, x, y, keepUnconscious: true);

        ScriptFile ISpellWorld.ScriptOf(int number) => _scriptDb?.Get(number);

        bool ISpellWorld.RunScript(ScriptFile script, WorldObject triggerer, WorldObject attachee, Sap sap, int number)
            => RunScriptCore(script, triggerer, attachee, sap, number, 0);

        void ISpellWorld.RunTileScript(Vector2Int tile, WorldObject triggerer) => RunTileScript(PackGlobalLoc(tile), triggerer);

        void ISpellWorld.Run(IEnumerator steps) => StartCoroutine(steps);

        void ISpellWorld.Remove(WorldObject target)
        {
            if (!target) return;
            if (Interaction.IsItemType(target.Type)) { NotifyObjectConsumed(target); return; }
            if (target.Inventory != null)
                foreach (WorldObject item in new List<WorldObject>(target.Inventory)) NotifyObjectConsumed(item);
            if (target.ParentOid != null) _map.State?.ByOid(target.ParentOid)?.Inventory?.Remove(target);
            _worldDeltas?.MarkRemoved(target);
            if (target.Blocks) _map.State?.Unblock(target.Tile);
            _sim?.Unregister(target.Critter);
            DespawnSummon(target);
        }

        void ISpellWorld.CompleteDestruction(WorldObject target)
        {
            if (!target || target == _playerObject || (target.ObjectFlags & 1) != 0) return;
            DestroyObject(target);
            if (!target || (target.ObjectFlags & 1) == 0) return; // SAP_DESTROY can veto removal.
            if (target.Blocks) _map.State?.Unblock(target.Tile);
            if (target.Critter == null) return;
            CancelBodyDecay(target);
            Combat?.Leave(target.Critter);
            _party?.Remove(target.Critter);
            _sim?.Unregister(target.Critter);
        }

        void ISpellWorld.Identify(Critter caster, WorldObject target)
        {
            if (!target || caster != LocalCritter) return;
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
                if (script != null && !RunScriptCore(script, caster.Body, target, Sap.Examine, target.ExamineScriptNum, 0)) return;
                if (_hud) _hud.ShowRolloverObject(target);
            }
        }

        private void WarpSpellTarget(WorldObject target, Vector2Int tile)
        {
            if (!target) return;
            if (target == _playerObject && _playerCtrl) { WarpPlayer(tile); return; }
            FollowerController follower = target.GetComponent<FollowerController>();
            NpcCombatant.TryGet(target, out NpcCombatant combatant);
            ScriptedMoveController scripted = target.GetComponent<ScriptedMoveController>();
            _map.State?.Deregister(target);
            if (follower) follower.WarpTo(tile);
            if (combatant) combatant.WarpTo(tile);
            if (scripted) scripted.WarpTo(tile);
            target.Tile = tile;
            target.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            _map.State?.Register(target);
            _map.State?.RegisterByOid(target);
        }

        private void SetSpellArt(WorldObject target, uint art)
        {
            if (!target) return;
            target.SetArt(art);
            if (target == _playerObject && _playerCtrl) _playerCtrl.Body.ChangeArt(art);
            target.GetComponent<FollowerController>()?.RefreshArt();
            if (NpcCombatant.TryGet(target, out NpcCombatant fighter)) fighter.RefreshArt();
            target.GetComponent<ScriptedMoveController>()?.RefreshArt();
        }

        /// <summary>Shared dynamic prototype materializer for spell spawns and save restoration.</summary>
        private WorldObject SpawnSpellObject(int protoNum, Vector2Int tile, int palette = 0, SpellObjectRecord saved = null)
            => MaterializeDynamic(protoNum, tile, palette, saved);

        private WorldObject MaterializeDynamic(int protoNum, Vector2Int tile, int palette = 0,
            SpellObjectRecord saved = null, WorldPropRecord placement = null)
        {
            string oid = placement?.Oid ?? saved?.Oid;
            ObjectProtoInfo proto = _protos.Get(protoNum);
            if (proto == null || _map.State == null) return null;
            WorldObject body;
            if (proto.Type == ObjectType.Npc || proto.Type == ObjectType.Pc) body = SpawnSummon(protoNum, tile, stock: oid == null);
            else if (Interaction.IsItemType(proto.Type)) body = CreateItemFromProto(protoNum, -1, oid ?? $"SPELL_{Guid.NewGuid():N}");
            else body = _objects.Thing(protoNum, transform, saved?.ArtId);
            if (!body) return null;
            _map.State.Deregister(body); // the critter/item materializers already index their result
            ObjectBuilder.FillLight(body, null, proto);
            body.SoundEffect = proto.SoundEffect ?? 0;
            body.Oid = oid ?? $"SPELL_{Guid.NewGuid():N}";
            if (body.Type == ObjectType.Npc && oid == null) body.ArtId = (body.ArtId & ~(3u << 4)) | ((uint)(palette & 3) << 4);
            body.Tile = tile;
            body.transform.SetParent(transform, false);
            body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            ObjectBuilder.FillScripts(body, null, proto);
            body.CritterFlags = proto.CritterFlags ?? 0;
            body.CritterFlags2 = (uint)(proto.CritterFlags2 ?? 0);
            body.PortalFlags = (uint)(proto.PortalFlags ?? 0);
            body.ContainerFlags = (uint)(proto.ContainerFlags ?? 0);
            body.SceneryFlags = saved?.SceneryFlags ?? (uint)(proto.SceneryFlags ?? 0);
            body.TrapFlags = (uint)(proto.TrapFlags ?? 0);
            body.TrapDifficulty = proto.TrapDifficulty ?? 0;
            body.NotifyNpc = proto.NotifyNpc ?? 0;
            body.DestroyedArtId = proto.DestroyedArtId ?? uint.MaxValue;
            body.SceneryRespawnDelay = proto.SceneryRespawnDelay ?? 0;
            body.SpellTech = proto.SpellTech;
            body.AuthoredEffects = proto.Effects;
            body.AuthoredEffectCauses = proto.EffectCauses;
            body.Pictures = _objects.Pictures;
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
                    body.PortalOpenable = _objects.FrameCount(_pictures.Find(body.ArtId)) > 1;
                }
                tile = body.Tile;
                body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            }
            if (!body.View)
            {
                string path = _pictures.Find(body.ArtId);
                if (_pictures.Has(path))
                {
                    body.View = body.gameObject.AddComponent<SpriteRenderer>();
                    body.View.sprite = _objects.SpriteOf(body.ArtId, path);
                    body.View.sharedMaterial = _materials.Of(body);
                    if (body.Type != ObjectType.Container) _objects.Animate(body.View, path, tile.x, tile.y, body.SceneryFlags);
                }
            }
            else body.SetArt(body.ArtId);
            bool off = body.Off;
            WriteSpellObjectFlags(body, "obj_f_flags", body.ObjectFlags);
            if (placement != null) body.Off = off;
            body.Blocks = SpellObjectBlocks(body);
            body.gameObject.SetActive(!body.Off);
            _map.State.Register(body);
            _hazards.Track(body);
            _map.State.RegisterByOid(body);
            if (body.FollowsTheHour) _nocturnal?.Add(body);
            if (body.Blocks) _map.State.Block(tile);
            _sim?.Register(body.EnsureCritter());
            if (Interaction.IsItemType(body.Type)) NotifyItemDropped(body, tile);
            return body;
        }
    }
}
