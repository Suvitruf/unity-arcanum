using System;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>magictech_anim_play_hit_fx and sub_459C10: invocation-owned hit visuals and entangle saves.</summary>
    public static class SpellHitRules
    {
        private const uint Shielded = 0x400;
        private const uint MagneticInversion = 0x00400000;
        private const int KerghanShell = 27389; // BP_KERGHAN_3 + 20
        private const uint Entangled = 0x01000000;

        /// <summary><c>combat_play_hit_fx</c> (0x4B6930). A critical hit skips the scan for the channel that hurt
        /// most, so it draws no blood.</summary>
        /// <param name="channel">The channel that hurt most, none when nothing got through.</param>
        public static void CombatHit(Critter target, Critter attacker, bool critical, DamageType? channel, bool weaponEffect, int hitPoints)
        {
            if (weaponEffect) return;
            if (!critical && channel.HasValue) Wound(target, attacker, channel.Value, hitPoints);
            else React(target, attacker, hitPoints);
        }

        /// <summary><c>anim_play_blood_splotch_fx</c> (0x433020): the blood, then (0x433156) what the spells on the
        /// victim make of the hit.</summary>
        public static void Wound(Critter target, Critter attacker, DamageType channel, int hitPoints)
        {
            WorldObject body = target?.Body;
            if (!body || body.Off || (body.ObjectFlags & 3) != 0 || (body.CritterFlags2 & BloodSplash.Never) != 0) return;
            Casting.World.Bleed(body, channel, hitPoints);
            React(target, attacker, hitPoints);
        }

        // magictech_anim_play_hit_fx (0x459A30).
        private static void React(Critter target, Critter attacker, int hitPoints)
        {
            OnHit(target, attacker);
            // 0x459BCD requests a separate, unowned effect even if a shield also played.
            if (hitPoints == 0 && target?.Body && target.Body.PrototypeNumber == KerghanShell)
                Casting.World.ShowEyeCandy(target.Body, SpellEyeCandyResolver.ExternalKey(1259));
        }

        public static void OnHit(Critter target, Critter attacker = null)
        {
            WorldObject body = target?.Body;
            if (!body) return;
            uint flags = body.SpellFlags;
            if ((flags & Shielded) != 0)
            {
                MaintainedSpell owner = FindOwner(body, Shielded);
                if (owner != null) Casting.World.ShowShieldHit(owner, body);
            }
            if ((flags & MagneticInversion) != 0)
            {
                MaintainedSpell owner = FindOwner(body, MagneticInversion);
                if (owner != null) Casting.World.ShowShieldHit(owner, body);
                else Casting.World.ShowEyeCandy(body, SpellEyeCandyResolver.ExternalKey(1097));
            }
            if ((flags & Entangled) == 0) return;
            MaintainedSpell entangle = FindOwner(body, Entangled);
            if (entangle == null || SurvivesHit(entangle, target, Casting.Rng)) return;
            Casting.World.ShowEyeCandy(body, 643); // native shared resurrection/resistance eye candy
            SpellMaintenance.InterruptLater(entangle);
        }

        private static MaintainedSpell FindOwner(WorldObject target, uint flag)
        {
            if (Casting.Maintenance == null) return null;
            foreach (MaintainedSpell run in Casting.Maintenance.Active)
                if (!run.Ended)
                    foreach (SpellFlagBinding binding in run.OwnedFlags)
                        if (binding.Target == target && binding.Field == "obj_f_spell_flags" && (binding.Mask & flag) == flag)
                            return run;
            return null;
        }

        // Both saves compare the parent with the victim. A thrown item and its thrower can differ.
        internal static bool IsSelf(Critter caster, WorldObject parent, Critter target)
            => parent && target.Body ? parent == target.Body : ReferenceEquals(caster, target);

        // 0x453808 and 0x459C95 check immunity before the self exemption or Fate.
        internal static bool IsImmuneToDisintegrate(Spell spell, WorldObject target)
            => spell.Id == 34 && target && (target.CritterFlags2 & 0x2000) != 0;

        internal static int RawResistance(WorldObject body) => body && body.Resistances?.Length > 4 ? body.Resistances[4] : 0;

        /// <summary>The hit-time save differs from BEGIN: maintained spells can break on a successful
        /// stat save, while their ordinary partial resistance only increases upkeep.</summary>
        public static bool SurvivesHit(MaintainedSpell run, Critter target, Random random)
        {
            if (run == null || target == null || run.Spell.IsTech || run.Unresistable) return true;
            Spell spell = run.Spell;
            if (IsImmuneToDisintegrate(spell, target.Body)) return false;
            if (IsSelf(run.Caster, run.Parent, target)) return true;
            int saveAdjustment = 0;
            if (!FateRules.Resolve(target, Fate.SaveAgainstMagick))
            {
                int resistance = RawResistance(target.Body);
                int aptitude = target.MagickAptitude;
                if (aptitude < 0 && !Casting.IsFateMaximized) resistance = 100 - (aptitude + 100) * (100 - resistance) / 100;
                int roll = random.Next(1, 101);
                int partial = roll < resistance ? resistance - roll : 0;
                if (resistance > 0 && !spell.HasDamage && !spell.IsMaintained)
                {
                    if (spell.ResistStat != -1) saveAdjustment = partial / 10;
                    else if (roll < resistance) return false;
                }
            }
            // 0x459DE1 tests the global left by spell execution only after Fate or d100.
            if (Casting.Maintenance?.LastTargetIsCritter != true) return true;
            if (spell.ResistStat < 0 || spell.ResistStat >= CritterStats.BasicCount) return true;
            int stat = target.Stats.Effective((Stat)spell.ResistStat);
            if (spell.ResistStat == (int)Stat.Willpower && stat >= 20) return false;
            int difficulty = stat + spell.ResistValue - saveAdjustment;
            return difficulty <= 0 || random.Next(1, 21) > difficulty;
        }

        /// <summary>magictech.c:4154: losing water walking on a blocked terrain tile applies anonymous
        /// FULL damage. Resistance does not reduce FULL; ordinary invulnerability/stone gates still apply.</summary>
        public static void WaterWalkingRemoved(Critter target, bool tileBlocked)
        {
            if (target == null || !tileBlocked || CombatStats.IsDead(target)) return;
            CombatStats.ApplyDamage(target, new[] { target.Stats.Hp, 0, 0, 0, 0 }, ignoreResistance: true);
            if (CombatStats.IsDead(target)) Casting.World.Killed(target, null);
        }
    }
}
