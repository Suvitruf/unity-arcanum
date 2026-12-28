using System;
using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Dev
{
    /// <summary>Stands between the rules of magick and their world, so that a test or a scenario can answer single questions itself.</summary>
    public sealed class CastingWorldProbe : ICastingWorld
    {
        private readonly ICastingWorld _inner;

        /// <param name="inner">Who answers what is not answered here. None: rules without a world.</param>
        public CastingWorldProbe(ICastingWorld inner = null)
        {
            _inner = inner ?? NoCastingWorld.Instance;
            Memory = inner != null ? inner.Memory : new CastingMemory();
        }

        public CastingMemory Memory { get; }

        public Func<int, Spell> FindSpell;
        public Func<int, float, Effect> BuildEffect;
        public Func<Spell, float, Effect> BuildSpellEffect;
        public Func<int, int, Effect> BuildAuthoredEffect;
        public Func<WorldObject, Critter> CritterOf;
        public Func<Critter, Spell, bool> IsCollegeMastered;
        public Func<WorldObject, WorldObject, bool> IsMindControlledBy;
        public Func<uint> EnvironmentSpellFlags;
        public delegate CastResult AdmitRule(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin);
        public AdmitRule Admit;
        public Func<Critter, bool, bool> SpendAction;
        public Func<MaintainedSpell, bool> BeginPresentation;
        public Func<MaintainedSpell, SpellStage, IEnumerable<SpellTargetRow>> StageTargets;
        public Func<MaintainedSpell, SpellComponent, IEnumerable<WorldObject>> ComponentTargets;
        public Action<MaintainedSpell, SpellComponent, WorldObject> ExecuteComponent;
        public Action<Critter> ConcentrationLost;
        public Action<Critter> MaintainTerminated;
        public Func<MaintainedSpell, WorldObject, bool> Unlock;
        public Action<WorldObject, string, uint> WriteFlags;
        public Action<MaintainedSpell, WorldObject, string, uint, bool> FlagChanged;
        public Action<SpellTraitBinding> RestoreTrait;
        public Action<MaintainedSpell, WorldObject, int> CorrodeEquipment;
        public Action<MaintainedSpell, WorldObject> DamageApplied;
        public Action<MaintainedSpell, WorldObject> TargetAffected;
        public Action<Critter, Critter> Killed;
        public Action<MaintainedSpell> SummonsRetired;
        public Action<Critter> AptitudeChanged;
        public Action<MaintainedSpell, WorldObject> ShowShieldHit;
        public Action<WorldObject, int> ShowEyeCandy;
        public Action<WorldObject, DamageType, int> Bleed;
        public Action<WorldObject> ConsumableSpent;
        public Action<WorldObject, WorldObject> ItemExhausted;

        Spell ICastingWorld.FindSpell(int id)
            => FindSpell != null ? FindSpell(id) : _inner.FindSpell(id);

        Effect ICastingWorld.BuildEffect(int id, float duration)
            => BuildEffect != null ? BuildEffect(id, duration) : _inner.BuildEffect(id, duration);

        Effect ICastingWorld.BuildEffect(Spell spell, float duration)
            => BuildSpellEffect != null ? BuildSpellEffect(spell, duration) : _inner.BuildEffect(spell, duration);

        Effect ICastingWorld.BuildAuthoredEffect(int id, int cause)
            => BuildAuthoredEffect != null ? BuildAuthoredEffect(id, cause) : _inner.BuildAuthoredEffect(id, cause);

        Critter ICastingWorld.CritterOf(WorldObject obj)
            => CritterOf != null ? CritterOf(obj) : _inner.CritterOf(obj);

        bool ICastingWorld.IsCollegeMastered(Critter caster, Spell spell)
            => IsCollegeMastered != null ? IsCollegeMastered(caster, spell) : _inner.IsCollegeMastered(caster, spell);

        bool ICastingWorld.IsMindControlledBy(WorldObject npc, WorldObject pc)
            => IsMindControlledBy != null ? IsMindControlledBy(npc, pc) : _inner.IsMindControlledBy(npc, pc);

        uint ICastingWorld.EnvironmentSpellFlags => EnvironmentSpellFlags != null ? EnvironmentSpellFlags() : _inner.EnvironmentSpellFlags;

        CastResult ICastingWorld.Admit(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin)
            => Admit != null ? Admit(caster, spell, ref selection, origin) : _inner.Admit(caster, spell, ref selection, origin);

        bool ICastingWorld.SpendAction(Critter caster, bool friendly)
            => SpendAction != null ? SpendAction(caster, friendly) : _inner.SpendAction(caster, friendly);

        bool ICastingWorld.BeginPresentation(MaintainedSpell run)
            => BeginPresentation != null ? BeginPresentation(run) : _inner.BeginPresentation(run);

        IEnumerable<SpellTargetRow> ICastingWorld.StageTargets(MaintainedSpell run, SpellStage stage)
            => StageTargets != null ? StageTargets(run, stage) : _inner.StageTargets(run, stage);

        IEnumerable<WorldObject> ICastingWorld.ComponentTargets(MaintainedSpell run, SpellComponent component)
            => ComponentTargets != null ? ComponentTargets(run, component) : _inner.ComponentTargets(run, component);

        void ICastingWorld.ExecuteComponent(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (ExecuteComponent != null) ExecuteComponent(run, component, target);
            else _inner.ExecuteComponent(run, component, target);
        }

        void ICastingWorld.ConcentrationLost(Critter caster)
        {
            if (ConcentrationLost != null) ConcentrationLost(caster);
            else _inner.ConcentrationLost(caster);
        }

        void ICastingWorld.MaintainTerminated(Critter caster)
        {
            if (MaintainTerminated != null) MaintainTerminated(caster);
            else _inner.MaintainTerminated(caster);
        }

        bool ICastingWorld.Unlock(MaintainedSpell run, WorldObject target)
            => Unlock != null ? Unlock(run, target) : _inner.Unlock(run, target);

        void ICastingWorld.WriteFlags(WorldObject obj, string field, uint flags)
        {
            if (WriteFlags != null) WriteFlags(obj, field, flags);
            else _inner.WriteFlags(obj, field, flags);
        }

        void ICastingWorld.FlagChanged(MaintainedSpell run, WorldObject obj, string field, uint mask, bool on)
        {
            if (FlagChanged != null) FlagChanged(run, obj, field, mask, on);
            else _inner.FlagChanged(run, obj, field, mask, on);
        }

        void ICastingWorld.RestoreTrait(SpellTraitBinding trait)
        {
            if (RestoreTrait != null) RestoreTrait(trait);
            else _inner.RestoreTrait(trait);
        }

        void ICastingWorld.CorrodeEquipment(MaintainedSpell run, WorldObject target, int amount)
        {
            if (CorrodeEquipment != null) CorrodeEquipment(run, target, amount);
            else _inner.CorrodeEquipment(run, target, amount);
        }

        void ICastingWorld.DamageApplied(MaintainedSpell run, WorldObject target)
        {
            if (DamageApplied != null) DamageApplied(run, target);
            else _inner.DamageApplied(run, target);
        }

        void ICastingWorld.TargetAffected(MaintainedSpell run, WorldObject target)
        {
            if (TargetAffected != null) TargetAffected(run, target);
            else _inner.TargetAffected(run, target);
        }

        void ICastingWorld.Killed(Critter target, Critter killer)
        {
            if (Killed != null) Killed(target, killer);
            else _inner.Killed(target, killer);
        }

        void ICastingWorld.SummonsRetired(MaintainedSpell run)
        {
            if (SummonsRetired != null) SummonsRetired(run);
            else _inner.SummonsRetired(run);
        }

        void ICastingWorld.AptitudeChanged(Critter critter)
        {
            if (AptitudeChanged != null) AptitudeChanged(critter);
            else _inner.AptitudeChanged(critter);
        }

        void ICastingWorld.ShowShieldHit(MaintainedSpell run, WorldObject target)
        {
            if (ShowShieldHit != null) ShowShieldHit(run, target);
            else _inner.ShowShieldHit(run, target);
        }

        void ICastingWorld.ShowEyeCandy(WorldObject target, int id)
        {
            if (ShowEyeCandy != null) ShowEyeCandy(target, id);
            else _inner.ShowEyeCandy(target, id);
        }

        void ICastingWorld.Bleed(WorldObject target, DamageType channel, int hitPoints)
        {
            if (Bleed != null) Bleed(target, channel, hitPoints);
            else _inner.Bleed(target, channel, hitPoints);
        }

        void ICastingWorld.ConsumableSpent(WorldObject item)
        {
            if (ConsumableSpent != null) ConsumableSpent(item);
            else _inner.ConsumableSpent(item);
        }

        void ICastingWorld.ItemExhausted(WorldObject holder, WorldObject item)
        {
            if (ItemExhausted != null) ItemExhausted(holder, item);
            else _inner.ItemExhausted(holder, item);
        }
    }
}
