# The inventory: packs, cells and worn slots

How the original game stores what a creature or a chest holds, where an item may go, and what the
inventory window shows. Source references are to the `arcanum-ce` decompilation (`src/game/item.c`,
`src/ui/inven_ui.c`); addresses (`0x…`) are in the retail executable. Trading is in
[Barter](barter.md), the weight rules in [Weight and encumbrance](weight-and-encumbrance.md), using
an item in [Using items](using-items.md).

## Contents

- [A pack is a grid of cells](#a-pack-is-a-grid-of-cells)
- [Putting an item in: the insert test](#putting-an-item-in-the-insert-test)
- [Stacks](#stacks)
- [Worn slots and their test](#worn-slots-and-their-test)
- [The window](#the-window)
- [What the mouse does](#what-the-mouse-does)

## A pack is a grid of cells

Every item a holder has carries one number, its inventory location (`OBJ_F_ITEM_INV_LOCATION`):

| Location | Meaning |
|---|---|
| `column + 10 × row` | a cell of the pack — the item's top-left corner |
| 1000 … 1008 | worn: helmet, ring, ring, medallion, weapon, shield, armour, gauntlets, boots |
| 2000 … 2009 | on the hotkey bar (the item is still the holder's, but takes no cell) |

The pack is **ten cells wide**. A creature's has **twelve rows** (120 cells); a container's has
**ninety-six** (960 cells) and is scrolled (`item.c:3534`, `find_free_inv_loc_horizontal` `:4151`,
retail 0x4675A0). An item takes a block of cells the size of its inventory art, one cell for every 32
pixels started, and one cell when the art is missing (`item.c:577`). A free place is looked for row by
row, column by column, and the first block that fits is taken.

No item is ever without a location, and no two items share a cell.

## Putting an item in: the insert test

Every way an item comes to a holder — picked up, taken from a chest, bought, handed over by a
script — passes `item_check_insert` (`item.c:3639`, retail 0x466510), in this order:

1. A **creature** refuses what would take its load over its carry weight ("The item is too heavy.").
   A container has no weight limit.
2. A creature with the Technophobia background refuses a technological item.
3. An item that joins a [stack](#stacks) the holder already has needs no cell.
4. Otherwise the first free block of the pack; none — "There is no room for that item."

The veto scripts run before the test: `SAP_GET` on a loose item, `SAP_TRANSFER` on the receiver for an
item that has a holder (`item.c:635`, `:786`). When the test fails nothing moves and the player is
told why — as the giver and as the taker — with line 100 + reason of `mes/item.mes`; an NPC that
could not pick a loose item up shows the line over its head.

Picking a loose item up costs one action point and does not run its use script (`anim.c:7850`, retail 0x42AA70). A note that starts a quest does so when it is read. A polymorphed player picks nothing up and opens no door or container (`intgame.c:3328-3482`).

A transfer may name a cell. The item goes there if its block is free there, else to the cell the
test found (`item.c:660`). An item sent to an empty worn slot needs no cell at all.

| Reason | `item.mes` | Said when |
|---|---|---|
| 1 | 101 | the item is too heavy |
| 2 | 102 | there is no room |
| 3 | 103 | the item is the wrong type for the slot |
| 4 | 104 | no free hand |
| 5 | 105 | a crippled arm |
| 7 | 107 | the item is broken |
| 8 | 108 | armour of the wrong size |
| 9 | 109 | the item cannot be wielded |
| 10 | 110 | armour for the other sex |
| 11 | 111 | the item cannot be dropped |
| 15 | 115 | technophobia: cannot pick up technological items |
| 18 | 118 | magick allergy: cannot wield magickal items |

## Stacks

Only two kinds of item have a quantity: **gold** and **ammunition** (arrows, bullets, power cells,
fuel). When one is inserted into a holder that already has an object of the same prototype, the
quantities are added and the incoming object is destroyed (`item_insert`, `item.c:3715`). Nothing
else is compared — not flags, not the description. Everything else in the game is one object per
piece.

Gold is an ordinary object of the pack: it has a cell and is drawn in the grid. A stack that leaves
its holder for another one, for the ground or for a throw is split by a quantity window — except
when it is looted to the player, or taken with Take All, which move the whole pile, and except a
stack of exactly one (`sub_5788C0`, `ui/inven_ui.c:3987`).

The quantity window is a tab of the interface's rotating window, where messages are otherwise shown
(`ui/intgame.c:4647`): art 298 at (196, 492). The count starts at **0** and may go up to the size of
the stack. Take All sets it to the whole stack without confirming; plus and minus step by one; a
digit key appends a digit, held to the stack's size; Backspace and Delete take the last digit off;
Enter is OK. OK with a count of 0 does nothing. In barter the count times the price of one piece
changes hands.

## Worn slots and their test

An item goes into a worn slot only if `sub_464D20` (`item.c:2658`, retail 0x464D20) allows it. The
first refusal wins:

1. the creature is polymorphed or has a body of air, earth, fire or water — it wields nothing;
2. a magickal item, and the creature has the Magick Allergy background;
3. the item is broken;
4. the item is not of the slot's kind (a weapon goes in the weapon slot, armour by the coverage bits
   of its art, a torch in the shield slot; the second ring slot counts as the first);
5. **weapon**: a two-handed weapon needs the shield slot empty and both arms whole; any other weapon
   is refused only when both arms are crippled; then the creature must have the art to be drawn
   attacking with that kind of weapon;
6. **shield**: not with a two-handed weapon, not with a crippled arm;
7. **armour**: the size must fit the race (small for dwarves, gnomes and halflings, large for
   half-ogres and ogres, medium for everyone else), and armour made for one sex is refused to the
   other; then the creature must have the art to be drawn wearing it.

The other slots — helmet, rings, medallion, gauntlets, boots — have no further test. A weapon's
minimum strength never refuses: it only makes the weapon worse to use.

Putting an item on an occupied slot of the **player's** doll swaps the two: the item that was worn
gets a cell of the pack, found with both items out of it; if there is none the swap is refused with
"no room" and nothing changes. An occupied slot of anyone else's doll refuses.

## The window

One window, 800 × 400, serves seven modes (`inven_ui.h:7`). Its left 358 pixels are the mode's
picture, its right 442 pixels are the player's pack.

| Mode | Left picture | Left half holds |
|---|---|---|
| plain inventory, NPC identify, NPC repair | 223 | the player's doll with nine worn slots; three lines — total weight, encumbrance, speed — in the plaque |
| loot, steal, See Contents | 234 | the other side's pack: 10 columns, 8 rows on screen, a scroll bar; Take All (loot only) |
| barter | 235 (825 with a follower) | the name and the merchant's line, then its pack: 7 rows on screen |

The right half (art 221) is the same in every mode: the pack of 10 × 12 cells at (368,8); five
counters at x 729 — gold, arrows, bullets, power cells, fuel; the arrange button; the use box; the
drop box; in barter the gamble box.

**Worn items have art of their own.** In the pack an item is drawn with its inventory art
(`OBJ_F_ITEM_INV_AID`); on a doll a weapon is drawn with `OBJ_F_WEAPON_PAPER_DOLL_AID` and armour
with `OBJ_F_ARMOR_PAPER_DOLL_AID` — a larger picture, at its own size, centred in the slot; anything
else worn keeps its inventory art (`ui/inven_ui.c:3378`).

**The picture of the other side** is drawn at (183,33) — at (141,36) and half the size in the NPC's
services. Only the player and an NPC who follows the player have a portrait there; everyone else is
shown by an icon (`intgame_examine_portrait`, `ui/intgame.c:6288`): undead, monster, animal or
machine by its kind, any other creature by its race — humans by the crossed pistols — and a
container by its kind: a junk pile, a safe, a rubbish bin, a body, an altar, a plant, or the plain
chest.

When the other side is a creature — a body, a merchant, a follower, a victim — a pair of buttons
turns the left half between its pack and a small doll of what it wears, with slots two thirds the
size of the player's. A container has only a pack.

With another side open the player's own half has such a pair too: the pack, or the player's doll
over it (art 341), so that what is worn can be seen and changed while looting or trading.

In the top left corner sits the "lens", a small live view of the world around the player. An item
of the plain inventory let go over it is taken in hand: the window closes, and the next click in the
world throws the item there (`ui/inven_ui.c:1800`).

The world goes on while the window is open, and nothing in it costs action points except using an
item.

## What the mouse does

- **Left button down** on an item picks it up; **release** drops it: on a cell, on a worn slot, on the
  other side, on the use box or the drop box. There is no double click.
- **Right button** on an item of the plain inventory uses it on the player. With another side open
  it sends the item across at once — takes, gives, buys or sells — by the same road as a drag.
- **Take All** takes the other side's items in the order of its list, worn ones too; an item that
  fails the insert test is left where it is and nothing is said.
- Resting the pointer on an item describes it in the message window, and in barter makes the
  merchant quote its price.
- A spell that is cast at a carried item — Divine Magick, which identifies one — is aimed in this
  window (`ui/spell_ui.c:176`): the barter and the steal window are shut for it, any other stays
  open, and with none open the plain inventory opens. While it waits nothing is dragged; a press on
  an item of either side casts it there, and the window stays.
