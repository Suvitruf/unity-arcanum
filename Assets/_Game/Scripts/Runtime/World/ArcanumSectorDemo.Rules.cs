using System.Collections.Generic;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    // The running game's answers to the rules of magick and of combat.
    public sealed partial class ArcanumSectorDemo : ICastingWorld, ICombatWorld
    {
        private const int BookSpells = 80; // the colleges' five each; the items' own come after them
        private const int LineMaintainTerminated = 601, LineConcentrationLost = 602; // mes/spell.mes

        private readonly CastingMemory _magickMemory = new CastingMemory { Maintenance = new SpellMaintenance() };

        /// <summary>From here on the rules ask this world. Called once the tables they need are read.</summary>
        internal void EnterRules()
        {
            Casting.World = this;
            CombatScriptCallbacks.World = this;
        }

        /// <summary>A newer world may have taken over already.</summary>
        internal void LeaveRules()
        {
            if (ReferenceEquals(Casting.World, this)) Casting.World = null;
            if (ReferenceEquals(CombatScriptCallbacks.World, this)) CombatScriptCallbacks.World = null;
        }

        // ── magick ────────────────────────────────────────────────────────────────────────────────────

        CastingMemory ICastingWorld.Memory => _magickMemory;

        uint ICastingWorld.EnvironmentSpellFlags => _playerObject ? _playerObject.SpellFlags : 0;

        Spell ICastingWorld.FindSpell(int id) => _tables.FindSpell(id);

        Effect ICastingWorld.BuildEffect(int id, float duration)
        {
            Effect effect = _tables.BuildEffect(id, "Effect " + id, EffectCause.Spell, duration);
            // effect_add (0x4E9F70) appends the id and cause even when no modifier row exists.
            if (effect == null && _tables.HasEffect(id))
                effect = new Effect { Id = id, Name = "Effect " + id, Cause = EffectCause.Spell, Duration = duration };
            return effect;
        }

        Effect ICastingWorld.BuildEffect(Spell spell, float duration)
        {
            return spell.EffectNum < 0 ? null : _tables.BuildEffect(spell.EffectNum, spell.Name, EffectCause.Spell, duration);
        }

        Effect ICastingWorld.BuildAuthoredEffect(int id, int cause) => BuildAuthoredEffect(id, cause);

        Critter ICastingWorld.CritterOf(WorldObject obj)
        {
            Critter critter = obj ? obj.EnsureCritter() : null;
            if (critter != null) _sim?.Register(critter);
            return critter;
        }

        bool ICastingWorld.IsCollegeMastered(Critter caster, Spell spell) => caster != null && caster.Body && spell != null
            && spell.Id < BookSpells && caster.Body.SpellMastery == (int)spell.College;

        bool ICastingWorld.IsMindControlledBy(WorldObject npc, WorldObject pc) => MindControllerOf(npc) == pc;

        CastResult ICastingWorld.Admit(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin)
            => _spellTargets.Check(caster, spell, ref selection, origin);

        bool ICastingWorld.SpendAction(Critter caster, bool friendly) => SpendSpellAction(caster, friendly);

        bool ICastingWorld.BeginPresentation(MaintainedSpell run) => _casts.Begin(run);

        IEnumerable<SpellTargetRow> ICastingWorld.StageTargets(MaintainedSpell run, SpellStage stage) => _spellTargets.OfStage(run, stage);

        IEnumerable<WorldObject> ICastingWorld.ComponentTargets(MaintainedSpell run, SpellComponent component)
            => _spellTargets.OfComponent(run, component);

        void ICastingWorld.ExecuteComponent(MaintainedSpell run, SpellComponent component, WorldObject target)
            => _spellEffects.Execute(run, component, target);

        void ICastingWorld.ConcentrationLost(Critter caster) => TellCaster(caster, LineConcentrationLost);

        void ICastingWorld.MaintainTerminated(Critter caster) => TellCaster(caster, LineMaintainTerminated);

        private void TellCaster(Critter caster, int line)
        {
            if (caster == LocalCritter) _messages.Warn(_texts.Spell(line));
        }

        bool ICastingWorld.Unlock(MaintainedSpell run, WorldObject target) => _spellEffects.Unlock(run, target);

        void ICastingWorld.WriteFlags(WorldObject obj, string field, uint flags) => WriteSpellObjectFlags(obj, field, flags);

        void ICastingWorld.FlagChanged(MaintainedSpell run, WorldObject obj, string field, uint mask, bool on)
            => _spellEffects.FlagChanged(run, obj, field, mask, on);

        void ICastingWorld.RestoreTrait(SpellTraitBinding trait) => _spellEffects.RestoreTrait(trait);

        void ICastingWorld.CorrodeEquipment(MaintainedSpell run, WorldObject target, int amount) => _spellEffects.Corrode(run, target, amount);

        void ICastingWorld.DamageApplied(MaintainedSpell run, WorldObject target)
            => _spellPictures.Play(run, SpellFxType.Damage, target, null, false);

        void ICastingWorld.TargetAffected(MaintainedSpell run, WorldObject target) => RespondToAttack(run?.Caster?.Body, target);

        void ICastingWorld.Killed(Critter target, Critter killer) => FinalizeSpellDeath(target, killer?.Body);

        void ICastingWorld.SummonsRetired(MaintainedSpell run) => RetainSpellObjects(run);

        void ICastingWorld.AptitudeChanged(Critter critter) => _packs.Rewield(critter?.Body);

        void ICastingWorld.ShowShieldHit(MaintainedSpell run, WorldObject target)
            => _spellPictures.Play(run, SpellFxType.Damage, target, "Stack", false);

        void ICastingWorld.ShowEyeCandy(WorldObject target, int id) => _scriptEffects.PlayOfSpell(target, id);

        void ICastingWorld.Bleed(WorldObject target, DamageType channel, int hitPoints) => DrawBlood(target, channel, hitPoints);

        void ICastingWorld.ConsumableSpent(WorldObject item) => NotifyObjectConsumed(item);

        void ICastingWorld.ItemExhausted(WorldObject holder, WorldObject item) => InvalidateMagicChoices(holder, item);

        // ── combat ────────────────────────────────────────────────────────────────────────────────────

        ICombatConditionHost ICombatWorld.Conditions => this;

        bool ICombatWorld.RunScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra)
            => RunAttachedScript(triggerer, attachee, sap, extra);

        void ICombatWorld.ProcessAi(WorldObject actor) => ProcessCombatAiCycle(actor);

        bool ICombatWorld.IsLocalPlayer(WorldObject actor) => actor == _playerObject;

        void ICombatWorld.NearDeath(WorldObject body) => SayNearDeath(body);

        bool ICombatWorld.ShowWeaponHit(WorldObject weapon, WorldObject target) => PlayWeaponHitVisual(weapon, target);

        void ICombatWorld.ItemHit(WorldObject attacker, WorldObject target, Weapon weapon) => NotifySpellHit(attacker, target, weapon);

        void ICombatWorld.EquipmentEvent(WorldObject wearer, WorldObject other, uint trigger) => NotifyWornItems(wearer, other, trigger);

        void ICombatWorld.CriticalByPc(WorldObject attacker, WorldObject target, bool isMiss) => TauntPcCritical(attacker, target, isMiss);

        void ICombatWorld.StartedFleeing(WorldObject npc, WorldObject danger) => CryOutFleeing(npc, danger);
    }
}
