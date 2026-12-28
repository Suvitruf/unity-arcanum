using System;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>What a blow does besides its points of damage (engine <c>CDF_*</c>, combat.h). A spell's damage
    /// component carries the same mask in its data.</summary>
    [Flags]
    public enum DamageFlags : uint
    {
        None = 0,
        Death = 0x4,
        Bonus50 = 0x8,
        Bonus100 = 0x10,
        Bonus200 = 0x20,
        Stun = 0x40,
        Knockdown = 0x80,
        Knockout = 0x100,
        Blind = 0x200,
        CrippleArm = 0x400,
        CrippleLeg = 0x800,
        Scar = 0x1000,
        DropWeapon = 0x2000,
        DamageWeapon = 0x4000,
        DestroyWeapon = 0x8000,
        ExplodeWeapon = 0x10000,
        LoseAmmo = 0x20000,
        DestroyAmmo = 0x40000,
        DropHelmet = 0x80000,
        DamageArmor = 0x100000,
    }

    /// <summary><c>OBJ_F_WEAPON_CRIT_HIT_CHART</c>. Anything that is not a weapon crushes.</summary>
    public enum CriticalHitChart { Cutting, Crushing, Impaling, Electrical, Fire }

    /// <summary><c>OBJ_F_WEAPON_CRIT_MISS_CHART</c>.</summary>
    public enum CriticalMissChart { Bladed, Bludgeon, Handled, Guns, Bows, Hands, Explosive, Fire, Electrical }

    /// <summary><c>OBJ_F_CRITTER_CRIT_HIT_CHART</c>: which wounds a body can take.</summary>
    public enum CriticalBodyChart { Biped, Quadruped, Amorphous, Insect, Snake, Avian }

    /// <summary>
    /// The critical hit and critical miss tables (retail <c>0x4B5F40</c> and <c>0x4B6410</c>). Severity comes
    /// from the weapon's magickal adjustment and the attacker's <c>crithiteffect</c> / <c>critfaileffect</c>.
    /// The executable is followed where arcanum-ce differs: a crushing blow never blinds, and the knockout
    /// roll includes its limit.
    /// </summary>
    public static class CriticalRules
    {
        public const int ScarEffect = 50; // EFFECT_SCARRING

        internal static Func<int, int, int> Rng = (min, max) => UnityEngine.Random.Range(min, max + 1);

        /// <summary>The outcome of a critical hit. A blow that lands on its own attacker uses it too.</summary>
        public static DamageFlags Hit(Critter attacker, Critter target, Weapon weapon, AttackResult strike,
            Func<int, int, int> rng = null)
        {
            if (attacker == null || target == null) return DamageFlags.None;
            rng ??= Rng;
            bool Roll(int chance) => rng(1, 100) <= chance;
            WorldObject body = target.Body;
            WorldObject item = weapon?.SourceItem;
            bool npcAttacksPc = target is PlayerCharacter && !(attacker is PlayerCharacter);
            var chart = CriticalHitChart.Crushing;
            int severity = 0;
            if (item && item.Type == ObjectType.Weapon && item.WeaponData != null)
            {
                chart = (CriticalHitChart)item.WeaponData.CritHitChart;
                if (!strike.NoMagic)
                    severity = ItemPower.AdjustMagic(item.WeaponData.MagicCritHitEffect, item.ItemComplexity, attacker.MagickAptitude);
            }
            severity = attacker.Effects.Adjust("crithiteffect", severity);
            if (strike.Aimed) severity += 10;

            DamageFlags result = strike.Flags;
            if (!npcAttacksPc)
            {
                if (Roll(severity + 10)) result |= DamageFlags.Bonus200;
                else if (Roll(severity + 30)) result |= DamageFlags.Bonus100;
                else if (Roll(severity + 60)) result |= DamageFlags.Bonus50;
            }

            var shape = (CriticalBodyChart)(body ? body.CritHitChart : 0);
            uint flags = body ? (uint)body.CritterFlags : 0;
            if (shape != CriticalBodyChart.Amorphous)
            {
                if ((flags & WorldObject.OcfUndead) == 0)
                    result |= Wounds(target, strike, chart, shape, severity, npcAttacksPc, flags, rng);
                if (shape == CriticalBodyChart.Biped)
                {
                    int chance = severity + 5;
                    if (chart == CriticalHitChart.Crushing) chance += 5;
                    if (strike.Location == HitLocation.Leg) chance += 10;
                    if (Roll(chance)) result |= DamageFlags.Knockdown;
                }
            }
            if (EquipmentSlots.WornItem(body, EquipmentSlots.Weapon))
            {
                if (Roll(severity + 10)) result |= DamageFlags.DamageWeapon;
                if (!npcAttacksPc && Roll(severity + 10)) result |= DamageFlags.DropWeapon;
            }
            if (EquipmentSlots.WornItem(body, ArmorSlot(strike.Location)) && Roll(severity + 10)) result |= DamageFlags.DamageArmor;
            return result == DamageFlags.None ? DamageFlags.Bonus50 : result;
        }

        private static DamageFlags Wounds(Critter target, AttackResult strike, CriticalHitChart chart, CriticalBodyChart shape,
            int severity, bool npcAttacksPc, uint flags, Func<int, int, int> rng)
        {
            const uint fatigueImmune = 0x04000000;
            var result = DamageFlags.None;
            bool isPc = target is PlayerCharacter;
            bool helmet = EquipmentSlots.WornItem(target.Body, EquipmentSlots.Helmet);
            HitLocation location = strike.Location;
            bool Roll(int limit) => rng(1, 100) <= limit;

            // critter_check_stat (0x45F060)
            bool Endures(int modifier) => rng(1, RaceCaps.MaxStat(target.Race, Stat.Constitution))
                <= target.Stats.Effective(Stat.Constitution) + modifier;

            int stun = severity + 5;
            if (chart == CriticalHitChart.Crushing || chart == CriticalHitChart.Electrical) stun += 10;
            if (location == HitLocation.Head && !helmet) stun += 10;
            if (Roll(stun) && !Endures(-5))
            {
                result |= DamageFlags.Stun;
                if (!isPc && (flags & fatigueImmune) == 0 && Roll(stun) && !Endures(-5)) result |= DamageFlags.Knockout;
            }

            bool hasArms = shape != CriticalBodyChart.Snake && shape != CriticalBodyChart.Avian;
            if (location == HitLocation.Arm && hasArms)
            {
                if (Roll(severity + 1) && !Endures(-5)) result |= DamageFlags.CrippleArm;
            }
            else if (location == HitLocation.Leg && shape != CriticalBodyChart.Snake)
            {
                if (Roll(severity + 1) && !Endures(-5)) result |= DamageFlags.CrippleLeg;
            }
            else if (location == HitLocation.Head)
            {
                // 0x4B6279: a crushing blow can only knock the helmet off. arcanum-ce lets it blind.
                if (chart == CriticalHitChart.Crushing)
                {
                    if (helmet && Roll(severity + 5)) result |= DamageFlags.DropHelmet;
                }
                else if (!npcAttacksPc && Roll(severity + (helmet ? 0 : 1)) && !Endures(0)) result |= DamageFlags.Blind;
            }

            if (isPc && (!strike.Fumble || !HasScar(target)) && Roll(severity + 5)) result |= DamageFlags.Scar;
            return result;
        }

        private static bool HasScar(Critter critter)
        {
            foreach (Effect effect in critter.Effects.Active)
                if (effect.Id == ScarEffect) return true;
            return false;
        }

        /// <summary>A critical miss strikes its own attacker. Half the time it is a critical hit there as well,
        /// and then the weapon and its ammunition are at risk. The caller applies the result to the attacker.</summary>
        public static void TurnOnAttacker(ref AttackResult strike, Critter attacker, Weapon weapon, Func<int, int, int> rng = null)
        {
            rng ??= Rng;
            bool Roll(int limit) => rng(1, 100) <= limit;
            WorldObject item = weapon?.SourceItem;
            var chart = CriticalMissChart.Hands;
            int severity = 0;
            if (item)
            {
                chart = CriticalMissChart.Bludgeon;
                if (item.Type == ObjectType.Weapon && item.WeaponData != null)
                {
                    chart = (CriticalMissChart)item.WeaponData.CritMissChart;
                    if (!strike.NoMagic)
                        severity = ItemPower.AdjustMagic(item.WeaponData.MagicCritMissEffect, item.ItemComplexity, attacker.MagickAptitude);
                }
            }
            severity = attacker.Effects.Adjust("critfaileffect", severity);

            strike.Aimed = false;
            strike.Fumble = true;
            strike.Hit = true;
            strike.Critical = Roll(50);
            if (!strike.Critical) return;
            if (chart != CriticalMissChart.Hands && Roll(severity + 1)) strike.Flags |= DamageFlags.DestroyWeapon;
            if ((chart == CriticalMissChart.Explosive || chart == CriticalMissChart.Fire || chart == CriticalMissChart.Electrical)
                && Roll(severity + 1)) strike.Flags |= DamageFlags.ExplodeWeapon;
            if (weapon != null && weapon.UsesAmmo)
            {
                if (Roll(severity + 1)) strike.Flags |= DamageFlags.DestroyAmmo;
                else if (Roll(severity + 11)) strike.Flags |= DamageFlags.LoseAmmo;
            }
            // The table is rolled here and again when the damage lands (0x4B4511), as in the engine.
            strike.Flags = Hit(attacker, attacker, weapon, strike, rng);
        }

        /// <summary><c>combat_critter_armor</c> (0x4B54B0): the piece that covers the place struck.</summary>
        public static int ArmorSlot(HitLocation location) => location switch
        {
            HitLocation.Head => EquipmentSlots.Helmet,
            HitLocation.Arm => EquipmentSlots.Gauntlet,
            HitLocation.Leg => EquipmentSlots.Boots,
            _ => EquipmentSlots.Armor,
        };
    }
}
