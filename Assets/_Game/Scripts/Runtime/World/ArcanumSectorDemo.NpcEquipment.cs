using System;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const int CheckWield = 0x40, CheckWeapon = 0x80;

        internal bool CheckNpcWield(WorldObject actor, WorldObject target)
        {
            if (!actor || (actor.NpcFlags & (CheckWield | CheckWeapon)) == 0) return false;
            int request = (actor.NpcFlags & CheckWield) != 0 ? CheckWield : CheckWeapon;
            if (actor.EnsureCritter() != null && actor.Inventory != null)
            {
                if (request == CheckWield)
                {
                    for (int slot = 0; slot <= EquipmentSlots.Boots && actor && !actor.IsDead; slot++)
                        WieldBest(actor, target, slot);
                }
                else WieldBest(actor, target, EquipmentSlots.Weapon);
            }
            if (actor) actor.NpcFlags &= ~request;
            return true;
        }

        private bool NpcEquipmentArtExists(uint art) => _pictures.FindClip(art) != null;

        private static WorldObject WornItem(WorldObject actor, int slot)
            => EquipmentSlots.WornItem(actor, slot);

        private void WieldBest(WorldObject actor, WorldObject target, int slot)
        {
            int location = EquipmentSlots.LocOf(slot);
            WorldObject old = WornItem(actor, slot);
            WorldObject previous = old;
            if (old && !CanNpcWield(actor, old, slot))
            {
                ReturnWornItem(actor, old);
                if (!actor || actor.IsDead) return;
                old = WornItem(actor, slot);
            }
            WorldObject best = slot == EquipmentSlots.Weapon ? null : old;
            WorldObject withinRange = null;
            int score = best ? EquipmentWorth(best) : int.MinValue;
            int rangeScore = int.MinValue;
            Critter defender = target ? target.EnsureCritter() : null;
            int distance = target ? CombatGeometry.TileDistance(LiveTileOf(actor), LiveTileOf(target)) : 0;
            foreach (WorldObject item in actor.Inventory)
            {
                if (!item || !CanNpcWield(actor, item, slot)) continue;
                if (slot != EquipmentSlots.Weapon)
                {
                    if (EquipmentSlots.IsWornLoc(item.InvLocation)) continue;
                    int worth = EquipmentWorth(item);
                    if (worth > score) { best = item; score = worth; }
                    continue;
                }
                if (item.WeaponData == null) continue;
                Weapon weapon = WeaponResolver.FromItem(item, actor.Critter);
                if (weapon.UsesAmmo && weapon.AmmoConsumption > Ammunition.Quantity(actor, weapon.AmmoType)) continue;
                int value = WeaponWieldScore(actor.Critter, defender, weapon);
                if (value > score || (value == score && (!best || item.CreationOrder > best.CreationOrder)))
                { score = value; best = item; }
                if (target && weapon.Range >= distance && (value > rangeScore
                    || (value == rangeScore && (!withinRange || item.CreationOrder > withinRange.CreationOrder))))
                { rangeScore = value; withinRange = item; }
            }
            if (withinRange) best = withinRange;
            if (best && best != old)
            {
                // item_wield_set tests the old weapon against the pack with both items temporarily removed.
                int displacedLocation = -1;
                if (old && _itemRules.CheckInsert(old, actor, out displacedLocation, best) != ItemRefusal.None) return;
                _packs.SetLocation(best, actor, location, displacedLocation);
            }
            else if (!best && old && slot == EquipmentSlots.Weapon) ReturnWornItem(actor, old);

            if (slot == EquipmentSlots.Armor && actor && WornItem(actor, slot) != previous)
            {
                WorldObject torso = WornItem(actor, slot);
                uint palette = torso ? (torso.UseArtId ?? torso.ArtId) : _protos.Get(actor.PrototypeNumber)?.CurrentArtId ?? actor.ArtId;
                actor.SetArt(ItemRules.WornArmorArt(actor.ArtId, palette, torso ? EquipmentSlots.WieldSubtype(torso) : 0));
                RefreshEquipment(actor);
            }
        }

        private void ReturnWornItem(WorldObject actor, WorldObject item)
        {
            // sub_464C80 (item.c:2633): it is tested while it is still worn, so its weight counts twice.
            if (_itemRules.CheckInsert(item, actor, out int free) == ItemRefusal.None) _packs.SetLocation(item, actor, free);
        }

        private static int EquipmentWorth(WorldObject item) => NpcItemServices.IsIdentified(item) ? Math.Max(2, item.Worth) : 300;

        // item_wield_best, retail 0x465300 and 0x465420: accumulate all five average damages and keep the best in-range score.
        private static int WeaponWieldScore(Critter actor, Critter target, Weapon weapon)
        {
            int skill = weapon.Skill switch
            {
                WeaponSkill.Throwing => (int)BasicSkill.Throwing,
                WeaponSkill.Bow => (int)BasicSkill.Bow,
                WeaponSkill.Firearms => 12 + (int)TechSkill.Firearms,
                _ => (int)BasicSkill.Melee
            };
            int chance = skill == (int)BasicSkill.Melee || SkillActions.Level(actor, skill) != 0
                ? SkillActions.Effectiveness(actor, skill, target) : -1;
            if (chance == 0) chance = -1;
            int damage = 0;
            int bonus = CombatStats.DamageBonus(actor);
            for (int t = 0; t < Weapon.DamageTypeCount; t++)
            {
                CombatStats.WeaponDamageRange(actor, weapon, t, bonus, out int min, out int max);
                damage += (min + max) / 2;
            }
            return damage * chance / 100;
        }

        private bool CanNpcWield(WorldObject actor, WorldObject item, int slot)
            => _itemRules.CheckWield(actor, item, slot) == ItemRefusal.None;
    }
}
