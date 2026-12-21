# The hotkey bar

Ten slots run along the top of the bottom interface bar. Each can hold an **item**, a **skill** of
the skill bar or a **spell**, and is pressed with a digit key or a click.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable.

## The slots

| | |
| --- | --- |
| Position (800×600) | x = 198, 237, 276, 315, 354, 418, 456, 495, 534, 573; y = 445; 32×32 each (table at `0x5CB4BC` — the spacing is not regular) |
| Keys | **1 … 9, 0**, acting when the key is let go |
| Empty slot | nothing is drawn: the frames are part of the bar's art (interface art 184) |

The bar shows an icon and, for an item, a number. There are **no key numbers** on the slots, no
"cannot use" tint and no pressed look — and no working way to throw something away: the little red
button to the right of the bar exists in the art and does nothing.

### Icons

| Slot holds | Icon |
| --- | --- |
| a skill | the skill bar's button (arts 279, 280, 282, 278) |
| a spell | the spell's icon from the spell tab |
| an item | its own inventory picture **if that fits in 32×32**; otherwise the icon of its *class*, drawn at half size (`intgame_item_icon_get`, `0x554C20`) |

Class icons: weapons 391 (392 firearms, 395 bows); armour 402 clothes, 405 armour, 408 robes, 411
rings, 414 medallions; food 423; scrolls 425; keys 426; books 428, notes 429, telegrams 430,
newspapers 431, schematics 462; anything else 432. Weapons, armour and "anything else" use the next
art for a magickal item and the one after for a technological one; magickal food is 418, and
technological food 420 / 421 / 419 for herbology, chemistry and therapeutics. A cursed item that has
been identified shows a "hexed" icon instead.

### The number

An item slot shows **how many items of that prototype the character holds** — the slot's own, those
in the pack, those worn (`item.c:1367`). It is shown for one as well, in small white figures four
pixels above the slot.

## Filling a slot

| What | How |
| --- | --- |
| an item | the ordinary inventory drag, let go over a slot |
| a skill | a drag with the **right** button from the skill bar |
| a spell | a drag with the **right** button from the spell tab — only a spell the character knows |
| what another slot holds | a drag with the right button from that slot |

An item on the bar is not a shortcut to it: **the item itself moves to the slot**. It is still the
character's and still weighs what it weighs, but it takes no cell of the pack — the bar is ten extra
places to carry things.

An item is refused (`0x57E8D0`):

- if it is not the character's own — a merchant's, a follower's, a chest's;
- if it is ammunition or money;
- if another item of the same prototype is on the bar already: "You already have a duplicate item on
  the hotkey bank." (`intgame.mes` 4000).

Any other item may be placed — weapons, armour, books, keys, junk.

Dropping onto a slot that is full **replaces** what was there: an item goes back to the pack (or to
the ground, if the pack is full), a skill or a spell is lost. Slots are not swapped.

## What empties a slot

- An item slot is emptied by **anything that takes the item from it**: it is sold, given, dropped,
  worn, moved into the pack, or used up. Nothing takes its place — not even another item of the same
  prototype.
- Because pressing a slot uses up the copies in the pack first (below), the slot's own item is the
  last to go; the slot empties with it.
- A spell the character loses is taken off the bar.
- In the retail game a skill or a spell **cannot really be removed**: dragged off the bar it turns
  invisible and unusable, and is back after the game is saved and loaded (`0x57ED2B`).

## Pressing a slot

`intgame_hotkey_activate` (`0x54FCF0`). Nothing happens for a character that is dead, unconscious,
stunned or paralysed. The keys work with any window open; in a turn-based fight only on the
character's own turn.

| Slot holds | A press |
| --- | --- |
| a skill | is the press of that button of the skill bar |
| a spell | is the press of that spell in the spell tab |
| an item | see below |

For an item every open window is closed first. Then:

1. **A copy from the pack is taken in place of the slot's own item**, if there is one — except for a
   book that can be read, which is always the slot's own.
2. If that item is **usable**, it is used exactly as from the inventory's use box: with no target, so
   that an item which needs one is aimed — or, with **Shift** held, on the character itself. See
   [Using an item](using-items.md).
3. Otherwise a **weapon** is taken in hand and a piece of **armour** put on — always the slot's own
   item. What was worn before goes to the pack, *not* into the slot, which is now empty.
4. Ammunition and money do nothing.
5. Anything else is taken in hand to be thrown.

## Saving

The bar is saved with the interface, one bar per saved game: for each slot its kind and either the
item's identity and count, or the number of the skill or spell (`hotkey_ui_save`, `0x57DB40`). A new
game starts with an empty bar.
