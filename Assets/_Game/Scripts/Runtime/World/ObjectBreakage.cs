using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    /// <summary>Native physical-state queries (object.c object_is_busted, tig art.c item destroyed bit).
    /// Busting and destruction are separate operations; zero HP alone does not imply either state.</summary>
    public static class ObjectBreakage
    {
        public static bool IsWeaponTarget(WorldObject obj) => obj && !obj.Off && (obj.ObjectFlags & 3) == 0
            && (obj.Type == ObjectType.Wall || obj.Type == ObjectType.Portal || obj.Type == ObjectType.Container || obj.Type == ObjectType.Scenery);

        public static bool CanFocusObstacle(WorldObject obj) => IsWeaponTarget(obj) && obj.Type != ObjectType.Wall
            && !obj.Invulnerable && (obj.ObjectFlags & 0x400100u) == 0 && obj.NameIndex != 6719 && !IsBusted(obj);

        public static long RespawnDelayMs(int delay) => delay == 0 ? GameCalendar.MsPerDay :
            delay > 0 ? 8000L * delay : -60000L * delay;

        public static bool IsBusted(WorldObject target)
        {
            if (!target || (target.ObjectFlags & 0x00000001u) != 0) return false;
            switch (target.Type)
            {
                case ObjectType.Portal: return (target.PortalFlags & 0x80u) != 0;
                case ObjectType.Container: return (target.ContainerFlags & 0x80u) != 0;
                case ObjectType.Scenery: return (target.SceneryFlags & 0x02u) != 0;
                case ObjectType.Trap: return (target.TrapFlags & 0x01u) != 0;
                case ObjectType.Weapon:
                case ObjectType.Ammo:
                case ObjectType.Armor:
                case ObjectType.Gold:
                case ObjectType.Food:
                case ObjectType.Scroll:
                case ObjectType.Key:
                case ObjectType.KeyRing:
                case ObjectType.Written:
                case ObjectType.Generic:
                    return IsItemArtDestroyed(target.ArtId);
                default: return false;
            }
        }

        public static bool IsItemArtDestroyed(uint artId)
            => ArtId.Type(artId) == ArtId.TypeItem && (artId & 0x400u) != 0;

        /// <summary>Ports tig_art_item_id_destroyed_set; other art families remain unchanged.</summary>
        public static uint WithItemArtDestroyed(uint artId, bool destroyed)
            => ArtId.Type(artId) != ArtId.TypeItem ? artId : destroyed ? artId | 0x400u : artId & ~0x400u;
    }
}
