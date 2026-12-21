using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary>Initializes the same authored item state for ground objects, inventory mobiles and
        /// prototype-created items. Identity, placement, names and artwork stay with the materializer.</summary>
        private static void InitializeItemData(WorldObject item, ObjectInstance instance, ObjectProtoInfo proto)
        {
            SetRouteObjectLight(item, instance, proto);
            item.NameIndex = instance?.NameIndex ?? proto?.NameIndex ?? 0;
            item.DescriptionIndex = instance?.Description ?? proto?.Description ?? 0;
            item.MagicWeightAdjustment = instance?.MagicWeightAdjustment ?? proto?.MagicWeightAdjustment ?? 0;
            item.Weight = instance?.Weight ?? proto?.Weight ?? 0;
            item.KeyId = instance?.KeyId ?? proto?.KeyId ?? 0;
            item.KeyRingIds = instance?.KeyRingIds ?? proto?.KeyRingIds;
            item.Worth = instance?.Worth ?? proto?.Worth ?? 0;
            item.GoldQuantity = instance?.GoldQuantity ?? proto?.GoldQuantity ?? 0;
            item.AmmoQuantity = instance?.AmmoQuantity ?? proto?.AmmoQuantity ?? 0;
            item.AmmoItemType = instance?.AmmoItemType ?? proto?.AmmoItemType ?? -1;
            item.Material = instance?.Material ?? proto?.Material ?? 0;
            item.SoundEffect = instance?.SoundEffect ?? proto?.SoundEffect ?? 0;
            item.ItemFlags = instance?.ItemFlags ?? proto?.ItemFlags ?? 0;
            item.ItemComplexity = instance?.ItemComplexity ?? proto?.ItemComplexity ?? 0;
            item.HpPoints = instance?.HpPoints ?? proto?.HpPoints ?? 0;
            item.HpAdjustment = instance?.HpAdjustment ?? proto?.HpAdjustment ?? 0;
            item.Resistances = instance?.Resistances ?? proto?.Resistances;
            item.GenericFlags = instance?.GenericFlags ?? proto?.GenericFlags ?? 0;
            item.GenericUsageBonus = instance?.GenericUsageBonus ?? proto?.GenericUsageBonus ?? 0;
            item.GenericUsageCountRemaining = instance?.GenericUsageCountRemaining ?? proto?.GenericUsageCountRemaining ?? 0;
            item.WrittenSubtype = instance?.WrittenSubtype ?? proto?.WrittenSubtype ?? -1;
            item.WrittenStartLine = instance?.TextStartLine ?? proto?.TextStartLine ?? 0;
            int spell = instance?.ItemSpell ?? proto?.ItemSpell ?? 10000;
            item.ItemSpell = spell < 0 || spell >= 10000 ? -1 : spell;
            item.AdditionalItemSpells = null;
            if (instance?.AdditionalItemSpells != null || proto?.AdditionalItemSpells != null)
            {
                item.AdditionalItemSpells = new int[4];
                for (int slot = 0; slot < 4; slot++)
                {
                    int id = instance?.AdditionalItemSpells?[slot] ?? proto?.AdditionalItemSpells?[slot] ?? 10000;
                    item.AdditionalItemSpells[slot] = id == 10000 ? -1 : id;
                }
            }
            item.ItemAiAction = instance?.ItemAiAction ?? proto?.ItemAiAction ?? 0;
            item.SpellMana = instance?.SpellMana ?? proto?.SpellMana ?? 0;
            item.ManaStore = instance?.ManaStore ?? proto?.ManaStore ?? 0;
            item.SpellFlags = instance?.SpellFlags ?? proto?.SpellFlags ?? 0;
            item.ObjectFlags = unchecked((uint)(instance?.Flags ?? proto?.Flags ?? 0));
            item.PortalFlags = unchecked((uint)(instance?.PortalFlags ?? proto?.PortalFlags ?? 0));
            item.ContainerFlags = unchecked((uint)(instance?.ContainerFlags ?? proto?.ContainerFlags ?? 0));
            item.SceneryFlags = unchecked((uint)(instance?.SceneryFlags ?? proto?.SceneryFlags ?? 0));
            item.CritterFlags2 = unchecked((uint)(instance?.CritterFlags2 ?? proto?.CritterFlags2 ?? 0));
            item.Off = (item.ObjectFlags & OF_Off) != 0;
            item.Invulnerable = (item.ObjectFlags & OF_Invulnerable) != 0;
            item.ClickThrough = (item.ObjectFlags & OF_ClickThrough) != 0;
            item.IsSummoned = (item.SpellFlags & 0x4000) != 0; // OSF_SUMMONED
            item.HpDamage = instance?.HpDamage ?? 0;
            item.WeaponData = ObjectInstanceReader.ResolveWeapon(instance, proto?.Weapon);
            item.UseArtId = instance?.UseArtId ?? proto?.UseArtId;
            item.InventoryArtId = instance?.InvAid ?? proto?.InvAid;
            item.PaperDollArtId = instance?.PaperDollArtId ?? proto?.PaperDollArtId;
            item.ArmorFlags = instance?.ArmorFlags ?? proto?.ArmorFlags ?? 2;
            item.ArmorMagicAc = instance?.ArmorMagicAc ?? proto?.ArmorMagicAc;
            item.ArmorMagicResist = (int[])(instance?.ArmorMagicResist ?? proto?.ArmorMagicResist)?.Clone();
            item.ArmorAc = instance?.ArmorAc ?? proto?.ArmorAc;
            item.UnarmedBonusDamage = instance?.UnarmedBonusDamage ?? proto?.UnarmedBonusDamage;
            item.ArmorSilentMove = instance?.ArmorSilentMove ?? proto?.ArmorSilentMove ?? 0;
            item.ItemDiscipline = instance?.ItemDiscipline ?? proto?.ItemDiscipline ?? -1;
            item.ArmorMagicSilentMove = instance?.ArmorMagicSilentMove ?? proto?.ArmorMagicSilentMove ?? 0;
            int[] armorResist = instance?.ArmorResist ?? proto?.ArmorResist;
            item.ArmorResist = armorResist != null ? (int[])armorResist.Clone() : null;

            item.DialogNum = ItemScript(instance?.DialogNum, proto?.DialogNum);
            item.UseScriptNum = ItemScript(instance?.UseScriptNum, proto?.UseScriptNum);
            item.ExamineScriptNum = ItemScript(instance?.ExamineScriptNum, proto?.ExamineScriptNum);
            item.HeartbeatScriptNum = ItemScript(instance?.HeartbeatScriptNum, proto?.HeartbeatScriptNum);
            item.FirstHeartbeatScriptNum = ItemScript(instance?.FirstHeartbeatScriptNum, proto?.FirstHeartbeatScriptNum);
            item.DyingScriptNum = ItemScript(instance?.DyingScriptNum, proto?.DyingScriptNum);
            item.ResurrectScriptNum = ItemScript(instance?.ResurrectScriptNum, proto?.ResurrectScriptNum);
            item.EnterCombatScriptNum = ItemScript(instance?.EnterCombatScriptNum, proto?.EnterCombatScriptNum);
            item.NewSectorScriptNum = ItemScript(instance?.NewSectorScriptNum, proto?.NewSectorScriptNum);
            item.WillKosScriptNum = ItemScript(instance?.WillKosScriptNum, proto?.WillKosScriptNum);
            item.BuyObjectScriptNum = ItemScript(instance?.BuyObjectScriptNum, proto?.BuyObjectScriptNum);
            item.DialogOverrideNum = ItemScript(instance?.DialogOverrideNum, proto?.DialogOverrideNum);
            InitializeScriptAttachments(item, instance, proto);
        }

        // The parsed script fast paths use zero for an absent slot, as on the placed-object materializer.
        private static int ItemScript(int? instance, int? prototype) => instance.GetValueOrDefault() != 0
            ? instance.Value : prototype.GetValueOrDefault();
    }
}
