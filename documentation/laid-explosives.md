# Dynamite and the time bomb

Two explosives are **laid, not thrown**: dynamite and the time bomb. Used on a tile or on an object,
the item is gone at once, and **88 game seconds later — eleven real seconds — the place goes up**.
There is no skill roll, no chance of failure and no cost in action points. Grenades are a different
thing: they are thrown and go off on landing.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. The fuse runs on [game time](game-clock.md).

## Which items

A **trap device** is a generic item with `OGF_IS_TRAP_DEVICE` (0x4) in its generic flags
(`trap_is_trap_device`, `trap.c:536`). Its second item spell (`OBJ_F_ITEM_SPELL_2`, read as a plain
number) decides which kind:

| Second spell | Kind | Shipped items (prototype) |
|---|---|---|
| 10000 (none) | a trap to set on the floor or on a door — another system | Spike Trap (15100), Bear Trap (15120) |
| anything else | a charge with a fuse; the number is the spell it goes off with | Dynamite (15154): 176 · Time Bomb (15193): 220 |

Both spells are the same blast (`rules/spelllist.mes` 11800 and 14000): everything within two tiles
takes 5–20 fire and 100–200 normal damage and is thrown back.

## Laying one

The item is used from the inventory's use box and then aimed (`item_ui.c:72`); aiming needs four
action points in turn-based combat, **but laying costs none** — the dispatcher handles a trap device
before the item's use script and before the charge of four points (`item.c:1445`).

| The click | What happens | Where |
|---|---|---|
| on the ground | the user walks to within one tile and lays the charge on the tile | `AG_USE_ITEM_ON_TILE`, `anim.c:1321`; `trap_use_at_loc`, `trap.c:366`, `0x4BC480` |
| on an object | laid **from where the user stands**, at any distance — dynamite and the time bomb may be used from afar | `item_ui.c:213`, `0x571EAC`; `trap_use_on_obj`, `trap.c:314`, `0x4BC2E0` |
| on a wall | as on the ground, at the wall's tile | `trap.c:326` |

Laid **on the ground**, the item is destroyed and a piece of scenery takes its place — "Lit Dynamite"
(prototype 4067) or "Ticking Time Bomb" (4069): it does not block, cannot be picked up, damaged or put
out, and is marked as the party's own.

Laid **on an object**, the item is destroyed and nothing is put there at all: the place is the tile
the target stood on at that moment — a creature that walks away does not carry the charge — and
nothing shows until it goes up.

**Dynamite is noticed.** When it is lit, every NPC within ten tiles of the one who lit it — not of the
charge — who sees or hears him attacks him (`ai_notify_explosion_dynamite`, `ai.c:1226`, `0x4AA0D0`);
not the dead, the mind-controlled or his own followers. A time bomb is laid in peace. This is the only
hostility the whole thing causes.

## Going off

`trap_timeevent_schedule` (`trap.c:438`) queues the event 88 000 game ms ahead with the spell, the
tile and the lit object, if any. When it fires (`trap.c:463`, `0x4BC780`) the spell is cast **on the
tile with no caster and no owner**, and the lit object is destroyed.

- Nobody is blamed: the blast gives no experience for what it kills and turns nobody against anybody.
- Nothing calls it off. The lit object cannot be removed, and the tile is fixed.
- In turn-based combat game time stands and gains one second per round: a charge laid there needs 88
  rounds, or the rest of its fuse once the fight is over.
- Sleeping or travelling past the moment sets it off on waking or arriving.
- The pending event is saved with the game; on leaving the map it is put away with the map and goes
  off on return if its time has passed.
