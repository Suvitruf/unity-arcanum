using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Text;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const uint TrapScriptFlags = 3, PlayerTrapFlag = 0x01000000, SpottedTrapFlag = 0x02000000;
        private const int MagicTrap = 30000, ArrowTrap = 30002, PoisonTrap = 30006, TrapSource = 30007;
        private const uint TrapSourceTypes = (1u << (int)ObjectType.Trap) | (1u << (int)ObjectType.Scenery)
            | (1u << (int)ObjectType.Portal) | (1u << (int)ObjectType.Wall);
        private SpellEyeCandyResolver _trapFxTable;
        private MesFile _trapMessages;

        internal static bool KnowsTrap(bool usesPartyKnowledge, uint flags) => usesPartyKnowledge
            ? (flags & (PlayerTrapFlag | SpottedTrapFlag)) != 0 : (flags & PlayerTrapFlag) == 0;

        private bool UsesPartyTrapKnowledge(WorldObject actor) => actor.Type == ObjectType.Pc || actor.IsFollower
            || (!string.IsNullOrEmpty(actor.LeaderOid) && FollowerRules.PcLeader(actor, FindNpcLeader));

        // sub_427110 checks every floor trap before the walker starts the next step.
        internal bool SpotFloorTrap(WorldObject actor, Vector2Int tile)
        {
            List<WorldObject> objects = _worldState.ObjectsAt(tile);
            if (objects == null) return false;
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject trap = objects[i];
                if (!trap || trap.Type != ObjectType.Trap || trap.Off || (trap.ObjectFlags & 3u) != 0 || trap.UseScriptNum <= 0) continue;
                ScriptFile file = GetScript(trap.UseScriptNum);
                if (file != null && (file.Flags & TrapScriptFlags) != 0 && TrySpotAttachedTrap(actor, trap)) return true;
            }
            return false;
        }

        // object_script_execute runs a spot attempt before USE. A new discovery interrupts that use.
        private bool TrySpotAttachedTrap(WorldObject actor, WorldObject trap)
        {
            if (!actor || !trap || actor.EnsureCritter() == null || trap.Type == ObjectType.Generic && (trap.GenericFlags & 4) != 0)
                return false;
            bool party = UsesPartyTrapKnowledge(actor);
            if (KnowsTrap(party, trap.ObjectFlags)) return false;
            if (!_playerObject || (_playerObject.SpellFlags & 0x100u) == 0)
            {
                WorldObject shield = WornItem(actor, EquipmentSlots.Shield);
                int modifier = shield && shield.NameIndex == 2866 && Ammunition.Quantity(actor, 2) > 0
                    ? Math.Min(0, actor.Critter.MagickAptitude) : 0;
                var environment = CreateSkillEnvironment();
                var result = SkillActions.Invoke(actor.Critter, trap, null, (int)BasicSkill.SpotTrap, modifier, environment, _skillRandom);
                if (!result.Success) return false;
            }
            if (party && (actor.Type != ObjectType.Pc || actor == _playerObject))
            {
                uint flags = trap.ObjectFlags | SpottedTrapFlag;
                if (trap.Type == ObjectType.Trap) flags &= ~0x100u;
                WriteSpellObjectFlags(trap, "obj_f_flags", flags);
                if (trap.Type != ObjectType.Trap) ShowTrapMarker(trap);
                if (actor == _playerObject && _vfs != null)
                    ShowHudWarning(MesLine(ref _trapMessages, "mes/trap.mes", 0)); // trap.c:285
            }
            return true;
        }

        // trap_invoke (0x4BCB00) calls script_execute with a COPY of the USE slot. It does not run
        // the ordinary spotting check or write local counters, a changed script, or removal back.
        internal void InvokeAttachedTrap(WorldObject triggerer, WorldObject attachee)
        {
            if (!attachee || attachee.UseScriptNum <= 0) return;
            int number = attachee.UseScriptNum;
            ScriptFile file = GetScript(number);
            if (file == null || (file.Flags & TrapScriptFlags) == 0) return;
            var slot = attachee.ScriptSlot((int)Sap.Use);
            var copy = new WorldObject.ScriptSlotState { Flags = slot.Flags, Counters = slot.Counters };
            RunScriptWithSlot(file, triggerer, attachee, Sap.Use, number, 0, copy, out _, out _);
        }

        // trap_script_execute handles the built-ins before script bytecode. Modded traps with
        // their own script numbers continue through the ordinary VM with their per-object locals.
        private bool TryExecuteBuiltinTrap(ScriptFile file, int number, WorldObject.ScriptSlotState slot,
            WorldObject triggerer, WorldObject trap, out bool remove)
        {
            remove = false;
            if ((file.Flags & TrapScriptFlags) == 0 || number < MagicTrap || number > TrapSource) return false;
            if (number == TrapSource || !trap) return true;
            int radius = (file.Flags & 0x80) != 0 ? 4 : (file.Flags & 0x40) != 0 ? 2 : (file.Flags & 0x20) != 0 ? 1 : 0;
            uint counters = slot?.Counters ?? 0;
            List<Critter> victims = null;
            if (radius > 0 && _worldState != null)
            {
                victims = new List<Critter>();
                if (_playerObject) _worldState.TrackPlayerSector(_playerObject, PlayerTile);
                _worldState.CollectTurnActors(LiveTileOf(trap), radius, victims);
            }
            PlayTrapFx(triggerer, number, 0);
            trap.StopSpottedTrapEffect?.Invoke();
            trap.StopSpottedTrapEffect = null;
            if (radius > 0)
            {
                if (victims != null)
                    foreach (Critter victim in victims)
                        if (trap && victim?.Body) TriggerTrap(number, counters, trap, victim.Body);
            }
            else if (triggerer) TriggerTrap(number, counters, trap, triggerer);
            remove = (file.Flags & 4) != 0 && (radius > 0 || triggerer);
            return true;
        }

        private void TriggerTrap(int number, uint counters, WorldObject trap, WorldObject victim)
        {
            int spellId = (int)(counters >> 24);
            if (number != MagicTrap)
            {
                WorldObject credit = (trap.ObjectFlags & PlayerTrapFlag) != 0 ? _playerObject : null;
                int low = (byte)counters, high = (byte)(counters >> 8);
                if (number == ArrowTrap)
                {
                    byte sourceId = (byte)(counters >> 16);
                    foreach (WorldObject source in ScriptVicinity(trap, TrapSourceTypes))
                    {
                        if (source.UseScriptNum != TrapSource || (byte)(source.ScriptSlot((int)Sap.Use).Counters >> 16) != sourceId) continue;
                        FireTrapArrow(source, victim, Random.Range(Math.Min(low, high), Math.Max(low, high) + 1));
                        break;
                    }
                }
                else
                {
                    DamageType type = number switch
                    {
                        30004 => DamageType.Fire,
                        30005 => DamageType.Electrical,
                        PoisonTrap => DamageType.Poison,
                        _ => DamageType.Normal
                    };
                    ApplyTrapDamage(trap, victim, credit, type, Random.Range(Math.Min(low, high), Math.Max(low, high) + 1));
                }
            }
            if (victim && (number == MagicTrap || spellId != 0) && FindSpell(spellId) is Spell spell)
                Casting.CastObject(null, spell, victim, options: CastOptions.Free | CastOptions.AnonymousSource);
            if (victim) PlayTrapFx(victim, number, 1);
        }

        // Forced-damage projectiles use scenery art 0, retain their rolled damage, and travel up
        // to twenty tiles. A secondary spell is invoked upon release, independently of contact.
        private void FireTrapArrow(WorldObject source, WorldObject victim, int damage)
        {
            Vector2Int start = LiveTileOf(source), aim = LiveTileOf(victim);
            var flight = new WeaponProjectile(start, aim, 20, source, victim, true);
            Func<WorldObject, Vector2Int> liveTile = LiveTileOf;
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt = _worldState.ObjectsAt;
            Func<bool> intercept = Intercept;
            Vector3 height = Vector3.up * 0.4f;
            void Arrive()
            {
                if (!source || !flight.Struck) return;
                WorldObject struck = flight.Struck;
                CombatScriptCallbacks.AttackResolved(source, struck, null, true, false);
                ApplyTrapDamage(source, struck, null, DamageType.Normal, damage);
            }
            FireProjectile((int)SceneryArtResolver.MakeArtId(0, 0), source.transform.position + height,
                IsoProjection.TileToWorld(flight.End.x, flight.End.y, PixelsPerUnit) + height, onArrive: Arrive,
                projectileProgress: progress => flight.Advance(progress, liveTile, objectsAt, _playerObject, intercept));
        }

        private void ApplyTrapDamage(WorldObject source, WorldObject victim, WorldObject credit, DamageType type, int amount)
        {
            if (!victim) return;
            var damage = new int[Weapon.DamageTypeCount];
            damage[(int)type] = amount;
            Critter critter = victim.EnsureCritter();
            if (critter == null) { ApplyObstacleDamage(source, credit, victim, damage, ranged: true); return; }
            if (CombatStats.TryApplyDamage(critter, damage, out _, credit ? credit.Critter : null, damageSource: source, combatHit: true)
                && victim && CombatStats.IsDead(critter)) KillCritter(victim, credit, animate: true);
        }

        private void ShowTrapMarker(WorldObject trap)
        {
            if (trap.StopSpottedTrapEffect == null && trap.Type != ObjectType.Trap && (trap.ObjectFlags & SpottedTrapFlag) != 0)
                trap.StopSpottedTrapEffect = PlayTrapFx(trap, trap.UseScriptNum, 2);
        }

        private Action PlayTrapFx(WorldObject target, int number, int slot)
        {
            if (!target || _vfx == null || _vfs == null || number < MagicTrap || number > PoisonTrap) return null;
            _trapFxTable ??= new SpellEyeCandyResolver(null, LoadMesIfExists("rules/trapeyecandy.mes"), LoadMesIfExists("art/eye_candy/eye_candy.mes"));
            SpellFx fx = _trapFxTable.ResolveKey((number - MagicTrap) * 10 + slot);
            if (fx == null) return null;
            if (fx.ArtPath == null && fx.LightArtNumber < 0)
            {
                if (fx.Sound >= 0) PlaySoundOn(fx.Sound, target);
                return null;
            }
            (Sprite[] frames, float fps) = ResolveFx(fx);
            (Sprite[] back, float backFps) = ResolveSpellArt(fx.BackArtPath, fx.Palette);
            return _vfx.PlayFx(target.transform.position, Color.white, fx, frames, fps, back, backFps,
                target.transform, fx.Loops, lightSprite: SpellLightSprite(fx));
        }
    }
}
