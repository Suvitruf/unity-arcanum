using System;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Where an attack lands (engine <c>HIT_LOC_*</c>). Random distribution + called-shot penalties.</summary>
    public enum HitLocation { Torso, Head, Arm, Leg }

    /// <summary>The outcome of one resolved attack.</summary>
    public struct AttackResult
    {
        public bool Hit;
        public bool Dodged;
        public bool Critical;        // critical hit (on a hit) or fumble (on a miss)
        public HitLocation Location;
        public int[] Damage;         // per DamageType, post-resistance
        public int TotalDamage;      // sum across types
        public int BackstabDamage;   // what a backstab adds to the normal damage of this strike
        public bool Aimed;           // a called shot (CF_AIM): its critical hits are more severe
        public bool Fumble;          // a critical miss, turned on the attacker (combat flag 0x8)
        public bool NoMagic;         // the target cancelled the weapon's magick (0x20000)
        public DamageFlags Flags;    // decided before the damage step, by a critical miss
    }

    /// <summary>A strike from behind with a blade (combat.c:370): none, one where the target merely
    /// faces away (flag 0x4000), or one whose target neither sees the attacker nor hears it move
    /// (0x8000).</summary>
    public enum Backstab { None, Positional, Unaware }

    /// <summary>
    /// Pure combat math — the mode-independent formulas, ported from the engine (skill.c resolution,
    /// combat.c damage/AC). Identical in real-time and turn-based. No Unity, no side effects: takes the
    /// attacker/target <see cref="Critter"/>s + <see cref="Weapon"/> and returns an <see cref="AttackResult"/>.
    ///
    /// Two derived values it needs aren't fully modelled yet (documentation/combat-and-characters.md, step 2): the target's AC and
    /// the attacker's melee damage bonus. They're taken as <see cref="AttackOptions"/> inputs (caller-supplied)
    /// so the *known* formulas stay exact and the gaps are explicit. The RNG is injected for determinism/testing.
    /// </summary>
    public static class CombatMath
    {
        private const uint FatigueLimiting = 0x80000000; // OCF_FATIGUE_LIMITING
        private const int FatigueDraining = 0x8;         // OCF2_FATIGUE_DRAINING

        public struct AttackOptions
        {
            public int TargetAc;        // 0..95 (engine object_get_ac); caller computes until step 2 derives it
            public int AttackerDamageBonus; // STAT_DAMAGE_BONUS for melee; 0 until step 2 derives it
            public bool Aimed;          // called shot
            public HitLocation AimLocation;
            public Func<int, int, int> Rng; // inclusive [min,max]; defaults to UnityEngine.Random

            /// <summary>skill.c:2298: the target is not in combat mode and neither sees the attacker nor
            /// hears it at an ordinary loudness — 30 easier to hit, when nothing worse holds it.</summary>
            public bool TargetUnaware;

            public Backstab Backstab;
            public int BackstabDamage;  // for the damage step: added to the rolled normal damage

            /// <summary>combat.c:793, :919: the attack was aimed at an occupied bed — its sleeper was
            /// turned out and is struck in its place, thirty easier (the invocation's modifier, which
            /// retail counts twice: once in the difficulty and once in the roll, 0x4C721C).</summary>
            public bool TurnedOutOfBed;
        }

        /// <summary>Resolve an attack with AC + damage-bonus auto-filled from <see cref="CombatStats"/>.</summary>
        public static AttackResult ResolveAttack(Critter attacker, Critter target, Weapon weapon,
            bool aimed = false, HitLocation aimLocation = HitLocation.Torso, Func<int, int, int> rng = null,
            bool rollDamage = true, bool targetUnaware = false, Backstab backstab = Backstab.None, bool turnedOutOfBed = false)
        {
            return ResolveAttack(attacker, target, weapon, new AttackOptions
            {
                TargetAc = CombatStats.ArmorClass(target),
                AttackerDamageBonus = CombatStats.DamageBonus(attacker),
                Aimed = aimed,
                AimLocation = aimLocation,
                Rng = rng,
                TargetUnaware = targetUnaware,
                Backstab = backstab,
                TurnedOutOfBed = turnedOutOfBed,
            }, rollDamage);
        }

        // skill.c:1557 — HIT ⇔ difficulty + d100 ≤ effectiveness.
        public static AttackResult ResolveAttack(Critter attacker, Critter target, Weapon weapon, AttackOptions opt,
            bool rollDamage = true)
        {
            Func<int, int, int> rng = opt.Rng ?? DefaultRng;
            var result = new AttackResult { Damage = new int[Weapon.DamageTypeCount] };
            // combat.c:2644: an unaware target takes five points for each level of Backstab, one that
            // only faces away one point.
            if (opt.Backstab != Backstab.None)
                result.BackstabDamage = Advancement.SkillLevel(attacker, BasicSkill.Backstab) * (opt.Backstab == Backstab.Unaware ? 5 : 1);
            opt.BackstabDamage = result.BackstabDamage;

            result.Aimed = opt.Aimed;
            result.Location = opt.Aimed ? opt.AimLocation : RandomHitLocation(rng);
            if (Misfires(attacker, weapon, rng)) result.Critical = true;
            else if (!ShrugsOff(attacker, target, ref weapon, rng, out result.NoMagic))
                RollSkill(attacker, target, weapon, opt, rng, ref result);

            // combat.c:964 (retail 0x4B36A6 / 0x4B36E4), once the roll, the critical and the dodge are
            // settled: a player's armed fate turns its attack into a critical hit — a miss and a dodged
            // blow too; and the first attack on a player by anybody else into a critical miss.
            if (attacker is PlayerCharacter)
            {
                if (FateRules.Resolve(attacker, Fate.CritHit))
                {
                    result.Hit = true;
                    result.Dodged = false;
                    result.Critical = true;
                }
            }
            else if (target is PlayerCharacter && FateRules.Resolve(target, Fate.CritMiss))
            {
                result.Hit = false;
                result.Critical = true;
            }

            if (!result.Hit || !rollDamage) return result;
            ComputeDamage(attacker, target, weapon, opt, rng, result.Damage);
            for (int i = 0; i < result.Damage.Length; i++) result.TotalDamage += result.Damage[i];
            return result;
        }

        /// <summary>An attack on something that is not a creature: it always lands, unless the weapon
        /// misfires. The player's armed fate overrules a misfire here as well (retail 0x4B367C).</summary>
        public static AttackResult ResolveObjectAttack(Critter attacker, Weapon weapon, HitLocation aimLocation, Func<int, int, int> rng)
        {
            bool aimed = aimLocation != HitLocation.Torso;
            var result = new AttackResult
            {
                Hit = true,
                Aimed = aimed,
                Location = aimed ? aimLocation : RandomHitLocation(rng),
                Damage = new int[Weapon.DamageTypeCount]
            };
            if (Misfires(attacker, weapon, rng))
            {
                result.Hit = false;
                result.Critical = true;
            }
            if (FateRules.Resolve(attacker, Fate.CritHit)) result.Hit = result.Critical = true;
            return result;
        }

        /// <summary>combat.c:866: a technological weapon in a magickal hand may fail before anything is
        /// rolled, against an object as well as against a creature. That is a critical miss.</summary>
        public static bool Misfires(Critter attacker, Weapon weapon, Func<int, int, int> rng)
        {
            WorldObject item = weapon.SourceItem;
            if (!item || weapon.Skill == WeaponSkill.Throwing) return false;
            int chance = ItemPower.MisfireChance(item.ItemComplexity, attacker.MagickAptitude);
            return chance > 0 && rng(1, 100) <= chance;
        }

        // combat.c:887: a target of the opposite aptitude shrugs the weapon off. A magickal melee weapon
        // then strikes as plain steel; anything else misses, with no dodge and no critical.
        private static bool ShrugsOff(Critter attacker, Critter target, ref Weapon weapon, Func<int, int, int> rng, out bool noMagic)
        {
            noMagic = false;
            WorldObject item = weapon.SourceItem;
            if (!item || weapon.Skill == WeaponSkill.Throwing) return false;
            int chance = ItemPower.AdjustmentRatio(item.ItemComplexity, attacker.MagickAptitude, target?.MagickAptitude);
            if (chance <= 0 || rng(1, 100) > chance) return false;
            if (weapon.Skill != WeaponSkill.Melee || item.ItemComplexity <= 0) return true;
            noMagic = true;
            weapon = weapon.WithoutMagic();
            return false;
        }

        private static void RollSkill(Critter attacker, Critter target, Weapon weapon, AttackOptions opt,
            Func<int, int, int> rng, ref AttackResult result)
        {
            int effectiveness = ToHitEffectiveness(attacker, weapon, target);
            int difficulty = ToHitDifficulty(attacker, target, weapon, opt, effectiveness);
            result.Hit = difficulty + rng(1, 100) <= effectiveness;
            if (!result.Hit)
            {
                result.Critical = IsFumble(effectiveness, rng, attacker, weapon);
                if (weapon.Skill == WeaponSkill.Melee && attacker.Skills.BasicTraining(BasicSkill.Melee) == SkillTraining.Master)
                    result.Critical = false;
            }
            else
            {
                result.Critical = IsCriticalHit(effectiveness, weapon, opt, rng, attacker, target);
                if (Dodge(target, rng, out bool fumble))
                {
                    result.Hit = false;
                    result.Dodged = true;
                    result.Critical = fumble;
                }
            }
        }

        // skill.c:771 — attacker success rate by weapon skill.
        public static int ToHitEffectiveness(Critter attacker, Weapon weapon, Critter target = null)
        {
            int skill = weapon.Skill switch
            {
                WeaponSkill.Bow => (int)BasicSkill.Bow,
                WeaponSkill.Throwing => (int)BasicSkill.Throwing,
                WeaponSkill.Firearms => 12 + (int)TechSkill.Firearms,
                _ => (int)BasicSkill.Melee,
            };
            return SkillActions.Effectiveness(attacker, skill, target);
        }

        // combat.c:934 and skill.c:1619. Both invocation rolls happen even for an incapacitated
        // defender. A critical dodge can turn the incoming hit into a critical failure for its owner.
        private static bool Dodge(Critter defender, Func<int, int, int> rng, out bool fumble)
        {
            fumble = false;
            const int skill = (int)BasicSkill.Dodge;
            int effectiveness = SkillActions.Effectiveness(defender, skill, null);
            SkillActions.TryDifficulty(defender, null, null, skill, 0, null, out int difficulty);
            bool success = rng(1, 100) + difficulty <= effectiveness;
            int criticalRoll = rng(1, 100);
            if (!success || CombatStats.IsDead(defender) || CombatStats.IsUnconscious(defender) || defender.Status.IsStunned ||
                (defender.Body && ((defender.Body.SpellFlags & 0x10000) != 0 || (defender.Body.CritterFlags & 0x60) != 0))) return false;
            if (criticalRoll <= defender.Effects.Adjust("crithitchance", effectiveness / 20))
            {
                int chance = defender.Skills.BasicTraining(BasicSkill.Dodge) switch
                {
                    SkillTraining.Apprentice => 10,
                    SkillTraining.Expert => 50,
                    SkillTraining.Master => 100,
                    _ => 0,
                };
                fumble = rng(1, 100) <= chance;
            }
            return true;
        }

        // skill.c:2210 — difficulty accumulates (lower = easier to hit). Modelled subset; see documentation/combat-and-characters.md.
        public static int ToHitDifficulty(Critter attacker, Critter target, Weapon weapon, AttackOptions opt, int effectiveness)
        {
            int difficulty = opt.TurnedOutOfBed ? -60 : 0;
            difficulty -= weapon.BonusToHit;                                       // weapon to-hit bonus

            int strGap = attacker.Stats.Effective(Stat.Strength) - weapon.MinStrength;
            if (strGap < 0) difficulty += -strGap * 5;                             // too weak for the weapon

            // Target armour — which a trained backstabber's strike at an unaware target goes round
            // (skill.c:2326, retail 0x4C873D).
            if (opt.Backstab != Backstab.Unaware || attacker.Skills.BasicTraining(BasicSkill.Backstab) == SkillTraining.None)
                difficulty += effectiveness * (opt.TargetAc / 2) / 100;

            if (opt.Aimed)
            {
                int penalty = CalledShotPenalty(opt.AimLocation);
                // skill.c:2312. Training eases the hit check only. Critical chance uses the full penalty.
                if (weapon.Skill == WeaponSkill.Firearms && attacker.Skills.TechTraining(TechSkill.Firearms) >= SkillTraining.Expert)
                    penalty = 2 * penalty / 3;
                difficulty -= penalty;
            }

            // Target status — incapacitated targets are far easier to hit; the first that holds
            // (skill.c:2289, retail 0x4C862F): paralysed or unconscious, down or stunned, asleep, unaware.
            uint targetFlags = target?.Body ? (uint)target.Body.CritterFlags : 0;
            if ((targetFlags & 0x40) != 0 || CombatStats.IsUnconscious(target)) difficulty -= 50;
            else if (target.Status.IsProne || target.Status.IsStunned || (targetFlags & 0x20) != 0) difficulty -= 30;
            else if ((targetFlags & 0x1000) != 0) difficulty -= 50;
            else if (opt.TargetUnaware) difficulty -= 30;
            // Spell-set injuries share the native flags used by ordinary critical wounds (skill.c:2457).
            uint attackerFlags = attacker.Body ? (uint)attacker.Body.CritterFlags : 0;
            if (attacker.Status.Blind || (attackerFlags & 0x80) != 0) difficulty += 30;
            if ((attackerFlags & 0x200) != 0) difficulty += 50;
            else if (attacker.Status.CrippledArm || (attackerFlags & 0x100) != 0) difficulty += 20;
            return difficulty;
        }

        // skill.c:2066 — crit hit: d100 ≤ effectiveness/divisor (+ called-shot bonus). Combat skills /20.
        public static bool IsCriticalHit(int effectiveness, Weapon weapon, AttackOptions opt, Func<int, int, int> rng,
            Critter attacker = null, Critter target = null)
        {
            int chance = effectiveness / 20; // all our weapon skills are combat skills
            if (opt.Aimed) chance += -CalledShotPenalty(opt.AimLocation) / 5;
            // skill.c:2100 (retail 0x4C8278): a backstab of an unaware target — two for each level of
            // the skill, less the target's level, and twenty more for a Master.
            if (opt.Backstab == Backstab.Unaware && attacker != null)
            {
                chance += 2 * Advancement.SkillLevel(attacker, BasicSkill.Backstab) - (target?.Level ?? 0);
                if (attacker.Skills.BasicTraining(BasicSkill.Backstab) == SkillTraining.Master) chance += 20;
            }

            return rng(1, 100) <= SkillActions.CriticalHitChance(attacker, weapon?.SourceItem, chance, weapon?.MagicSuppressed ?? false);
        }

        // skill.c:2131 — fumble: d100 ≤ (100−effectiveness)/divisor, min 2%. Combat skills /7.
        public static bool IsFumble(int effectiveness, Func<int, int, int> rng, Critter attacker = null, Weapon weapon = null)
            => rng(1, 100) <= SkillActions.FumbleChance(attacker, weapon?.SourceItem, effectiveness, 7, weapon?.MagicSuppressed ?? false);

        // combat.c:2606 / item.c:3399 — per-type damage, then resistance. What a critical hit adds is worked
        // out when the damage is taken (CombatStats.TryApplyDamage).
        public static void ComputeDamage(Critter attacker, Critter target, Weapon weapon, AttackOptions opt,
            Func<int, int, int> rng, int[] outDamage)
        {
            for (int t = 0; t < Weapon.DamageTypeCount; t++)
            {
                CombatStats.WeaponDamageRange(attacker, weapon, t, opt.AttackerDamageBonus, out int min, out int max);
                if (max <= 0) { outDamage[t] = 0; continue; }

                int dam = rng(Math.Min(min, max), Math.Max(min, max));
                if (t == (int)DamageType.Normal) dam += opt.BackstabDamage;
                if (t == (int)DamageType.Fatigue && target?.Body && dam > 0)
                {
                    if ((target.Body.CritterFlags2 & FatigueDraining) != 0) dam *= 4;
                    if (((uint)target.Body.CritterFlags & FatigueLimiting) != 0) dam /= 4;
                }

                int resist = Resistance(target, (DamageType)t);
                if (t == (int)DamageType.Fatigue) resist = 3 * resist / 4; // fatigue resist ×¾
                if (resist > 0) dam -= resist * dam / 100;

                outDamage[t] = Math.Max(0, dam);
            }
        }

        // combat.c:2564 — hit-location distribution: torso 70 / leg 15 / arm 10 / head 5.
        public static HitLocation RandomHitLocation(Func<int, int, int> rng)
        {
            int r = rng(1, 100);
            if (r <= 70) return HitLocation.Torso;
            if (r <= 85) return HitLocation.Leg;
            if (r <= 95) return HitLocation.Arm;
            return HitLocation.Head;
        }

        // combat.c:77 — called-shot to-hit penalties (negative).
        public static int CalledShotPenalty(HitLocation loc)
        {
            switch (loc)
            {
                case HitLocation.Head: return -50;
                case HitLocation.Arm: return -30;
                case HitLocation.Leg: return -30;
                default: return 0; // Torso
            }
        }

        // --- inputs that depend on data we don't fully model yet (kept narrow + replaceable) ---

        // Resistance per damage type — ⚠ not parsed yet (needs armour/critter resistance fields); 0 for now.
        private static int Resistance(Critter target, DamageType type) => 0;

        private static int DefaultRng(int min, int max) => UnityEngine.Random.Range(min, max + 1);
    }
}
