using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Where an item may go (item.c): the cells of a pack, the test every insert passes
    /// (<c>item_check_insert</c>, retail 0x466510), the test of a worn slot (<c>sub_464D20</c>, retail
    /// 0x464D20), stacks that join, and the line that tells the player why not.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        // background.h: the two backgrounds the item rules read.
        private const int BackgroundMagickAllergy = 69, BackgroundTechnophobia = 72;

        /// <summary>The block of cells an item takes: its inventory art in 32-pixel cells, one cell when
        /// the art is missing (item.c:577 <c>item_inv_icon_size</c>).</summary>
        public Vector2Int ItemFootprint(WorldObject item)
        {
            if (!item) return Vector2Int.one;
            if (!item.Icon && _vfs != null) EnsureInventoryIcon(item);
            if (!item.Icon) return Vector2Int.one;
            Rect rect = item.Icon.rect;
            return new Vector2Int(Mathf.Clamp(Mathf.CeilToInt(rect.width / 32), 1, InventorySpace.Columns),
                Mathf.Max(1, Mathf.CeilToInt(rect.height / 32)));
        }

        // Only the player has a background (background_get of an NPC is 0).
        private int BackgroundOf(WorldObject critter)
            => critter && critter == _playerObject && _playerBackground != null ? _playerBackground.Index : 0;

        /// <summary><c>item_find_first_matching_prototype</c> for the two kinds that have a quantity
        /// (<c>sub_462410</c>, item.c:1037): the holder's first gold or ammunition object of the same
        /// prototype — nothing else about the two is compared — or null.</summary>
        public WorldObject StackFor(WorldObject holder, WorldObject item)
        {
            if (!holder || !item || holder.Inventory == null) return null;
            if (item.Type != ObjectType.Gold && item.Type != ObjectType.Ammo) return null;
            foreach (WorldObject held in holder.Inventory)
                if (held && held != item && held.Type == item.Type && held.PrototypeNumber == item.PrototypeNumber
                    && (held.ObjectFlags & 1u) == 0) return held;
            return null;
        }

        /// <summary>
        /// <c>item_check_insert</c> (item.c:3639): whether <paramref name="holder"/> can take the item,
        /// and the cell it would get. A creature refuses what takes it over its carry weight, and a
        /// technophobe anything technological; an item that joins a stack needs no cell; otherwise the
        /// first free block of the pack, or "no room". A container has no weight limit.
        /// </summary>
        public ItemRefusal CheckInsert(WorldObject item, WorldObject holder, out int location)
        {
            location = -1;
            if (!item || !holder) return ItemRefusal.NoRoom;
            if (IsCritter(holder))
            {
                // A key that will go onto the holder's ring weighs nothing and needs no cell (item.c:3645).
                bool ontoRing = item.Type == ObjectType.Key && KeyRingOf(holder);
                if (!ontoRing && IsTooHeavyFor(item, holder)) return ItemRefusal.TooHeavy;
                if (item.ItemComplexity < 0 && BackgroundOf(holder) == BackgroundTechnophobia) return ItemRefusal.PickupTech;
                if (ontoRing)
                {
                    location = 0;
                    return ItemRefusal.None;
                }
            }

            if (StackFor(holder, item))
            {
                location = 0;
                return ItemRefusal.None;
            }

            location = FreeCellFor(item, holder);
            return location < 0 ? ItemRefusal.NoRoom : ItemRefusal.None;
        }

        /// <summary><c>item_find_free_inv_loc_for_insertion</c>: the first free block of the holder's
        /// pack for the item — not counting the cells the item itself holds there — or −1.</summary>
        public int FreeCellFor(WorldObject item, WorldObject holder, WorldObject alsoWithout = null)
        {
            GiveEveryItemACell(holder);
            return new InventorySpace(holder, ItemFootprint, item, alsoWithout).FirstFit(ItemFootprint(item));
        }

        /// <summary><c>item_inventory_slots_has_room_for</c> (item.c:3579) on the holder's pack as it
        /// stands, less the item itself.</summary>
        public bool HasRoomAt(WorldObject item, WorldObject holder, int location)
        {
            GiveEveryItemACell(holder);
            return new InventorySpace(holder, ItemFootprint, item).HasRoomAt(location, ItemFootprint(item));
        }

        /// <summary>Whether a pack's view shows the item (redraw_inven, inven_ui.c:3343 / :3604): not one
        /// that is switched off, and not one marked <c>OIF_NO_DISPLAY</c> — gold and ammunition excepted,
        /// which the window un-marks when it opens.</summary>
        public static bool ShowsInPack(WorldObject item)
        {
            if (!item || item.Off) return false;
            // The engine has no gold object without gold in it; our purse may stand empty.
            if (item.Type == ObjectType.Gold) return item.GoldQuantity > 0;
            return (item.ItemFlags & 0x10) == 0 || item.Type == ObjectType.Ammo;
        }

        /// <summary>A creature's money as the engine keeps it — an object of its pack, on a cell
        /// (<c>OBJ_F_CRITTER_GOLD</c>). Made when the creature has coins but no such object yet.</summary>
        public void ShowGoldAsItem(WorldObject holder)
        {
            if (!IsCritter(holder) || !(holder.EnsureCritter() is Critter critter)) return;
            if (critter.Gold > 0 && !holder.GoldPurse) EnsureGoldPurse(critter);
        }

        private Formats.Text.MesFile _gameKeyMes;

        /// <summary>The name of a key by its number (<c>key_description_get</c>, description.c:155):
        /// a line of <c>mes/gamekey.mes</c>, or "" when the file has none for it.</summary>
        public string KeyDescription(int keyId) => MesLine(ref _gameKeyMes, "mes/gamekey.mes", keyId);

        // object_examine (object.c:3944): a key is called by its key number's line of gamekey.mes,
        // whatever its prototype is called.
        private void NameKey(WorldObject item)
        {
            if (!item || item.Type != ObjectType.Key) return;
            string name = KeyDescription(item.KeyId);
            if (!string.IsNullOrEmpty(name)) item.DisplayName = name;
        }

        /// <summary>The key ring a creature's keys are on (<c>item_find_key_ring</c>, item.c:1601): the
        /// first ring of its pack that holds a key, or else the last ring it has, or null.</summary>
        public WorldObject KeyRingOf(WorldObject critter, WorldObject except = null)
        {
            if (!critter || critter.Inventory == null) return null;
            WorldObject found = null;
            foreach (WorldObject held in critter.Inventory)
            {
                if (!held || held == except || held.Type != ObjectType.KeyRing || (held.ObjectFlags & 1u) != 0) continue;
                found = held;
                if (held.KeyRingIds != null && held.KeyRingIds.Length > 0) return held;
            }

            return found;
        }

        /// <summary>The numbers of the keys a creature has on its ring (<c>item_get_keys</c>, item.c:1572)
        /// — what the logbook's keys page lists.</summary>
        public int[] KeysOnRing(WorldObject critter)
        {
            WorldObject ring = KeyRingOf(critter);
            return ring && ring.KeyRingIds != null ? ring.KeyRingIds : System.Array.Empty<int>();
        }

        // sub_466BD0 (item.c:3846): a ring's inventory art is item art 0 with keys on it and 1 without
        // (disposition "inventory", item type 7).
        private void RefreshKeyRingArt(WorldObject ring)
        {
            bool empty = ring.KeyRingIds == null || ring.KeyRingIds.Length == 0;
            ring.InventoryArtId = ((uint)ArtId.TypeItem << 28) | ((empty ? 1u : 0u) << 17)
                | ((uint)ArtId.ItemDispositionInventory << 12) | 7u;
            ring.Icon = null; // drawn anew from the new art
            CaptureItemLocation(ring, FindSpellObject(ring.ParentOid));
        }

        // sub_466A50 (item.c:3793): the key's number goes on the ring and the key is no more.
        private void PutKeyOnRing(WorldObject key, WorldObject ring)
        {
            int count = ring.KeyRingIds?.Length ?? 0;
            var ids = new int[count + 1];
            if (count > 0) System.Array.Copy(ring.KeyRingIds, ids, count);
            ids[count] = key.KeyId;
            ring.KeyRingIds = ids;
            TryConsumeSkillItem(key);
        }

        // sub_466AA0 (item.c:3811), as a ring is about to join a creature's pack. A creature that has
        // a ring already keeps its keys on that one: the incoming ring's keys move over, last first,
        // and it arrives empty. Otherwise every key the creature carries goes onto the new ring.
        private void KeyRingArrives(WorldObject critter, WorldObject ring)
        {
            WorldObject held = KeyRingOf(critter, ring);
            if (held)
            {
                int incoming = ring.KeyRingIds?.Length ?? 0;
                if (incoming > 0)
                {
                    int count = held.KeyRingIds?.Length ?? 0;
                    var ids = new int[count + incoming];
                    if (count > 0) System.Array.Copy(held.KeyRingIds, ids, count);
                    for (int i = 0; i < incoming; i++) ids[count + i] = ring.KeyRingIds[incoming - 1 - i];
                    held.KeyRingIds = ids;
                    ring.KeyRingIds = System.Array.Empty<int>();
                }

                RefreshKeyRingArt(held);
                RefreshKeyRingArt(ring);
                return;
            }

            if (critter.Inventory != null)
                for (int i = critter.Inventory.Count - 1; i >= 0; i--)
                {
                    WorldObject carried = i < critter.Inventory.Count ? critter.Inventory[i] : null;
                    if (carried && carried != ring && carried.Type == ObjectType.Key) PutKeyOnRing(carried, ring);
                }

            RefreshKeyRingArt(ring);
        }

        // sub_466A00 (item.c:3779), after a key has joined a creature's pack: with a ring there, the
        // key goes onto it.
        private void KeyArrived(WorldObject critter, WorldObject key)
        {
            WorldObject ring = KeyRingOf(critter);
            if (!ring) return;
            PutKeyOnRing(key, ring);
            RefreshKeyRingArt(ring);
            InventoryChanged?.Invoke(critter);
        }

        // intgame_race_icons (intgame.c:519), by race; and the icons of the kinds of creature and of
        // container (intgame_examine_portrait, intgame.c:6288).
        private static readonly int[] RaceIconArt = { 375, 378, 376, 377, 379, 380, 381, 382, 376, 382, 381 };
        private const int UndeadIconArt = 384, MonsterIconArt = 383, AnimalIconArt = 385, MechanicalIconArt = 434;
        private const int OcfMonsterFlag = 0x8000;

        /// <summary>
        /// The picture shown for what the player looks at (<c>intgame_examine_portrait</c>, intgame.c:6288,
        /// retail 0x553D10): a portrait — the player's own, or that of an NPC who follows the player and
        /// has one — or else the number of an interface icon in <paramref name="iconArt"/>: by the kind
        /// of creature, by its race, by the kind of container.
        /// </summary>
        public Sprite ExaminePortrait(WorldObject target, out int iconArt)
        {
            iconArt = 432; // levelupicon
            if (!target) return null;
            switch (target.Type)
            {
                case ObjectType.Portal:
                    iconArt = 436; // door_icon (a window has 786; ours does not tell them apart here)
                    return null;
                case ObjectType.Container:
                    iconArt = (target.PrototypeNumber - BasicPrototypeOffset) switch
                    {
                        3023 => 832,         // BP_JUNK_PILE: cont_junk
                        3033 or 3034 => 834, // BP_SAFE_1 / _2: cont_safe
                        3055 => 835,         // BP_RUBBISH_BIN: cont_trash
                        3056 => 833,         // BP_BODY: cont_body
                        3057 => 837,         // BP_ALTAR_GOOD
                        3058 => 838,         // BP_ALTAR_NEUTRAL
                        3059 => 839,         // BP_ALTAR_EVIL
                        3060 => 836,         // BP_PLANT_CONTAINER
                        _ => 435,            // containericon
                    };
                    return null;
                case ObjectType.Scenery:
                    iconArt = 437;
                    return null;
                case ObjectType.Pc:
                    return PortraitSprite(PortraitIdOf(target.EnsureCritter()));
                case ObjectType.Npc:
                {
                    if (FollowerRules.PcLeader(target, FindNpcLeader) == _playerObject)
                    {
                        Sprite own = PortraitSprite(target.Portrait);
                        if (own) return own;
                    }

                    int flags = target.CritterFlags;
                    if ((flags & WorldObject.OcfUndead) != 0) iconArt = UndeadIconArt;
                    else if ((flags & OcfMonsterFlag) != 0) iconArt = MonsterIconArt;
                    else if ((flags & WorldObject.OcfAnimal) != 0) iconArt = AnimalIconArt;
                    else if ((flags & WorldObject.OcfMechanical) != 0) iconArt = MechanicalIconArt;
                    else
                    {
                        Critter critter = target.EnsureCritter();
                        iconArt = RaceIconArt[Mathf.Clamp(critter != null ? (int)critter.Race : 0, 0, RaceIconArt.Length - 1)];
                    }

                    return null;
                }
                default:
                    return null;
            }
        }

        /// <summary>How many a stack holds: coins, or rounds of ammunition; anything else is one.</summary>
        public static int StackSize(WorldObject item)
            => !item ? 0 : item.Type == ObjectType.Gold ? item.GoldQuantity : item.Type == ObjectType.Ammo ? item.AmmoQuantity : 1;

        private static void SetStackSize(WorldObject item, int size)
        {
            if (item.Type == ObjectType.Gold) item.GoldQuantity = size;
            else item.AmmoQuantity = size;
        }

        // item_gold_transfer / item_ammo_transfer (item.c:2463, :3113): the part that goes is a new
        // object of the same prototype; the stack keeps the rest.
        private WorldObject SplitStack(WorldObject stack, int quantity)
        {
            if (quantity <= 0 || quantity >= StackSize(stack)) return null;
            WorldObject part = CreateItemFromProto(stack.PrototypeNumber, -1, $"SPLIT_{System.Guid.NewGuid():N}");
            if (!part) return null;
            SetStackSize(part, quantity);
            SetStackSize(stack, StackSize(stack) - quantity);
            CaptureItemLocation(stack, FindSpellObject(stack.ParentOid));
            return part;
        }

        private void RejoinStack(WorldObject stack, WorldObject part)
        {
            if (!part || (part.ObjectFlags & 1u) != 0) return;
            SetStackSize(stack, StackSize(stack) + StackSize(part));
            CaptureItemLocation(stack, FindSpellObject(stack.ParentOid));
            TryConsumeSkillItem(part);
        }

        /// <summary>So many of a stack of gold or ammunition go to another holder (<c>sub_578B80</c>,
        /// inven_ui.c:4149): the whole stack as it is, or a part of it that joins the holder's own stack
        /// or takes a cell. False when the holder would not take it — nothing has changed then.</summary>
        public bool TransferQuantity(WorldObject stack, WorldObject to, int quantity)
        {
            if (!stack || !to || quantity <= 0) return false;
            if (quantity > StackSize(stack)) return false;
            if (quantity == StackSize(stack)) return TryTransferItem(stack, to);
            WorldObject part = SplitStack(stack, quantity);
            if (!part) return false;
            if (part.Type == ObjectType.Gold && IsCritter(to) && !to.GoldPurse && to.EnsureCritter() is Critter taker)
                EnsureGoldPurse(taker);
            if (InsertCreatedItem(part, to)) return true;
            RejoinStack(stack, part);
            return false;
        }

        /// <summary>So many of a stack are put down where its holder stands (<c>sub_578B80</c> with the
        /// drop flag, inven_ui.c:4161): a new pile of that many, laid as a dropped item is.</summary>
        public bool DropQuantityAtFeet(WorldObject stack, int quantity)
        {
            if (!stack || quantity <= 0) return false;
            if (quantity > StackSize(stack)) return false;
            if (quantity == StackSize(stack)) return DropItemAtFeet(stack);
            WorldObject holder = FindSpellObject(stack.ParentOid);
            WorldObject part = holder ? SplitStack(stack, quantity) : null;
            if (!part) return false;
            ScatterBrokenContainerItem(part, LiveTileOf(holder));
            InventoryChanged?.Invoke(holder);
            return true;
        }

        /// <summary>
        /// The arrange button (<c>item_arrange_inventory</c>, item.c:3984, retail 0x4670A0): everything
        /// in the pack's cells — what is worn or on the hotkey bar stays out of it — is put in order,
        /// the taller first and of two as tall the wider, and laid down again from the first cell: row
        /// by row, or with <paramref name="vertical"/> column by column. If any item finds no place
        /// nothing is changed.
        /// </summary>
        public void ArrangePack(WorldObject holder, bool vertical)
        {
            if (!holder || holder.Inventory == null) return;
            GiveEveryItemACell(holder);
            int rows = InventorySpace.RowsOf(holder);
            var items = new System.Collections.Generic.List<WorldObject>();
            foreach (WorldObject held in holder.Inventory)
                if (held && InventorySpace.IsCell(held.InvLocation, rows)) items.Add(held);
            if (items.Count == 0) return;

            // The engine's own ordering loop, not a stable sort: the order of equals follows from it.
            var sizes = new System.Collections.Generic.Dictionary<WorldObject, Vector2Int>();
            foreach (WorldObject held in items) sizes[held] = ItemFootprint(held);
            for (int i = 1; i < items.Count; i++)
            {
                for (int j = i; j < items.Count; j++)
                {
                    Vector2Int before = sizes[items[i - 1]], other = sizes[items[j]];
                    if (other.y > before.y || (other.y == before.y && other.x > before.x))
                        (items[i - 1], items[j]) = (items[j], items[i - 1]);
                }
            }

            var space = new InventorySpace(rows);
            var cells = new int[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                cells[i] = space.FirstFit(sizes[items[i]], vertical);
                if (cells[i] < 0) return;
                space.Occupy(cells[i], sizes[items[i]]);
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].InvLocation == cells[i]) continue;
                items[i].InvLocation = cells[i];
                CaptureItemLocation(items[i], holder);
            }

            InventoryChanged?.Invoke(holder);
        }

        /// <summary><c>critter_is_active</c> (critter.c:569): there, alive, conscious, and neither
        /// stunned, paralysed nor turned to stone. A sleeper is active.</summary>
        public bool IsCritterActive(WorldObject body)
        {
            if (!body || body.Off || body.IsDead || (body.ObjectFlags & 1u) != 0) return false;
            if ((body.SpellFlags & OsfStoned) != 0 || (body.CritterFlags & (OcfParalyzed | OcfStunned)) != 0) return false;
            Critter critter = body.EnsureCritter();
            return critter != null && !CombatStats.IsDead(critter) && !CombatStats.IsUnconscious(critter);
        }

        /// <summary>The pointer rests on an item of the inventory window (<c>sub_57CD60</c>, tb_ui.c:270):
        /// the item's <c>SAP_EXAMINE</c> script runs for the player; false when it asks for no
        /// description to follow.</summary>
        public bool ExamineItem(WorldObject item) => item && _playerObject && RunExamineScript(item, _playerObject);

        /// <summary>For the developer's probe: a pack as the rules see it — how many items lie in cells,
        /// how many have none, and whether any two share a cell.</summary>
        public string DescribePack(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return "no pack";
            int rows = InventorySpace.RowsOf(holder), inCells = 0, without = 0, worn = 0;
            bool overlap = false;
            var space = new InventorySpace(rows);
            var listing = new System.Text.StringBuilder();
            foreach (WorldObject held in holder.Inventory)
            {
                if (!held || IsHotkeyLocation(held.InvLocation)) continue;
                if (held.Type == ObjectType.Gold && held.GoldQuantity <= 0) continue;
                if (EquipmentSlots.IsWornLoc(held.InvLocation)) { worn++; continue; }
                if (!InventorySpace.IsCell(held.InvLocation, rows)) { without++; continue; }
                Vector2Int size = ItemFootprint(held);
                if (!space.HasRoomAt(held.InvLocation, size)) overlap = true;
                space.Occupy(held.InvLocation, size);
                inCells++;
                listing.Append($" {held.DisplayName}@{held.InvLocation}");
                if (held.Type == ObjectType.Gold || held.Type == ObjectType.Ammo) listing.Append($"x{StackSize(held)}");
            }

            Critter critter = IsCritter(holder) ? holder.EnsureCritter() : null;
            string weight = critter != null ? $" weight={Encumbrance.TotalWeight(holder, critter)}/{DerivedStats.CarryWeight(critter.Stats)}" : "";
            return $"rows={rows} cells={inCells} worn={worn} nocell={without} overlap={overlap}{weight} items:{listing}";
        }

        /// <summary>For the developer's probe: takes an object out of the world.</summary>
        public bool DestroyItem(WorldObject item) => TryConsumeSkillItem(item);

        /// <summary>Every item of the holder that should lie in the pack has a cell after this.</summary>
        public void EnsureCells(WorldObject holder) => GiveEveryItemACell(holder);

        // In the engine no item is ever without a location. Ours could be: what a save from before the
        // packs had cells holds, and whatever was made straight into a list. Each such item takes the
        // first free block; one that finds none stays as it is until room appears.
        private void GiveEveryItemACell(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            InventorySpace space = null;
            int rows = InventorySpace.RowsOf(holder);
            foreach (WorldObject held in holder.Inventory)
            {
                if (!held || EquipmentSlots.IsWornLoc(held.InvLocation) || IsHotkeyLocation(held.InvLocation)) continue;
                // A purse with nothing in it is no object in the engine: it holds no cell.
                if (held.Type == ObjectType.Gold && held.GoldQuantity <= 0)
                {
                    if (held.InvLocation != -1)
                    {
                        held.InvLocation = -1;
                        space = null;
                    }

                    continue;
                }

                if (InventorySpace.IsCell(held.InvLocation, rows)) continue;
                space ??= new InventorySpace(holder, ItemFootprint);
                Vector2Int size = ItemFootprint(held);
                int cell = space.FirstFit(size);
                if (cell < 0) continue;
                held.InvLocation = cell;
                space.Occupy(cell, size);
                CaptureItemLocation(held, holder);
            }
        }

        /// <summary><c>item_error_msg</c> (item.c:4084): the player is told why — line 100 + reason of
        /// <c>mes/item.mes</c> — and nobody else is.</summary>
        public void ItemError(WorldObject who, ItemRefusal reason)
        {
            if (reason == ItemRefusal.None || !who || who != _playerObject) return;
            ShowHudWarning(MesLine(ref _itemMes, "mes/item.mes", 100 + (int)reason)); // item.c:4098
        }

        // item_transfer_ex / sub_461CA0 (item.c:654, :801): a refused transfer speaks. The player is
        // told, as the giver and as the taker; an NPC that could not pick a loose item up shows the
        // reason over its head, in white.
        private void OnTransferRefused(WorldObject from, WorldObject to, ItemRefusal reason)
        {
            ItemError(from, reason);
            if (to != from) ItemError(to, reason);
            if (!from && to && to.Type == ObjectType.Npc)
            {
                string line = MesLine(ref _itemMes, "mes/item.mes", 100 + (int)reason);
                if (!string.IsNullOrEmpty(line))
                    UI.FloatingText.Spawn(to.transform.position + Vector3.up * FloatTextHeight, line, Color.white);
            }
        }

        // item_insert (item.c:3715): what joins a stack adds its quantity to it and is no more.
        private void JoinStack(WorldObject stack, WorldObject item)
        {
            // A purse that goes into another pile is its holder's money no longer.
            WorldObject previous = FindSpellObject(item.ParentOid);
            if (item.IsGoldPurse && previous && previous.GoldPurse == item)
            {
                int coins = item.GoldQuantity;
                GoldPurses.Detach(item, previous);
                item.IsGoldPurse = false;
                item.GoldQuantity = coins;
            }

            if (item.Type == ObjectType.Gold) stack.GoldQuantity += Mathf.Max(0, item.GoldQuantity);
            else stack.AmmoQuantity += Mathf.Max(0, item.AmmoQuantity);
            CaptureItemLocation(stack, FindSpellObject(stack.ParentOid));
        }

        /// <summary>
        /// The test of a worn slot (<c>sub_464D20</c>, item.c:2658), first refusal wins: a body that is
        /// not its own; a magick item on the allergic; a broken item; the wrong kind for the slot; then
        /// by slot — a two-handed weapon against a shield or a crippled arm, a shield against a
        /// two-handed weapon or a crippled arm, armour of the wrong size or for the other sex — and at
        /// last whether the creature has the art to be drawn with it.
        /// </summary>
        public ItemRefusal WieldRefusal(WorldObject actor, WorldObject item, int slot)
        {
            if (!actor || !item) return ItemRefusal.NotWieldable;
            if ((actor.SpellFlags & 0x2003Cu) != 0) return ItemRefusal.NotWieldable; // polymorphed, a body of an element
            if (item.ItemComplexity > 0 && BackgroundOf(actor) == BackgroundMagickAllergy) return ItemRefusal.WieldMagick;
            if (ObjectBreakage.IsItemArtDestroyed(item.ArtId)) return ItemRefusal.Broken;
            if (!EquipmentSlots.CanWear(item, slot)) return ItemRefusal.WrongType;
            if (slot != EquipmentSlots.Weapon && slot != EquipmentSlots.Shield && slot != EquipmentSlots.Armor) return ItemRefusal.None;

            int subtype = EquipmentSlots.WieldSubtype(item);
            if (slot == EquipmentSlots.Armor)
            {
                int race = actor.StatBase != null && actor.StatBase.Length > 27 ? actor.StatBase[27] : (int)actor.EnsureCritter().Race;
                int size = ArmorSize(race);
                if ((item.ArmorFlags & size) == 0) return ItemRefusal.WrongSize;
                bool male = actor.StatBase != null && actor.StatBase.Length > 26 ? actor.StatBase[26] == 1 : (actor.ArtId & 0x08000000) != 0;
                if ((item.ArmorFlags & 8) != 0 ? !male : (item.ArmorFlags & 16) != 0 && male) return ItemRefusal.WrongGender;
                int type = ArtId.Type(actor.ArtId);
                if (type != ArtId.TypeMonster && type != ArtId.TypeCritter) return ItemRefusal.NotWieldable;
                if (subtype >= (type == ArtId.TypeMonster ? 8 : 9)) return ItemRefusal.NotWieldable;
                return NpcEquipmentArtExists(WornArmorArt(actor.ArtId, item.UseArtId ?? item.ArtId, subtype))
                    ? ItemRefusal.None : ItemRefusal.NotWieldable;
            }

            const int oneArm = 0x100, bothArms = 0x200; // OCF_CRIPPLED_ARMS_ONE / _BOTH
            WorldObject weapon = slot == EquipmentSlots.Weapon ? item : WornItem(actor, EquipmentSlots.Weapon);
            WorldObject shield = slot == EquipmentSlots.Shield ? item : WornItem(actor, EquipmentSlots.Shield);
            bool twoHanded = weapon && (weapon.WeaponData?.Flags & 0xC) == 0xC; // TWO_HANDED and HAND_COUNT_FIXED
            if (slot == EquipmentSlots.Weapon)
            {
                if (twoHanded)
                {
                    if (WornItem(actor, EquipmentSlots.Shield)) return ItemRefusal.NoFreeHand;
                    if ((actor.CritterFlags & (oneArm | bothArms)) != 0) return ItemRefusal.Crippled;
                }
                else if ((actor.CritterFlags & bothArms) != 0) return ItemRefusal.Crippled;
            }
            else
            {
                if (twoHanded) return ItemRefusal.NoFreeHand;
                // Retail 0x464F0A tests either arm (arcanum-ce, item.c:2727, only both).
                if ((actor.CritterFlags & (oneArm | bothArms)) != 0) return ItemRefusal.Crippled;
                if (item.Type != ObjectType.Armor) return ItemRefusal.None;
            }

            int pose = weapon ? EquipmentSlots.WieldSubtype(weapon) : 1;
            if (pose >= 15) return ItemRefusal.NotWieldable;
            uint attack = CritterArtResolver.WithAnimRotation(actor.ArtId, 20, CritterArtResolver.RotationOf(actor.ArtId));
            attack = (attack & ~0x8000Fu) | (uint)pose;
            if (shield && shield.Type == ObjectType.Armor) attack |= 0x80000;
            return NpcEquipmentArtExists(attack) ? ItemRefusal.None : ItemRefusal.NotWieldable;
        }
    }
}
