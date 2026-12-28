using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// What a spell does to the world, component by component (<c>magictech.c</c>). Points, effects and flags are the
    /// matter of <see cref="Casting"/>.
    /// </summary>
    public sealed partial class SpellEffects
    {
        private const uint OfDontDraw = 0x100;
        private const uint Ocf2NoPickPocket = 0x80u;
        private const int LineBlinded = 4;             // mes/combat.mes
        private const int LineTeleportBlocked = 10000; // mes/spell.mes

        private readonly ISpellWorld _world;
        private readonly SpellTargets _targets;
        private readonly SpellPictures _pictures;
        private readonly SpellLook _look;
        private readonly ScriptEffects _scriptEffects;
        private readonly GameTexts _texts;
        private readonly GameTables _tables;
        private readonly HudMessages _messages;
        private readonly ProtoLibrary _protos;
        private readonly WorldAreas _areas;
        private readonly ItemRules _itemRules;
        private readonly Packs _packs;
        private readonly GameEvents _events;

        internal SpellEffects(ISpellWorld world, SpellTargets targets, SpellPictures pictures, SpellLook look, ScriptEffects scriptEffects,
            GameTexts texts, GameTables tables, HudMessages messages, ProtoLibrary protos, WorldAreas areas, ItemRules itemRules, Packs packs,
            GameEvents events)
        {
            _world = world;
            _targets = targets;
            _pictures = pictures;
            _look = look;
            _scriptEffects = scriptEffects;
            _texts = texts;
            _tables = tables;
            _messages = messages;
            _protos = protos;
            _areas = areas;
            _itemRules = itemRules;
            _packs = packs;
            _events = events;
        }

        private LoadedMap Map => _world.Map;

        internal void Execute(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            switch (component.Type)
            {
                case SpellComponentType.Recharge:
                    if (target && Interaction.IsItemType(target.Type) && target.SpellMana < component.Max)
                        target.SpellMana = Math.Min(component.Max, target.SpellMana + component.Value);
                    break;
                case SpellComponentType.AiRedirect:
                    RedirectAnimals(target, component);
                    break;
                case SpellComponentType.Dispel:
                    Dispel(target);
                    break;
                case SpellComponentType.Summon:
                {
                    run.CurrentSummons.Clear();
                    Vector2Int tile = run.CurrentTile ?? run.TargetTile ?? (target ? _world.LiveTileOf(target) :
                        run.Parent ? _world.LiveTileOf(run.Parent) : default);
                    int list = component.SummonList;
                    int basic = component.Proto > 0 ? component.Proto : SummonPrototype(list,
                        run.ParentAptitude, list >= 0 && list < 3 ? Casting.Rng.Next(101) : 0);
                    if (basic <= 0) break;
                    WorldObject summoned = _world.Spawn(basic + ArcanumSectorDemo.BasicPrototypeOffset, tile, component.Palette);
                    if (!summoned) break;
                    summoned.IsSummoned = true;
                    summoned.SpellFlags |= 0x4000; // OSF_SUMMONED
                    if (summoned.Type == ObjectType.Npc)
                        PrepareSummoned(summoned, run.Parent, component.ClearFaction);
                    run.SummonedObjects.Add(summoned);
                    run.CurrentSummons.Add(summoned);
                    Casting.Maintenance?.IncludeObject(run, summoned);
                    break;
                }
                case SpellComponentType.Destroy:
                    if (target && (target.IsSummoned || !ResistsInPart(run, target))) _world.Remove(target);
                    break;
                case SpellComponentType.AGoal:
                    if (!target) break;
                    if (component.Goal == 43) KnockBack(run, target);
                    else if (component.Goal == 62) _world.KnockDown(target);
                    else if (component.Goal == 24 && target.EnsureCritter() is NpcCharacter follower) FollowCaster(run, follower);
                    break;
                case SpellComponentType.Movement:
                    Move(run, component, target);
                    break;
                case SpellComponentType.Trait:
                    if (target && component.TraitField == "art_num") Transform(run, target, component.Value, component.Palette);
                    break;
                case SpellComponentType.Identify:
                    _world.Identify(run.Caster, target);
                    break;
                case SpellComponentType.EyeCandy:
                    _pictures.Play(run, component.EyeCandy, target, component.Play, component.Remove);
                    break;
                case SpellComponentType.Damage:
                    if (target && target.EnsureCritter() == null) DamageThing(run, component, target);
                    else if (target) ApplyConditions(run, component, target);
                    break;
                case SpellComponentType.Heal:
                    Heal(run, component, target);
                    break;
                case SpellComponentType.Use:
                    if (target && target.UseScriptNum > 0)
                    {
                        ScriptFile script = _world.ScriptOf(target.UseScriptNum);
                        if (script != null) _world.RunScript(script, target, target, Sap.Use, target.UseScriptNum);
                    }
                    break;
                case SpellComponentType.Cast:
                    Spell chained = _tables.FindSpell(component.SpellId);
                    if (chained != null && run.Caster != null)
                    {
                        if (target) Casting.CastObject(run.Caster, chained, target, options: CastOptions.BypassKnowledge | CastOptions.Free);
                        else if ((run.CurrentTile ?? run.TargetTile) is Vector2Int tile) Casting.CastAt(run.Caster, chained, tile, options: CastOptions.BypassKnowledge | CastOptions.Free);
                    }
                    break;
            }
        }

        // ---- making and unmaking ----

        // magictech_effect_summon, 0x450E78. Only a new summon receives this setup.
        private void PrepareSummoned(WorldObject npc, WorldObject parent, bool clearFaction)
        {
            if (parent)
            {
                Vector2Int delta = _world.LiveTileOf(parent) - npc.Tile;
                int rotation = IsoProjection.LocationRot(delta.x, delta.y);
                npc.SetArt((npc.ArtId & ~(7u << 11)) | ((uint)rotation << 11));
            }
            _world.SetConcealed(npc, true);
            _world.WriteFlags(npc, "obj_f_flags", npc.ObjectFlags | OfDontDraw);
            npc.CritterFlags2 |= Ocf2NoPickPocket;
            npc.ExperienceWorth = npc.ExperiencePool = 0;
            if (clearFaction) npc.Faction = 0;
            else if (parent)
            {
                npc.SetBaseAlignment(StatLevels.Of(parent, 19));
                if (parent.Type == ObjectType.Npc) npc.Faction = parent.Faction;
            }
        }

        // Native built-in summon tables, magictech.c:476-537. These are prototype data rules, not spell-id cases.
        internal static int SummonPrototype(int list, int aptitude, int roll)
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

        // 0x451E2F also repairs persistent state with no remaining invocation.
        internal void Dispel(WorldObject target)
        {
            if (!target) return;
            if (target.Type == ObjectType.Portal && (target.PortalFlags & 4) != 0)
                _world.WriteFlags(target, "obj_f_portal_flags", target.PortalFlags & ~4u);
            if (target.Type == ObjectType.Container && (target.ContainerFlags & 4) != 0)
                _world.WriteFlags(target, "obj_f_container_flags", target.ContainerFlags & ~4u);
            if (target.Type != ObjectType.Pc && target.Type != ObjectType.Npc) return;
            if ((target.SpellFlags & 0x10000) != 0)
            {
                target.SpellFlags &= ~0x10000u;
                _world.WriteFlags(target, "obj_f_flags", target.ObjectFlags & ~0x80000u);
                _look.ShowFlags(target);
            }
            if ((target.SpellFlags & 0x4000) != 0)
            {
                _world.Remove(target);
                return;
            }
            if ((target.CritterFlags2 & 0x400000) == 0) return;
            uint? original = target.OriginalShapeArt;
            if (!original.HasValue && target.Type == ObjectType.Npc) original = _protos.Get(target.PrototypeNumber)?.CurrentArtId;
            _look.RestoreShape(target, original);
            target.OriginalShapeArt = null;
            target.CritterFlags2 &= ~0x400000u;
            target.Critter?.Effects.RemoveFirstById(156);
        }

        // ---- what a flag brings with it ----

        private static void StopFlight(WorldObject target)
        {
            target.CritterFlags &= ~(WorldObject.OcfFleeing | WorldObject.OcfSurrendered);
            target.FleeingFromOid = null;
        }

        internal void FlagChanged(MaintainedSpell run, WorldObject target, string field, uint mask, bool on)
        {
            if (!target) return;
            if (field == "obj_f_flags" && (mask & OfDontDraw) != 0 && target.Critter != null)
            {
                if (on) target.CritterFlags |= 0x40;
                else
                {
                    target.CritterFlags &= ~0x40;
                    if ((target.CritterFlags2 & 2) != 0 && !Concealment.IsOn(_world.LeaderOf(target)))
                        _world.SetConcealed(target, false);
                }
            }
            if (field == "obj_f_critter_flags")
            {
                if ((mask & WorldObject.OcfUndead) != 0)
                    _world.WriteFlags(target, "obj_f_flags", on ? target.ObjectFlags | 0x20000000u : target.ObjectFlags & ~0x20000000u);
                if ((mask & WorldObject.OcfFleeing) != 0 && target.Type == ObjectType.Npc && !run.Restoring)
                {
                    StopFlight(target);
                    if (on && run.Parent) _world.FleeFrom(target, run.Parent);
                }
                // combat_set_blinded (0x4B81B0) has no colour of its own for the followers.
                if ((mask & 0x80) != 0 && on && !run.Restoring)
                    _world.FloatOver(target, _texts.Combat(LineBlinded), target.Type == ObjectType.Pc ? FloatingLines.Red : Color.white);
            }
            if (field != "obj_f_spell_flags") return;
            uint mirrored = 0;
            if ((mask & 1) != 0) mirrored |= target == _world.Player ? 0x40u : 0x240u;
            if ((mask & 0x80000) != 0) mirrored |= 0x80;
            if ((mask & 0x10000) != 0) mirrored |= 0x80000;
            if (mirrored != 0) _world.WriteFlags(target, "obj_f_flags", on ? target.ObjectFlags | mirrored : target.ObjectFlags & ~mirrored);
            _look.ShowFlags(target);
            if (target == _world.Player && (mask & 0x200) != 0) _look.Advance();
            if ((mask & 0x00200000) != 0)
            {
                uint flags = on ? target.ObjectFlags | 0x00040000u : target.ObjectFlags & ~0x00040000u;
                _world.WriteFlags(target, "obj_f_flags", flags);
                if (!on && !run.Restoring)
                    SpellHitRules.WaterWalkingRemoved(target.EnsureCritter(),
                        Map.State != null && Map.State.IsTerrainBlocked(_world.LiveTileOf(target)));
            }
            if ((mask & 0x01010000) != 0 && on) _world.Warp(target, _world.LiveTileOf(target)); // entangle/stone stop movement
            if (target.EnsureCritter() is not NpcCharacter npc) return;
            if ((mask & 0x08000000) != 0)
            {
                if (on)
                {
                    if (!run.Restoring && run.Caster is PlayerCharacter && !target.IsSummoned)
                        _world.AdjustReaction(target, run.Parent, -50, beforeControl: true);
                    FollowCaster(run, npc);
                    StopFlight(target);
                    target.CritterFlags |= (int)AiKos.OcfNoFlee;
                }
                else _world.DisbandFollower(npc);
            }
            if ((mask & 0x00800000) != 0)
            {
                bool animal = (target.CritterFlags & WorldObject.OcfAnimal) != 0;
                if (!run.Restoring && run.Caster is PlayerCharacter && !animal) _world.AdjustReaction(target, run.Parent, on ? 30 : -30);
                if (on) target.NpcFlags |= WorldObject.OnfKosOverride; // retail does not clear this bit at END
                if (animal && on && run.Caster?.Body) _world.EndHostility(target, run.Caster.Body);
            }
        }

        internal void FollowCaster(MaintainedSpell run, NpcCharacter npc)
        {
            if (!npc.Body || !run.Caster?.Body) return;
            _world.StopAttacking(npc.Body);
            if (NpcCombatant.TryGet(npc.Body, out NpcCombatant enemy)) enemy.Retire();
            _world.FollowCritter(npc, run.Caster.Body, force: true, restoring: run.Restoring);
            _world.Simulation?.Register(npc);
        }

        private void RedirectAnimals(WorldObject source, SpellComponent component)
        {
            if (!source || source.Type != ObjectType.Npc || source.IsDead) return;
            foreach (WorldObject other in new List<WorldObject>(_targets.All()))
            {
                if (!other || other == source || other.Type != ObjectType.Npc || other.IsDead ||
                    (component.FlagMask != 0 && (other.CritterFlags & component.FlagMask) == 0)) continue;
                Vector3 delta = (other.transform.position - source.transform.position) * PixelsPerUnit;
                if (Mathf.Abs(delta.x) > ArcanumSectorDemo.VicinityHalfWidth || Mathf.Abs(delta.y) > ArcanumSectorDemo.VicinityHalfHeight) continue;
                if (component.MinIntelligence > 0 && other.EnsureCritter().Stats.Effective(Stat.Intelligence) > component.MinIntelligence) continue;
                _world.Engage(source, other);
                _world.RememberCombatFocus(other, source);
                _world.RememberAttack(source, other, false);
            }
        }

        // ---- shape ----

        internal void Transform(MaintainedSpell run, WorldObject target, int species, int palette)
        {
            SpellTraitBinding original = run.Traits.Find(t => t.Target == target && t.Field == "art_num");
            if (species < 0)
            {
                if (original != null) { RestoreTrait(original); run.Traits.Remove(original); }
                return;
            }
            if (original == null) run.Traits.Add(new SpellTraitBinding { Target = target, Field = "art_num", OriginalValue = unchecked((int)target.ArtId) });
            if ((target.CritterFlags2 & 0x400000) != 0) target.OriginalShapeArt ??= target.ArtId;
            Unequip(target);
            // tig_art_monster_id_create(species, armor0, shield0, weapon/current facing/anim, palette).
            target.ArtId = ((uint)ArtId.TypeMonster << 28) | ((uint)(species & 31) << 23) |
                (target.ArtId & 0x3FCFu) | ((uint)(palette & 3) << 4);
            _look.ApplyShape(target, target.ArtId);
        }

        internal void RestoreTrait(SpellTraitBinding trait)
        {
            if (!trait.Target) return;
            if (trait.Field == "art_num") _look.RestoreShape(trait.Target, unchecked((uint)trait.OriginalValue));
        }

        private void Unequip(WorldObject target)
        {
            if (target.Inventory == null) return;
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = _world.WornItem(target, slot);
                if (!item || (item.ItemFlags & 0x20) != 0) continue;
                int location = _itemRules.FreeCellFor(item, target);
                if (location < 0 || !_packs.SetLocation(item, target, location)) DropHeldItem(target, item);
            }
        }

        internal void DropHeldItem(WorldObject holder, WorldObject item, bool nearby = false)
        {
            if (!item || (item.ItemFlags & 0x20) != 0) return;
            Vector2Int tile = nearby ? _world.FindDisplacementTile(_world.LiveTileOf(holder), Casting.Rng.Next(2, 5)) : _world.LiveTileOf(holder);
            if (!_packs.Drop(item, tile, () => item.ObjectFlags &= ~0x100u)) return;
            if (holder.Type == ObjectType.Npc) holder.NpcFlags |= item.Type == ObjectType.Weapon ? 0x02000000 : item.Type == ObjectType.Armor ? 0x04000000 : 0;
            _world.RefreshEquipment(holder);
            _events?.Items.RaiseMoved(item, holder, ItemMove.Drop);
        }

        // ---- things ----

        internal bool Unlock(MaintainedSpell run, WorldObject target)
        {
            bool allowed = !Interaction.IsCreature(run.Parent) || Casting.IsFateMaximized || target.LockDifficulty < 20 ||
                run.ParentAptitude >= target.LockDifficulty;
            if (!allowed) _scriptEffects.PlayOfSpell(target, 643);
            _world.AlarmOwners(run.Parent, target);
            return allowed;
        }

        internal void Corrode(MaintainedSpell run, WorldObject target, int amount)
        {
            var damage = new int[Weapon.DamageTypeCount];
            damage[0] = amount;
            for (int slot = 0; slot <= EquipmentSlots.Boots; slot++)
            {
                WorldObject item = _world.WornItem(target, slot);
                if (item) _world.DamageThing(run.Parent, run.ResponsibleActor, item, damage, true);
            }
        }

        internal void DamageThing(MaintainedSpell run, SpellComponent component, WorldObject target)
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
            _world.DamageThing(parent, responsible, target, damage, true, (component.DamageFlags & 0x01000000) != 0, fullHealth);
            if (target && (target.ObjectFlags & 1u) == 0) _pictures.Play(run, SpellFxType.Damage, target, null, false);
        }

        // ---- bodies ----

        private void ApplyConditions(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            Critter critter = target.EnsureCritter();
            if (critter == null || target.IsDead || target.Invulnerable) return;
            // combat_dmg takes the component's mask as it stands. The points themselves were dealt before.
            const DamageFlags conditions = DamageFlags.Stun | DamageFlags.Knockdown | DamageFlags.Knockout | DamageFlags.Blind
                | DamageFlags.CrippleArm | DamageFlags.CrippleLeg | DamageFlags.Scar | DamageFlags.DropWeapon;
            CombatStatus.Apply(_world.Conditions, critter, run.ResponsibleActor ? run.ResponsibleActor : run.Parent,
                (DamageFlags)component.DamageFlags & conditions);
        }

        internal void Stun(WorldObject target)
        {
            Critter critter = target.EnsureCritter();
            if (critter == null || critter.Status.IsStunned) return;
            uint art = CritterArtResolver.WithAnimRotation(target.ArtId, 23, CritterArtResolver.RotationOf(target.ArtId));
            if (!_world.TryLoadCombatAnim(art, out Sprite[] frames, out float fps) || frames.Length == 0) return;
            int cycles = (20 - critter.Stats.Effective(Stat.Constitution)) / 2;
            float cycleSeconds = frames.Length * CombatAnimationRate.FrameMilliseconds(art, (int)fps,
                CombatStats.Speed(critter), target.SpellFlags) / 1000f;
            critter.Status.ApplyStunCycles(cycles, cycleSeconds);
            target.CritterFlags |= 0x20;
            _world.Simulation?.Register(critter);
            _world.Warp(target, _world.LiveTileOf(target));
            if (_world.Combat.Mode == CombatMode.TurnBased && _world.Combat.Current == critter) _world.Combat.EndTurn();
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
                    _world.ShowArt(target, CritterArtResolver.WithAnimRotation(target.ArtId, 0, CritterArtResolver.RotationOf(target.ArtId)));
                }
            }
            animator.PlayOnce(frames, fps, null, Next, artId: art);
        }

        private void Heal(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (!target) return;
            Critter critter = target.EnsureCritter();
            uint flags = component.DamageFlags;
            if (critter == null) return; // native combat_heal only accepts critters
            if ((flags & (2 | 0x00400000)) != 0 && (target.IsDead || critter.Stats.Hp <= 0))
            {
                bool reanimate = (flags & 0x00400000) != 0;
                bool blocked = (target.CritterFlags & (reanimate ? 0x00800000 : 0x01000000)) != 0;
                ScriptFile script = target.ResurrectScriptNum > 0 ? _world.ScriptOf(target.ResurrectScriptNum) : null;
                if ((script != null && !_world.RunScript(script, run.Caster?.Body, target, Sap.Resurrect, target.ResurrectScriptNum)) || blocked)
                {
                    _messages.Warn(_texts.Spell(605));
                    if (target) _scriptEffects.PlayOfSpell(target, 643);
                    return;
                }
                if (!target) return;
                StopFlight(target);
                target.IsDead = false;
                _world.CancelDecay(target);
                target.ObjectFlags &= ~(WorldObject.Flat | WorldObject.NoBlock);
                _world.Relist(target);
                target.CritterFlags &= ~0x20;
                critter.Stats.FatigueDamage = 10;
                _world.TellLifeChanged(target, run);
                critter.Status.ClearStun();
                critter.Status.ProneTime = 0f; // combat.c:2145: it stands at once, whatever had knocked it down before it died
                if (NpcCombatant.TryGet(target, out NpcCombatant brain)) brain.enabled = true;
                // combat.c:2170: one raised by a player thinks at least 70 of it — unless it hated it.
                if (critter is NpcCharacter && run.Caster is PlayerCharacter raiser && raiser.Body)
                {
                    int shown = _world.GetReaction(target, raiser.Body);
                    if (shown > 0 && shown < 70) _world.AdjustReaction(target, raiser.Body, 70 - shown);
                }
                critter.Stats.HpDamage = Math.Min(critter.Stats.HpDamage, Math.Max(0, critter.Stats.MaxHp - 1));
                target.HpDamage = critter.Stats.HpDamage;
                target.ArtId = CritterArtResolver.WithAnimRotation(target.ArtId, 0, CritterArtResolver.RotationOf(target.ArtId));
                target.SetArt(target.ArtId);
                _world.RestoreRevivedFollower(target);
                _world.Simulation?.Register(critter);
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

        private static bool ResistsInPart(MaintainedSpell run, WorldObject target) =>
            run.CurrentReduction > 0 || (target.Critter != null &&
                run.Resistance.TryGetValue(target.Critter, out SpellResistOutcome resistance) && resistance.DamageReductionPercent > 0);
    }
}
