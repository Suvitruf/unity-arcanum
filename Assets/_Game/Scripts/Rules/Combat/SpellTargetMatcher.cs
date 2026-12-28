using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Object predicates from target_context_evaluate, shared by cast and component targeting.</summary>
    public static class SpellTargetMatcher
    {
        public static bool Matches(SpellTargetParameters parameters, WorldObject target, WorldObject caster,
            WorldObject source, bool sameParty = false, bool isParty = false)
        {
            if (parameters == null || parameters.Flags == 0) return true;
            ulong flags = parameters.Flags;
            if ((flags & (SpellTargetFlags.Object | SpellTargetFlags.ObjRadius | SpellTargetFlags.Self)) == 0)
                return true;
            if (!target) return (flags & (SpellTargetFlags.Tile | SpellTargetFlags.List)) != 0;
            bool critter = target.Type == ObjectType.Pc || target.Type == ObjectType.Npc;
            uint critterFlags = (uint)target.CritterFlags;
            uint critterFlags2 = Casting.ReadObjectFlags?.Invoke(target, "obj_f_critter_flags2") ?? 0;
            if (((target.ObjectFlags & 1) != 0 || target.Off) && (!critter || (critterFlags2 & 0x00800000) == 0)) return false;
            if ((target.ObjectFlags & 0x100) != 0 && (!critter || (critterFlags & 0x1000) == 0)) return false;
            if ((target.SpellFlags & parameters.RequiredSpellFlags) != parameters.RequiredSpellFlags) return false;
            if ((target.SpellFlags & parameters.ExcludedSpellFlags) != 0) return false;
            if ((flags & (SpellTargetFlags.ObjSelf | SpellTargetFlags.Self)) != 0)
            {
                if ((flags & SpellTargetFlags.ObjNoSelf) == 0 && target != caster) return false;
            }
            else if ((flags & SpellTargetFlags.ObjNoSelf) != 0 && (target == caster || target == source)) return false;
            if ((flags & SpellTargetFlags.Source) != 0 && (flags & SpellTargetFlags.ObjNoSelf) == 0 && target != source) return false;

            bool dead = target.IsDead || (target.Critter != null && target.Critter.Stats.Hp <= 0);
            if ((flags & SpellTargetFlags.ObjTCritter) != 0)
            {
                if (!critter) return false;
                if ((flags & SpellTargetFlags.ObjTPc) != 0 && target.Type != ObjectType.Pc) return false;
                if ((flags & SpellTargetFlags.ObjNoTPc) != 0 && target.Type == ObjectType.Pc) return false;
                if ((flags & SpellTargetFlags.ObjStCritterDead) != 0 && !dead) return false;
                if ((flags & SpellTargetFlags.ObjNoStCritterDead) != 0 && dead) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterAnimal, SpellTargetFlags.ObjNoStCritterAnimal, critterFlags, 8)) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterUndead, SpellTargetFlags.ObjNoStCritterUndead, critterFlags, 4)) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterDemon, SpellTargetFlags.ObjNoStCritterDemon, critterFlags, 0x02000000)) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterMechanical, SpellTargetFlags.ObjNoStCritterMechanical, critterFlags, 0x20000000)) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterUnrevivifiable, SpellTargetFlags.ObjNoStCritterUnrevivifiable, critterFlags, 0x00800000)) return false;
                if (!Pair(flags, SpellTargetFlags.ObjStCritterUnresurrectable, SpellTargetFlags.ObjNoStCritterUnresurrectable, critterFlags, 0x01000000)) return false;
                int alignment = target.Critter is PlayerCharacter pc ? pc.Story.Alignment
                    : target.StatBase != null && target.StatBase.Length > 19 ? target.StatBase[19] : 0;
                if (target.Critter != null) alignment = target.Critter.Effects.Adjust("alignment", alignment);
                if ((flags & SpellTargetFlags.ObjStCritterGood) != 0 && alignment < 0) return false;
                if ((flags & SpellTargetFlags.ObjStCritterEvil) != 0 && alignment >= 0) return false;
                if ((flags & SpellTargetFlags.ObjNoStCritterGood) != 0 && alignment >= 0) return false;
                if ((flags & SpellTargetFlags.ObjNoStCritterEvil) != 0 && alignment < 0) return false;
                if ((flags & SpellTargetFlags.ObjPoisoned) != 0 && (target.Critter?.Stats.PoisonLevel ?? 0) <= 0) return false;
            }
            else
            {
                if ((flags & SpellTargetFlags.ObjTPortal) != 0)
                {
                    if (target.Type != ObjectType.Portal && ((flags & SpellTargetFlags.ObjTContainer) == 0 || target.Type != ObjectType.Container)) return false;
                }
                else if ((flags & SpellTargetFlags.ObjTContainer) != 0 && target.Type != ObjectType.Container) return false;
                else if ((flags & SpellTargetFlags.ObjTWall) != 0 && target.Type != ObjectType.Wall) return false;
                if ((flags & SpellTargetFlags.ObjNoStCritterDead) != 0 && dead) return false;
            }
            if ((flags & SpellTargetFlags.ObjNoTWall) != 0 && target.Type == ObjectType.Wall) return false;
            if (critter && (flags & (SpellTargetFlags.AllPartyCritters | SpellTargetFlags.PartyCritter)) != 0 && !isParty) return false;
            if (critter && (flags & SpellTargetFlags.NonPartyCritters) != 0 && sameParty) return false;
            int damage = target.Critter?.Stats.HpDamage ?? target.HpDamage;
            bool injured = critter && (critterFlags & 0x780) != 0;
            if ((flags & SpellTargetFlags.ObjDamaged) != 0 && damage <= 0 && !injured) return false;
            if ((flags & SpellTargetFlags.ObjNoDamaged) != 0 && damage > 0 && (!critter || injured)) return false;
            if ((flags & SpellTargetFlags.ObjDamagedPoisoned) != 0 && damage <= 0 && (target.Critter?.Stats.PoisonLevel ?? 0) <= 0) return false;
            if ((flags & SpellTargetFlags.ObjStOpenableLocked) != 0 && !target.Locked) return false;
            if ((flags & SpellTargetFlags.ObjNoStOpenableLocked) != 0 && target.Locked) return false;
            if ((flags & SpellTargetFlags.ObjNoStMagicallyHeld) != 0)
            {
                string field = target.Type == ObjectType.Portal ? "obj_f_portal_flags" : "obj_f_container_flags";
                if (((Casting.ReadObjectFlags?.Invoke(target, field) ?? 0) & 0x4) != 0) return false;
            }
            if ((flags & SpellTargetFlags.ObjMFlesh) != 0 && target.Material != 4) return false;
            // Native target_context_evaluate does not enforce its M_STONE / NO_M_STONE / IN_WALL bits.
            if ((flags & SpellTargetFlags.Summoned) != 0 && (target.SpellFlags & 0x4000) == 0) return false;
            bool inventory = !string.IsNullOrEmpty(target.ParentOid) || (target.ObjectFlags & 0x1000) != 0;
            if ((flags & SpellTargetFlags.ObjInven) != 0 && !inventory) return false;
            if ((flags & SpellTargetFlags.ObjNoInven) != 0 && inventory) return false;
            if ((flags & SpellTargetFlags.ObjNoInvulnerable) != 0 && target.Invulnerable) return false;
            if ((flags & SpellTargetFlags.ObjWeightBelow5) != 0 && (!IsItem(target.Type) || target.Weight >= 5)) return false;
            return true;
        }

        private static bool Pair(ulong flags, ulong required, ulong excluded, uint actual, uint mask)
        {
            return ((flags & required) == 0 || (actual & mask) != 0)
                && ((flags & excluded) == 0 || (actual & mask) == 0);
        }

        private static bool IsItem(ObjectType type) => type >= ObjectType.Weapon && type <= ObjectType.Generic;
    }
}
