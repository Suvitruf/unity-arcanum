using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What <see cref="Packs"/> needs of the world: things come from it, lie on its ground and have scripts.</summary>
    public interface IPackWorld
    {
        WorldObject Player { get; }

        WorldObject FindObject(string oid);
        Vector2Int LiveTileOf(WorldObject obj);

        /// <summary>Makes a thing that lies nowhere yet.</summary>
        /// <param name="use">Begins its id, for whoever reads a save.</param>
        WorldObject CreateItem(int prototype, string use);

        /// <summary>Takes a thing out of the world. False when its script keeps it.</summary>
        bool TryDestroy(WorldObject item);

        /// <summary>The thing was taken out of the world before.</summary>
        bool IsDestroyed(WorldObject item);

        bool RunAttachedScript(WorldObject triggerer, WorldObject attachee, Sap sap, WorldObject extra = null);

        void NotifyItemMoved(WorldObject item, WorldObject holder);
        void NotifyItemDropped(WorldObject item, Vector2Int tile);

        /// <summary>Lays a thing on the ground, onto the junk pile there or into a new one when something lies there
        /// already.</summary>
        void LayOnPile(WorldObject item, Vector2Int tile);

        /// <summary>A thing on the ground or in a junk pile has two days from now.</summary>
        void ScheduleItemDecay(WorldObject item);

        /// <summary>Notes for the save where the thing is and how much of it there is.</summary>
        void CaptureItemLocation(WorldObject item, WorldObject holder);

        void NotifyWear(WorldObject holder, WorldObject item, bool isWorn);
        void NotifyPossession(WorldObject holder, WorldObject item, bool isHeld);
        void NotifyContents(WorldObject holder);
        void RefreshEquipment(WorldObject holder);

        int EncumbranceLevelOf(WorldObject holder);
        void ReweighLoad(WorldObject holder, int levelBefore, bool isQuiet);

        void FloatOver(WorldObject over, string text, Color color);
    }

    /// <summary>The moving of things (<c>item.c</c>): from hand to hand, into a cell or a slot of the body, onto the ground, whole
    /// or part of a stack, with the coins of a creature and its key ring. What may go where is asked of <see cref="ItemRules"/>,
    /// the order of scripts is that of <see cref="InventoryTransactions"/>.</summary>
    public sealed class Packs
    {
        private const int ErrorLines = 100; // mes/item.mes: the refusals (item.c:4084)
        private const int FirstAmmo = 7038; // BP_ARROW, BULLET, BATTERY, FUEL
        private const uint Destroyed = 1u;

        private readonly IPackWorld _world;
        private readonly ItemRules _rules;
        private readonly GameTexts _texts;
        private readonly HudMessages _messages;
        private readonly InventoryTransactions _moves;
        private ItemRefusal _lastRefusal;

        public Packs(IPackWorld world, ItemRules rules, GameTexts texts, HudMessages messages)
        {
            _world = world;
            _rules = rules;
            _texts = texts;
            _messages = messages;
            _moves = new InventoryTransactions(world.FindObject, world.RunAttachedScript, world.NotifyItemMoved,
                world.NotifyItemDropped, world.RefreshEquipment, world.IsDestroyed)
            {
                WearChanged = world.NotifyWear,
                PossessionChanged = world.NotifyPossession,
                LoadLevel = world.EncumbranceLevelOf,
                LoadChanged = world.ReweighLoad,
                CheckInsert = (item, holder) => (rules.CheckInsert(item, holder, out int cell), cell),
                HasRoomAt = rules.HasRoomAt,
                FreeCellWithout = rules.FreeCellFor,
                Refused = OnRefused,
                StackFor = rules.StackFor,
                JoinStack = JoinStack,
                Destroy = world.TryDestroy,
                Changed = holder =>
                {
                    world.NotifyContents(holder);
                    NoteChange(holder);
                },
                Arriving = (holder, item) =>
                {
                    if (item.Type == ObjectType.KeyRing && Interaction.IsCreature(holder)) RingArrives(holder, item);
                },
                Arrived = (holder, item) =>
                {
                    if (item.Type == ObjectType.Key && Interaction.IsCreature(holder)) KeyArrived(holder, item);
                },
            };
        }

        /// <summary>Something went into a pack, out of it or to another place there.</summary>
        public event Action<WorldObject> Changed;

        /// <summary>All that is worn is being taken off and put on again.</summary>
        public bool IsRewielding => _moves.IsRewielding;

        public void NoteChange(WorldObject holder) => Changed?.Invoke(holder);

        /// <summary>Hands a thing over, or takes it from the ground.</summary>
        /// <param name="location">The cell or the slot of the body, -1 for the first that is free.</param>
        /// <param name="approve">Asked last, when nothing else stands against it.</param>
        public bool Transfer(WorldObject item, WorldObject holder, int location = -1, Func<bool> approve = null)
        {
            // Coins that come to a creature join its money (OBJ_F_CRITTER_GOLD): there has to be a purse before the insert
            // looks for one.
            if (item && item.Type == ObjectType.Gold) EnsurePurse(holder);
            bool changesHands = item && _world.FindObject(item.ParentOid);
            if (!_moves.Transfer(item, holder, location, approve)) return false;
            NormalizeGold(item, holder);
            // sub_461CA0 (item.c:837): what changes hands is given two days. That matters only where things decay, in a junk pile.
            // What was picked up from the ground keeps the hour it had there (item_transfer_ex, item.c:685).
            if (changesHands && item && holder && holder.PrototypeNumber == WorldObject.JunkPilePrototype) _world.ScheduleItemDecay(item);
            return true;
        }

        /// <summary>Puts a new thing into a pack.</summary>
        public bool Insert(WorldObject item, WorldObject holder, int location = -1)
        {
            if (!_moves.Insert(item, holder, location)) return false;
            NormalizeGold(item, holder);
            return true;
        }

        /// <summary>Takes a thing out of a pack. It is nowhere then.</summary>
        public void Remove(WorldObject item, WorldObject holder) => _moves.Remove(item, holder);

        /// <summary>Moves a thing within a pack, or puts it on or off.</summary>
        /// <param name="displacedLocation">Where what was there goes.</param>
        public bool SetLocation(WorldObject item, WorldObject holder, int location, int displacedLocation = -1)
            => _moves.SetLocation(item, holder, location, displacedLocation);

        /// <summary>Takes off all that is worn and puts it on again, for its effects go by the wearer's aptitude.</summary>
        public void Rewield(WorldObject holder) => _moves.Rewield(holder);

        /// <summary>Out of its holder's hands and onto the tile. A script may refuse.</summary>
        public bool Drop(WorldObject item, Vector2Int tile, Action beforePlace) => _moves.Drop(item, tile, beforePlace);

        /// <summary>Out of its holder's hands and onto the tile, into the junk pile there if there is one.</summary>
        public bool LayDown(WorldObject item, Vector2Int tile) => _moves.Drop(item, tile, null, (dropped, at) =>
        {
            dropped.ParentOid = null;
            _world.LayOnPile(dropped, at);
        });

        /// <summary>The drop box (<c>item_drop</c>, item.c:695): lays the thing down where its holder stands and gives it two days
        /// to decay (<c>sub_466E50</c>, item.c:3906).</summary>
        public bool DropAtFeet(WorldObject item)
        {
            WorldObject holder = item ? _world.FindObject(item.ParentOid) : null;
            return holder && LayDown(item, _world.LiveTileOf(holder));
        }

        /// <summary>Hands over so many of a stack (<c>sub_578B80</c>, inven_ui.c:4149): the whole of it as it is, or a part, which
        /// joins the holder's own stack or takes a cell. When the holder does not take it, nothing has changed.</summary>
        public bool TransferQuantity(WorldObject stack, WorldObject to, int quantity)
        {
            if (!stack || !to || quantity <= 0 || quantity > ItemRules.StackSize(stack)) return false;
            if (quantity == ItemRules.StackSize(stack)) return Transfer(stack, to);
            WorldObject part = SplitStack(stack, quantity);
            if (!part) return false;
            if (part.Type == ObjectType.Gold) EnsurePurse(to);
            if (Insert(part, to)) return true;
            RejoinStack(stack, part);
            return false;
        }

        /// <summary>Lays so many of a stack down where its holder stands (<c>sub_578B80</c>, inven_ui.c:4161).</summary>
        public bool DropQuantityAtFeet(WorldObject stack, int quantity)
        {
            if (!stack || quantity <= 0 || quantity > ItemRules.StackSize(stack)) return false;
            if (quantity == ItemRules.StackSize(stack)) return DropAtFeet(stack);
            WorldObject holder = _world.FindObject(stack.ParentOid);
            return holder && LayDownPart(stack, holder, quantity, _world.LiveTileOf(holder));
        }

        /// <summary>Hands over what was won at gambling. What the winner cannot carry is laid at the winner's feet, as the original
        /// does with a thing given in a conversation (dialog.c:2024). False when a script forbids it to leave its owner: it stays
        /// there. Retail announces the win either way (0x5793B4), see documentation_unity/gameplay-options.md.</summary>
        public bool DeliverWinnings(WorldObject item, WorldObject winner, int quantity)
        {
            WorldObject owner = item ? _world.FindObject(item.ParentOid) : null;
            if (!owner || !winner || quantity <= 0 || quantity > ItemRules.StackSize(item)) return false;
            _lastRefusal = ItemRefusal.None;
            bool isWhole = quantity == ItemRules.StackSize(item);
            if (isWhole ? Transfer(item, winner) : TransferQuantity(item, winner, quantity)) return true;
            if (_lastRefusal == ItemRefusal.None || !item || item.ParentOid != owner.Oid) return false;
            Vector2Int tile = _world.LiveTileOf(winner);
            return isWhole ? LayDown(item, tile) : LayDownPart(item, owner, quantity, tile);
        }

        private bool LayDownPart(WorldObject stack, WorldObject holder, int quantity, Vector2Int tile)
        {
            WorldObject part = SplitStack(stack, quantity);
            if (!part) return false;
            _world.LayOnPile(part, tile);
            NoteChange(holder);
            return true;
        }

        /// <summary>Takes a part from a stack as a new thing of the same prototype, the stack keeps the rest
        /// (<c>item_gold_transfer</c>, item.c:2463; <c>item_ammo_transfer</c>, item.c:3113). Null for none and for all of
        /// it.</summary>
        internal WorldObject SplitStack(WorldObject stack, int quantity)
        {
            if (quantity <= 0 || quantity >= ItemRules.StackSize(stack)) return null;
            WorldObject part = _world.CreateItem(stack.PrototypeNumber, "SPLIT");
            if (!part) return null;
            SetStackSize(part, quantity);
            SetStackSize(stack, ItemRules.StackSize(stack) - quantity);
            Capture(stack);
            return part;
        }

        private void RejoinStack(WorldObject stack, WorldObject part)
        {
            if (!part || (part.ObjectFlags & Destroyed) != 0) return;
            SetStackSize(stack, ItemRules.StackSize(stack) + ItemRules.StackSize(part));
            Capture(stack);
            _world.TryDestroy(part);
        }

        private static void SetStackSize(WorldObject item, int size)
        {
            if (item.Type == ObjectType.Gold) item.GoldQuantity = size;
            else item.AmmoQuantity = size;
        }

        // item_insert (item.c:3715): what joins a stack adds its quantity to it and is no more.
        private void JoinStack(WorldObject stack, WorldObject item)
        {
            // A purse that goes into another pile is its holder's money no longer.
            WorldObject previous = _world.FindObject(item.ParentOid);
            if (item.IsGoldPurse && previous && previous.GoldPurse == item)
            {
                int coins = item.GoldQuantity;
                GoldPurses.Detach(item, previous);
                item.IsGoldPurse = false;
                item.GoldQuantity = coins;
            }

            if (item.Type == ObjectType.Gold) stack.GoldQuantity += Mathf.Max(0, item.GoldQuantity);
            else stack.AmmoQuantity += Mathf.Max(0, item.AmmoQuantity);
            Capture(stack);
        }

        private void Capture(WorldObject item) => _world.CaptureItemLocation(item, _world.FindObject(item.ParentOid));

        /// <summary>Puts the pack in order (<see cref="ItemRules.Arrange"/>).</summary>
        public void Arrange(WorldObject holder, bool isByColumns)
        {
            if (!holder || holder.Inventory == null) return;
            List<(WorldObject Item, int Cell)> order = _rules.Arrange(holder, isByColumns);
            if (order == null || order.Count == 0) return;
            foreach ((WorldObject item, int cell) in order)
            {
                if (item.InvLocation == cell) continue;
                item.InvLocation = cell;
                _world.CaptureItemLocation(item, holder);
            }

            NoteChange(holder);
        }

        // ---- the money of a creature ----

        /// <summary>The coins of a creature as a thing of its pack (<c>OBJ_F_CRITTER_GOLD</c>). Made when there are none yet, and
        /// every other pile there joins them.</summary>
        public WorldObject PurseOf(Critter owner) => GoldPurses.Ensure(owner,
            () => _world.CreateItem(GoldPurses.GoldPrototype + ArcanumSectorDemo.BasicPrototypeOffset, "GOLD"), _world.NotifyItemMoved, _world.TryDestroy);

        private void EnsurePurse(WorldObject holder)
        {
            if (Interaction.IsCreature(holder) && !holder.GoldPurse && holder.EnsureCritter() is Critter owner) PurseOf(owner);
        }

        /// <summary>Lays a creature's money into its pack as a thing, if it has any.</summary>
        public void ShowMoney(WorldObject holder)
        {
            if (Interaction.IsCreature(holder) && holder.EnsureCritter() is Critter owner && owner.Gold > 0) EnsurePurse(holder);
        }

        private void NormalizeGold(WorldObject item, WorldObject holder)
        {
            if (item && item.Type == ObjectType.Gold && holder && holder.Inventory != null && holder.Inventory.Contains(item)
                && holder.EnsureCritter() is Critter owner) PurseOf(owner);
        }

        /// <summary>Moves coins into the purse of a creature (<c>item_gold_transfer</c>).</summary>
        public bool TransferGold(Critter to, WorldObject source, int quantity)
        {
            bool isMoved = GoldPurses.Transfer(source, PurseOf(to), quantity,
                item => _world.RunAttachedScript(to.Body, item, Sap.InsertItem), _world.TryDestroy, () => PurseOf(to));
            WorldObject purse = to.Body ? to.Body.GoldPurse : null;
            if (source && (source.ObjectFlags & Destroyed) == 0) Capture(source);
            if (purse && (purse.ObjectFlags & Destroyed) == 0) Capture(purse);
            return isMoved;
        }

        /// <summary>One creature pays another as much as it has, up to the amount.</summary>
        /// <returns>What was paid.</returns>
        public int Pay(Critter from, Critter to, int amount)
        {
            int pay = Math.Min(from.Gold, amount);
            if (pay <= 0) return 0;
            WorldObject purse = PurseOf(from);
            return purse && TransferGold(to, purse, pay) ? pay : 0;
        }

        /// <summary>All coins of a pack go to somebody's purse.</summary>
        public void AbsorbGold(WorldObject holder, Critter into)
        {
            if (!holder || holder.Inventory == null || into == null) return;
            WorldObject purse = PurseOf(into);
            if (!purse) return;
            foreach (WorldObject pile in new List<WorldObject>(holder.Inventory))
                if (pile && pile != purse && pile.Type == ObjectType.Gold)
                    GoldPurses.Transfer(pile, purse, pile.GoldQuantity,
                        item => _world.RunAttachedScript(into.Body, item, Sap.InsertItem), _world.TryDestroy, () => PurseOf(into));
            purse = into.Body ? into.Body.GoldPurse : null;
            if (purse && (purse.ObjectFlags & Destroyed) == 0) Capture(purse);
        }

        /// <summary>Moves ammunition to the first stack of its kind in a creature's pack, or to a new one there
        /// (<c>item_ammo_transfer</c>, item.c:3113).</summary>
        public bool TransferAmmo(Critter to, WorldObject source, int quantity)
        {
            if (!source || !to?.Body || quantity <= 0 || source.AmmoQuantity < quantity) return false;
            int kind = source.AmmoItemType;
            if (kind < 0 || kind > 3) return false;
            WorldObject stack = to.Body.EnsureInventory().Find(item => item && item.Type == ObjectType.Ammo && item.AmmoItemType == kind);
            bool isNew = !stack;
            // item_ammo_create goes by the kind alone and not by the thing it is taken from.
            if (isNew) stack = _world.CreateItem(FirstAmmo + kind + ArcanumSectorDemo.BasicPrototypeOffset, "AMMO");
            if (!stack) return false;
            _world.RunAttachedScript(to.Body, source, Sap.InsertItem); // told, not asked
            if (!source || (source.ObjectFlags & Destroyed) != 0 || source.AmmoQuantity < quantity
                || (source.AmmoQuantity == quantity && !_world.TryDestroy(source)))
            {
                if (isNew) _world.TryDestroy(stack);
                return false;
            }

            if (source && (source.ObjectFlags & Destroyed) == 0)
            {
                source.AmmoQuantity -= quantity;
                Capture(source);
            }

            stack.AmmoQuantity = isNew ? quantity : stack.AmmoQuantity + quantity;
            if (isNew) Insert(stack, to.Body);
            else Capture(stack);
            return true;
        }

        // ---- keys ----

        // sub_466BD0 (item.c:3846): the picture of a ring is thing 0 with keys on it and 1 without.
        private void RefreshRing(WorldObject ring)
        {
            bool isEmpty = ring.KeyRingIds == null || ring.KeyRingIds.Length == 0;
            ring.InventoryArtId = ((uint)Formats.Art.ArtId.TypeItem << 28) | ((isEmpty ? 1u : 0u) << 17)
                | ((uint)Formats.Art.ArtId.ItemDispositionInventory << 12) | 7u;
            ring.Icon = null; // drawn anew from the new number
            Capture(ring);
        }

        // sub_466A50 (item.c:3793): the key's number goes on the ring and the key is no more.
        private void PutOnRing(WorldObject key, WorldObject ring)
        {
            var keys = new List<int>(ring.KeyRingIds ?? Array.Empty<int>()) { key.KeyId };
            ring.KeyRingIds = keys.ToArray();
            _world.TryDestroy(key);
        }

        // sub_466AA0 (item.c:3811), as a ring is about to join a creature's pack. A creature that has a ring already keeps its
        // keys on that one: the keys of the other move over, last first, and it arrives empty. Else every key the creature carries
        // goes onto the new ring.
        private void RingArrives(WorldObject creature, WorldObject ring)
        {
            WorldObject held = ItemRules.KeyRingOf(creature, ring);
            if (held)
            {
                if (ring.KeyRingIds != null && ring.KeyRingIds.Length > 0)
                {
                    var keys = new List<int>(held.KeyRingIds ?? Array.Empty<int>());
                    for (int i = ring.KeyRingIds.Length - 1; i >= 0; i--) keys.Add(ring.KeyRingIds[i]);
                    held.KeyRingIds = keys.ToArray();
                    ring.KeyRingIds = Array.Empty<int>();
                }

                RefreshRing(held);
            }
            else if (creature.Inventory != null)
            {
                for (int i = creature.Inventory.Count - 1; i >= 0; i--)
                {
                    WorldObject carried = i < creature.Inventory.Count ? creature.Inventory[i] : null;
                    if (carried && carried != ring && carried.Type == ObjectType.Key) PutOnRing(carried, ring);
                }
            }

            RefreshRing(ring);
        }

        // sub_466A00 (item.c:3779), after a key has joined the pack of a creature with a ring.
        private void KeyArrived(WorldObject creature, WorldObject key)
        {
            WorldObject ring = ItemRules.KeyRingOf(creature);
            if (!ring) return;
            PutOnRing(key, ring);
            RefreshRing(ring);
            NoteChange(creature);
        }

        // ---- refusals ----

        /// <summary>Tells the player why not (<c>item_error_msg</c>, item.c:4084). Nobody else is told.</summary>
        public void ItemError(WorldObject who, ItemRefusal reason)
        {
            if (reason != ItemRefusal.None && who && who == _world.Player) _messages.Warn(LineOf(reason));
        }

        private string LineOf(ItemRefusal reason) => _texts.Item(ErrorLines + (int)reason);

        // item_transfer_ex, sub_461CA0 (item.c:654, :801): a refused transfer speaks. The player is told, as the giver and as the
        // taker. An NPC that could not pick up a thing from the ground shows the reason over its head, in white.
        private void OnRefused(WorldObject from, WorldObject to, ItemRefusal reason)
        {
            _lastRefusal = reason;
            ItemError(from, reason);
            if (to != from) ItemError(to, reason);
            if (!from && to && to.Type == ObjectType.Npc) _world.FloatOver(to, LineOf(reason), Color.white);
        }
    }
}
