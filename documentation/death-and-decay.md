# Dead bodies and their decay

A creature that dies in the game leaves a body. **One game day later the body is taken away**, and
everything it held is left on its tile, where each thing has two more days before it vanishes too.
The pool of blood the body fell in goes after two days. A body the map was made with — placed dead by
its author — has no such clock and lies for ever.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. The clock is [game time](game-clock.md).

## The body's day

`critter_notify_killed` (`critter.c:657-757`) is where every death ends up — of the player, a
follower, any NPC, an animal, a summoned thing. In order:

1. The victim's `SAP_DYING` script runs. If it answers "no", nothing below happens.
2. The dying animation starts.
3. Unless the creature is flagged never to decay (`OCF2_NO_DECAY`, 0x40 in its second flags word),
   its decay is queued **86 400 000 game ms — one game day — ahead**
   (`critter_decay_timeevent_schedule`, `critter.c:1562`, `0x45EBE0`).

No prototype carries the flag; 23 placed creatures do (a dozen bandits and others on the main map,
the guardians of Tulla's trials, a "Dead Guy" in the crash-site cave).

Only **raising the dead** calls the decay off (`combat.c:2160`). Looting does not, and nothing puts
it off.

## When the day is over

`critter_decay_timeevent_process` (`critter.c:1533`, `0x45EB50`):

1. The creature must still be dead; one that lives again is left alone for good.
2. Its inventory is emptied onto its tile (`sub_463860`, `item.c:1867`), from the last item to the
   first. Each item is taken out as any item is — its unequip and removal scripts run — and then:

   | Item | What happens |
   |---|---|
   | summoned, or flagged never to be shown | destroyed |
   | anything else — worn things, coins, quest items, even what the player could not drop by hand | laid on the tile |

3. The body is destroyed. Its `SAP_DESTROY` script may refuse — after the things have already been
   dropped.

There is no fade, no sound and no check of whether anybody is looking.

**Laying an item on the tile** (`sub_466E50`, `item.c:3906`): into a junk pile if one is there; if
other loose items already lie there, a junk pile is made and takes them all; otherwise the item lies
loose. Either way the item gets **two game days** of its own (`item_decay`), which picking it up
calls off. A junk pile left with one thing dissolves and lays that thing down anew, with a fresh two
days; an empty one is removed.

The things a new pile takes up from the tile keep the time they had: `item_transfer` (`0x461810`) only calls a decay off, and `item_cancel_decay` (`0x468110`) does so solely where a thing cannot decay. Something the map was made with has no time running, and it gets none by being gathered. What is handed over from a creature or a container into a pile does get two days (`0x461CA0`).

## The pool of blood

When the body has fallen — at the end of the dying animation — a pool of blood is put on its tile
(`sub_432D90`, `anim.c:12970`, `0x432D90`): scenery prototype 4048, drawn under everything, walked
and shot through. Not for:

| Victim | |
|---|---|
| the undead, machines, elementals | flags `OCF_UNDEAD`, `OCF_MECHANICAL`, `OCF2_ELEMENTAL` |
| one turned to stone | `OSF_STONED` |
| a body on a tile that cannot be walked on | (that body is itself removed at once) |
| anybody, when the violence filter is on | |

The blood spreads **once** and stays on the last frame. Prototype 4048 carries
`OSCF_NO_AUTO_ANIMATE` (`proto.c:1330`), which keeps it out of the automatic scenery loop
(`0x43F710`). The death routine explicitly starts `AG_ANIMATE` (`0x432D90`). Its frame advance
stops on the final frame (`0x42CC80`).

The pool decays **two game days** after it appears. Raising the body removes the pool at once.
The splash from a blow is a separate effect on the creature and needs no clearing.

A dead body is flagged flat and no longer blocks (`0x42FF40`). Everything flat is drawn before everything that stands, so nobody is hidden behind a corpse.

## The splash from a wound

A blow that hurts plays one short effect on the victim (`anim_play_blood_splotch_fx`, `0x433020`), a row of `Rules\AnimEyeCandy.mes`. The kind of damage that hurt most decides, after resistances. Fatigue does not count.

| Damage | Victim | Row |
|---|---|---|
| ordinary, up to 5 points | | 0, a little blood |
| ordinary, 6–9 / 10–14 / 15 and more | | 8 / 9 / 10, growing splashes |
| ordinary | undead | 6 |
| ordinary | a machine, somebody turned to stone, anybody under the violence filter | 7, chips of stone |
| poison / electrical / fire | | 1 / 2 / 3 |

At most three splashes of a kind show on one creature. Creatures flagged `OCF2_NO_BLOOD_SPLOTCHES` never show one, and a weapon with a hit effect of its own shows that instead. **A critical hit draws no blood**: the search for the worst damage is skipped for it (`0x4B6971`), and nothing is found. A damaging spell always draws ordinary blood, and each bite of poison its own row.

## Across saves and maps

The pending decay is saved with the game under the body's id. On the map the player is on, a body
goes at the end of its day wherever it lies — its sector need not be loaded — and its things' two
days run from that hour: a body nobody returns to within three days leaves nothing but the last
thing of its pile (below). When the player leaves the map, the map's pending events are put away
with it and cannot fire while he is elsewhere; on his return a body whose day ran out meanwhile goes
at the first moment — and its things' two days start then. See
[Events and objects that are not in memory](game-clock.md#events-and-objects-that-are-not-in-memory).

A pile left with one thing lays it out anew with two more days, so of two things dropped by a body
one goes three days after the death and the other five.

`OBJ_F_CRITTER_DEATH_TIME` is written at death and never read by anything. There is no respawn of a
creature that died: the engine's "NPC respawn" event is the [restock](generated-inventories.md) of
inventories.
