using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class DialogItemTransferTests
    {
        private GameObject _root;
        private PlayerCharacter _pc;
        private NpcCharacter _npc;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("dialog-item-transfer-tests");
            _root.SetActive(false);
            _pc = new PlayerCharacter(CreateObject("PLAYER", ObjectType.Pc), CritterStats.Default());
            _npc = new NpcCharacter(CreateObject("NPC", ObjectType.Npc), CritterStats.Default(), 0);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) Object.DestroyImmediate(_root);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void TransferByName_MovesFirstMatchWithConsistentOwnership(bool pcToNpc, bool withHost)
        {
            WorldObject from = pcToNpc ? _pc.Body : _npc.Body;
            WorldObject to = pcToNpc ? _npc.Body : _pc.Body;
            WorldObject first = AddItem(from, "FIRST", 5697);
            WorldObject second = AddItem(from, "SECOND", 5697);
            WorldObject wrongName = AddItem(from, "WRONG", 15085);
            first.PrototypeNumber = 15085; // dialog transfer selects OBJ_F_NAME, not prototype
            first.InvLocation = 1003;
            var host = withHost ? new Host { PreviousHolder = from } : null;
            var context = new DialogContextAdapter(_pc, _npc, new GameState(), host);

            context.TransferItem(5697, pcToNpc);

            CollectionAssert.AreEquivalent(new[] { second, wrongName }, from.Inventory);
            CollectionAssert.AreEqual(new[] { first }, to.Inventory);
            Assert.That(first.Oid, Is.EqualTo("FIRST"));
            Assert.That(first.ParentOid, Is.EqualTo(to.Oid));
            Assert.That(first.transform.parent, Is.SameAs(to.transform));
            Assert.That(first.InvLocation, Is.EqualTo(-1), "the old holder's worn slot must not follow the item");
            if (host != null)
            {
                Assert.That(host.MovedItem, Is.SameAs(first));
                Assert.That(host.NewHolder, Is.SameAs(to));
                Assert.That(host.OwnershipWasConsistent, Is.True,
                    "persistence sees the completed transfer, including holder lists and final slot");
            }

            context.TransferItem(5697, !pcToNpc);

            Assert.That(from.Inventory.FindAll(i => ReferenceEquals(i, first)).Count, Is.EqualTo(1));
            Assert.That(to.Inventory, Is.Empty);
            Assert.That(first.ParentOid, Is.EqualTo(from.Oid));
            Assert.That(first.transform.parent, Is.SameAs(from.transform));
        }

        [Test]
        public void MissingName_DoesNotMoveOrNotify()
        {
            WorldObject item = AddItem(_npc.Body, "ITEM", 42);
            var host = new Host();
            var context = new DialogContextAdapter(_pc, _npc, new GameState(), host);

            context.TransferItem(99, false);

            CollectionAssert.AreEqual(new[] { item }, _npc.Body.Inventory);
            Assert.That(_pc.Body.Inventory, Is.Null);
            Assert.That(host.MovedItem, Is.Null);
        }

        private WorldObject CreateObject(string oid, ObjectType type)
        {
            var go = new GameObject(oid);
            go.transform.SetParent(_root.transform, false);
            WorldObject obj = go.AddComponent<WorldObject>();
            obj.Oid = oid;
            obj.Type = type;
            return obj;
        }

        private WorldObject AddItem(WorldObject holder, string oid, int name)
        {
            WorldObject item = CreateObject(oid, ObjectType.Generic);
            item.NameIndex = name;
            item.ParentOid = holder.Oid;
            item.transform.SetParent(holder.transform, false);
            holder.EnsureInventory().Add(item);
            return item;
        }

        private sealed class Host : IDialogHost
        {
            public WorldObject PreviousHolder;
            public WorldObject MovedItem;
            public WorldObject NewHolder;
            public bool OwnershipWasConsistent;

            public void NotifyItemMoved(WorldObject item, WorldObject holder)
            {
                MovedItem = item;
                NewHolder = holder;
                OwnershipWasConsistent = holder.Inventory.Contains(item)
                    && (!PreviousHolder || !PreviousHolder.Inventory.Contains(item))
                    && item.ParentOid == holder.Oid && ReferenceEquals(item.transform.parent, holder.transform)
                    && item.InvLocation == -1;
                PreviousHolder = holder;
            }

            public void RecruitNpc(NpcCharacter npc) { }
            public void DisbandNpc(NpcCharacter npc) { }
            public void KillNpc(NpcCharacter npc) { }
            public void StartCombat(NpcCharacter npc) { }
            public void GiveQuestXp(int questNum) { }
            public bool PartyHasMemberNamed(int nameId) => false;
            public int PcAreaId() => 0;
            public void WaitNpc(NpcCharacter npc) { }
            public void UnwaitNpc(NpcCharacter npc, bool force) { }
            public string NpcGenericLine(NpcCharacter npc, int lo, int hi) => null;
        }
    }
}
