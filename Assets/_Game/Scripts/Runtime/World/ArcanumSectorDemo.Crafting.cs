using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What crafting needs of the world, and the script action that opens the book.
    public sealed partial class ArcanumSectorDemo : ICraftingWorld
    {
        /// <summary>SAT_START_SCHEMATIC_UI (script.c:2706-2719): the operand supplies the crafter, a PC
        /// for itself and anybody else for its PC leader. NOT retail behaviour: in retail the action
        /// reaches a callback slot nothing ever fills (<c>sub_460B50</c> calls slot +0x110, and
        /// <c>tb_ui_init</c> 0x57C6E0 writes +0x10C and +0x114 only), and none of the 2399 shipped scripts
        /// uses it. Kept working by the owner's decision of 2026-12-08, for modules —
        /// documentation_unity/gameplay-options.md. A follower's book opens in the shipped game from the dialog
        /// action <c>su</c>, which calls <see cref="Crafting.ToggleBook"/> itself.</summary>
        public void StartSchematicUi(object crafter)
        {
            if (!(crafter is WorldObject body) || !body || !_playerObject) return;
            if (body == _playerObject || FollowsPlayer(body)) _crafting.ToggleBook(body, _playerObject);
        }

        Vector2Int ICraftingWorld.LiveTileOf(WorldObject obj) => LiveTileOf(obj);
    }
}
