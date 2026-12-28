using System;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Opening a door (<c>AG_OPEN_DOOR</c> and <c>AG_ATTEMPT_OPEN_DOOR</c>, anim.c:565 and 592), for the player who clicks
    /// on it and for everybody who walks through it.
    /// </summary>
    internal static class DoorGoal
    {
        private const uint DestroyedFlag = 1; // OF_DESTROYED

        /// <summary>
        /// The lock first (sub_428750, retail 0x428750): a refused door costs nothing, skips SAP_USE, makes no sound and
        /// says nothing. An allowed one costs two action points and runs its use script — a door that leads elsewhere takes
        /// the actor there, one that is guarded may stay shut — and is then asked once more (sub_428550): only a refusal
        /// at that point rattles the lock. A picture of one frame, as most windows have, has nothing to swing (portal_open,
        /// 0x4F0950); the rest is the same for it.
        /// </summary>
        /// <returns>True when the door is open now, or swings.</returns>
        public static bool Open(IDoorWorld world, WorldObject actor, Vector2Int from, WorldObject door)
        {
            // Every attempt runs SAP_UNLOCK. Any of the scripts can move the actor or remove the door.
            bool IsThere() => actor && door && !door.Off && (door.ObjectFlags & DestroyedFlag) == 0;
            bool IsShut() => IsThere() && !door.IsOpen;
            bool Attempt()
            {
                if (!IsShut()) return false;
                Vector2Int delta = door.Tile - from;
                return world.MayUnlockPortal(actor, door, IsoProjection.LocationRot(delta.x, delta.y));
            }

            if (Preflight(Attempt) && IsShut() && world.TrySpend(actor, 2)
                && (!Interaction.HasUseScript(door) || world.RunUseScript(door, actor)))
            {
                bool isAllowed = Attempt();
                if (IsShut())
                {
                    if (!isAllowed) world.RattleLock(door);
                    else if (door.PortalOpenable) world.SwingDoor(door, opens: true);
                }
            }

            return IsThere() && door.IsOpen;
        }

        // sub_428750 repeats a refused attempt through sub_4287E0, ignoring its result. The intermediate sub_428690 check
        // ends the goal on its own.
        internal static bool Preflight(Func<bool> attempt)
        {
            if (!attempt())
            {
                attempt();
                return false;
            }

            if (!attempt()) return false;
            if (attempt()) return true;
            attempt();
            return false;
        }
    }
}
