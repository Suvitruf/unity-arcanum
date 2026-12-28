using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const uint ParentAttacksLocation = 0x00800000u;
        private readonly Dictionary<WorldObject, WorldObject> _throwActors = new Dictionary<WorldObject, WorldObject>();
        private readonly List<WorldObject> _restoredThrows = new List<WorldObject>();

        public bool IsThrowPending(WorldObject actor) => actor && _throwActors.ContainsKey(actor);

        private void EndThrow(WorldObject actor, WorldObject item)
        {
            if (_throwActors.TryGetValue(actor, out WorldObject pending) && ReferenceEquals(pending, item)) _throwActors.Remove(actor);
        }

        // Retail executable 0x466244: only an empty first item slot takes the radius branch.
        // Its sentinel 10000 is masked to eight bits by mt_item_spell_to_magictech_spell.
        public int ThrowRadius(WorldObject item) => !item || item.ItemSpell >= 0 ? 0
            : _tables.FindSpell(10000 & 255)?.StageTargets[(int)SpellStage.Begin]?.Radius ?? 0;

        public bool TryThrowItem(WorldObject actor, WorldObject item, Vector2Int tile, bool removeOnOrder = false)
            => TryThrowItem(actor, item, tile, removeOnOrder, 0);

        private bool TryThrowItem(WorldObject actor, WorldObject item, Vector2Int tile, bool removeOnOrder, int quantity)
        {
            if (quantity > ItemRules.StackSize(item)) return false;
            if (!actor || !item || !Interaction.IsItemType(item.Type) || actor.IsDead || !Combat.IsTurn(actor.Critter)
                || (item.ItemFlags & 0x20) != 0 || !(actor.Inventory?.Contains(item) ?? false)
                || !CombatStats.CanAct(actor.EnsureCritter()) || IsWeaponActionPending(actor) || IsThrowPending(actor)) return false;
            GameObject visual = actor.View ? actor.View.gameObject : actor.gameObject;
            var animator = visual.GetComponent<SpriteFrameAnimator>();
            if (animator && animator.IsPlayingOnce) return false;
            Vector2Int here = LiveTileOf(actor);
            Vector2Int delta = tile - here;
            uint art = actor == Player && _playerCtrl ? _playerCtrl.Body.ArtId : actor.ArtId;
            int towards = IsoProjection.LocationRot(delta.x, delta.y);
            uint clip = CritterArtResolver.WithAnimRotation(art, 14, towards);
            if (!TryLoadCombatAnim(clip, out Sprite[] frames, out float fps, out _, out int actionFrame)) return false;
            if (!animator) animator = visual.AddComponent<SpriteFrameAnimator>();
            _throwActors[actor] = item;
            if (removeOnOrder)
            {
                var reservation = new ThrownItemRecord { ActorOid = SpellObjectIdentity(actor), Preparing = true, PreviousSlot = item.InvLocation };
                if (!DetachForThrow(actor, item, here, reservation))
                {
                    EndThrow(actor, item);
                    return false;
                }
            }
            bool finished = false, airborne = false;
            void Complete()
            {
                finished = true;
                if (airborne) return;
                if (item && item.PendingThrow?.Preparing == true) ReturnReservedThrow(item, actor);
                EndThrow(actor, item);
            }
            void Release()
            {
                if (!actor || actor.IsDead || !item || (item.ObjectFlags & 1u) != 0
                    || (removeOnOrder ? item.PendingThrow?.Preparing != true : !(actor.Inventory?.Contains(item) ?? false))) return;
                // Keep the selected quantity in the pack until the action frame. It can change
                // while aiming or winding up. Never substitute the remaining stack for a shortfall.
                WorldObject projectile = item;
                if (quantity > 0)
                {
                    int available = ItemRules.StackSize(item);
                    if (quantity > available) return;
                    if (quantity < available)
                    {
                        int before = Encumbrance.Level(actor, actor.EnsureCritter());
                        projectile = _packs.SplitStack(item, quantity);
                        if (!projectile) return;
                        projectile.transform.SetParent(transform, true);
                        projectile.Tile = LiveTileOf(actor);
                        ReweighLoad(actor, before, quiet: false);
                        _packs.NoteChange(actor);
                    }
                }
                airborne = true;
                LaunchThrownItem(actor, projectile, tile, () =>
                {
                    airborne = false;
                    if (finished) EndThrow(actor, item);
                });
            }
            if (actor != Player) SetRotation(actor, towards); // it stays turned after the throw
            RecordCombatAction(actor, "throw", null, tile, item.PrototypeNumber);
            animator.PlayOnce(frames, fps, Release, Complete, artId: clip, actionFrame: actionFrame);
            return true;
        }

        private bool DetachForThrow(WorldObject actor, WorldObject item, Vector2Int tile, ThrownItemRecord reservation = null)
        {
            _packs.Remove(item, actor);
            if (!item || (item.ObjectFlags & 1) != 0 || (item.ParentOid != actor.Oid && !string.IsNullOrEmpty(item.ParentOid))
                || (actor.Inventory?.Contains(item) ?? false)) return false;
            // item_force_remove leaves OF_INVENTORY and ITEM_PARENT observable by SAP_THROW.
            // combat_throw clears inventory and sets OFF only after the script accepts the launch.
            item.PendingThrow = reservation;
            item.transform.SetParent(transform, true);
            item.Tile = tile;
            if (reservation != null)
                _worldItems.Capture(item, _map.Folder, null, tile + _worldDeltas.RenderOrigin, false);
            return true;
        }

        private void ReturnReservedThrow(WorldObject item, WorldObject actor)
        {
            int slot = item.PendingThrow?.PreviousSlot ?? -1;
            item.PendingThrow = null;
            item.Off = false;
            item.ObjectFlags &= ~2u;
            NotifyItemDropped(item, actor ? LiveTileOf(actor) : item.Tile);
            if (actor) _packs.Transfer(item, actor, slot);
        }

        private void LaunchThrownItem(WorldObject actor, WorldObject item, Vector2Int tile, System.Action done)
        {
            Vector2Int from = LiveTileOf(actor);
            bool held = actor.Inventory?.Contains(item) ?? false;
            if (held && actor.Type != ObjectType.Pc && !DetachForThrow(actor, item, from)) { done(); return; }
            string actorOid = actor.Oid;
            bool allowed = RunAttachedScript(actor, item, Sap.Throw);
            if (!item || (item.ObjectFlags & 1) != 0 || (!string.IsNullOrEmpty(item.ParentOid) && item.ParentOid != actorOid))
            { done(); return; }
            held = actor && (actor.Inventory?.Contains(item) ?? false);
            if (held && !DetachForThrow(actor, item, from)) { done(); return; }
            if (!allowed || !actor) { ReturnReservedThrow(item, actor); done(); return; }
            Critter thrower = actor.EnsureCritter();
            SpellGeometry.Trace(from, tile, _map.State.ObjectsAt, null, true, true, out int cover, out WorldObject obstruction);
            bool hit = obstruction;
            bool critical = false;
            if (!obstruction)
            {
                SkillActionEnvironment env = CreateSkillEnvironment();
                env.TileCoverPenalty = (_, _) => cover;
                env.TileLuminance = destination => _vfs != null ? _light.Capture().Luminance(destination) : (int?)null;
                SkillActionResult roll = SkillActions.Invoke(thrower, null, item, (int)BasicSkill.Throwing, 0, env, _skillRandom, targetTile: tile);
                hit = roll.Success;
                critical = roll.Critical;
            }
            // combat_process_crit_miss: a badly fumbled throw comes down on the thrower.
            var strike = new AttackResult { Location = CombatMath.RandomHitLocation(CriticalRules.Rng) };
            if (!hit && critical)
            {
                CriticalRules.TurnOnAttacker(ref strike, thrower, ThrownWeapon(item));
                hit = true;
                critical = strike.Critical;
                obstruction = actor;
                tile = from;
            }
            if (!hit && ((item.WeaponData?.Flags ?? 0) & 0x40) == 0)
            {
                int scatter = Mathf.Min(CombatGeometry.TileDistance(from, tile), (20 - Advancement.SkillLevel(thrower, BasicSkill.Throwing)) / 5 + 1);
                tile += IsoProjection.DirDelta[Random.Range(0, 8)] * scatter;
            }
            Vector2Int origin = _worldDeltas.RenderOrigin;
            item.PendingThrow = new ThrownItemRecord
            {
                ActorOid = SpellObjectIdentity(actor),
                ImpactOid = obstruction ? SpellObjectIdentity(obstruction) : null,
                StartX = from.x + origin.x,
                StartY = from.y + origin.y,
                LandingX = tile.x + origin.x,
                LandingY = tile.y + origin.y,
                Range = SkillActions.ThrowingDistance(thrower, item),
                Miss = !hit,
                Critical = critical,
                Fumble = strike.Fumble,
                Location = (int)strike.Location,
                DamageFlags = (uint)strike.Flags,
            };
            _events?.Combat.RaiseWeaponReleased(actor, ThrownWeapon(item), true);
            item.Off = true;
            item.ObjectFlags |= 2u;
            NotifyItemDropped(item, from);
            AdvanceThrownItem(item, done);
        }

        private void RestoreThrownItems()
        {
            if (_restoredThrows.Count == 0) return;
            for (int i = _restoredThrows.Count - 1; i >= 0; i--)
            {
                WorldObject item = _restoredThrows[i];
                _restoredThrows.RemoveAt(i);
                if (!item || item.PendingThrow == null) continue;
                try
                {
                    RestoreThrow(item);
                }
                catch (System.Exception e)
                {
                    ReportFault("The flight", item, e);
                }
            }
        }

        private void RestoreThrow(WorldObject item)
        {
            WorldObject actor = FindSpellObject(item.PendingThrow.ActorOid);
            if (item.PendingThrow.Preparing)
            {
                ReturnReservedThrow(item, actor);
                return;
            }

            if (actor) _throwActors[actor] = item;
            AdvanceThrownItem(item, () => { if (!ReferenceEquals(actor, null)) EndThrow(actor, item); });
        }

        private void AdvanceThrownItem(WorldObject item, System.Action done)
        {
            ThrownItemRecord record = item.PendingThrow;
            Vector2Int origin = _worldDeltas.RenderOrigin;
            var start = new Vector2Int(record.StartX, record.StartY) - origin;
            var aim = new Vector2Int(record.LandingX, record.LandingY) - origin;
            WorldObject actor = FindSpellObject(record.ActorOid), target = FindSpellObject(record.ImpactOid);
            var shot = new WeaponProjectile(start, aim, record.Range, actor, target, !record.Miss, string.IsNullOrEmpty(record.ImpactOid),
                grows: item.Type != ObjectType.Weapon);
            int before = record.Sample;
            if (before > 0) shot.Restore(before, new Vector2Int(record.CurrentX, record.CurrentY) - origin, record.OnTarget, record.TestEdges);
            System.Func<WorldObject, Vector2Int> liveTile = LiveTileOf;
            System.Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt = _map.State.SightObjectsAt;
            bool Advance(int samples)
            {
                if (!item || item.PendingThrow != record || (item.ObjectFlags & 1u) != 0) return true;
                bool arrived = shot.Advance(samples == int.MaxValue ? samples : before + samples, liveTile, objectsAt, Intercept);
                record.Sample = shot.Sample;
                record.CurrentX = shot.Tile.x + origin.x;
                record.CurrentY = shot.Tile.y + origin.y;
                record.OnTarget = shot.OnTarget;
                record.TestEdges = shot.TestEdges;
                return arrived;
            }
            void Arrive()
            {
                if (item && item.PendingThrow == record && (item.ObjectFlags & 1u) == 0)
                {
                    if (shot.Diverted) record.Critical = false;
                    LandThrownItem(item, shot.Tile, shot.Struck, shot.Expired, shot.Diverted);
                }
                done();
            }
            int missileAid = item.WeaponData?.MissileAid ?? -1;
            uint art = MissileArt.Turn(missileAid >= 0 ? (uint)missileAid : item.ArtId, MissileArt.Direction(aim.x - start.x, aim.y - start.y));
            ShowMissile(shot, art, item, Advance, Arrive);
        }

        private void LandThrownItem(WorldObject item, Vector2Int tile, WorldObject struck, bool miss, bool accidental = false)
        {
            ThrownItemRecord flight = item.PendingThrow;
            item.PendingThrow = null;
            WorldObject actor = FindSpellObject(flight.ActorOid);
            item.Off = false;
            item.ObjectFlags &= ~2u;
            NotifyItemDropped(item, tile);
            RecordCombatAction(actor, "land", struck, tile, item.PrototypeNumber);
            Vector2Int triggerTile = struck ? LiveTileOf(struck) : tile;
            if (struck && actor && struck.EnsureCritter() is Critter victim)
            {
                Weapon weapon = ThrownWeapon(item);
                var result = new AttackResult
                {
                    Hit = true,
                    Critical = flight.Critical,
                    Location = accidental ? HitLocation.Torso : (HitLocation)flight.Location,
                    Fumble = flight.Fumble,
                    Flags = accidental ? DamageFlags.None : (DamageFlags)flight.DamageFlags,
                    Damage = new int[Weapon.DamageTypeCount],
                };
                int flags = item.WeaponData?.Flags ?? 0;
                if (struck != actor) RespondToAttack(actor, struck, (flags & 1) != 0 ? 15 : (flags & 2) != 0 ? 2 : 8, accidental);
                CombatAction.Outcome outcome = CombatAction.ApplyAttack(actor.EnsureCritter(), victim, weapon, result);
                PublishAttack(actor, struck, weapon, true, outcome.Critical);
                if (outcome.TargetDied) KillCritter(struck, actor, animate: true);
            }
            else
            {
                if (struck && !miss && !accidental) NotifyFollowerCombatFocus(actor, struck);
                CombatScriptCallbacks.AttackResolved(actor, struck, item, !miss, flight.Critical);
                if (struck && actor) DamageWeaponObstacle(actor, struck, ThrownWeapon(item));
            }
            if (item && (item.ObjectFlags & 1) == 0) InvokeThrownItemTriggers(actor, item, triggerTile);
        }

        private static Weapon ThrownWeapon(WorldObject item)
        {
            Weapon weapon = item.WeaponData != null ? Weapon.FromFields(item.WeaponData) : new Weapon();
            weapon.Skill = WeaponSkill.Throwing; // combat_throw (0x4B3C00): a thrown sword too
            weapon.Range = Mathf.Max(2, weapon.Range);
            weapon.SourceItem = item;
            return weapon;
        }

        private void InvokeThrownItemTriggers(WorldObject actor, WorldObject item, Vector2Int tile)
        {
            for (int slot = 0; item && (item.ObjectFlags & 1u) == 0 && slot < 5; slot++)
            {
                int id = item.ItemSpellAt(slot);
                if (id < 0) break;
                Spell spell = _tables.FindSpell(id & 255);
                if (spell == null || (spell.ItemTriggers & ParentAttacksLocation) == 0 || !RollItemTrigger(spell.ItemTriggers)) continue;
                // No extra attacker object is supplied for this event. An attacker-object selector wins
                // over the tile selector and has no target in mt_item.c handle_item_event_func.
                if ((spell.ItemTriggers & 0xE100) != 0) continue;
                Casting.CastAt(actor ? actor.EnsureCritter() : null, spell, tile, sourceItem: item, itemTrigger: ParentAttacksLocation,
                    origin: new SpellOrigin(item, item, actor));
            }
        }
    }
}
