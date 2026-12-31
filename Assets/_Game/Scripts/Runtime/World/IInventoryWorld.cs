using Arcanum.Formats.Dialog;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    /// <summary>What the inventory window asks of the world. The moving of things, the rules for it and the prices are
    /// <see cref="Packs"/>, <see cref="ItemRules"/> and <see cref="Trade"/>.</summary>
    public interface IInventoryWorld : IDialogHost
    {
        /// <summary>The next or the last of the party after one of it, for the arrows of the window.</summary>
        Critter AdjacentFollower(Critter subject, bool isNext);

        bool CanOpenInventoryOf(WorldObject npc);

        /// <summary>The NPC follows the player, straight or through another.</summary>
        bool FollowsPlayer(WorldObject npc);

        /// <summary>The chest a merchant trades out of, or null.</summary>
        WorldObject SubstituteInventoryOf(WorldObject npc);

        /// <summary>What a merchant says while trading. Null when there is nothing.</summary>
        NpcBarterLines BarterLinesFor(WorldObject npc);

        bool RunBuyObjectScript(WorldObject item, WorldObject npc, WorldObject pc);

        /// <summary>The wares were looked at: they are stocked anew half a day from now.</summary>
        void ArmRestock(WorldObject holder);

        void ContainerClosed(WorldObject container);

        void NoticePickedPocket();
        bool BeginTheft(WorldObject target, WorldObject item, bool plant);

        bool ExamineItem(WorldObject item);
        string LoadSummary(WorldObject holder, string separator, bool showSpeed = true);

        void UseOwnItem(WorldObject item, bool onSelf);
        void ApplyRepairTo(WorldObject item);
        void ResolveSpellAt(WorldObject target);
        bool BeginThrowTargeting(WorldObject item, int quantity = 0);
    }
}
