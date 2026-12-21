# The message window

The dark panel in the middle of the bottom bar is where the game talks to the player: what the pointer
is on, why something was refused, a level gained, a schematic learned. It is one of the tabs of the
bar's *rotating window* — the spells and the skills are the others — and it is the one that shows when
neither of those is open.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable.

## Three things are drawn there

1. **A message** — sent by the game with a *kind* (`UiMessage`, `game/ui.h`; drawn by
   `intgame_message_draw`, `0x5529C0`).
2. **A plain string**, centred — the text of a map note, the name of a place on the world map
   (`intgame_message_window_display_str`).
3. **The description of the thing under the pointer** — a creature's name, level and health, an item's
   name and weight, the state of a lock.

Each draws over whatever was there. **Nothing disappears by itself**: there is no timer. What is shown
stays until something else is drawn or until the pointer leaves the thing it was describing, which
wipes the window.

## Kinds of message

| # | Kind | Picture | Kept | Sound | Who sends it |
| --- | --- | --- | --- | --- | --- |
| 0 | Level | level-up (art 438) | yes | level-up | a level gained: "Level Up", the new level, the character points to spend |
| 1 | Poison | poisoned (439) | yes | poisoned | nothing in the shipped engine |
| 2 | Curse | cursed (440) | yes | cursed | a curse received, with its description |
| 3 | Bless | blessed (441) | yes | blessed | a blessing received, with its description |
| 4 | Exclamation | exclamation mark (442) | yes | exclamation | refusals and warnings: a pack too full, a locked chest, a trap noticed, "You lack the expertise…", too heavy a load, no sleeping here |
| 5 | Question | question mark (443) | yes | — | nothing in the shipped engine |
| 6 | Feedback | the Arcanum emblem (444) | no | — | hints: the name of a button, the help line of a control, the outcome of a skill, "There is nothing to loot." |
| 7 | Skill | emblem | no | — | a skill pointed at: name, description |
| 8 | Spell | the college's picture | no | — | a spell pointed at: name, minimum Willpower, cost, description |
| 9 | College | the college's picture | no | — | a college pointed at |
| 10 | Tech | emblem | no | — | a discipline pointed at: name, description |
| 11 | Degree | emblem | no | — | a degree pointed at: name, minimum Intelligence, what it teaches |
| 12 | Stat | emblem | no | — | a line of the character sheet pointed at |
| 13 | Schematic | emblem | yes | — | a schematic paper used: the schematic's name, "You have learned a new schematic!" |

A message is laid out beside its picture: a header in the larger face, and the text under it. An
exclamation, a question or a piece of feedback whose text has a line break uses the first line as the
header. A text too long for its place is cut after its last whole line. (The code has a second layout
for these three kinds, without the picture and across the whole window, but it is taken only when the
text routine fails, and that routine does not fail on a long text — `tig_font_write`, `0x535570` — so
it is never seen.)

A plain string that fits on one line is centred; one that wraps starts at the window's left edge and
is centred only up and down.

## Kept messages and hints

The kinds fall into two groups (`sub_552770`, `0x552770`):

- **Kept** (0–5 and 13). The message goes into a history of the last **ten**, the message tab comes
  forward if the spells or the skills were open, the message is drawn and its sound played. An
  exclamation or a question that says exactly what the newest entry says is not stored twice — but it
  sounds again.
- **Hints** (6–12). Drawn, never stored — and **not drawn at all for three seconds after a kept
  message**, nor while another tab is in front. So the name of a button the pointer happens to cross
  does not wipe "You have learned a new schematic!" the moment it appears.

## Looking back

The window's upper and lower halves are two invisible buttons. A click on the upper half steps back
through the kept messages, a click on the lower half forward; the pointer turns into an up or a down
arrow over them. Either click also brings back the message the window was on after a description
wiped it. The history holds ten messages, each cut to 199 characters, and starts empty with every
loaded or new game.

## Scripts

A script prints a line of its dialog file with `SAT_PRINT_LINE`, and names the kind in the action's
second operand. Nearly all shipped scripts name feedback: the text of a sign or a plaque is a hint,
shown while the pointer rests on the thing and wiped when it leaves. Two name another kind by what
looks like a slip, and their lines wear that kind's layout — one script prints as a level-up, with
"Level Up" above its text, and the examine script of the Pillar of Truth prints as a poisoning.

## When the interface takes no input

During somebody else's turn in turn-based combat the interface answers no key and no button — the
window keys, the bar's buttons, the clicks on the message window. Pointing at a button of the bar
still names it; pointing at a thing in the world describes nothing until the turn comes back.
