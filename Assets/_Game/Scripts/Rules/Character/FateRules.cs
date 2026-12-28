using System;

namespace Arcanum.Runtime.Character
{
    /// <summary>The twelve things a fate point buys (engine <c>FATE_*</c>, fate.c:19; labels
    /// <c>mes/fate_ui.mes</c> 0…11).</summary>
    public enum Fate
    {
        FullHeal,                   // at once
        ForceGoodReaction,          // the next conversation with somebody who thinks less than the best
        CritHit,                    // the player's next attack
        CritMiss,                   // the next attack on the player by anybody but a player
        SaveAgainstMagick,          // the next resistible magick spell of somebody else on the player
        SpellAtMaximum,             // the player's next spell
        CritSuccessGambling,
        CritSuccessHeal,
        CritSuccessPickPocket,
        CritSuccessRepair,
        CritSuccessPickLocks,
        CritSuccessDisarmTraps,
    }

    /// <summary>
    /// Fate points (engine <c>fate.c</c>, 0x4F5090…0x4F5320). A point is <b>spent when a fate is armed</b>
    /// and given back if the fate is switched off by hand. An armed fate waits — through saves and map
    /// changes, with no time limit — until the thing it is for comes up, and the mere asking uses it,
    /// whether or not the forced outcome then mattered. One of each at a time; any number together.
    /// <para>Points come from scripts and conversations only (<c>SAT_GRANT_ONE_FATE_POINT</c>, the
    /// dialog's <c>fp</c>); there is no schedule by level. They belong to a player's character.</para>
    /// </summary>
    public static class FateRules
    {
        public const int Count = 12;
        public const int MaxPoints = 100; // STAT_FATE_POINTS (stat.c:136)

        // fate_flags (retail 0x5BC48C): the bit of each fate in OBJ_F_PC_FLAGS_FATE; the full heal has none.
        private static readonly int[] Bits = { 0, 0x001, 0x002, 0x004, 0x008, 0x010, 0x020, 0x040, 0x080, 0x100, 0x200, 0x400 };

        /// <summary>An armed fate was used (<c>fate_ui_handle_fate_resolved</c>): the window lets its
        /// button up. Nothing else tells the player.</summary>
        public static event Action<PlayerCharacter, Fate> Resolved;

        public static bool IsArmed(PlayerCharacter pc, Fate fate)
            => pc != null && Bits[(int)fate] != 0 && (pc.Story.ArmedFates & Bits[(int)fate]) != 0;

        /// <summary><c>fate_activate</c> (0x4F50C0): refused when the fate is armed already or no point
        /// is left. The point goes now. The full heal happens at once — also with nothing to heal.</summary>
        public static bool Activate(PlayerCharacter pc, Fate fate)
        {
            if (pc == null || IsArmed(pc, fate) || pc.Story.FatePoints <= 0) return false;
            pc.Story.FatePoints--;
            int bit = Bits[(int)fate];
            if (bit != 0)
            {
                pc.Story.ArmedFates |= bit;
                return true;
            }

            // fate_apply (0x4F52D0): hit points, fatigue and poison; no injury is cured.
            pc.Stats.HpDamage = 0;
            pc.Stats.FatigueDamage = 0;
            pc.Stats.PoisonLevel = 0;
            Resolved?.Invoke(pc, fate);
            return true;
        }

        /// <summary><c>fate_deactivate</c> (0x4F51B0): an armed fate is switched off and its point returned.</summary>
        public static bool Deactivate(PlayerCharacter pc, Fate fate)
        {
            if (!IsArmed(pc, fate)) return false;
            pc.Story.ArmedFates &= ~Bits[(int)fate];
            pc.Story.FatePoints = Math.Min(MaxPoints, pc.Story.FatePoints + 1);
            return true;
        }

        /// <summary><c>fate_resolve</c> (0x4F5270): whether the fate is armed for this critter — and if it
        /// is, it is used up by the asking.</summary>
        public static bool Resolve(Critter critter, Fate fate)
        {
            if (!(critter is PlayerCharacter pc) || !IsArmed(pc, fate)) return false;
            pc.Story.ArmedFates &= ~Bits[(int)fate];
            Resolved?.Invoke(pc, fate);
            return true;
        }

        /// <summary>skill.c:1587: the fate that makes a use of this skill a critical success, if any
        /// (skill numbers: basic 0…11, tech 12…15).</summary>
        public static Fate? ForSkill(int skill)
        {
            switch (skill)
            {
                case 5: return Fate.CritSuccessPickPocket;
                case 8: return Fate.CritSuccessGambling;
                case 10: return Fate.CritSuccessHeal;
                case 12: return Fate.CritSuccessRepair;
                case 14: return Fate.CritSuccessPickLocks;
                case 15: return Fate.CritSuccessDisarmTraps;
                default: return null;
            }
        }
    }
}
