# The inventory window and the pack

How this reimplementation keeps what a creature or a chest holds and shows it. The original's rules
are in [`documentation/inventory.md`](../documentation/inventory.md); trading is in
[Barter](barter.md).

## The pack

An item's place is `WorldObject.InvLocation`, the engine's number: a cell (`column + 10 × row`), a
worn slot (1000–1008) or a hotkey slot (2000–2009). `InventorySpace` (`Runtime/World`) is the pack's
cells — twelve rows for a creature, ninety-six for a container — and answers whether a block fits
on a cell and where the first free block is.

`ItemRules` holds the rules, `Packs` moves the things:

| Engine | Here |
|---|---|
| `item_check_insert` | `ItemRules.CheckInsert(item, holder, out cell)` — weight, technophobia, a stack to join, the first free block |
| `item_inventory_slots_has_room_for` | `ItemRules.HasRoomAt(item, holder, cell)` |
| `sub_464D20`, the worn slot's test | `ItemRules.CheckWield(actor, item, slot)` — one test for the player, followers and NPCs |
| `item_error_msg` | `Packs.ItemError(who, reason)` — line 100 + reason of `mes/item.mes`, to the player only |
| stacking in `item_insert` | `ItemRules.StackFor` / `Packs.JoinStack` — gold and ammunition of one prototype |

`InventoryTransactions` runs a move in the engine's order: the veto script, the insert test, the
refusal's message, removal, insertion at the cell asked for or the one found. A swap on a worn slot
finds the old item a cell first and is refused when there is none.

An item made by a script or a dialog is laid where its holder stands and then handed over; when the
pack has no room it stays on the ground, as in the original.

## The window

`InventoryWindow` (prefab built by `Assets/Editor/InventoryWindowBuilder.cs`, menu **Arcanum → UI →
Create Inventory Window Prefab**) is laid out on the engine's picture: the mode's art on the left
358 pixels (`_leftBackground`, swapped by `ApplyModeLayout`), art 221 with the 10 × 12 pack on the
right. The other side's pack shows 8 rows (7 in barter) of its 12 or 96 through an
`InventoryGridView` with a row offset, a mask and a scroll bar. A creature on the other side has the
pair of pack / doll buttons and its own small doll.

Every item is drawn at the cell it holds; the window never places anything by itself. Money is an
item of the pack like the rest (`Packs.ShowMoney`).

On a doll a weapon or a piece of armour is drawn with the art made for it
(`WorldObject.PaperDollArtId`, `ItemPictures.OnFigure`), at its own size, centred in the
slot. The left half shows whom the window is open on: `PortraitGallery.Examine` gives a
portrait or the number of the icon that stands for one.

The 89 × 89 lens follows the player in every mode. A companion exchange displays weight and encumbrance. With several direct followers, the two arrows cycle through those who can speak and are eligible for inventory access. The window resets both views on a change of companion.

Equipment panels display attack and defence. Hover or press a rating for its breakdown in the HUD. `CombatStats.TotalAttack` uses weapon skill and the mean of each damage range. `TotalDefence` uses AC and the five resistance values. Identification reveals the aptitude-scaled adjustments from fields 153 and 155. Combat uses them even when the display hides them.

Dragging a multi-cell item preserves the original grip within its footprint. In a priced exchange the merchant's inventory cannot be rearranged. Only visible grid cells and equipment slots accept drops. A quantity confirmation rechecks that the source still owns enough of the stack.

## Inventory actions

| Original | Here |
|---|---|
| pointer rests on an item | `OnItemHovered`: the item's `SAP_EXAMINE` script, its description in the message window, the merchant's quote in barter |
| right button on an item, another side open | `SendAcross` |
| the arrange button | `Arrange` → `Packs.Arrange` — by rows and by columns by turns |
| the drop box | `Packs.DropAtFeet`: onto the junk pile where the holder stands, or into a new one |
| the pack / doll pair on the player's side, with another side open | `SetPcView`: the doll over the pack (`_pcDoll`, art 341) |
| an item let go over the lens | In plain inventory, `ReleaseOverWorld` asks how much gold or ammunition to throw and starts targeting. Cancelling leaves the pack intact. The action frame checks the count again before splitting the pile. With another side open, the item stays with its holder and the window closes. |
| a spell cast at a carried item (Divine Magick) | `ArcanumSectorDemo.OpenPackForSpell` opens or keeps the window; while the spell waits (`Targeting.IsSpellAtPack`) items are not dragged and a press on one casts it — `CastAimedSpellAt` |
| Take All | `TakeAll`: what fails the insert test stays |
| "how many" for gold and ammunition | `MoveAcross` asks through `InterfaceHud.AskQuantity` — the `QuantityTray` tab of the rotating window, built by `InterfaceHudBuilder` — and `SplitAcross` moves the count with `Packs.TransferQuantity`; the drop box uses `DropQuantityAtFeet` |
| the inventory button and key (I by default, rebindable) | open the inventory, and shut the window whatever it is open on |
| the window's own end | it closes when what it is open on is destroyed, and in barter when the trader sleeps or cannot act; it is drawn again whenever either inventory changes (`Packs.Changed`) |

## Checking it

Run `InventorySpaceTests`, `InventoryTransactionsTests`, `ItemSaveMapperTests` and `WorldItemIntegrationTests` in EditMode. Check a full pack in Play Mode by transferring a stack, equipping an item and switching companions. Reopen the inventory after loading and verify the worn slot, stack quantity and carry weight for each actor.
