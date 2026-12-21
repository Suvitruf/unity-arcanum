# Followers — companions and their AI

In *Arcanum* an NPC that joins the player keeps running the same AI as every other NPC, with a
leader. This page describes how the original engine decides who may join, when a follower leaves,
what a follower does on its own, and how the player gives it orders.

Reconstructed from the `arcanum-ce` decompilation (`src/game/ai.c`, `critter.c`, `reaction.c`,
`stat.c`, `broadcast.c`, `dialog.c`, `src/ui/follower_ui.c`), checked against the retail executable
where the two disagree, and from the shipped data.

## Contents

- [Leader and followers](#leader-and-followers)
- [Who may join](#who-may-join)
- [Waiting](#waiting)
- [Leaving](#leaving)
- [What a follower does by itself](#what-a-follower-does-by-itself)
- [In a fight](#in-a-fight)
- [Orders and the follower panel](#orders-and-the-follower-panel)
- [What followers say](#what-followers-say)
- [The companions' limits](#the-companions-limits)
- [Quirks](#quirks)

## Leader and followers

Every NPC has a leader field; a critter also keeps an ordered array of its direct followers, and
that array — not the pointer on the follower — decides who is in the party
(`object_list_followers`). A leader may itself be an NPC, so followers form chains; "the PC leader"
of an NPC is found by walking up (`critter_pc_leader_get`, `critter.c:826`).

`critter_follow(follower, leader, force)` (`critter.c:877`) appends to the array, clears the
"jilted" flag, copies the leader's concealment and Tempus Fugit, and with `force` sets
`ONF_FORCED_FOLLOWER` — a follower that is never asked whether it wants to stay (summons,
mind-controlled creatures, scripted escorts). `critter_disband` (`critter.c:935`) undoes it; without
`force` it is refused while the leader's Charisma is extraordinary (20 or more) or a maintained
mind-control spell holds the follower.

The number of ordinary followers is limited to Charisma / 4, plus one for an expert in Persuasion,
adjusted by effects and kept between 1 and 7. Forced followers do not count. The limit is checked
only when someone joins — losing Charisma later evicts nobody.

Changing leaders first disbands the follower from the old leader, even on a forced join. This removes the old leader's Tempus Fugit effect and frees the old master's familiar slot if the follower is a familiar. The new leader then shares its concealment and any active Tempus Fugit effect with the follower.

## Who may join

`ai_check_follow(npc, pc, ignore_limit)` (`ai.c:3134`) answers with a reason, tested in this order:

| # | Test | Result |
|---|---|---|
| 1 | The NPC is mind-controlled by this PC (or has a PC leader while under such a spell) | joins |
| 2 | The PC is a master of Persuasion | joins |
| 3 | The NPC already follows someone whose Charisma is at least the PC's | *already in a group* |
| 4 | The NPC is a forced follower | joins |
| 5 | Reaction to the PC is at or below the packet's threshold | *dislike* |
| 6 | The PC's alignment exceeds the NPC's by more than the packet allows | *too good* |
| 7 | The NPC's alignment exceeds the PC's by more than the packet allows | *too bad* |
| 8 | The NPC's level is at least the PC's level plus the packet's gap | *level too low* |
| 9 | The PC has no room (unless the limit is ignored) | *not allowed* / *limit reached* |

"The packet" is the NPC's AI packet, a row of `rules/ai_params.mes` (17 numbers; 41 rows shipped).
The columns that matter here:

| Column | Meaning | Typical values |
|---|---|---|
| 5 | Will not follow at reaction ≤ this | 15 or 20; 1000 for monsters (never join); −1000 for Virgil and the dog (always) |
| 6 | Will not follow a PC more than this much *better* | 1001 or 2001 (never) for most; 150–400 for evil companions |
| 7 | Will not follow a PC more than this much *worse* | 1000 for most; 355–510 for good companions |
| 8 | Level gap | 2 for 33 of 41 packets: the PC must be no more than one level below the NPC |
| 9 | Reaction change when the leader hits it | 0 almost everywhere |
| 10 | Attacks below this reaction | |
| 12 | A good follower will not attack someone at or above this alignment | |

## Waiting

Told to wait (`ai_npc_wait`, `ai.c:1456`), a follower leaves the leader's array but keeps the leader
pointer and the flag `ONF_AI_WAIT_HERE`. Its patience comes from its own "wait" field: 0, 15
minutes, 2 hours, 1 day, 7 days or 30 days — one step longer if the leader has any training in
Persuasion. No timer runs at all for a leader of extraordinary Charisma or under mind control. When
the timer fires, the follower is **jilted**: the wait flag and the leader are cleared, the flag
`ONF_JILTED` is set (dialogs test it), and its reaction changes by 2 × (the leader's Charisma − the
racial maximum). Nothing is said. Being asked to follow again runs the admission check.

## Leaving

Followers are re-examined all the time. On each AI tick an idle follower — standing in range of its
leader, no animation running — runs the admission check again, without the follower limit
(`ai.c:2415`, retail `0x4AC380`). If it would no longer join and the disband is not refused, it
leaves, is marked jilted, and says the "won't follow" line for the reason.

Before that point it gives a warning. Two events ask a follower to "look at its leader again"
(`ONF_CHECK_LEADER`, with a reason bit):

- the PC's alignment changes (`stat.c:739`) — every direct follower, with the direction;
- the follower's reaction to its leader is lowered (`reaction.c:288`).

On its next idle tick the follower runs `ai_check_leader` (`ai.c:3206`) and speaks a warning if the
leader is close to the limit: reaction within 20 of the threshold, or alignment within 100 of the
limit in the direction that just changed. The warning has no other effect.

Other ways out: the dialog `lv` effect and the script action `SAT_CRITTER_DISBAND`; death (the dead
follower is removed from the array but keeps its leader, and a resurrection lets it rejoin through
the normal check); and being hit by the leader — the follower's reaction is adjusted, the admission
check runs at once, and the follower then turns on the leader, which drops its reaction to the
packet's "attack" level.

## What a follower does by itself

The AI tick fires every 250 ms for an NPC next to the player, stretching to 5 s at 30 tiles and
beyond, and not at all during turn-based combat. Each tick, in order (`ai_process`, `ai.c:288`):

1. **Heal.** Itself, then the PC leader, then the leader's other followers: resurrect the dead; use
   the Heal skill with a healing item below 90 % health; a heavy heal spell below 40 %, a medium one
   below 55 %, cure poison, a light one below 90 %. Outside combat this is unconditional; in combat
   the packet's heal chance applies.
2. **Equip.** If its inventory changed (`ONF_CHECK_WIELD`), wield the best weapon and armour.
3. **Look for items** it has been flagged as needing — ammunition, a weapon, armour.
4. **Danger.** Fight, flee or surrender if there is cause.
5. **Otherwise follow.** Start moving when farther than 4 tiles from the leader — 7 when told to
   spread out — and stop within 2 (5). A follow that has just started runs; only a follower that is
   significantly encumbered walks.
6. **Loyalty**, as described under [Leaving](#leaving), when it is standing idle.
7. Put the weapon away, and one tick in a hundred pick up any item lying within
   `clamp(Perception − 5, 1, 10)` tiles.

The pickup order names the item. On arrival the NPC checks that the item is still loose or in a junk pile before spending one action point. Two NPCs may approach the same item, but the second cannot take it from the first. When a pile collapses and exposes its last item, an order for that item remains valid.

A follower more than 30 tiles from both the player and its PC leader is simply placed on the
leader's tile. On a map change every non-waiting follower, however far away and however deep in a
chain, arrives on the PC's tile; an unconscious direct follower is told to wait instead. When the
party sleeps, every follower recovers as the PC does (per hour: the heal rate in hit points and
three times that in fatigue, doubled in a bed).

## In a fight

An attack by or on the leader is relayed to its direct followers, who take the same target — unless
the follower objects (`ai_check_upset_attacking`, `ai.c:3262`): the target is in the same party, the
follower is good and the target is at or above the packet's alignment (column 12), or they share an
origin or a faction. An objecting follower says so and its reaction drops by 5.

Followers flee by the same rule as anyone (`ai_should_flee`, `ai.c:1853`) but never while their
leader's Charisma is extraordinary — and the stock companion packets have a flee threshold of 0, so
in practice they do not flee. A follower with a leader holds back its spells against a target that
is not clearly stronger while it and its leader are above half health. When a fight ends, an NPC
drops the spells it was maintaining unless its leader is still in combat mode. Every kill credited
to the PC, a follower's included, shifts the PC's alignment.

When a target becomes invalid, the NPC releases its target lock and looks for a nearby enemy, then checks the last attacker and its list of remembered opponents. Leaving combat mode clears the lock. Leaving a fighting stance also clears the order to back away.

Kill credit follows the chain of leaders up to the player. The game sends the `LEADER_KILLING` script event to the player's direct followers, with the victim as the triggerer and the player as the extra object.

## Orders and the follower panel

Followers appear as a column of portraits on the left of the screen, each with a health and a
fatigue bar. A **left click** on a portrait is a click on the follower itself — the target of a
spell or an item, or a conversation. A **right click** opens a menu:

| Command | Effect |
|---|---|
| Walk | pick a tile; the follower runs there |
| Attack | pick a target; the follower attacks it, or objects |
| Stay Close / Spread Out | follow at 4 or at 7 tiles |
| Back Off | drop the target, leave combat mode, do not attack until told otherwise |
| Wait | see [Waiting](#waiting); the portrait disappears |
| Inventory | the trade screen with free exchange — only for followers that can speak and are not animals, machines or summons |
| Character Sheet | the follower's sheet, read-only |

Orders are delivered as **broadcasts**: the engine composes the text "<name> <command>", matches it
against `mes/broadcast.mes`, and every follower within 10 tiles whose name fits obeys. F1–F6 send
the same orders to all followers at once — F1 Walk to the tile under the cursor, F2 Attack what is
under it, F3 Stay Close, F4 Spread Out, F5 Back Off. (F6 "Follow" has no effect, see Quirks.) The
player character says the order aloud in green; followers answer in white. Back Off lasts until
the player draws a weapon or orders an attack. Dialogs give orders with effect codes: `jo` join, `lv` leave, `wa`
wait, `uw` stop waiting, `sc` stay close, `so` spread out.

## What followers say

Lines come from `mes/gd_npc_m2m.mes`, `_m2f`, `_f2m`, `_f2f` (NPC gender, then PC gender); a random
entry of the range is used. A companion with its own override dialog speaks its own line instead,
found at entry `range / 100 + 11999`.

| Occasion | Ranges |
|---|---|
| Won't follow — refusing to join, and leaving | too good 1600, too bad 1700, dislike 1800, already in a group 2600, limit reached 2700, not allowed 2800, level too low 2900 |
| Warning | too good 5200, too bad 5300, dislike 5400 |
| Order accepted / refused | 2100 / 2200 |
| Hit by the leader | 2300 |
| Upset at the leader's target | 4800 party, 4900 good, 5000 origin, 5100 faction |
| Near death | 5500 |

## The companions' limits

Base values from the shipped data. "Tolerates" is the range of PC alignment in which the companion
does not refuse or leave over alignment.

| Companion | Alignment | Leaves at reaction ≤ | Tolerates PC alignment | Level gap |
|---|---|---|---|---|
| Virgil, the dog, Gorgoth | 1 / −1 / −1 | never | any | 30 |
| Franklin Payne | 200 | never | any | 5 |
| Sogg Mead Mug | 100 | 15 | any | 2 |
| Vollinger | −250 | 15 | any | 2 |
| Sebastian | 25 | 15 | any | 2 |
| Thorvald, Weldo, Jormund, Waromon | 0 to 250 | 20 | any | 2 |
| Chukka | 250 | 20 | any | 8 |
| Jayna Stiles | 250 | 15 | −160 and above | 2 |
| Gar | 250 | 15 | −105 and above | 2 |
| Dante | 350 | 15 | −60 and above | 2 |
| Magnus, Loghaire | 350 | 15 | −5 and above | 2 |
| Raven | 600 | 15 | 90 and above | 2 |
| Perriman Smythe | 300 | 15 | 100 and above | 2 |
| Torian Kel | −200 | 15 | 200 and below | 2 |
| Z'an Al'urin | −300 | 15 | 100 and below | 2 |
| Geoffrey | −250 | 15 | 0 and below | 2 |
| Kraka-tur | −500 | 15 | −100 and below | 2 |
| Tollo | −350 | 25 | −200 and below | 5 |
| Bane of Kree | −750 | 15 | −350 and below | 2 |

## Quirks

- **arcanum-ce is not always retail.** A leaving follower speaks the warning line in arcanum-ce
  (`ai.c:2431`); retail speaks the won't-follow line (`0x4AC49B`). `ai_is_stronger` and the party
  level sum also differ (`ai.c:2242`, `:3418` against `0x4ABEB0`, `0x4AE0A0`), as do two lines of
  the order code (`broadcast.c:346`, `intgame.c:3075`).
- The packet column "reaction lost when hit" is *added*: the two companions with a non-zero value
  like the PC more after being hit.
- The Attack order uses whatever is under the cursor when the order is executed, not the target
  picked.
- F6 "Follow" does nothing but make the PC say the word: its text lacks the `#` that addresses the
  followers, and the fallback goal is refused for a player character.
- Waiting cannot be cancelled from the panel, only in conversation.
- Orders match names by prefix.
- Mechanical patients are never healed (the code tests the wrong flag field).
- A follower will throw a grenade at its own PC: the safety check counts NPCs only.
- The "look again" request flags survive a follower's departure.
