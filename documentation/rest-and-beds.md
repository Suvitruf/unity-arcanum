# Rest, sleep and beds

The party recovers by sleeping. Where it may sleep, for how long, and how fast it heals is decided by
one small interface (`src/ui/sleep_ui.c`) and by the bed's script.

## Opening the sleep menu

The rest button (or **S**) asks to sleep where the player stands; using a bed asks to sleep in that
bed. The request is refused, in this order:

| Condition | Result |
|---|---|
| The player is dead | nothing |
| The menu is already open | it closes (and the party wakes) |
| The player is unconscious | "You are unconscious already." |
| No bed, and the sector belongs to a town whose map does not allow waiting | "You cannot wait here." |
| No bed, and the town allows waiting | the **wait** menu: time passes, nobody heals |
| Enemies near (combat mode cannot be left) | "You cannot sleep with enemies near." |
| A bed whose use script does not take the use upon itself | "You cannot sleep here. Find an inn and pay for a bed." |
| A bed with somebody in it | refused |

Outside any town there is no test: the wilderness is always slept in. A bed skips the town test
altogether, so a bed is the only way to *sleep* inside a town.

The menu (`mes/sleepui.mes`) offers one, two, four or eight hours, a day, until morning (7:00), until
evening (20:00) and — when sleeping, not when waiting — until healed.

## What an hour does

Time advances one hour every 200 ms behind a black screen. While sleeping, the player and every
follower each recover their **heal rate** in hit points and three times that in fatigue — twice as
much in a bed. The heal rate is (Constitution + 1) / 3, adjusted by effects, between 0 and 6.

The sleep ends when the hours run out, when the hour is 7 or 20 for the two "until" choices, when the
player's own hit-point damage is gone for "until healed" (fatigue and the followers are not looked
at), when the player dies, or when a random encounter turns up. Each choice runs at least one hour:
asking for the morning at 7:00 sleeps a whole day.

Choosing a row also ends the player's maintained spells and runs the followers'
"leader is sleeping" scripts.

## Beds

A bed is scenery whose art is of the *beds* kind. Using it does not run its use script as other
scenery would; the sleep interface runs the script itself and reads the verdict the other way round:
**the script must say "do not run the default"** for the bed to be usable. A bed with no script
therefore always refuses — and that is 355 of the 394 beds in the game.

Getting in marks the sleeper as asleep and hides it, records it as the bed's occupant, and moves the
bed's art one frame on (four bed arts have an occupied picture). Leaving undoes all of it. The player
is never saved in a bed: saving closes the sleep interface first.

| Script | Beds | When the bed may be used |
|---|---|---|
| 1990 | 21 — the inns (main map and the Wheel Clan) | While paid for: global variable 1042 + the inn's number holds the hour, counted from the start of the game, until which the room is paid |
| 1893 | 9 | Always |
| 3023 | 6 — the Bates mansion | Once the house is the player's (global flag 2676) |
| 2429, 2452 | 3 — Black Root | By the room rented from the innkeeper (global flag 2326), free after a quest (flag 2400) |

An innkeeper's dialog takes the coins and sets the variable: a night is paid until 7:00 the next
morning, a week adds 151 hours.

## NPCs

An NPC whose standpoint is on a bed's tile gets into that bed when it arrives there, and wakes when it
has to leave, when it is attacked, or when it witnesses an attack. A sleeper sees nothing, hears at
half its Perception, refuses to talk, and is easier to steal from. Clicking an occupied bed picks the
sleeper; attacking the bed throws the sleeper out — awake, but that one attack is easier to land
(`combat.c:793`, `:919`). A barter ends if the merchant falls asleep (`inven_ui.c:2217`).

An NPC flagged as a **wanderer** (`ONF_WANDERS`) does not stand at its standpoint: whenever it has
nothing else to do there, it walks to a tile picked at random within four tiles of it
(`ai.c:2740`, `anim_goal_wander`). A second flag makes it keep to unlit tiles while it does.

## Using scenery

A bed is one case of a general rule: **every piece of scenery answers a click** (`intgame.c:3364`).
The character walks up to it and uses it — from as far as **two tiles** away when nothing stands in
the line, where containers and creatures need the next tile (`anim.c:6504`). A wall between the
character and the thing prevents the use, and the way round it must be short. Using scenery costs two
action points in a turn-based fight. Scenery with a use script runs it; a bed opens the sleep menu;
anything else simply was walked up to. A polymorphed character uses no scenery.

The sleep menu is one of the interface's modes: opening any window, or starting to aim a spell, a
skill or an item, closes it (`intgame.c:4950`).
