using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// One-shot melee/ranged attack: resolve via <see cref="CombatMath"/>, apply the damage, report the
    /// outcome. The reusable "an attacker swings at a target" step — shared by the player and (later) NPC AI,
    /// independent of real-time vs turn-based pacing. Recoil/timing is the caller's concern.
    /// </summary>
    public static class CombatAction
    {
        public struct Outcome
        {
            public bool Hit;
            public bool Critical;
            public int Damage;
            public bool TargetDied;
        }

        public static Outcome Attack(Critter attacker, Critter target, Weapon weapon)
        {
            if (attacker == null || target == null || weapon == null || !CombatStats.CanAttack(attacker)) return default;
            AttackResult strike = CombatMath.ResolveAttack(attacker, target, weapon, rollDamage: false);
            if (!strike.Hit && strike.Critical)
            {
                CriticalRules.TurnOnAttacker(ref strike, attacker, weapon);
                target = attacker;
            }
            return ApplyAttack(attacker, target, weapon, strike);
        }

        internal static Outcome ApplyAttack(Critter attacker, Critter target, Weapon weapon, AttackResult r)
        {
            var outcome = new Outcome();
            outcome.Hit = r.Hit;
            outcome.Critical = r.Critical;
            if (r.NoMagic) weapon = weapon.WithoutMagic();
            CombatScriptCallbacks.AttackResolved(attacker.Body, target.Body, weapon.SourceItem, r.Hit, r.Critical);
            // combat_process_taunts: a blow that struck its own attacker is a miss worth a remark, critical or not.
            if (r.Hit && (r.Critical || r.Fumble) && attacker is PlayerCharacter && attacker.Body && target.Body)
                CombatScriptCallbacks.World.CriticalByPc(attacker.Body, target.Body, r.Fumble);
            if (r.Hit)
            {
                // Native HIT/CRITTER_HITS scripts run before combat_calc_dmg, so a script's changes
                // to strength/effects affect this strike rather than only the next one.
                CombatMath.ComputeDamage(attacker, target, weapon, new CombatMath.AttackOptions
                { AttackerDamageBonus = CombatStats.DamageBonus(attacker), BackstabDamage = r.BackstabDamage },
                    (min, max) => Random.Range(min, max + 1), r.Damage);
                ApplyUnarmedSpellBonus(attacker, weapon, r.Damage);
                CombatStats.TryApplyDamage(target, r.Damage, out outcome.Damage, attacker,
                    critical: r.Critical, combatHit: true, weapon: weapon, strike: r);
                outcome.TargetDied = CombatStats.IsDead(target);
                if (!weapon.IsRanged && target.Body && (target.Body.SpellFlags & 0x10) != 0
                    && !(attacker.Body && (attacker.Body.SpellFlags & 0x10) != 0))
                {
                    CombatStats.ApplyDamage(attacker, new[] { 0, 0, 0, 5, 0 }, target);
                    if (CombatStats.IsDead(attacker)) Casting.World.Killed(attacker, target);
                }
            }
            return outcome;
        }

        public static void ApplyUnarmedSpellBonus(Critter attacker, Weapon weapon, int[] damage)
        {
            if (attacker == null || !attacker.Body || weapon == null || !weapon.IsUnarmed || damage == null || damage.Length < 5) return;
            uint flags = attacker.Body.SpellFlags;
            if ((flags & 8) != 0) damage[(int)DamageType.Normal] += 5;
            else if ((flags & 0x10) != 0) damage[(int)DamageType.Fire] += 15;
            else if ((flags & 0x20) != 0) damage[(int)DamageType.Fatigue] += 15;
            else if ((flags & 0x80000000) != 0) damage[(int)DamageType.Normal] += 2;
        }

        /// <summary>Action-point cost of an attack (turn-based), from weapon speed (combat.c:3470
        /// combat_attack_cost): fast weapons cost 1, slow ones up to ~7.</summary>
        public static int AttackCost(Weapon weapon, Critter owner = null)
        {
            int s = CombatStats.WeaponSpeed(weapon, owner);
            if (s > 24) return 1;
            if (s > 20) return 2;
            int c = 8 - s / 3;
            return c < 1 ? 1 : c;
        }

    }
}
