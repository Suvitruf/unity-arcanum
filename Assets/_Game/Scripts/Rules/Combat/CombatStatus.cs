using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>What the wounds of a blow need from the world: clips, items on the ground, floating lines.</summary>
    public interface ICombatConditionHost
    {
        void Stun(WorldObject body);
        void KnockDown(WorldObject body);
        bool CanStillWield(WorldObject body, WorldObject item, int slot);
        void DropNearby(WorldObject body, WorldObject item);

        /// <summary>Takes points off an item. True when that broke it.</summary>
        bool DamageItem(WorldObject body, WorldObject item, int amount, WorldObject attacker);
        void DestroyItem(WorldObject body, WorldObject item);
        void Explode(WorldObject body);
        void LoseAmmunition(WorldObject body, WorldObject weapon, bool all);

        /// <summary>Lines of <c>mes/combat.mes</c> over the one who was struck.</summary>
        void Report(WorldObject body, List<int> lines, bool alwaysRed = false);

        /// <summary>The points a blow took, for whoever plays with verbose floats.</summary>
        void ReportPoints(WorldObject body, int hitPoints, int fatigue, int poison);
        void ReportFists(WorldObject body, int points);

        /// <summary>The Auto Switch Weapons option: a player whose weapon is gone takes the next best one.</summary>
        void SwitchWeapon(WorldObject body, WorldObject target);
    }

    /// <summary>
    /// Lays the conditions of a blow on its target, in the order of <c>combat_dmg</c> (retail 0x4B47FA-0x4B5060).
    /// Critical hits, critical misses and the damage components of spells all come through here.
    /// </summary>
    public static class CombatStatus
    {
        private const float StunSeconds = 2.5f, ProneSeconds = 2.5f; // with no world to play the clips
        private const int EquipmentDamage = 10;

        private const int LineCriticalMiss = 2, LineScarred = 3, LineBlinded = 4, LineArm = 5, LineLeg = 6,
            LineArmorDamaged = 7, LineWeaponDamaged = 8, LineAmmoLost = 9, LineCriticalHit = 12, LineBonus50 = 13,
            LineBonus100 = 14, LineBonus200 = 15, LineStunned = 16, LineUnconscious = 17, LineKnockedDown = 18,
            LineWeaponDropped = 19, LineItemDropped = 20, LineWeaponDestroyed = 22, LineWeaponBroken = 23, LineArmorBroken = 24;

        public static void Apply(Critter target, WorldObject attacker, DamageFlags flags, HitLocation location = HitLocation.Torso,
            bool critical = false, bool fumble = false)
            => Apply(CombatScriptCallbacks.World.Conditions, target, attacker, flags, location, critical, fumble);

        internal static void Apply(ICombatConditionHost host, Critter target, WorldObject attacker, DamageFlags flags,
            HitLocation location = HitLocation.Torso, bool critical = false, bool fumble = false)
        {
            if (target == null || (flags == DamageFlags.None && !critical && !fumble)) return;
            var lines = new List<int>();
            if (fumble) lines.Add(LineCriticalMiss);
            else if (critical) lines.Add(LineCriticalHit);
            if ((flags & DamageFlags.Bonus200) != 0) lines.Add(LineBonus200);
            else if ((flags & DamageFlags.Bonus100) != 0) lines.Add(LineBonus100);
            else if ((flags & DamageFlags.Bonus50) != 0) lines.Add(LineBonus50);

            Incapacitate(host, target, attacker, flags, lines);
            if ((flags & DamageFlags.Scar) != 0) Scar(target, attacker, lines);
            if ((flags & DamageFlags.Blind) != 0 && Inflict(target, attacker, InjuryKind.Blind)) lines.Add(LineBlinded);
            if ((flags & DamageFlags.CrippleArm) != 0)
            {
                if (Inflict(target, attacker, InjuryKind.Arm)) lines.Add(LineArm);
                DropUnwieldable(host, target.Body, EquipmentSlots.Weapon, LineWeaponDropped, lines);
                DropUnwieldable(host, target.Body, EquipmentSlots.Shield, LineItemDropped, lines);
            }
            if ((flags & DamageFlags.CrippleLeg) != 0 && Inflict(target, attacker, InjuryKind.Leg)) lines.Add(LineLeg);
            if (host != null && target.Body)
            {
                WearArmor(host, target.Body, attacker, flags, location, lines);
                WearWeapon(host, target.Body, attacker, flags, lines);
                if (target.Body && lines.Count > 0) host.Report(target.Body, lines);
            }
        }

        /// <summary>combat_apply_weapon_wear: an ordinary melee blow that did damage wears what dealt it.</summary>
        internal static void WearStrikingWeapon(ICombatConditionHost host, Critter attacker, WorldObject target, Weapon weapon)
        {
            WorldObject body = attacker?.Body;
            if (host == null || !body || ReferenceEquals(target, null) || weapon == null || weapon.Skill != WeaponSkill.Melee) return;
            WorldObject item = weapon.SourceItem;
            if (ReferenceEquals(item, null))
            {
                int hurt = WeaponWear.ForFists(target.Material, attacker.Stats.Hp);
                attacker.Stats.HpDamage += hurt;
                if (hurt > 0) host.ReportFists(body, hurt);
                return;
            }
            int points = item ? WeaponWear.ForWeapon(target.Material, item) : 0;
            if (points <= 0) return;
            bool broken = host.DamageItem(body, item, points, body);
            if (broken) host.SwitchWeapon(body, target);
            host.Report(body, new List<int> { broken ? LineWeaponBroken : LineWeaponDamaged }, alwaysRed: true);
        }

        private static void Incapacitate(ICombatConditionHost host, Critter target, WorldObject attacker, DamageFlags flags, List<int> lines)
        {
            const DamageFlags down = DamageFlags.Knockdown | DamageFlags.Knockout;
            WorldObject body = target.Body;
            if ((flags & down) != 0)
            {
                if (body)
                {
                    CombatScriptCallbacks.World.EquipmentEvent(body, attacker, CombatScriptCallbacks.ParentGoingUnconscious);
                    if (attacker) CombatScriptCallbacks.World.EquipmentEvent(attacker, body, CombatScriptCallbacks.TargetGoingUnconscious);
                }
                if (host != null && body) host.KnockDown(body);
                else target.Status.Knockdown(ProneSeconds);
                if ((flags & DamageFlags.Knockout) == 0) lines.Add(LineKnockedDown);
                else if (!CombatStats.IsUnconscious(target))
                {
                    target.Stats.FatigueDamage = target.Stats.MaxFatigue + CriticalRules.Rng(10, 20);
                    lines.Add(LineUnconscious);
                }
            }
            else if ((flags & DamageFlags.Stun) != 0 && !target.Status.IsStunned && (!body || (body.CritterFlags & 0x20) == 0))
            {
                if (body) CombatScriptCallbacks.World.EquipmentEvent(body, attacker, CombatScriptCallbacks.ParentStunned);
                if (host != null && body) host.Stun(body);
                else target.Status.Stun(StunSeconds);
                lines.Add(LineStunned);
            }
        }

        private static void Scar(Critter target, WorldObject attacker, List<int> lines)
        {
            Effect scar = Casting.World.BuildEffect(CriticalRules.ScarEffect, 0);
            if (scar == null) return;
            scar.Id = CriticalRules.ScarEffect;
            scar.Cause = EffectCause.Injury;
            target.Effects.Add(scar);
            Inflict(target, attacker, InjuryKind.Scar);
            lines.Add(LineScarred);
        }

        private static void DropUnwieldable(ICombatConditionHost host, WorldObject body, int slot, int line, List<int> lines)
        {
            WorldObject item = EquipmentSlots.WornItem(body, slot);
            if (host == null || !item || host.CanStillWield(body, item, slot)) return;
            host.DropNearby(body, item);
            lines.Add(line);
        }

        private static void WearArmor(ICombatConditionHost host, WorldObject body, WorldObject attacker, DamageFlags flags, HitLocation location, List<int> lines)
        {
            if ((flags & DamageFlags.DamageArmor) != 0)
            {
                WorldObject armor = EquipmentSlots.WornItem(body, CriticalRules.ArmorSlot(location));
                if (armor)
                    lines.Add(host.DamageItem(body, armor, EquipmentDamage, attacker) ? LineArmorBroken : LineArmorDamaged);
            }
            WorldObject helmet = (flags & DamageFlags.DropHelmet) != 0 ? EquipmentSlots.WornItem(body, EquipmentSlots.Helmet) : null;
            if (helmet)
            {
                host.DropNearby(body, helmet);
                lines.Add(LineItemDropped);
            }
        }

        private static void WearWeapon(ICombatConditionHost host, WorldObject body, WorldObject attacker, DamageFlags flags, List<int> lines)
        {
            WorldObject weapon = EquipmentSlots.WornItem(body, EquipmentSlots.Weapon);
            if (!weapon) return;
            if (weapon.Invulnerable || (weapon.ObjectFlags & 0x00400000u) != 0)
                flags &= ~(DamageFlags.ExplodeWeapon | DamageFlags.DestroyWeapon | DamageFlags.DamageWeapon);
            if ((flags & DamageFlags.DamageWeapon) != 0)
                lines.Add(host.DamageItem(body, weapon, EquipmentDamage, attacker) ? LineWeaponBroken : LineWeaponDamaged);
            if ((flags & DamageFlags.ExplodeWeapon) != 0)
            {
                flags |= DamageFlags.DestroyWeapon;
                host.Explode(body);
            }
            if ((flags & DamageFlags.DestroyWeapon) != 0)
            {
                if (weapon) host.DestroyItem(body, weapon);
                lines.Add(LineWeaponDestroyed);
                return;
            }
            if ((flags & (DamageFlags.DestroyAmmo | DamageFlags.LoseAmmo)) != 0)
            {
                host.LoseAmmunition(body, weapon, all: (flags & DamageFlags.DestroyAmmo) != 0);
                lines.Add(LineAmmoLost);
            }
            // A weapon the blow has just broken went into the pack. The engine drops it from there too.
            if ((flags & DamageFlags.DropWeapon) == 0 || !weapon) return;
            host.DropNearby(body, weapon);
            lines.Add(LineWeaponDropped);
        }

        // combat.c records each new condition once. A second arm can be crippled independently.
        // Scars are stackable effects, already applied by the caller. False when the wound is not new.
        internal static bool Inflict(Critter target, WorldObject attacker, InjuryKind kind)
        {
            WorldObject body = target.Body;
            CritterStatus status = target.Status;
            int flags = body ? body.CritterFlags : 0;
            switch (kind)
            {
                case InjuryKind.Blind:
                    if (status.Blind || (flags & 0x80) != 0) return false;
                    status.Blind = true;
                    flags |= 0x80;
                    break;
                case InjuryKind.Arm:
                    if ((flags & 0x200) != 0) return false;
                    if (status.CrippledArm || (flags & 0x100) != 0)
                    {
                        if (!Roll(50)) return false;
                        flags |= 0x200;
                    }
                    status.CrippledArm = true;
                    flags |= 0x100;
                    break;
                case InjuryKind.Leg:
                    if (status.CrippledLeg || (flags & 0x400) != 0) return false;
                    status.CrippledLeg = true;
                    flags |= 0x400;
                    break;
            }
            if (body) body.CritterFlags = flags;
            if (!(target is PlayerCharacter pc) || !attacker ||
                (attacker.Type != ObjectType.Pc && attacker.Type != ObjectType.Npc)) return true;
            int description = attacker == body ? 30286 : attacker.Type == ObjectType.Pc ? 30287 : 0;
            pc.Story.Logbook.AddInjury(new LogbookInjury(kind, attacker.EffectiveName, description));
            return true;
        }

        private static bool Roll(int percent) => CriticalRules.Rng(1, 100) <= percent;
    }
}
