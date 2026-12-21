# Weight and encumbrance

What a character carries is weighed against what its strength lets it carry. The share decides one of
seven **encumbrance levels**. Every level above the first costs speed; from the fifth on the character
can no longer run and loses fatigue on a timer. Over the carry weight nothing more can be taken.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable.

## Carry weight and the load

**Carry weight** is `500 × Strength`, then the "carry" effects, limited to 300…10000
(`stat.c:557`, `0x4B07B1`). Strength is the effective one: effects, the day and night rules of some
backgrounds and the poison penalty all count. Three shipped effects change the carry weight itself
(`rules/effect.mes` 215 and 294: +500; 293: −500).

**The load** is the plain sum of every item in the inventory — worn items and the backpack alike
(`item_total_weight`, `item.c:390`). Per item (`item_weight`, `item.c:365`, `0x461370`):

| Item | Weight |
|---|---|
| Gold | 0 |
| Anything else | its weight plus its magical weight adjustment, scaled by how well the item works for its owner |
| A stack of ammunition | `(weight × rounds) / 4` |

No flag makes an item weightless. (`arcanum-ce` writes the ammunition rule as `weight × (rounds / 4)`,
which loses up to three rounds of every stack; the retail code at `0x4613ED` multiplies first.)

An item that would take the load **over** the carry weight is refused — "The item is too heavy."
(`mes/item.mes` 101; `item_check_insert`, `item.c:3649`). A key going onto a key ring already carried is
the one exception.

## The seven levels

The level is the first whose share of the carry weight the load stays **under**
(`critter_encumbrance_level_get`, `critter.c:2142`, `0x45F790`; tables at `0x5B306C` and `0x5B3050`).

| Level | Name | Load under | Speed | May run | Fatigue |
|---|---|---|---|---|---|
| 0 | none | 15% | — | yes | — |
| 1 | light | 30% | −2 | yes | — |
| 2 | moderate | 45% | −4 | yes | — |
| 3 | medium | 60% | −6 | yes | — |
| 4 | significant | 75% | −8 | no | 7 points every 10 game minutes |
| 5 | heavy | 90% | −10 | no | 1 point every game minute |
| 6 | severe | 100% and over | −16 | no | 1 point every 5 game seconds |

- **Speed.** The penalty is the effect `rules/effect.mes` 158 ("speed −2"), laid on once per level and
  eight times at the heaviest. Speed sets how fast a character's walking, running and attack
  animations play, and its action points in turn-based combat.
- **Running.** From level 4 a run is turned into a walk (`sub_42B940`, `anim.c:8450`, and the other
  run gates).
- Nothing else reads the level: no skill, no chance to hit, no cost of an action.

The level itself is never stored — everything that needs it works it out anew. What *is* stored on the
character is the speed penalty and the pending fatigue tick, and both are set only at the moments
below. Between those moments they can lag behind the true level.

## When the load is weighed again

`critter_encumbrance_level_recalc` (`critter.c:2172`, `0x45F820`) compares the level with the level
before the change and does nothing when they are equal. Otherwise it:

1. takes every penalty off and lays it on again for the new level;
2. recalculates the animation speed;
3. tells the player (only the player, and not while an item merely changes places in the inventory):
   `mes/critter.mes` 11 "You are no longer encumbered." to 17 "You are severely encumbered and
   suffering speed and fatigue penalties.";
4. starts the fatigue timer if the new level has one.

It runs when:

| Moment | Where |
|---|---|
| an item is put into a character's inventory | `item_insert`, `item.c:3750` |
| an item is taken out | `item_force_remove`, `item.c:4371` |
| base strength is set | `stat_base_set`, `stat.c:720` |
| an effect is added or removed **and** effective strength changed | `effect.c:517`, `:709` |

It does **not** run when a game or a map is loaded, when rounds are merged into a stack already
carried or are fired off, when a "carry" effect comes or goes without a change of strength, or when
strength moves by a background's day and night rule or by poison.

## The fatigue timer

One timer per character, on [game time](game-clock.md) (`critter_fatigue_timeevent_process`,
`critter.c:1304`, `0x45E610`). When it fires:

1. A dead character: nothing, and the timer is not started again.
2. `points` = the game seconds waited, divided by 80, at least 1. (Ten minutes waited give 7; the
   shorter waits of the two heaviest levels give 1; an hour slept gives 45.)
3. With 5 or more fatigue left: the character loses `points` — or only 1 if that would leave fewer
   than 5.
4. The level is looked at **now**, and a level that costs fatigue starts the timer again with its
   delay.

What follows from that:

- **A load alone never knocks anybody out.** Below 5 fatigue the timer takes nothing; the least it
  leaves is 4.
- **One tick after the load is put down.** A timer already running is never called off: it fires
  once more, takes its points, and only then finds nothing to restart.
- **A heavier load does not hurry it.** Going from "significant" to "severe" keeps the ten-minute
  wait that was running; the five-second pace starts after it fires.
- **Nobody is exempt.** Followers and other NPCs pay like the player once their load has been weighed,
  and so do the undead.
- Fatigue lost this way comes back like any other: the heal rate every 80 game seconds.

## In the interface

The inventory states three things about the character, in white (`inven_ui.c:3140-3180`,
`mes/inven_ui.mes` 9, 10, 11 and 6):

```
Total weight: 1240 stone
Encumbrance: moderate (1800)
Speed: 9
```

The number after the level's name is the load at which that level ends. Hovering an item names its
weight. There is no icon, colour or sound for encumbrance.
