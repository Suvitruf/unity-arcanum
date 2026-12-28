using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Saves
{
    /// <summary>Copies item instance data without moving objects, rendering art or invoking gameplay.
    /// Callers create from the prototype first, then apply the saved state and register its owner/view.</summary>
    public static class ItemSaveMapper
    {
        private static readonly Sap[] AttachmentPoints = (Sap[])Enum.GetValues(typeof(Sap));

        internal static Dictionary<int, int> CaptureNumbers(WorldObject item)
        {
            var numbers = new Dictionary<int, int>(AttachmentPoints.Length);
            foreach (Sap sap in AttachmentPoints) numbers[(int)sap] = item?.ScriptNumber(sap) ?? 0;
            return numbers;
        }

        public static ItemRecord Capture(WorldObject item)
        {
            if (!item) return null;
            var saved = new ItemRecord
            {
                Oid = item.Oid,
                Proto = item.PrototypeNumber,
                InvLocation = item.InvLocation,
                SpellMana = item.SpellMana,
                Ammo = item.AmmoQuantity,
                ItemFlags = item.ItemFlags,
                ItemComplexity = item.ItemComplexity,
                ManaStore = item.ManaStore,
                ManaRechargeDebt = item.ManaRechargeDebt,
                ManaRechargeElapsed = item.ManaRechargeElapsed,
                ArtId = item.ArtId,
                NameIndex = item.NameIndex,
                DescriptionIndex = item.DescriptionIndex,
                DisplayName = item.DisplayName,
                MagicWeightAdjustment = item.MagicWeightAdjustment,
                Weight = item.Weight,
                KeyId = item.Type == ObjectType.Key ? item.KeyId : (int?)null,
                KeyRingIds = item.KeyRingIds != null ? (int[])item.KeyRingIds.Clone() : null,
                Worth = item.Worth,
                GoldQuantity = item.GoldQuantity,
                AmmoItemType = item.AmmoItemType,
                Material = item.Material,
                SoundEffect = item.SoundEffect,
                ItemSpell = item.ItemSpell,
                PendingThrow = item.PendingThrow?.Clone(),
                DecayAtMs = item.ItemDecayAtMs > 0 ? item.ItemDecayAtMs : (long?)null,
                AdditionalItemSpells = item.AdditionalItemSpells != null ? (int[])item.AdditionalItemSpells.Clone() : null,
                ItemAiAction = (item.ItemFlags & 0x200000) != 0 ? item.ItemAiAction : (int?)null,
                ObjectFlags = item.ObjectFlags,
                SpellFlags = item.SpellFlags,
                Off = item.Off,
                Invulnerable = item.Invulnerable,
                Blocks = item.Blocks,
                ClickThrough = item.ClickThrough,
                IsSummoned = item.IsSummoned,
                HpDamage = item.HpDamage,
                WrittenSubtype = item.WrittenSubtype,
                WrittenStartLine = item.WrittenStartLine,
                HpPoints = item.HpPoints,
                HpAdjustment = item.HpAdjustment,
                GenericFlags = item.GenericFlags,
                GenericUsageBonus = item.GenericUsageBonus,
                GenericUsageCountRemaining = item.GenericUsageCountRemaining,
                IsGoldPurse = item.IsGoldPurse,
                FirstHeartbeatDone = item.FirstHeartbeatDone,
                ScriptSlots = new Dictionary<int, long>(),
                WeaponData = CaptureWeapon(item.WeaponData),
                ArmorAc = item.ArmorAc,
                ArmorMagicAc = item.ArmorMagicAc,
                ArmorMagicResist = (int[])item.ArmorMagicResist?.Clone(),
                UnarmedBonusDamage = item.UnarmedBonusDamage,
                ArmorFlags = item.Type == ObjectType.Armor ? (int?)item.ArmorFlags : null,
                UseArtId = item.UseArtId,
                InventoryArtId = item.InventoryArtId,
                PaperDollArtId = item.PaperDollArtId,
                ArmorResist = item.ArmorResist != null ? (int[])item.ArmorResist.Clone() : null,
            };
            // Zero is significant: a removed authored script must stay removed after prototype reconstruction.
            if (item.HasAttachedScripts) saved.ScriptNumbers = CaptureNumbers(item);
            else saved.ClearAllScripts();
            if (item.ScriptSlotsView != null)
                foreach (KeyValuePair<int, WorldObject.ScriptSlotState> slot in item.ScriptSlotsView)
                    saved.ScriptSlots[slot.Key] = slot.Value.Flags | ((long)slot.Value.Counters << 32);
            return saved;
        }

        public static void Apply(ItemRecord saved, WorldObject item)
        {
            if (saved == null || !item) return;
            if (saved.Oid != null) item.Oid = saved.Oid;
            item.PrototypeNumber = saved.Proto;
            item.InvLocation = saved.InvLocation;
            if (saved.SpellMana.HasValue) item.SpellMana = saved.SpellMana.Value;
            if (saved.Ammo.HasValue) item.AmmoQuantity = saved.Ammo.Value;
            if (saved.ItemFlags.HasValue) item.ItemFlags = saved.ItemFlags.Value;
            if (saved.ItemComplexity.HasValue) item.ItemComplexity = saved.ItemComplexity.Value;
            if (saved.ManaStore.HasValue) item.ManaStore = saved.ManaStore.Value;
            if (saved.ManaRechargeDebt.HasValue) item.ManaRechargeDebt = saved.ManaRechargeDebt.Value;
            if (saved.ManaRechargeElapsed.HasValue) item.ManaRechargeElapsed = saved.ManaRechargeElapsed.Value;
            if (saved.ArtId.HasValue) item.ArtId = saved.ArtId.Value;
            if (saved.NameIndex.HasValue) item.NameIndex = saved.NameIndex.Value;
            if (saved.DescriptionIndex.HasValue) item.DescriptionIndex = saved.DescriptionIndex.Value;
            if (saved.DisplayName != null) item.DisplayName = saved.DisplayName;
            if (saved.MagicWeightAdjustment.HasValue) item.MagicWeightAdjustment = saved.MagicWeightAdjustment.Value;
            if (saved.Weight.HasValue) item.Weight = saved.Weight.Value;
            if (saved.KeyId.HasValue) item.KeyId = saved.KeyId.Value;
            if (saved.KeyRingIds != null) item.KeyRingIds = (int[])saved.KeyRingIds.Clone();
            if (saved.Worth.HasValue) item.Worth = saved.Worth.Value;
            if (saved.GoldQuantity.HasValue) item.GoldQuantity = saved.GoldQuantity.Value;
            if (saved.AmmoItemType.HasValue) item.AmmoItemType = saved.AmmoItemType.Value;
            if (saved.Material.HasValue) item.Material = saved.Material.Value;
            if (saved.SoundEffect.HasValue) item.SoundEffect = saved.SoundEffect.Value;
            if (saved.ItemSpell.HasValue) item.ItemSpell = saved.ItemSpell.Value;
            item.PendingThrow = saved.PendingThrow?.Clone();
            item.ItemDecayAtMs = saved.DecayAtMs ?? 0;
            if (saved.AdditionalItemSpells != null) item.AdditionalItemSpells = (int[])saved.AdditionalItemSpells.Clone();
            if (saved.ItemAiAction.HasValue) item.ItemAiAction = saved.ItemAiAction.Value;
            if (saved.ObjectFlags.HasValue) item.ObjectFlags = saved.ObjectFlags.Value;
            if (saved.SpellFlags.HasValue) item.SpellFlags = saved.SpellFlags.Value;
            if (saved.Off.HasValue) item.Off = saved.Off.Value;
            if (saved.Invulnerable.HasValue) item.Invulnerable = saved.Invulnerable.Value;
            if (saved.Blocks.HasValue) item.Blocks = saved.Blocks.Value;
            if (saved.ClickThrough.HasValue) item.ClickThrough = saved.ClickThrough.Value;
            if (saved.IsSummoned.HasValue) item.IsSummoned = saved.IsSummoned.Value;
            if (saved.HpDamage.HasValue) item.HpDamage = saved.HpDamage.Value;
            if (saved.HpPoints.HasValue) item.HpPoints = saved.HpPoints.Value;
            if (saved.HpAdjustment.HasValue) item.HpAdjustment = saved.HpAdjustment.Value;
            if (saved.GenericFlags.HasValue) item.GenericFlags = saved.GenericFlags.Value;
            if (saved.GenericUsageBonus.HasValue) item.GenericUsageBonus = saved.GenericUsageBonus.Value;
            if (saved.GenericUsageCountRemaining.HasValue) item.GenericUsageCountRemaining = saved.GenericUsageCountRemaining.Value;
            if (saved.IsGoldPurse.HasValue) item.IsGoldPurse = saved.IsGoldPurse.Value;
            if (saved.WrittenSubtype.HasValue) item.WrittenSubtype = saved.WrittenSubtype.Value;
            if (saved.WrittenStartLine.HasValue) item.WrittenStartLine = saved.WrittenStartLine.Value;
            if (saved.FirstHeartbeatDone.HasValue) item.FirstHeartbeatDone = saved.FirstHeartbeatDone.Value;
            if (saved.ScriptNumbers != null)
                foreach (KeyValuePair<int, int> script in saved.ScriptNumbers)
                    item.SetScriptNumber((Sap)script.Key, script.Value);
            if (saved.ScriptSlots != null)
            {
                // A present dictionary is a full snapshot. Empty means clear authored/stale local state.
                if (item.ScriptSlotsView != null)
                    foreach (WorldObject.ScriptSlotState slot in item.ScriptSlotsView.Values)
                        slot.Flags = slot.Counters = 0;
                foreach (KeyValuePair<int, long> savedSlot in saved.ScriptSlots)
                {
                    WorldObject.ScriptSlotState slot = item.ScriptSlot(savedSlot.Key);
                    slot.Flags = unchecked((uint)savedSlot.Value);
                    slot.Counters = unchecked((uint)(savedSlot.Value >> 32));
                }
            }
            if (saved.WeaponData != null) item.WeaponData = RestoreWeapon(saved.WeaponData, item.WeaponData);
            if (saved.ArmorFlags.HasValue) item.ArmorFlags = saved.ArmorFlags.Value;
            if (saved.UseArtId.HasValue) item.UseArtId = saved.UseArtId;
            if (saved.InventoryArtId.HasValue) item.InventoryArtId = saved.InventoryArtId;
            if (saved.PaperDollArtId.HasValue) item.PaperDollArtId = saved.PaperDollArtId;
            if (saved.UnarmedBonusDamage.HasValue) item.UnarmedBonusDamage = saved.UnarmedBonusDamage.Value;
            if (saved.ArmorMagicAc.HasValue) item.ArmorMagicAc = saved.ArmorMagicAc.Value;
            if (saved.ArmorMagicResist != null) item.ArmorMagicResist = (int[])saved.ArmorMagicResist.Clone();
            if (saved.ArmorAc.HasValue) item.ArmorAc = saved.ArmorAc.Value;
            if (saved.ArmorResist != null) item.ArmorResist = (int[])saved.ArmorResist.Clone();
        }

        private static ItemWeaponRecord CaptureWeapon(WeaponFields weapon) => weapon == null ? null : new ItemWeaponRecord
        {
            Flags = weapon.Flags,
            BonusToHit = weapon.BonusToHit,
            SpeedFactor = weapon.SpeedFactor,
            MagicHitAdjustment = weapon.MagicHitAdjustment,
            MagicCritHitChance = weapon.MagicCritHitChance,
            MagicCritMissChance = weapon.MagicCritMissChance,
            MagicSpeedAdjustment = weapon.MagicSpeedAdjustment,
            MagicRangeAdjustment = weapon.MagicRangeAdjustment,
            MagicDamageAdjustment = (int[])weapon.MagicDamageAdjustment.Clone(),
            Range = weapon.Range,
            MinStrength = weapon.MinStrength,
            MagicMinStrengthAdjustment = weapon.MagicMinStrengthAdjustment,
            AmmoType = weapon.AmmoType,
            AmmoConsumption = weapon.AmmoConsumption,
            MissileAid = weapon.MissileAid,
            MagicTechComplexity = weapon.MagicTechComplexity,
            DamageMin = (int[])weapon.DamageMin.Clone(),
            DamageMax = (int[])weapon.DamageMax.Clone(),
        };

        private static WeaponFields RestoreWeapon(ItemWeaponRecord saved, WeaponFields authored)
        {
            var weapon = new WeaponFields
            {
                Flags = saved.Flags,
                BonusToHit = saved.BonusToHit,
                SpeedFactor = saved.SpeedFactor,
                MagicHitAdjustment = saved.MagicHitAdjustment ?? authored?.MagicHitAdjustment ?? 0,
                MagicCritHitChance = saved.MagicCritHitChance ?? authored?.MagicCritHitChance ?? 0,
                MagicCritMissChance = saved.MagicCritMissChance ?? authored?.MagicCritMissChance ?? 0,
                MagicSpeedAdjustment = saved.MagicSpeedAdjustment ?? authored?.MagicSpeedAdjustment ?? 0,
                Range = saved.Range,
                MagicRangeAdjustment = saved.MagicRangeAdjustment ?? authored?.MagicRangeAdjustment ?? 0,
                MinStrength = saved.MinStrength,
                MagicMinStrengthAdjustment = saved.MagicMinStrengthAdjustment ?? authored?.MagicMinStrengthAdjustment ?? 0,
                AmmoType = saved.AmmoType,
                AmmoConsumption = saved.AmmoConsumption,
                MissileAid = saved.MissileAid,
                MagicTechComplexity = saved.MagicTechComplexity,
            };
            int[] magic = saved.MagicDamageAdjustment ?? authored?.MagicDamageAdjustment;
            if (magic != null) Array.Copy(magic, weapon.MagicDamageAdjustment, Math.Min(magic.Length, weapon.MagicDamageAdjustment.Length));
            if (saved.DamageMin != null)
                Array.Copy(saved.DamageMin, weapon.DamageMin, Math.Min(saved.DamageMin.Length, weapon.DamageMin.Length));
            if (saved.DamageMax != null)
                Array.Copy(saved.DamageMax, weapon.DamageMax, Math.Min(saved.DamageMax.Length, weapon.DamageMax.Length));
            return weapon;
        }
    }
}
