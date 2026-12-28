using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The player uses a thing: from how far, whether at all, and in which order a door, a bed, a chest, a body or a
    /// person is asked. How the player gets there is for those who walk.
    /// </summary>
    public sealed class PlayerUse
    {
        /// <summary><c>ai_max_dialog_distance</c> (ai.c:4335): a player speaks from under five tiles.</summary>
        public const int TalkRange = 5;

        private const int SceneryRange = 2;
        internal const uint PolymorphedFlag = 0x20000; // OSF_POLYMORPHED
        private const uint DestroyedFlag = 1;         // OF_DESTROYED

        private readonly IUseWorld _world;

        public PlayerUse(IUseWorld world) => _world = world;

        /// <summary>The thing answers a click by itself. Every piece of scenery does, script or no script
        /// (intgame.c:3364), and every door and window, also one whose picture has nothing to open (intgame.c:3428): the
        /// player goes up to it.</summary>
        public static bool Answers(WorldObject o)
            => IsPortal(o) || Interaction.IsContainer(o) || Interaction.IsCorpse(o)
                || Interaction.CanTalk(o) || Interaction.HasUseScript(o) || Interaction.IsItem(o) || Interaction.IsBed(o)
                || IsScenery(o);

        public static bool IsScenery(WorldObject o) => o && o.Type == ObjectType.Scenery && !o.Off;

        private static bool IsPortal(WorldObject o) => o && o.Type == ObjectType.Portal;

        /// <summary>What <see cref="Use"/> does first with a thing is what its button is called.</summary>
        public static string NameOf(WorldObject o)
        {
            if (Interaction.CanInteract(o)) return o.IsOpen ? "Close" : "Open";
            if (Interaction.CanTalk(o)) return "Talk";
            if (Interaction.IsContainer(o)) return "Open";
            if (Interaction.IsCorpse(o)) return "Loot";
            if (Interaction.IsItem(o)) return "Pick up";
            if (Interaction.IsBed(o)) return "Sleep";
            return "Use";
        }

        /// <summary>Whether the player sets out for the thing at all.</summary>
        public bool Begins(WorldObject o)
        {
            // A polymorphed player opens no door and no container, picks nothing up and loots no body, in combat mode or out
            // of it (intgame.c:3328-3378, :3429-3482), and uses no scenery in combat mode (:3360) — out of it scenery is
            // used whatever the shape (:3444).
            if ((_world.Player.SpellFlags & PolymorphedFlag) != 0
                && (o.Type == ObjectType.Portal || Interaction.IsContainer(o) || Interaction.IsItem(o) || Interaction.IsCorpse(o)
                    || (IsScenery(o) && _world.CombatEngaged))) return false;
            // The talk goal does not begin for one who cannot be spoken to (sub_42ACD0).
            return !Interaction.CanTalk(o) || _world.TalkGoalAllows(o);
        }

        /// <summary>
        /// sub_428930 / sub_428A10 (anim.c:6504, retail 0x428A10): scenery is used from two tiles away when nothing stands
        /// in the line; everything else from the next tile, unless a wall is between. The engine looks at the first of the
        /// two steps only, so that a wall right before the thing did not count from two tiles away. A creature is spoken to
        /// from under five tiles, with or without a wall between (sub_42AE10, anim.c:7985, retail 0x42AE10).
        /// </summary>
        public bool Reaches(WorldObject o, Vector2Int from)
        {
            int distance = Distance(from, o.Tile);
            if (Interaction.CanTalk(o)) return distance < TalkRange;
            if (distance <= 1) return Interaction.IsItem(o) || !_world.IsWalledOff(from, o);
            return IsScenery(o) && distance <= SceneryRange && !_world.SightBlocked(from, o.Tile, o);
        }

        internal static int Distance(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary>The player is there and uses the thing.</summary>
        public void Use(WorldObject o)
        {
            // A bed is not used like other scenery (anim.c:6603, retail 0x428A10): two action points, then the sleep
            // interface — which asks the bed's use script itself, once.
            if (Interaction.IsBed(o))
            {
                if (TrySpend(2)) _world.UseBed(o);
                return;
            }

            // A door has its own order of things: the lock before the action points and the script.
            if (IsPortal(o))
            {
                UseDoor(o);
                return;
            }

            // Speaking costs nothing and asks no use script (the talk goal, anim.c:808): the creature's dialog script and
            // the generic greeting have it from here.
            if (Interaction.CanTalk(o))
            {
                if (_world.TalkGoalAllows(o)) _world.StartDialog(o);
                return;
            }

            // Picking a thing up costs one point and asks no use script (sub_42AA70, anim.c:7850): that one is for whoever
            // reads the note or drinks the potion.
            if (Interaction.IsItem(o))
            {
                if (TrySpend(1)) _world.PickUpItem(o);
                return;
            }

            // Using scenery costs two action points like opening a container (sub_428A10, anim.c:6558).
            if ((Interaction.IsContainer(o) || Interaction.IsCorpse(o) || IsScenery(o)) && !TrySpend(2)) return;

            // A container asks its lock before its use script (sub_572370): the world does both.
            if (Interaction.IsContainer(o))
            {
                _world.OpenContainerAsPlayer(o);
                return;
            }

            // For the rest (levers, signs) a use script runs first. If it handled the use, nothing else happens.
            if (Interaction.HasUseScript(o) && !_world.RunUseScript(o, _world.Player)) return;
            if (Interaction.IsCorpse(o)) _world.LootBodyAsPlayer(o);
        }

        // An open door closes, and that asks for nothing: no lock, no points, no script; only a spell that holds the door
        // stops it (sub_428620). A shut one is opened as by everybody.
        private void UseDoor(WorldObject door)
        {
            if (door.PortalAnimating) return;
            if (!door.IsOpen) DoorGoal.Open(_world, _world.Player, _world.PlayerTile, door);
            else if ((door.PortalFlags & ObjectLocks.MagicallyHeld) == 0) _world.SwingDoor(door, opens: false);
        }

        private bool TrySpend(int points) => _world.TrySpend(_world.Player, points);
    }
}
