using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// What the rules of magick and technology ask of the world they work in, and what they tell it. The running game
    /// answers from <c>ArcanumSectorDemo</c>; without a world the answers are those of <see cref="NoCastingWorld"/>.
    /// </summary>
    public interface ICastingWorld
    {
        CastingMemory Memory { get; }

        // ── the data ──────────────────────────────────────────────────────────────────────────────────

        Spell FindSpell(int id);

        /// <summary>A fresh effect by its number in <c>rules/effect.mes</c>.</summary>
        Effect BuildEffect(int id, float duration);

        /// <summary>The effect a spell names itself, for spells without a list of components.</summary>
        Effect BuildEffect(Spell spell, float duration);

        /// <summary>An effect of the list a creature was made with, by its number and its cause. Null lays nothing on.</summary>
        Effect BuildAuthoredEffect(int id, int cause);

        // ── who and what ──────────────────────────────────────────────────────────────────────────────

        Critter CritterOf(WorldObject obj);
        bool IsCollegeMastered(Critter caster, Spell spell);

        /// <summary>The NPC is under this PC's mind control. Asked only of one that carries the flag.</summary>
        bool IsMindControlledBy(WorldObject npc, WorldObject pc);

        /// <summary>The spell flags that count for everybody, such as those of a spell on time itself.</summary>
        uint EnvironmentSpellFlags { get; }

        // ── the cast ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>Range, sight and target. May change what was chosen.</summary>
        CastResult Admit(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin);

        /// <summary>Takes the action points. False when there are too few.</summary>
        bool SpendAction(Critter caster, bool friendly);

        /// <summary>True when an animation or a projectile will call <see cref="Casting.ResumeBegin"/> on arrival.</summary>
        bool BeginPresentation(MaintainedSpell run);

        /// <summary>Null leaves the choice to the rules.</summary>
        IEnumerable<SpellTargetRow> StageTargets(MaintainedSpell run, SpellStage stage);

        /// <summary>Null leaves the choice to the rules.</summary>
        IEnumerable<WorldObject> ComponentTargets(MaintainedSpell run, SpellComponent component);

        /// <summary>The components that are not a matter of numbers: summoning, moving, changing shape.</summary>
        void ExecuteComponent(MaintainedSpell run, SpellComponent component, WorldObject target);

        void ConcentrationLost(Critter caster);
        void MaintainTerminated(Critter caster);

        // ── what it does to things ────────────────────────────────────────────────────────────────────

        /// <summary>False when the lock does not give way.</summary>
        bool Unlock(MaintainedSpell run, WorldObject target);

        /// <summary>Called before the flags change, for what hangs on them: collision, sight, the draw list.</summary>
        void WriteFlags(WorldObject obj, string field, uint flags);

        void FlagChanged(MaintainedSpell run, WorldObject obj, string field, uint mask, bool on);
        void RestoreTrait(SpellTraitBinding trait);
        void CorrodeEquipment(MaintainedSpell run, WorldObject target, int amount);
        void DamageApplied(MaintainedSpell run, WorldObject target);

        /// <summary>The target will not take it kindly.</summary>
        void TargetAffected(MaintainedSpell run, WorldObject target);

        /// <summary>Hit points are used up, by a spell or by what a blow gave back.</summary>
        void Killed(Critter target, Critter killer);

        void SummonsRetired(MaintainedSpell run);
        void AptitudeChanged(Critter critter);

        // ── what is seen of it ────────────────────────────────────────────────────────────────────────

        /// <summary>A shield flares up under a blow.</summary>
        void ShowShieldHit(MaintainedSpell run, WorldObject target);

        void ShowEyeCandy(WorldObject target, int id);

        /// <summary>A splash of blood: the victim, the channel of the damage, the hit points taken.</summary>
        void Bleed(WorldObject target, DamageType channel, int hitPoints);

        // ── what it is paid with ──────────────────────────────────────────────────────────────────────

        /// <summary>The last charge of a stack is spent (<c>item_ammo_transfer</c> destroys it).</summary>
        void ConsumableSpent(WorldObject item);

        void ItemExhausted(WorldObject holder, WorldObject item);
    }

    /// <summary>Rules without a world: nobody forbids anything, nothing is shown.</summary>
    public sealed class NoCastingWorld : ICastingWorld
    {
        public static readonly NoCastingWorld Instance = new NoCastingWorld();

        private NoCastingWorld()
        {
        }

        public CastingMemory Memory { get; } = new CastingMemory();
        public uint EnvironmentSpellFlags => 0;

        public Spell FindSpell(int id) => null;
        public Effect BuildEffect(int id, float duration) => null;
        public Effect BuildEffect(Spell spell, float duration) => null;
        public Effect BuildAuthoredEffect(int id, int cause) => null;
        public Critter CritterOf(WorldObject obj) => obj ? obj.Critter : null;
        public bool IsCollegeMastered(Critter caster, Spell spell) => false;
        public bool IsMindControlledBy(WorldObject npc, WorldObject pc) => false;
        public CastResult Admit(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin) => CastResult.Ok;
        public bool SpendAction(Critter caster, bool friendly) => true;
        public bool BeginPresentation(MaintainedSpell run) => false;
        public IEnumerable<SpellTargetRow> StageTargets(MaintainedSpell run, SpellStage stage) => null;
        public IEnumerable<WorldObject> ComponentTargets(MaintainedSpell run, SpellComponent component) => null;
        public bool Unlock(MaintainedSpell run, WorldObject target) => true;

        public void ExecuteComponent(MaintainedSpell run, SpellComponent component, WorldObject target) { }
        public void ConcentrationLost(Critter caster) { }
        public void MaintainTerminated(Critter caster) { }
        public void WriteFlags(WorldObject obj, string field, uint flags) { }
        public void FlagChanged(MaintainedSpell run, WorldObject obj, string field, uint mask, bool on) { }
        public void RestoreTrait(SpellTraitBinding trait) { }
        public void CorrodeEquipment(MaintainedSpell run, WorldObject target, int amount) { }
        public void DamageApplied(MaintainedSpell run, WorldObject target) { }
        public void TargetAffected(MaintainedSpell run, WorldObject target) { }
        public void Killed(Critter target, Critter killer) { }
        public void SummonsRetired(MaintainedSpell run) { }
        public void AptitudeChanged(Critter critter) { }
        public void ShowShieldHit(MaintainedSpell run, WorldObject target) { }
        public void ShowEyeCandy(WorldObject target, int id) { }
        public void Bleed(WorldObject target, DamageType channel, int hitPoints) { }
        public void ConsumableSpent(WorldObject item) { }
        public void ItemExhausted(WorldObject holder, WorldObject item) { }
    }
}
