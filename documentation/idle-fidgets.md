# Idle fidgets

A creature that stands with nothing to do **shows the first frame of its standing art** — the
standing art is not a loop. Every four real seconds the game picks **one** creature in view and has
it play that art through once, with its fidget sound: the wolf shakes itself, the rat sniffs. That
is all the "idle animation" there is outside combat.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable.

## The timer

A real-time event, every 4000 ms ([not game time](game-clock.md); `sub_430460`, `anim.c:11304`). Its
handler (`anim_fidget_timeevent_process`, `anim.c:11171`, `0x4300D0`):

1. In turn-based combat, in a multiplayer game, or while the main menu holds the game: return.
2. List the players and NPCs in the view — the tile box that bounds the 800×400 world view — that may
   fidget (below).
3. With more than one on the list, strike the one that fidgeted last. Pick one at random.
4. Give it the fidget goal.
5. Queue the next firing 4000 ms ahead.

**Who may fidget** (`sub_4303D0`, `anim.c:11285`, `0x4303D0`): a creature that

- is switched on, alive, conscious, not stunned, paralysed or turned to stone;
- is not in combat mode;
- is not the NPC the player is talking to;
- stands — its art is the standing animation — and has no other animation running.

Followers and the player's own character qualify; nobody asks whether the creature is asleep or how
far away it is.

## The fidget

The goal `AG_ANIM_FIDGET` has no animation of its own (`anim.c:9243-9347`). It plays the creature's
**current standing art** from the first frame to the last at the art's own frame rate, makes the
creature's fidget sound (its sound set + 3) as the second frame comes up, and puts the creature back
on the first frame. It has the lowest priority there is: walking, attacking, talking — anything —
takes its place at once.

Art with a one-frame stand shows nothing and makes no sound. That decides who is seen fidgeting:

| Art | Standing art, unarmed | In combat stance |
|---|---|---|
| Humanoid bodies (`art/critter/`) | one frame in 43 of 44 | several frames, always |
| Monsters and animals (`art/monster/`) | several frames in all 33 (5–17 frames) | several |
| Unique NPCs (`art/unique_npc/`) | several frames in 19 of 37 | several |

So out of combat the timer animates animals, monsters and about half the unique NPCs. A creature
under the wine's effect fidgets with its "stunned" animation instead.

## Where a standing creature does keep moving

The same goal **repeats** instead of ending (`sub_4298D0`, `anim.c:7080`) for

- a creature in **combat mode**, in real-time combat — the swaying combat stance, which every body
  has frames for; and
- a creature flagged to animate on its own (`OCF2_AUTO_ANIMATES`, 23 prototypes: elementals,
  familiars, wraiths and the like) while within 30 tiles of the player.

## A bug of the original

The handler queues the next firing only at its end. When it returns early — step 1 — nothing is
queued, and in a single-player game the timer is started in one place only, once per run of the
program (`main.c:365`). The event is not saved either. So in the retail game the fidgets **stop for
good** the first time the timer fires during a turn-based fight or under the main menu, and after
any load of a game, and come back only when the program is restarted.

(`arcanum-ce` does not show the menu half of this: it has the pause flag twice, as two variables, so
its handler never sees the menu.)
