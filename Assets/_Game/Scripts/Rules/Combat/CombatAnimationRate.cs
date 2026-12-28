using System;
using Arcanum.Formats.Art;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Native animation pacing from anim.c sub_437990 and sub_42EE90.</summary>
    public static class CombatAnimationRate
    {
        public static int FramesPerSecond(uint artId, int authoredFps, int speed, uint spellFlags)
        {
            int fps = authoredFps > 0 ? authoredFps : 10;
            int type = ArtId.Type(artId);
            if ((type != ArtId.TypeCritter && type != ArtId.TypeMonster && type != ArtId.TypeUniqueNpc)
                || (spellFlags & 0x3C) != 0) return fps; // elemental body forms keep their authored cadence
            int body = (int)((artId >> 24) & 7);
            int shortBody = type == ArtId.TypeCritter && (body == 1 || body == 2) ? 4 : 0;
            int anim = (int)((artId >> 6) & 31), weapon = (int)(artId & 15);
            int middle = -1, low = 0, high = 0;
            switch (anim)
            {
                case 1: middle = shortBody + 17; low = shortBody + 6; high = shortBody + 30; break;
                case 3: middle = shortBody + 10; low = shortBody + 4; high = shortBody + 16; break;
                case 6: middle = shortBody + 20; low = shortBody + 8; high = shortBody + 30; break;
                case 20:
                    switch (weapon)
                    {
                        case 1: case 3: middle = 15; low = 7; high = 23; break;
                        case 2: case 8: middle = 10; low = 6; high = 14; break;
                        case 4: case 5: case 7: middle = 14; low = 8; high = 20; break;
                        case 6: middle = 8; low = 3; high = 12; break;
                        case 10: middle = 6; low = 3; high = 10; break;
                        case 13: middle = 12; low = 8; high = 16; break;
                    }
                    break;
                case 21:
                    switch (weapon)
                    {
                        case 1: middle = 13; low = 8; high = 18; break;
                        case 2: case 8: case 13: middle = 10; low = 6; high = 14; break;
                        case 3: middle = 14; low = 8; high = 20; break;
                        case 4: case 5: middle = 11; low = 7; high = 15; break;
                        case 6: case 10: middle = 6; low = 3; high = 10; break;
                        case 7: middle = 13; low = 9; high = 17; break;
                    }
                    break;
            }
            // The retail speed==8 branch deliberately keeps the authored FPS.
            if (middle >= 0)
            {
                if (speed < 8) fps = low + speed * (middle - low) / 8;
                else if (speed > 8) fps = speed < 30 ? middle + speed * (high - middle) / 30 : high;
            }
            return fps;
        }

        public static int FrameMilliseconds(uint artId, int authoredFps, int speed, uint spellFlags)
        {
            int fps = FramesPerSecond(artId, authoredFps, speed, spellFlags);
            int ms = Math.Max(30, Math.Min(800, 1000 / Math.Max(1, fps)));
            int anim = (int)((artId >> 6) & 31);
            if ((anim == 1 || anim == 3 || anim == 6) && (spellFlags & 0x80000) != 0) ms *= 2;
            return ms;
        }

        public static int AttackFrameMilliseconds(uint artId, int authoredFps, int actorSpeed, uint spellFlags, int weaponSpeed)
        {
            int delay = FrameMilliseconds(artId, authoredFps, actorSpeed, spellFlags) - 10 * (weaponSpeed - 10);
            return Math.Max(30, Math.Min(800, delay));
        }
    }
}
