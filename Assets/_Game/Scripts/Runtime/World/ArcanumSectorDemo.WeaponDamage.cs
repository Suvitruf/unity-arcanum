using System;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        internal void DamageWeaponObstacle(WorldObject attacker, WorldObject target, Weapon weapon)
        {
            if (!attacker || !target || weapon == null) return;
            var amounts = new int[Weapon.DamageTypeCount];
            CombatMath.ComputeDamage(attacker.Critter, null, weapon, new CombatMath.AttackOptions
            { AttackerDamageBonus = CombatStats.DamageBonus(attacker.Critter) },
                (a, b) => UnityEngine.Random.Range(a, b + 1), amounts);
            bool ignore = weapon.SourceItem && ((weapon.SourceItem.WeaponData?.Flags ?? 0) & 0x80) != 0;
            ApplyObstacleDamage(attacker, attacker, target, amounts, weapon.IsRanged, ignore, weapon: weapon);
        }

        // combat_dmg runs TAKING_DAMAGE even on a wall or an invulnerable object. The callback
        // may suppress the damage or destroy the object; check those states after it returns.
        internal void DamageObstacle(WorldObject attacker, WorldObject target, int[] damage, bool ranged, bool ignoreResistance = false, bool fullHealth = false)
            => ApplyObstacleDamage(attacker, attacker, target, damage, ranged, ignoreResistance, fullHealth);

        private void ApplyObstacleDamage(WorldObject attacker, WorldObject responsible, WorldObject target, int[] damage,
            bool ranged, bool ignoreResistance = false, bool fullHealth = false, Weapon weapon = null)
        {
            if (!target || damage == null || !CombatScriptCallbacks.BeforeDamage(attacker, target) || !target || target.Invulnerable
                || (target.ObjectFlags & 0x00400001) != 0 || target.Type == ObjectType.Wall) return;
            int Resisted(DamageType type, int resistanceIndex)
            {
                if ((int)type >= damage.Length) return 0;
                int amount = damage[(int)type];
                if (ignoreResistance || target.Resistances == null || resistanceIndex >= target.Resistances.Length) return amount;
                return amount - amount * Mathf.Clamp(target.Resistances[resistanceIndex], 0, 95) / 100;
            }
            int amount = fullHealth ? target.HpPoints + target.HpAdjustment - target.HpDamage
                : Resisted(DamageType.Normal, 0) + Resisted(DamageType.Electrical, 2) + Resisted(DamageType.Fire, 1);
            // combat.c:1477 — the difficulty scales what a player's character deals, before the material's share.
            if (attacker && attacker.Critter is Character.PlayerCharacter player)
                amount = Character.GameDifficultyRules.Scale(amount, player.Difficulty);
            if (target.Type == ObjectType.Portal || target.Type == ObjectType.Container)
                amount -= target.Material switch { 0 or 1 or 5 or 11 => 10, 2 => 5, _ => 0 };
            target.HpDamage = Math.Max(0, target.HpDamage + Math.Max(0, amount));
            ReportObjectPoints(target, Math.Max(0, amount));
            if (target.HpDamage < target.HpPoints + target.HpAdjustment)
            {
                NotifyPropertyGuards(responsible, target, true);
                // A blow that breaks the object leaves the weapon whole (combat.c:1925).
                if (amount > 0 && attacker) CombatStatus.WearStrikingWeapon(this, attacker.Critter, target, weapon);
            }
            else BreakFromDamage(target, attacker, responsible, ranged);
        }
    }
}
