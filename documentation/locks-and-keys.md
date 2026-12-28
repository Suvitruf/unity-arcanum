# Locks, keys and lockpicks

Doors and containers share one lock model: a set of flags, an optional key id, a difficulty for
picking, and two timers. (`src/game/object.c`, `ai.c`, `skill.c` in the decompilation.)

## The lock

| Flag | Meaning |
|---|---|
| LOCKED | the lock is shut |
| NEVER_LOCKED | the lock never holds, whatever LOCKED says |
| ALWAYS_LOCKED | (doors) no free passage for townsfolk or for leaving a building |
| LOCKED_DAY | holds only from 7:00 to 21:59 |
| LOCKED_NIGHT | holds only from 22:00 to 6:59 |
| JAMMED | cannot be opened at all, key or no key |
| MAGICALLY_HELD | held shut by a spell |
| BUSTED | broken open: nothing stops anybody |
| STICKY | (containers) stays open when the loot window closes |

A lock *holds* when LOCKED is set, it is neither busted nor never-locked, and the hour suits its day
or night flag.

## Opening

**A container.** The player walks up (2 action points) and the game asks, in order: junk piles and
busted containers open; the container's *unlock* script may refuse; a jammed one refuses; a
magically held one refuses; a lock that holds refuses unless someone in the party carries its key.
A refusal is one line in the message window — "Locked.", "You cannot open that.", "This seems to be
stuck." — and the rattle of the lock. Then the container's *use* script may still refuse (the rattle,
no line). Otherwise it opens: its art switches to the open picture and the loot window comes up;
closing the window shuts it again unless it is sticky.

**A door** asks the same questions, with two extra ways through when it is not ALWAYS_LOCKED: an NPC
that follows no player passes, and so does anyone going from inside a building to the outside. A
refused door costs nothing and says nothing; closing a door is never refused except when it is
magically held.

**An opened door shuts itself.** A second and a half after it has swung open it looks whether anybody alive stands in the doorway, and looks again at the same interval while somebody does or a turn-based fight goes on. Once the doorway was clear, the door swings shut another second and a half later. The STICKY flag prevents it, but no door of the game has it. A door that a script opens, or that was placed open, stays open. The way through is free from the first picture of the swing.

A single click can run the unlock script several times. The first refusal triggers a second call whose result is ignored. The normal opening sequence checks three times before spending two action points. If the use script permits it, one last check decides whether to open the door or rattle the lock.

Whoever walks through a shut door opens it in the same way: the checks, the two action points, the use script, the last check. This holds for the player, for followers and for everybody else. When any of it refuses, the walk ends there. So a trap on a door that is not locked goes off when somebody walks through, and a door whose script lets nobody pass stops everybody, however they come.

## Keys

A key fits a lock with the same id; id 1 on either side fits everything; id 0 fits nothing. The key
may be carried by the party's leader or by any follower, loose or on a key ring. **A key does not
unlock anything**: it lets its holder's party through and leaves the lock as it was — which is why a
door opened with a key is "locked" again the moment it closes.

The Iron Clan chest uses key ID 62. The key already carries that ID in prototype 12081. Other keys, including prototypes 12080 and 12082, can receive their IDs from individual placements.

**A key's name** is not its prototype's: every key is called by its number's line of
`mes/gamekey.mes` — "Key to the Shrouded Hills Bridge Gate" (`object_examine`, `game/object.c:3944`).

**The key ring.** A key ring is an item that holds key numbers, not keys (`OBJ_F_KEY_RING_LIST_IDX`).
A creature that carries one never carries a loose key (`item_insert`, `game/item.c:3703`, `:3771`):

- a key that comes into its pack is put onto the ring — its number is added and the key itself is
  destroyed. Such a key is never refused for weight or room;
- a ring that comes into a pack with no ring takes every key carried there;
- a second ring gives its keys to the one already held and stays as an empty ring.

The ring is drawn with keys on it or without (item art 0 or 1). The ring that counts is the first in
the pack that holds a key, or else the last ring carried (`item_find_key_ring`, `game/item.c:1601`).
The logbook's keys page — "Keyring Contents" — lists the keys on that ring by name
(`ui/logbook_ui.c:1442`); loose keys, carried without a ring, are not on it.

## Picking

A lockpick is used *on* a door or a container: dropped on the inventory's use box it is aimed, and
the next click picks the target (4 action points, then the walk up). Skill: Pick Locks,
effectiveness 6 × level, capped at 95. The difficulty is the lock's own (halved for a Master), less
the lockpick's bonus (Crude 0, Lockpicks 5, Auto Skeleton Key 10), plus penalties for darkness
(Experts are exempt), blindness and crippled arms.

| The lock … | Success | Failure | Critical failure |
|---|---|---|---|
| holds | unlocked | nothing | jammed |
| does not hold | **locked** | nothing | nothing |

Guards of the door or chest notice a pick at the quietest loudness: a success counts as the offence
itself, a failure earns a warning and −20 reaction. The lockpick never breaks.

With the *Follower Skills* option the best lock-picker of the party does it instead of the player,
with its own lockpick, unless the left Ctrl is held.

## The two timers

- A lock opened by picking — or by a script — **locks itself again after one game hour**.
- A jammed lock **works again after a day**.

Both are the same kind of event and each does all of this when it fires: lock, un-jam, shut the door
if it stands open, close the container's art. So the hour's event also clears a jam, and the day's
event also re-locks. Opening with a key starts no timer (nothing was unlocked); the Unlocking Cantrip
clears the lock for good.

Each actual unlock or new jam schedules a separate event. If someone picks a lock twice ten minutes apart, locking it again between attempts, it will lock at both deadlines. Anyone who opens it just after the first deadline has less than ten minutes before the second.
