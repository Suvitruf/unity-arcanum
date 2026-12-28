using System;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.UI
{
    /// <summary>Which interface art the pointer wears (ui/intgame.c <c>intgame_refresh_cursor</c>
    /// 0x553990 and its mode table <c>intgame_mode_cursors</c>; documentation_unity/controls.md). The world pointer
    /// never depends on what is under it: it tells the mode the interface is in.</summary>
    public static class CursorArt
    {
        public const int Arrow = 0;           // cursor.art
        public const int Spell = 21;          // spellcur.art, seven frames
        public const int Skill = 352;         // skillcur.art
        public const int Combat = 353;        // battlecur.art
        public const int MessageOlder = 498;  // Cursor_UP.ART
        public const int MessageNewer = 499;  // Cursor_DWN.ART
        public const int TechItem = 620;      // TechCur.ART
        public const int ScrollBlocked = 678; // scroll_not.art
        public const int ScrollFirst = 679;   // scroll-0.art … scroll-7.art, up and then clockwise

        private const float DesignWidth = 800f, DesignHeight = 600f;

        /// <summary>How many times the art is enlarged: the whole multiple nearest to the scale of the interface, which
        /// fills 800×600 in the original. The system takes the picture of a pointer in units of its own, and
        /// <paramref name="pixelsPerUnit"/> pixels of the game lie on one of them: 1 on Windows, 2 on a Mac's Retina
        /// display at its full resolution (<see cref="MacWindow.PixelsPerPoint"/>).</summary>
        public static int Enlargement(int width, int height, float pixelsPerUnit)
            => Math.Max(1, (int)Math.Round(Math.Min(width / DesignWidth, height / DesignHeight) / pixelsPerUnit));

        public struct State
        {
            /// <summary>A window, a conversation, barter, the sleep interface, the map, the main menu:
            /// every mode but the main one, the three aiming ones and the follower order.</summary>
            public bool IsWindowMode;
            public bool IsAimingSpell;
            public bool IsAimingSkill;
            public bool IsAimingItem;
            /// <summary>The item being aimed is a technological one (its complexity is below zero).</summary>
            public bool IsAimedItemTech;
            /// <summary>The player is in combat mode (the weapon bits of its art are not NO_WEAPON).</summary>
            public bool IsCombatMode;
            public HitLocation CalledShot;
            /// <summary>The pointer is on a half of the message window: 1 the upper, 2 the lower, 0 neither.</summary>
            public int MessageHalf;
            /// <summary>An item is carried on the pointer.</summary>
            public bool IsCarryingItem;
        }

        /// <summary>The art of the interface's mode — what <c>intgame_refresh_cursor</c> sets.</summary>
        public static int OfMode(in State state)
        {
            // The mode on top of the stack decides, and an aim begun over the inventory stays on top of
            // it (intgame.c:4958-4973): Repair is aimed there, and a spell at a carried item.
            if (state.IsAimingSpell) return Spell;
            if (state.IsAimingSkill) return Skill;
            if (state.IsAimingItem) return state.IsAimedItemTech ? TechItem : Spell;
            if (state.IsWindowMode) return Arrow;
            if (!state.IsCombatMode) return Arrow;
            // Keep the original attack keys and show the actual body part (retail swaps the two limb pictures).
            return state.CalledShot switch
            {
                HitLocation.Head => 818,
                HitLocation.Arm => 820,
                HitLocation.Leg => 819,
                _ => Combat,
            };
        }

        /// <summary>Where the pointer that can scroll no farther is held: by the side that lies on the edge
        /// (<c>scroll_start</c>, scroll.c:389-421; down-left as retail has it).</summary>
        public static (int X, int Y) BlockedHotSpot(int direction, int width, int height) => direction switch
        {
            0 => (width / 2, 0),
            1 => (width - 1, 0),
            2 => (width - 1, height / 2),
            3 => (width - 1, height - 1),
            4 => (width / 2, height - 1),
            5 => (0, height - 1),
            6 => (0, height / 2),
            _ => (0, 0),
        };

        /// <summary>The art shown: the mode's, or the scroll arrow of the half of the message window the
        /// pointer is on — which shows over the plain and the combat pointer only, and not while an
        /// item is carried (intgame.c:2327-2357).</summary>
        public static int Shown(in State state)
        {
            int art = OfMode(state);
            if (state.MessageHalf == 0 || state.IsCarryingItem || (art != Arrow && art != Combat)) return art;
            return state.MessageHalf == 1 ? MessageOlder : MessageNewer;
        }
    }
}
