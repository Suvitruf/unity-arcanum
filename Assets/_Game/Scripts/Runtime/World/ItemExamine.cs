using System;
using System.Text;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.UI;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// What the message window says of an item (engine <c>intgame_examine_item</c>, 0x554F10): the picture of its
    /// kind, the name, the line of item_effect.mes or, without one, the numbers of the item itself, the power it has
    /// in these hands, its charges, its weight and its condition. Pure: the texts are handed in.
    /// </summary>
    public static class ItemExamine
    {
        private const int OifHexed = 0x40;
        private const int OgfIsLockpick = 0x2, OgfIsHealingItem = 0x8, OgfShowsCondition = 0x20;
        private const int NoAmmo = 10000;

        // The lines of intgame.mes.
        private const int MagicPowerLine = 2, CriticalFailureLine = 3, WeightLine = 4, StoneLine = 5, QuantityLine = 6,
            KeysLine = 7, SpeedLine = 8, UsesLine = 19, LockpickLine = 71, HealingLine = 72;
        private const int DamageLine = 43, FatigueLine = 44, ToHitLine = 45, RangeLine = 46, PoisonLine = 47, FireLine = 48,
            ElectricalLine = 49, ArmorClassLine = 50, FirstResistanceLine = 51, NoiseLine = 56;

        /// <summary>The texts the block is put together from.</summary>
        public sealed class Texts
        {
            /// <summary>The name to show (<c>object_examine</c>).</summary>
            public string Name;

            /// <summary>The item's line of item_effect.mes or gameitemeffect.mes, null without one.</summary>
            public string Effects;

            /// <summary>A line of intgame.mes.</summary>
            public Func<int, string> Interface;

            /// <summary>The name of an ammunition type.</summary>
            public Func<int, string> Ammunition;
        }

        /// <param name="owner">Who the numbers are for: the wearer of a worn item, else the one who looks.</param>
        public static HudMessage Describe(WorldObject item, Critter owner, Texts texts)
        {
            bool isIdentified = NpcItemServices.IsIdentified(item);
            int complexity = item.ItemComplexity;
            string Line(int number) => texts.Interface(number);

            var message = new HudMessage
            {
                Kind = UiMessageKind.Feedback,
                Text = texts.Name ?? "",
                Header = texts.Name,
                HeaderTint = isIdentified && (item.ItemFlags & OifHexed) != 0 ? HudTint.Orange : complexity > 0 ? HudTint.Blue : HudTint.White,
                IconArt = Icon(item, isIdentified),
                Second = Numbers(item, isIdentified, texts),
                ThirdRight = Charges(item, isIdentified, texts),
                Fourth = $"{Line(WeightLine)}: {CritterMovement.ItemWeight(item, owner)} {Line(StoneLine)}",
            };

            if (item.Type == ObjectType.Weapon)
            {
                message.HeaderRight = $"{Line(SpeedLine)}: {CombatStats.WeaponSpeed(Weapon.FromFields(item.WeaponData), owner)}";
                message.IsHeaderRightRed = true;
            }

            if (isIdentified && (item.Type == ObjectType.Weapon || item.Type == ObjectType.Armor || item.Type == ObjectType.Scroll))
            {
                if (complexity > 0)
                    message.Third = $"{Line(MagicPowerLine)}: {100 * ItemPower.EffectivePower(complexity, owner?.MagickAptitude) / complexity}%";
                else if (complexity < 0)
                    message.Third = $"{Line(CriticalFailureLine)}: {ItemPower.MisfireChance(complexity, owner?.MagickAptitude):+0;-0;+0}%";
            }

            bool hasCondition = item.Type == ObjectType.Weapon || item.Type == ObjectType.Armor
                || (item.Type == ObjectType.Generic && (item.GenericFlags & OgfShowsCondition) != 0);
            if (hasCondition && !ObjectBreakage.IsItemArtDestroyed(item.ArtId))
            {
                int max = SkillActions.MaxHp(item);
                message.FourthRight = $"{max - item.HpDamage}/{max}";
            }
            return message;
        }

        // The row under the name.
        private static string Numbers(WorldObject item, bool isIdentified, Texts texts)
        {
            // An unidentified item keeps its line to itself.
            string effects = isIdentified && !string.IsNullOrEmpty(texts.Effects) ? texts.Effects : null;
            switch (item.Type)
            {
                case ObjectType.Weapon:
                    return effects ?? WeaponNumbers(item, isIdentified, texts);
                case ObjectType.Armor:
                    return effects ?? ArmorNumbers(item, isIdentified, texts);
                case ObjectType.Ammo:
                    return $"{texts.Interface(QuantityLine)}: {item.AmmoQuantity}";
                case ObjectType.Gold:
                    return $"{texts.Interface(QuantityLine)}: {item.GoldQuantity}";
                case ObjectType.Key:
                    return "";
                case ObjectType.KeyRing:
                    return $"{texts.Interface(KeysLine)}: {item.KeyRingIds?.Length ?? 0}";
                case ObjectType.Generic when effects == null && (item.GenericFlags & (OgfIsLockpick | OgfIsHealingItem)) != 0:
                {
                    // Retail keeps the line of item_effect.mes when there is one (0x555233). arcanum-ce overwrites it.
                    int line = (item.GenericFlags & OgfIsLockpick) != 0 ? LockpickLine : HealingLine;
                    return $"{texts.Interface(line)}: {item.GenericUsageBonus:+0;-0;+0}%";
                }
                default:
                    return effects ?? "";
            }
        }

        // The right end of the third row: what a magickal item or a healing kit has left, else the ammunition of a
        // weapon. Retail 0x5554DD-0x55553E writes a number for a positive store and "+" for an endless one, and
        // 0x55557F reads the uses left; arcanum-ce has the first two exchanged and shows the healing bonus.
        private static string Charges(WorldObject item, bool isIdentified, Texts texts)
        {
            if (item.ItemComplexity > 0 && item.SpellMana != 0)
            {
                string left = !isIdentified ? "??" : item.SpellMana > 0 ? item.SpellMana.ToString() : "+";
                return $"{texts.Interface(UsesLine)}: {left}";
            }

            if (item.Type == ObjectType.Generic && (item.GenericFlags & OgfIsHealingItem) != 0)
                return $"{texts.Interface(UsesLine)}: {item.GenericUsageCountRemaining}";

            WeaponFields weapon = item.Type == ObjectType.Weapon ? item.WeaponData : null;
            return weapon != null && weapon.AmmoType != NoAmmo && weapon.AmmoConsumption > 0
                ? $"{texts.Ammunition(weapon.AmmoType)}: {weapon.AmmoConsumption}" : "";
        }

        // format_weapon_stats (0x555910).
        private static string WeaponNumbers(WorldObject item, bool isIdentified, Texts texts)
        {
            WeaponFields weapon = item.WeaponData;
            if (weapon == null) return "";
            bool isMagic = isIdentified && item.ItemComplexity > 0;
            var text = new StringBuilder();
            void Damage(int line, DamageType type) => Append(text, texts, line, weapon.DamageMin[(int)type], weapon.DamageMax[(int)type],
                isMagic ? weapon.MagicDamageAdjustment[(int)type] : 0, false);

            Damage(DamageLine, DamageType.Normal);
            Damage(FatigueLine, DamageType.Fatigue);
            Append(text, texts, ToHitLine, weapon.BonusToHit, 0, isMagic ? weapon.MagicHitAdjustment : 0, true);
            Append(text, texts, RangeLine, weapon.Range == 1 ? 0 : weapon.Range, 0, isMagic ? weapon.MagicRangeAdjustment : 0, false);
            Damage(PoisonLine, DamageType.Poison);
            Damage(FireLine, DamageType.Fire);
            Damage(ElectricalLine, DamageType.Electrical);
            return text.ToString().TrimEnd();
        }

        // format_armor_stats (0x555B50). The rows name the resistances in the order normal, poison, fire, electrical, magic.
        private static readonly int[] ResistanceOrder = { 0, 3, 1, 2, 4 };

        private static string ArmorNumbers(WorldObject item, bool isIdentified, Texts texts)
        {
            bool isMagic = isIdentified && item.ItemComplexity > 0;
            var text = new StringBuilder();
            Append(text, texts, ArmorClassLine, item.ArmorAc ?? 0, 0, isMagic ? item.ArmorMagicAc ?? 0 : 0, false);
            for (int i = 0; i < ResistanceOrder.Length; i++)
                Append(text, texts, FirstResistanceLine + i, At(item.ArmorResist, ResistanceOrder[i]), 0,
                    isMagic ? At(item.ArmorMagicResist, ResistanceOrder[i]) : 0, true);
            Append(text, texts, NoiseLine, item.ArmorSilentMove, 0, isMagic ? item.ArmorMagicSilentMove : 0, true);
            if (EquipmentSlots.ArmorCoverage(item) == EquipmentSlots.GauntletsCoverage)
                Append(text, texts, DamageLine, item.UnarmedBonusDamage ?? 0, 0, 0, true);
            return text.ToString().TrimEnd();
        }

        private static int At(int[] values, int index) => values != null && index < values.Length ? values[index] : 0;

        // append_stat (0x555780).
        private static void Append(StringBuilder text, Texts texts, int line, int min, int max, int adjustment, bool isSigned)
        {
            if (min == 0 && max == 0 && adjustment == 0) return;
            text.Append(texts.Interface(line)).Append(':');
            if (max != 0) text.Append(min).Append('-').Append(max);
            else if (min != 0) text.Append(isSigned ? min.ToString("+0;-0") : min.ToString());
            if (adjustment != 0) text.Append(adjustment.ToString("(+0);(-0)"));
            text.Append("  ");
        }

        // The pictures: intgame_weapon_icons (0x5C6FE4), intgame_ammo_icons (0x5C7020), intgame_armor_type_icons
        // (0x5C7030), intgame_armor_coverage_icons (0x5C7054) and intgame_written_icons (0x5C7070).
        private static readonly int[] WeaponIcons = { 391, 391, 391, 391, 391, 391, 392, 391, 395, 391, 392, 391, 391, 391, 391 };
        private static readonly int[] AmmoIcons = { 398, 399, 400, 401 };
        private static readonly int[] ArmorTypeIcons = { 402, 402, 405, 405, 405, 408, 405, 405, 402 };
        private static readonly int[] ArmorCoverageIcons = { 0, 405, 405, 405, 405, 411, 414 };
        private static readonly int[] WrittenIcons = { 428, 429, 431, 430, 428, 462, 428 };

        /// <summary><c>intgame_item_icon_get</c> (0x554C20). The pictures of weapons and armour come in threes: plain,
        /// magickal, technological. A hexed item that is known for one has its own.</summary>
        public static int Icon(WorldObject item, bool isIdentified)
        {
            if (isIdentified && (item.ItemFlags & OifHexed) != 0) return HexedIcon(item);

            int complexity = item.ItemComplexity;
            int variant = complexity > 0 ? 1 : complexity < 0 ? 2 : 0;
            switch (item.Type)
            {
                case ObjectType.Weapon:
                    return Pick(WeaponIcons, EquipmentSlots.WieldSubtype(item)) + variant;
                case ObjectType.Ammo:
                    return Pick(AmmoIcons, item.AmmoItemType);
                case ObjectType.Armor:
                {
                    int coverage = EquipmentSlots.ArmorCoverage(item);
                    return variant + (coverage == 0 ? Pick(ArmorTypeIcons, EquipmentSlots.WieldSubtype(item)) : Pick(ArmorCoverageIcons, coverage));
                }
                case ObjectType.Gold: return 417;
                case ObjectType.Food:
                    if (complexity > 0) return 418;
                    // Herbology, chemistry and therapeutics have a flask each.
                    return complexity == 0 ? 423 : item.ItemDiscipline switch { 0 => 420, 1 => 421, 7 => 419, _ => 423 };
                case ObjectType.Scroll: return 425;
                case ObjectType.Key: return 426;
                case ObjectType.KeyRing: return 427;
                case ObjectType.Written: return Pick(WrittenIcons, item.WrittenSubtype);
                default: return 432 + variant;
            }
        }

        private static int Pick(int[] icons, int index) => index >= 0 && index < icons.Length ? icons[index] : icons[0];

        private static int HexedIcon(WorldObject item)
        {
            const int Plain = 440;
            int subtype = EquipmentSlots.WieldSubtype(item);
            if (item.Type == ObjectType.Weapon)
                return subtype switch
                {
                    8 => 792,                                  // bow
                    2 or 3 or 4 or 5 or 7 or 13 => 791,        // dagger, sword, axe, mace, two-handed sword, staff
                    _ => Plain,
                };
            if (item.Type != ObjectType.Armor) return Plain;
            return EquipmentSlots.ArmorCoverage(item) switch
            {
                0 => subtype switch { 1 or 8 => 794, 5 => 797, _ => 793 }, // clothes, a robe, armour
                5 => 796,                                      // ring
                6 => 795,                                      // medallion
                _ => 793,
            };
        }
    }
}
