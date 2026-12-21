using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The cells of a pack (item.c <c>find_free_inv_loc_horizontal</c> 0x4675A0,
    /// <c>item_inventory_slots_has_room_for</c> :3579): ten columns, twelve rows for a creature and
    /// ninety-six for a container, the first free block row by row.</summary>
    public class InventorySpaceTests
    {
        [Test]
        public void ACreatureHasTwelveRows_AContainerNinetySix()
        {
            var go = new GameObject("holders");
            var chest = go.AddComponent<WorldObject>();
            chest.Type = ObjectType.Container;
            var npc = go.AddComponent<WorldObject>();
            npc.Type = ObjectType.Npc;
            Assert.AreEqual(96, InventorySpace.RowsOf(chest));
            Assert.AreEqual(12, InventorySpace.RowsOf(npc));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void FirstFit_GoesRowByRow_PastWhatIsTaken()
        {
            var space = new InventorySpace(InventorySpace.CritterRows);
            Assert.AreEqual(0, space.FirstFit(new Vector2Int(2, 3)));
            space.Occupy(0, new Vector2Int(2, 3));
            Assert.AreEqual(2, space.FirstFit(new Vector2Int(1, 1)), "beside it on the first row");
            space.Occupy(2, new Vector2Int(8, 1));
            Assert.AreEqual(12, space.FirstFit(new Vector2Int(1, 1)), "the first row is full: the second, past the block");
            Assert.AreEqual(12, space.FirstFit(new Vector2Int(8, 2)));
            Assert.AreEqual(30, space.FirstFit(new Vector2Int(10, 1)), "a full row's width fits under the block only");
        }

        [Test]
        public void FirstFit_ColumnsFirst_IsTheArrangeButtonsSecondWay()
        {
            var space = new InventorySpace(InventorySpace.CritterRows);
            space.Occupy(0, new Vector2Int(1, 1));
            Assert.AreEqual(1, space.FirstFit(new Vector2Int(1, 1)));
            Assert.AreEqual(10, space.FirstFit(new Vector2Int(1, 1), columnsFirst: true), "down the first column");
        }

        [Test]
        public void ABlockMustLieInsideThePack_OnFreeCells()
        {
            var space = new InventorySpace(InventorySpace.CritterRows);
            Assert.IsTrue(space.HasRoomAt(119, new Vector2Int(1, 1)), "the last cell of the twelfth row");
            Assert.IsFalse(space.HasRoomAt(119, new Vector2Int(1, 2)), "it would hang below the pack");
            Assert.IsFalse(space.HasRoomAt(9, new Vector2Int(2, 1)), "it would hang over the right edge");
            Assert.IsFalse(space.HasRoomAt(120, new Vector2Int(1, 1)));
            Assert.IsFalse(space.HasRoomAt(1004, new Vector2Int(1, 1)), "a worn slot is no cell");
            space.Occupy(55, new Vector2Int(2, 2));
            Assert.IsFalse(space.HasRoomAt(44, new Vector2Int(2, 2)), "the corner cell is taken");
            Assert.IsTrue(space.HasRoomAt(43, new Vector2Int(2, 2)));
        }

        [Test]
        public void AFullPackHasNoRoom()
        {
            var space = new InventorySpace(InventorySpace.CritterRows);
            for (int cell = 0; cell < 120; cell++) space.Occupy(cell, Vector2Int.one);
            Assert.AreEqual(-1, space.FirstFit(Vector2Int.one));
            Assert.AreEqual(0, new InventorySpace(InventorySpace.ContainerRows).FirstFit(new Vector2Int(10, 96)));
        }
    }
}
