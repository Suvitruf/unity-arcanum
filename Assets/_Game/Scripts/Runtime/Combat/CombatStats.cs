using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Combat-facing derived stats + damage/death helpers, ported from the engine (stat.c derived stats,
    /// object_get_ac, combat damage application). Pure functions over a <see cref="Critter"/>. Fills the
    /// two inputs <see cref="CombatMath.AttackOptions"/> takes (target AC, attacker damage bonus).
    /// Equipment-derived bits (armour AC, weapon STR) plug in once items are wired.
    /// </summary>
    public static class CombatStats
    {
        // stat.c:575 — STAT_SPEED = DEX (action-point budget per turn in TB; min handled at turn start).
        public static System.Func<uint> EnvironmentSpellFlags;

        public static int Speed(Critter c)
        {
            int speed = c.Stats.Effective(Stat.Dexterity);
            if (speed >= 20) speed += 5; // stat_is_extraordinary: effective primary >=20.
            if (((EnvironmentSpellFlags?.Invoke() ?? 0) & 0x04000000) != 0)
                speed += c.Body && (c.Body.SpellFlags & 0x04000000) != 0 ? 10 : -10;
            if (c.Body && (c.Body.CritterFlags & 0x400) != 0) speed -= 5;
            return System.Math.Max(1, System.Math.Min(100, c.Effects.Adjust("speed", speed)));
        }

        /// <summary>item_weapon_magic_speed (item.c:3279). Bare hands have speed 10 regardless of
        /// training. Every armed skill gets the same speed bonus at Apprentice and above.</summary>
        public static int WeaponSpeed(Weapon weapon, Critter owner)
        {
            if (weapon == null || weapon.IsUnarmed) return 10;
            int adjustment = weapon.MagicSpeedAdjustment;
            if (owner == null) return weapon.SpeedFactor + adjustment;
            if (adjustment != 0) adjustment = ItemPower.AdjustMagic(adjustment, weapon.MagicTechComplexity, owner.MagickAptitude);
            SkillTraining training = weapon.Skill switch
            {
                WeaponSkill.Bow => owner.Skills.BasicTraining(BasicSkill.Bow),
                WeaponSkill.Throwing => owner.Skills.BasicTraining(BasicSkill.Throwing),
                WeaponSkill.Firearms => owner.Skills.TechTraining(TechSkill.Firearms),
                _ => Advancement.Training(owner, BasicSkill.Melee),
            };
            return weapon.SpeedFactor + adjustment + (training >= SkillTraining.Apprentice ? 5 : 0);
        }

        // critter_is_active (0x45D790) allows sleeping and prone actors to receive a turn.
        public static bool IsActive(Critter c) => c != null && !IsDead(c) && !IsUnconscious(c)
            && !c.Status.IsStunned && (!c.Body || (!c.Body.IsDead && !c.Body.Off && (c.Body.ObjectFlags & 3) == 0
                && (c.Body.SpellFlags & 0x10000) == 0 && (c.Body.CritterFlags & 0x60) == 0));

        public static bool CanAct(Critter c) => IsActive(c) && !c.Status.IsProne && (!c.Body || (c.Body.CritterFlags & 0x1000) == 0);

        public static bool CanMove(Critter c) => CanAct(c) && (!c.Body || (c.Body.SpellFlags & 0x01000000) == 0);

        public static bool CanAttack(Critter c) => CanAct(c) && (!c.Body || (c.Body.SpellFlags & 4) == 0
            || ((Casting.ReadObjectFlags?.Invoke(c.Body, "obj_f_critter_flags2") ?? 0) & 0x400) != 0);

        // stat.c:560 — STAT_DAMAGE_BONUS = STR − 10, halved if negative (melee normal/fatigue damage).
        public static int DamageBonus(Critter c)
        {
            int v = c.Stats.Effective(Stat.Strength) - 10;
            if (v < 0) v /= 2;
            if (c.Stats.Effective(Stat.Strength) >= 20) v *= 2;
            return System.Math.Max(-50, System.Math.Min(50, c.Effects.Adjust("damage", v)));
        }

        // item_weapon_damage (item.c:3399). Both the weapon comparison and the actual strike use these endpoints.
        public static void WeaponDamageRange(Critter owner, Weapon weapon, int type, int bonus, out int min, out int max)
        {
            min = weapon.DamageMin[type];
            max = weapon.DamageMax[type];
            WorldObject item = weapon.SourceItem;
            bool strengthDamage = type == (int)DamageType.Normal || type == (int)DamageType.Fatigue;
            if (weapon.IsUnarmed && owner?.Body)
            {
                if (AiKos.IsMonstrous(owner.Body))
                {
                    int[] natural = owner.Body.NaturalDamage;
                    int index = 2 * type;
                    min = natural != null && index < natural.Length ? natural[index] : 0;
                    max = natural != null && index + 1 < natural.Length ? natural[index + 1] : 0;
                }
                else if (strengthDamage)
                {
                    WorldObject gauntlet = EquipmentSlots.WornItem(owner.Body, EquipmentSlots.Gauntlet);
                    int unarmedBonus = gauntlet ? gauntlet.UnarmedBonusDamage ?? 0 : 0;
                    min = System.Math.Max(1, unarmedBonus - 25);
                    max = unarmedBonus + 5;
                }
            }
            if (item && weapon.Skill == WeaponSkill.Throwing && ((item.WeaponData?.Flags ?? 0) & 0x10) == 0)
            {
                int weight = type == (int)DamageType.Normal ? CritterMovement.ItemWeight(item, string.IsNullOrEmpty(item.ParentOid) ? null : owner) : 0;
                min = (weight + 99) / 100;
                max = (weight + 49) / 50;
            }
            int limit = max * (weapon.IsUnarmed ? 2 : 3);
            if (weapon.Skill == WeaponSkill.Melee && strengthDamage)
            {
                min = min > 0 && min + bonus <= 0 ? 1 : min + bonus;
                max = max > 0 && max + bonus <= 0 ? 1 : max + bonus;
            }
            int magic = item && item.WeaponData != null
                ? ItemPower.AdjustMagic(item.WeaponData.MagicDamageAdjustment[type], item.ItemComplexity, owner?.MagickAptitude) : 0;
            min = System.Math.Max(0, System.Math.Min(limit, min + magic));
            max = System.Math.Max(0, System.Math.Min(limit, max + magic));
        }

        // stat.c:573 — STAT_AC_ADJUSTMENT = DEX − 10.
        public static int AcAdjustment(Critter c) => c.Effects.Adjust("ac",
            c.Stats.Effective(Stat.Dexterity) - 10, c.Effects.AcDelta);

        // object.c:1733 — AC = base(0) + worn-armour AC adj + AC adjustment(DEX) + effect AC, clamped 0..95.
        public static int ArmorClass(Critter c) => ArmorClass(c, false);

        internal static int ArmorClass(Critter c, bool display)
        {
            int ac = AcAdjustment(c) + WornArmorAc(c, display); // base OBJ_F_AC is 0 for critters
            return ac < 0 ? 0 : (ac > 95 ? 95 : ac);
        }

        // Sum OBJ_F_ARMOR_AC_ADJ over every worn armour piece (helmet/armour/gauntlet/boots/shield).
        private static int WornArmorAc(Critter c, bool display)
        {
            var inv = c?.Body?.Inventory;
            if (inv == null) return 0;
            int sum = 0;
            for (int i = 0; i < inv.Count; i++)
            {
                WorldObject item = inv[i];
                if (!item || !EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                sum += item.ArmorAc ?? 0;
                if (item.ArmorMagicAc.HasValue && (!display || NpcItemServices.IsIdentified(item)))
                    sum += ItemPower.AdjustMagic(item.ArmorMagicAc.Value, item.ItemComplexity, c.MagickAptitude);
            }
            return sum;
        }

        // item_total_attack / item_total_defence, retail 0x4646F2 and 0x464769.
        // Damage and resistance use different type orders. Truncate each mean separately.
        private static readonly int[] AttackWeights = { 12, 12, 18, 15, 12 };
        private static readonly int[] DefenceWeights = { 25, 15, 10, 16, 15 };

        public static int TotalAttack(Critter actor, Weapon weapon)
        {
            int value = 15 * CombatMath.ToHitEffectiveness(actor, weapon);
            int bonus = DamageBonus(actor);
            for (int type = 0; type < AttackWeights.Length; type++)
            {
                WeaponDamageRange(actor, weapon, type, bonus, out int min, out int max);
                value += AttackWeights[type] * ((min + max) / 2);
            }
            return value / 90;
        }

        public static int TotalDefence(Critter actor)
        {
            int value = 24 * ArmorClass(actor, true);
            for (int type = 0; type < DefenceWeights.Length; type++)
                value += DefenceWeights[type] * Resistance(actor, type, true);
            return 2 * (value / 111);
        }

        private const int ResistancePoison = 3; // RESISTANCE_TYPE_POISON
        /// <summary>RESISTANCE_TYPE_MAGIC — a spell's base chance to be resisted (magictech resistance rolls).</summary>
        public const int ResistanceMagic = 4;
        // combat.c:120 combat_damage_to_resistance_tbl — DamageType {Normal,Poison,Electrical,Fire,Fatigue}
        // maps to RESISTANCE_TYPE {Normal,Fire,Electrical,Poison,Magic}; note Fire/Poison swap, Fatigue→Normal.
        private static readonly int[] DamageToResistance = { 0, 3, 2, 1, 0 };

        /// <summary>A critter's total resistance (%) of one <c>RESISTANCE_TYPE_*</c>: base
        /// <c>OBJ_F_RESISTANCE_IDX</c> + worn-armour <c>OBJ_F_ARMOR_RESISTANCE_ADJ_IDX</c> + the CON bonus to
        /// poison (object.c <c>object_get_resistance</c>).</summary>
        public static int Resistance(Critter c, int resistanceType) => Resistance(c, resistanceType, false);

        internal static int Resistance(Critter c, int resistanceType, bool display)
        {
            var body = c?.Body;
            if (body == null) return 0;
            int value = (body.Resistances != null && resistanceType < body.Resistances.Length)
                ? body.Resistances[resistanceType] : 0;

            var inv = body.Inventory;
            if (inv != null)
                for (int i = 0; i < inv.Count; i++)
                {
                    var it = inv[i];
                    if (!it || !EquipmentSlots.IsWornLoc(it.InvLocation)) continue;
                    if (it.ArmorResist != null && resistanceType < it.ArmorResist.Length)
                        value += it.ArmorResist[resistanceType];
                    if (it.ArmorMagicResist != null && resistanceType < it.ArmorMagicResist.Length
                        && (!display || NpcItemServices.IsIdentified(it)))
                        value += ItemPower.AdjustMagic(it.ArmorMagicResist[resistanceType], it.ItemComplexity, c.MagickAptitude);
                }

            if (resistanceType == ResistancePoison) // object.c: +5·(CON−4) when positive
            {
                int con = 5 * (c.Stats.Effective(Stat.Constitution) - 4);
                if (con > 0) value += con;
            }

            value = c.Effects.AdjustResistance(resistanceType, value);
            if (body.Type == Arcanum.Formats.Objects.ObjectType.Npc && AiKos.IsMonstrous(body)) return value;
            return System.Math.Max(0, System.Math.Min(95, value));
        }

        /// <summary>Applies a resolved attack's per-type damage: HP damage for all types, fatigue (subdual)
        /// for the fatigue type. Returns the HP+fatigue actually dealt.</summary>
        public static int ApplyDamage(Critter target, int[] damage, Critter attacker = null,
            bool ignoreResistance = false)
        {
            TryApplyDamage(target, damage, out int dealt, attacker, ignoreResistance);
            return dealt;
        }

        /// <summary>False means default damage processing was canceled, so callers must also skip
        /// attached damage conditions. Zero damage after resistance still counts as processed.</summary>
        public static bool TryApplyDamage(Critter target, int[] damage, out int dealt, Critter attacker = null,
            bool ignoreResistance = false, bool critical = false, WorldObject damageSource = null,
            bool combatHit = false, bool weaponEffect = false, Weapon weapon = null)
        {
            dealt = 0;
            if (target == null || damage == null) return false;
            WorldObject body = target.Body;
            if (!CombatScriptCallbacks.BeforeDamage(damageSource ? damageSource : attacker?.Body, body)) return false;
            if (!ReferenceEquals(body, null) && !body) return false; // script destroyed the target
            if (IsDead(target)) return false; // combat.c:1505 rejects HP-dead critters too
            if (body && (body.IsDead || body.Invulnerable || (body.ObjectFlags & 0x00400001) != 0)) return false;
            // combat_dmg returns before critical effects, equipment events and experience.
            // Weapon attacks still have an outer combat_play_hit_fx call, including bare fists.
            if (body && (body.CritterFlags2 & NighInvulnerable) != 0
                && (!(weapon?.SourceItem) || (weapon.SourceItem.ItemFlags & UberWeapon) == 0))
            {
                if (combatHit && weapon != null) PlayImpact(target, attacker, weapon, critical, false, false, weaponEffect);
                return false;
            }
            if (target.Body && (target.Body.SpellFlags & 0x10000) != 0
                && (target.Body.CritterFlags & (WorldObject.OcfUndead | WorldObject.OcfMechanical)) == 0) return false;
            if (critical) CombatScriptCallbacks.CriticalArmorDamage(attacker?.Body, body);
            if (!ReferenceEquals(body, null) && !body) return false;
            int total = 0, experienceDamage = 0;
            bool positiveDamage = false;
            int healthBefore = HealthPercent(target);
            for (int t = 0; t < damage.Length; t++)
            {
                if (damage[t] <= 0) continue;

                // Resistance reduction (combat.c combat_apply_resistance): reduce by the mapped resistance %;
                // fatigue uses ¾ of NORMAL resistance. Only a positive resistance reduces (no vulnerability here).
                int dmg = damage[t];
                if (!ignoreResistance && t < DamageToResistance.Length)
                {
                    int resist = Resistance(target, DamageToResistance[t]);
                    if (t == (int)DamageType.Fatigue) resist = 3 * resist / 4;
                    if (resist > 0) dmg -= resist * dmg / 100;
                }
                if (dmg <= 0) continue;
                if (t < 4) positiveDamage = true;

                if (t == (int)DamageType.Poison)
                {
                    if (target.Body && (target.Body.CritterFlags & (WorldObject.OcfUndead | WorldObject.OcfMechanical)) != 0)
                        continue;
                    target.Stats.PoisonLevel += dmg;
                }
                else if (t == (int)DamageType.Fatigue)
                {
                    if (target.Body && (target.Body.CritterFlags & 0x04000000) != 0) continue;
                    target.Stats.FatigueDamage += dmg;
                }
                else target.Stats.HpDamage += dmg;
                total += dmg;
                // combat.c: only normal/electrical/fire damage enters the XP ratio, not fatigue or poison.
                if (t == (int)DamageType.Normal || t == (int)DamageType.Electrical || t == (int)DamageType.Fire)
                    experienceDamage += dmg;
            }
            if (attacker != null && body && body.Type == Arcanum.Formats.Objects.ObjectType.Npc && (body.SpellFlags & 0x10000) == 0)
            {
                int xp = CombatExperience.DamageAward(body.ExperienceWorth, body.ExperiencePool,
                    target.Stats.MaxHp, experienceDamage);
                body.ExperiencePool -= xp; // NPC damage drains the pool too, but only a PC receives it.
                if (attacker is PlayerCharacter pc) pc.GiveExperience(xp);
            }
            if (combatHit)
            {
                PlayImpact(target, attacker, weapon, critical, positiveDamage, experienceDamage > 0, weaponEffect);
                if (attacker?.Body && body) CombatScriptCallbacks.ItemHit?.Invoke(attacker.Body, body, weapon);
            }
            // combat.c:1774 — every downward crossing of a fifth of the health counts, there is no "once".
            if (total > 0 && body && healthBefore >= CombatScriptCallbacks.NearDeathPercent
                && HealthPercent(target) < CombatScriptCallbacks.NearDeathPercent)
                CombatScriptCallbacks.NearDeath?.Invoke(body);
            if (body && body.Type == Arcanum.Formats.Objects.ObjectType.Npc && !IsDead(target))
                CombatScriptCallbacks.ProcessAi?.Invoke(body);
            dealt = total;
            return true;
        }

        private const uint NighInvulnerable = 0x200;
        private const int UberWeapon = 0x40000;

        private static void PlayImpact(Critter target, Critter attacker, Weapon weapon, bool critical,
            bool positiveDamage, bool hpDamage, bool weaponEffect)
        {
            if (!weaponEffect && target.Body && weapon?.SourceItem)
                weaponEffect = CombatScriptCallbacks.WeaponHitVisual?.Invoke(weapon.SourceItem, target.Body) == true;
            SpellHitRules.CombatHit(target, attacker, critical, positiveDamage, weaponEffect, hpDamage);
        }

        // 100 * current / maximum hit points, in whole numbers as the engine divides them.
        private static int HealthPercent(Critter c) => c.Stats.MaxHp > 0 ? 100 * c.Stats.Hp / c.Stats.MaxHp : 0;

        // critter.c:608 — dead when current HP ≤ 0.
        public static bool IsDead(Critter c) => c != null && c.Stats.Hp <= 0;

        // critter.c:583 — unconscious when current fatigue ≤ 0 (undead excepted; not modelled yet).
        /// <summary>Fatigue ≤ 0 knocks a critter out — except the undead, who have no fatigue to lose
        /// (engine <c>critter_is_unconscious</c>, critter.c:583: the OCF_UNDEAD check).</summary>
        public static bool IsUnconscious(Critter c) => c != null && c.Stats.Fatigue <= 0
            && !(c.Body && (c.Body.CritterFlags & World.WorldObject.OcfUndead) != 0);
    }
}
