# Generated inventories and restock

A shop's stock, the loot of many chests and the things a creature made at run time carries are
**rolled from a list** in `rules/InvenSource.mes`. Nothing is rolled when a map loads: what stands on
a map carries the stock its author baked into the map's files. A shop gets new stock half a game day
after the player last looked into it — and only if nobody is watching and its keeper is at hand.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. For the barter window itself see [Barter](barter.md).

## Who has a list

| Object | Field | Flags |
|---|---|---|
| Container | `OBJ_F_CONTAINER_INVENTORY_SOURCE` (61) | in `OBJ_F_CONTAINER_FLAGS` (56): `OCOF_INVEN_SPAWN_ONCE` 0x200, `OCOF_INVEN_SPAWN_INDEPENDENT` 0x400 |
| NPC | `OBJ_F_CRITTER_INVENTORY_SOURCE` (239) | none |
| Player | — (`item_inventory_source`, `item.c:2204`, answers 0) | |

The value is a 1-based set number, 0 for none. In the shipped game:

| Kind | Count | Stock |
|---|---|---|
| A shopkeeper's store container (no flag) | 55 in use | baked; restocked as below |
| A chest that spawns once (`SPAWN_ONCE`) | 151 | rolled at its first opening, then never again |
| A container that restocks on its own (`SPAWN_INDEPENDENT`) | 43, all "tech garbage" | baked; rolled anew at every restock |
| An NPC with a list (bandits, orcs, …) | 374 placed | baked; creatures made at run time are rolled at once |

A shopkeeper trades out of a store container (see [Barter](barter.md)); the shipped keepers have no
list of their own — the list is the container's.

## The file

`rules/InvenSource.mes`: `{id}{Name: minCoins,maxCoins rate,item rate,item …}`. The first pair is a
range of coins, every further pair one item with its chance in a hundred. Items are **basic
prototype numbers** (the prototype's number minus 20). 123 sets ship; entry numbers run from 1
without a gap, and the first gap ends the table.

The line is read with `strtok`, alternately up to the next comma and up to the next space, and
`atoi` (`parse_invensource_entry`, `invensource.c:271`, `0x4BF7B0`). The shipped file depends on it:

| In the file | Read as |
|---|---|
| `40,6075, 40,15183` | (40, 6075) and (40, 15183) |
| `80, 6167` | (80, 6167) |
| `100,10140 10141 100,7038` | (100, 10140) and (10141, 7038) — an item that always appears |
| a pair cut short | the whole set is emptied |

A reader that splits on blanks first loses entries in ten of the shipped sets. `arcanum-ce` also
refuses the last set (123) by an off-by-one that retail does not have (`0x4BF5D0`).

`rules/InvenSourceBuy.mes` names, per set, what a keeper of that set **buys**: a list of basic
prototypes, or `ALL`.

## Rolling a set

`sub_463E20` (`item.c:2072`, `0x463E20`), on a container or an NPC:

1. **Everything goes first.** Every item that is not marked persistent (`OIF_PERSISTENT`, 0x2000) is
   destroyed: what the player sold, the coins, an NPC's worn things. This happens before the list is
   even looked at — an object without a list is simply emptied.
2. Coins: a number from the set's range, given only if it is above zero (33 sets start below zero:
   often no coins at all).
3. One roll of 1…100 **per entry, in the file's order**, whether or not it succeeds; an entry whose
   roll is at or under its chance creates the item. An item the holder cannot take — no room, or too
   heavy for a creature — is destroyed and the list goes on. Rounds of ammunition join one stack.
4. An NPC puts on the best of what it now has.

Nothing depends on the player's level or the place. Items come unidentified unless their prototype
says otherwise; a shop's stock is identified when barter opens.

**A chest that spawns once** first seeds the game's random generator from the tile it stands on and
from the player — race × background, gender, and the letters of the name multiplied in pairs
(`item.c:2118-2140`). The same character therefore always finds the same things in the same chest.
Afterwards the chest has neither the flag nor the list. In retail such a chest also rolls its loot
when it is **broken open** or destroyed unopened (`0x463790` and three sister routines; `arcanum-ce`
lost those calls), so breaking a chest drops what opening it would have shown.

The generator hands out 15 bits a call (`random_rand`, `0x4CEF50`): `state = state × 1664525 +
1013904223`, result `(state >> 8) & 0x7FFF`. From the seed 12345 the junk dealer's set gives 2615
coins and twenty-two items.

## When a set is rolled

| Moment | Where |
|---|---|
| An object is created at run time (an encounter's monsters, a creature a script makes, a summons) | `sub_442260`, `object.c:4291` |
| A `SPAWN_ONCE` container is opened to loot for the first time, or broken or destroyed unopened | `inven_ui.c:700`; `0x463790` |
| A restock falls due | below |
| The shop of character creation; the creation of the player | `mainmenu_ui.c:4475`, `player.c:291` |

Never at the load of a map, and never at a death: a dead creature's loot is what it carried.

## Restock

**Arming.** Opening the inventory window on something that has a list — barter with a keeper (the
store container, or the NPC itself when it has none), looting, stealing — puts its restock ahead,
replacing one already waiting (`sub_4640C0`, `item.c:2166`; called from `inven_ui_create`,
`inven_ui.c:1082`). The delay is written as `random_between(12 hours, 24 hours)` in game
milliseconds, but the generator's 15 bits cover only the first 32 767 of them: it is **12 hours and
up to 33 seconds** of [game time](game-clock.md).

**Falling due** (`sub_463C60`, `item.c:2003`, `0x463C60`):

| What it is | What happens |
|---|---|
| An NPC | rolled now — unless it is dead or follows the player |
| A container that restocks on its own | rolled now |
| Any other container, **on screen** | put off by another half day; nothing is rolled |
| …off screen | rolled only if a keeper is found; the keeper is looked at first (and rolled itself if it has a list) |

A keeper is the first NPC that is switched on, stands within twelve tiles of the container along
both axes (the area of one screen: `object_list_vicinity`, `object.c:3518`), has no leader, and
names the container as its store. It must be alive and must not follow the player.

After a roll — or after an attempt that found no keeper — **nothing is waiting any more**. The next
restock is armed by the next look into the stock.

What follows:

- A shop restocks only if the player has traded there since the last restock.
- Standing in view of the store at the twelfth hour only pushes it another twelve hours.
- A dead or recruited keeper ends restocking for good.
- A keeper whose day or night place is more than twelve tiles from his store (one smith by day, one
  tailor by night in the shipped game) is restocked only while he stands at the other.
- Opening barter moves the store's coins onto the keeper, and the keeper is not emptied by a restock
  — his purse grows with every one.

A pending restock is saved with the game, under the object's id.
