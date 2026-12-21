# Fate points

A fate point buys one certain outcome: a critical hit, a save against a spell, a lock that opens. The
character collects points during the story and spends them in the fate window, opened with the small
round button next to the two-digit counter on the top bar, or with the **F** key.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable.

## Getting points

Only the story gives them: a script (`SAT_GRANT_ONE_FATE_POINT`, action 117) or a line of dialog (the
`fp` action) adds one. **Levels give none**, and nothing in character creation does. The shipped game
grants them in eleven scripts and in nineteen conversations. A character holds 100 at most
(`STAT_FATE_POINTS`, stat 20).

## How a fate works

`fate.c`, `0x4F50C0`–`0x4F52D0`:

- Pressing a fate's button **spends the point at once** and *arms* the fate.
- Letting the button up again **gives the point back**.
- An armed fate waits — through saved games and journeys, with no time limit — for the thing it is
  for. It is used up **the moment the game asks for it**, whether or not the forced outcome made any
  difference.
- One of each can be armed at a time; any number of different ones together.
- Nothing announces the use: no message, no sound. In the open window the button comes up.

Only a player's character has fate.

## The twelve fates

| | Label (`mes/fate_ui.mes`) | What it does | Used up by |
| --- | --- | --- | --- |
| 0 | Full heal now | **At once**: all hit-point damage, all fatigue and all poison are gone. No injury is cured. It is never "armed" — and can be wasted on a healthy character | the press itself |
| 1 | Force good reaction | The NPC's stored reaction becomes 100 — and stays so after the talk | the next conversation with somebody whose reaction is below 100 (`reaction.c:349`) |
| 2 | Critical success on next attack | The attack is a critical hit — even one that missed or was dodged | the character's next attack (`combat.c:966`) |
| 3 | Critical failure on next opponent attack | The attack is a critical miss | the next attack on the character by anybody who is not a player |
| 4 | Save against magick | The spell's effect is resisted in full | the next resistible *magick* spell — not technology — that somebody else casts on the character (`magictech.c:3369`) |
| 5 | Spell at maximum | The spell is cast as with an aptitude of 100, and the target's dislike of magick does not help it resist | the character's own next spell — not one cast from an item (`magictech.c:2038`) |
| 6 | Critical success at Gambling | success and critical | the next use of the skill by the character (`skill.c:1587`) |
| 7 | Critical success at Heal | the same: the full amount, and one injury cured | |
| 8 | Critical success at Pick pocket | the same — even armour comes off its wearer | |
| 9 | Critical success at Repair | the item is mended **whole**, not by the skill's share | |
| 10 | Critical success at Pick locks | the same | |
| 11 | Critical success at Disarm traps | the same | |

Things to know:

- A skill fate is used by **any** roll of that skill with the character as the one who rolls. When a
  follower does the work in the character's place ("Follower Skills"), the fate is neither used nor
  of any use.
- The forced critical is a real one: Pick Locks on an *open* lock locks it; Disarm Traps still fails
  on a trap nobody has spotted; Repair's fate is spent by a click on an item that needed no repair.
- There is no fate against one's own critical failures, and none for Prowling, Haggle or Spot Trap.

## The window

`fate_ui.c`. Interface art 292 (250×237) at the top left of the game view. Twelve rows, 18 pixels
apart: the label at x 11, and at x 223 a small toggle button (art 293). The game does not pause
under it. The button on the top bar (art 137, at 157, 9) and **F** open and close it; so does Space
while it is open.

The counter beside the button (at 190, 17) shows the points left as two digits. It drops when a fate
is armed — not when it is used.
