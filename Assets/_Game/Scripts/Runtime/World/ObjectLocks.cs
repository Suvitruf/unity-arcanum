using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The lock of a door or a container (engine object.c: <c>object_locked_get</c>, retail 0x441D40).
    /// The flag bits are the same for portals (<c>OPF_*</c>) and containers (<c>OCOF_*</c>).
    /// </summary>
    public static class ObjectLocks
    {
        public const uint Locked = 0x01, Jammed = 0x02, MagicallyHeld = 0x04, NeverLocked = 0x08, AlwaysLocked = 0x10,
            LockedDay = 0x20, LockedNight = 0x40, Busted = 0x80, Sticky = 0x100;

        /// <summary>The engine's two delays, in game milliseconds: a lock that was opened without a key
        /// locks itself again after an hour, a jammed one works again after a day.</summary>
        public const long RelockDelayMs = 3600000, UnjamDelayMs = 86400000;

        public static bool IsLockable(WorldObject obj)
            => obj && (obj.Type == ObjectType.Portal || obj.Type == ObjectType.Container && obj.PrototypeNumber != ArcanumSectorDemo.JunkPilePrototype);

        /// <summary>The object's lock flags (0 for anything that has no lock).</summary>
        public static uint Flags(WorldObject obj)
            => !obj ? 0 : obj.Type == ObjectType.Portal ? obj.PortalFlags : obj.Type == ObjectType.Container ? obj.ContainerFlags : 0;

        public static void SetFlag(WorldObject obj, uint flag, bool on)
        {
            if (!obj) return;
            if (obj.Type == ObjectType.Portal) obj.PortalFlags = on ? obj.PortalFlags | flag : obj.PortalFlags & ~flag;
            else if (obj.Type == ObjectType.Container) obj.ContainerFlags = on ? obj.ContainerFlags | flag : obj.ContainerFlags & ~flag;
        }

        /// <summary><c>object_locked_get</c>: whether the lock holds at this hour. A busted or never-locked
        /// object is open; a day lock holds from 7 to 21, a night lock outside those hours.</summary>
        public static bool IsLocked(WorldObject obj, int hour)
        {
            if (!IsLockable(obj)) return false;
            uint flags = Flags(obj);
            if ((flags & (Busted | NeverLocked)) != 0) return false;
            bool day = hour >= 7 && hour <= 21;
            if ((flags & LockedDay) != 0 && !day) return false;
            if ((flags & LockedNight) != 0 && day) return false;
            return (flags & Locked) != 0;
        }
    }
}
