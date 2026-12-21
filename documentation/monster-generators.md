# Monster generators

A **generator** is an NPC placed on a map, switched off and invulnerable, whose only job is to make
**copies of itself**. The copy — not the generator — is the creature the player meets. Twenty-seven
ship with the game: rabbits in a field, zombies in a graveyard, thieves who come by night, a few
townspeople and two shopkeepers.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. Intervals are [game time](game-clock.md).

## What marks a generator

| Field | Content |
|---|---|
| `OBJ_F_NPC_FLAGS` (280) | `ONF_GENERATOR` 0x00080000 — this is a generator; `ONF_GENERATED` 0x00100000 — this was made by one; bits 21–23 — the rate, 0 to 7 |
| `OBJ_F_FLAGS` (19) | `OF_OFF` and `OF_INVULNERABLE` (every shipped generator: 0x404032) |
| `OBJ_F_NPC_GENERATOR_DATA` (301) | its orders, packed (`monstergen_get`, `monstergen.c:137`, `0x4BA500`): |

| Bits of field 301 | Meaning |
|---|---|
| 0–6 | how many this generator has made so far |
| 7–13 | how many it may make in all |
| 14–18 | how many may be alive at once |
| 19–26 | its **id**, 0–255 |
| 27–31 | flags: 1 by day · 2 by night · 4 only out of sight · 8 fill up at once · 0x10 no limit in all |

| Rate | Interval | Rate | Interval |
|---|---|---|---|
| 0 | 1 second | 4 | 1 day |
| 1 | 30 seconds | 5 | 7 days |
| 2 | 1 minute | 6 | 30 days |
| 3 | 1 hour | 7 | 360 days |

(`monstergen_time_intervals_tbl`, `monstergen.c:23`, `0x5B5EC0`.)

## The shared state

One byte per id for the whole game (`monstergen_state`, 256 bytes, saved raw with the game): the
number of that id's creatures **alive** (bits 0–4, so at most 31) and whether the id is **switched
off** (bit 7). Generators with the same id share both — three different lizards on one tile of the
shipped game draw on one count of four. How many a generator has made in all, though, is its own.

Scripts reach the switch only: `SAT_TOGGLE_MONSTER_GENERATOR` flips it, and the condition
`SCT_MONSTERGEN_DISABLED` reads it (`script.c:2548`, `:1375`).

## When it works

A generator has no behaviour of its own. **No script ever runs on it** — `script_execute` returns at
once for an NPC flagged as a generator (`script.c:315`, `0x444A68`); its scripts are there for its
copies. On its AI tick (`ai_timeevent_process`, `ai.c:2860`, `0x4AD200`):

- **Within 30 tiles of the player and outside turn-based combat**, `monstergen_process` runs, and the
  next tick comes after the generator's interval — whether or not anything was made.
- Further away the generator looks again every 5 game seconds, for as long as its sector is loaded.
- Loading its sector gives it a tick at once: the interval only holds a generator back while its
  sector stays loaded.

`monstergen_process` (`monstergen.c:293`, `0x4BA790`), in this order:

1. wanted = alive at once − alive now (of its id); none wanted → stop;
2. the id is switched off → stop;
3. by day (06:00–18:00) it needs the day flag, otherwise the night flag;
4. with the "out of sight" flag: stop if the generator's own place is on screen;
5. unless it has no limit in all: stop when it has made them all, and want no more than are left;
6. unless it fills up at once: make **one**.

## Making a creature

`monstergen_generate` (`monstergen.c:406`, `0x4BA910`):

| Step | Detail |
|---|---|
| Where | A generator of one at a time: its own tile. Otherwise up to ten tries of a tile 1–5 tiles away in a random direction, reachable, of the same kind of ground (indoors or outdoors) and — with the "out of sight" flag — off screen; then its own tile after all. |
| What | A full copy of the generator (`object_duplicate`): name, level and stats, scripts with their local state, faction, dialog, shop, and a copy of every item it holds. |
| Then | The copy is no longer a generator, is switched on and vulnerable, is marked `ONF_GENERATED`, and has the tile it appeared on as its day and night place. Being made at run time, it has its [inventory set](generated-inventories.md) rolled if it has one. |

The alive count goes up by what was made. It goes down in one place only: the **death** of a creature
marked as generated (`monstergen_notify_killed`, `monstergen.c:503`, `0x4BAB30`). A copy removed any
other way keeps its place taken for ever.

## The shipped generators

All on the main map; ids 1–18, 20 and 21.

| Id | What | At once / in all | When | Interval |
|---|---|---|---|---|
| 1 | rabbits (4 generators) | 4 / — | day and night, unseen | 1 minute |
| 2 | zombies (3) | 8 / — | day and night | 1 minute |
| 3–8 | orc thieves (6, one id each) | 1 or 2 / — | **night only**, unseen | 1 day |
| 9 | three kinds of void creatures on one tile | 4 / 40 each | day and night | 1 second |
| 10 | a guard | 1 / 1 | unseen | 1 day |
| 11, 12 | a villager, a noble | 1 / — | unseen | 1 day |
| 13 | half-ogre guards | 2 / — , both at once | unseen | 1 day |
| 14 | **Gaylin**, the herbalist of Shrouded Hills | 1 / — | unseen | 1 hour |
| 15 | **Raymond Pierce**, a shopkeeper | 1 / — | unseen | 1 day |
| 16, 17, 20, 21 | townspeople | 1 / 4 | unseen | 1 hour to 7 days |
| 18 | a fen fiend | 1 / 4 | unseen | 1 minute |

So a shopkeeper who is killed is there again within the hour or the day — a new copy, with the
generator's dialog and store.
