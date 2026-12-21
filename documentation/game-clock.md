# The game clock and timed events

Arcanum keeps **three clocks**. Real time never stops; game time runs eight times as fast and stops in
turn-based combat and under the main menu; animation time runs at the same eightfold pace and stops
only under the main menu. Everything the engine does "after a while" is an event queued on one of the
three, so which clock an event is on decides whether a pause, a turn-based fight or a night's sleep
affects it.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. Rows marked *ce only* were read in `arcanum-ce` and not compared
with the executable.

## The three clocks

`timeevent_ping` (`timeevent.c:801`, `0x45B370`) runs once per pass of the main loop:

| Clock | Advances by | Stops when |
| --- | --- | --- |
| Real time | the real milliseconds since the last pass | never |
| Game time | **8 ×** the real milliseconds (`timeevent.c:837`) | the pause counter is up; turn-based combat is on (`timeevent.c:836`) |
| Animation time | **8 ×** the real milliseconds (`timeevent.c:839`) | the pause counter is up |

- A game hour is **7.5 real minutes**; a game day is **3 real hours**.
- A pass shorter than 5 ms is skipped and added to the next one. A pass longer than 250 ms counts as
  250 ms (`timeevent.c:810-817`): whatever blocks the main loop — a map load, a movie, a slide show, a
  confirmation box, a quick save — moves the game clock by two game seconds at most.
- A new game starts at the hour in entry 5 of the module's `rules/gameinit.mes` — 15:00 in Arcanum, in
  the year 1885 of entry 4 (`gameinit.c:104-117`).
- Day is 06:00–18:00 (`game_time_is_day`, `timeevent.c:468`).

### What stops the clock

Only two things:

1. **The main menu.** `mainmenu_ui_start` raises a pause counter (`sub_45B320`, `mainmenu_ui.c:1561`,
   `0x5411A9`) and closing the menu lowers it (`mainmenu_ui.c:1713`). While it is up neither game time
   nor animation time moves (`sub_45B300`, `timeevent.c:764`): the hour, every timed event and every
   animation stand still. The menu opened with **Esc** pauses; the options screen opened directly with
   **O** does not (`cmp esi, 4 / je` at `0x54119B`), and nothing pauses in a multiplayer game.
2. **Turn-based combat** stops game time only. Animations go on, and each completed round adds one
   game second (`combat_turn_based_end_turn`, `combat.c:3322-3330`).

Nothing else does. A conversation, the inventory, barter, the character sheet, the logbook, the
world map and the sleep screen all run inside the ordinary main loop, and the clock runs on under
them.

## Events on game time

Delays are in **game milliseconds**. Where the code multiplies a value by 8 first, the value in the
data is in real seconds — the multiplication cancels the clock's pace.

| Event | Delay | What happens |
| --- | --- | --- |
| AI tick of a creature | `250 + 4750 · clamp(distance to the player, 0, 30) / 30` (`ai.c:3001`): 31 to 625 real ms | heartbeat script, looking for a target, day and night places — see [Scripting](scripting.md) |
| Script call "in N seconds" | `1000 · N · 8` (`script.c:2008`): N real seconds | runs the script at the given line |
| Script call "at a time of day" | until that second of the day, counted **from the module's start hour**, not from midnight (`script.c:1990-1996`) | the same |
| Spell duration | the spell's `Duration` × 1000 × 8: real seconds; doubled for a master of the spell's college (`magictech.c:3779-3829`, `sub_455250`) | the spell's maintained effects run, then it ends |
| Spell upkeep | the `Maintain` period × 1000 × 8: real seconds (`magictech.c:3929-3938`) | the caster pays the upkeep cost |
| Magic item recharge | 60 000 × 8 = 480 000: one real minute (`magictech.c:6583-6606`) | the item's mana store refills |
| Poison damage | 15 000 (`stat.c:1092-1135`) | 1 point of damage; 2 at poison level 200 and over, 3 at 550 and over |
| Poison recovery | 120 000 | poison level falls by the creature's poison recovery |
| Fatigue recovery | 80 000 per actor, or ten real seconds at normal speed | Each elapsed interval restores the current healing rate, including modifiers. |
| Fatigue from a heavy load | 600 000 / 60 000 / 5 000 by encumbrance level (`critter.c:52-60`) | fatigue damage rises — see [Weight and encumbrance](weight-and-encumbrance.md) |
| Natural healing | 3 600 000: one game hour (`critter.c:1500-1525`) | **only an NPC with no player for a leader** heals: heal rate in hit points, three times that in fatigue (`critter.c:1480-1483`, `0x45EA00`) |
| A follower told to wait | 15 minutes, 2 hours, a day, a week or a month by the NPC's patience (`ai.c:152-159`) | it gives up waiting and leaves |
| A picked lock | one game hour; a jammed lock one day | it locks itself again — see [Locks](locks-and-keys.md) |
| Shop and container restock | 12 game hours and up to 33 seconds after the stock was last looked into (`item.c:2166-2189`) | the stock is rolled anew, if nobody watches — see [Generated inventories](generated-inventories.md) |
| A dead body | one game day; its pool of blood two days (`critter.c:1562-1587`, `0x45EBE0`) | the body is removed and what it held is left on its tile — see [Dead bodies](death-and-decay.md) |
| A dropped item that can decay | two game days (`item.c:4520-4541`, *ce only*) | it is removed |
| A dead NPC's memory of its killer | 600 000: ten game minutes, again while the killer is within 30 tiles (`critter.c:1646-1662`) | the memory is cleared |
| Newspapers | first at the first midnight, then every game day (`newspaper.c:224-240`, *ce only*) | the papers on sale change |
| Laid dynamite, time bomb | 88 000: eleven real seconds (`trap.c:438-460`) | it goes off — see [Dynamite and the time bomb](laid-explosives.md) |
| Screen fade-in after a script's fade-out | the script's delay × 1000 — game seconds, **not** multiplied by 8 (`script.c:2481-2495`) | the screen fades back in |
| Scenery that grows back | field 0: one game day; positive n: n real seconds; negative n: n game minutes (`object.c:2587-2601`, *ce only*) | it reappears |
| Random encounter check | a random 300 to 700 game minutes (`wmap_rnd.c:1444-1452`, *ce only*) | an encounter may be rolled |
| Hourly light, the clock dial | 3 600 000 (`anim_ui.c:242-261`, `intgame.c:5393-5408`) | the light scheme takes the new hour; the dial is redrawn |

The hourly light event counts an hour from its last firing, not from the hour's start.

An event queued while the clock is being advanced fires in the next pass at the earliest
(`timeevent.c:1078-1082`). An event that re-arms itself therefore fires once per pass at most, also
after the clock has jumped by hours; the ones that matter (fatigue, healing, recharge) carry the time
they were queued at and scale their effect by the time that really passed.

Fatigue damage starts a recovery event for that character. Spending more fatigue leaves the deadline unchanged. Even healing to full keeps the pending event. If the character spends fatigue again before the event fires, the original deadline still applies. When the event runs, it counts the elapsed 80-second intervals and applies the current healing rate once per interval. Any remaining damage starts a new interval. The event stops when the character is dead or fully rested.

## Events on animation time

| Event | Delay | Notes |
| --- | --- | --- |
| Next frame of an animation | `1000 / fps` of the art, then × 8 (`anim.c:3833-3850`, `shl edx, 3` at `0x423C9A`) | so a frame lasts `floor(1000 / fps)` **real** milliseconds |
| Next frame of an animated light | `1000 / fps`, **not** multiplied by 8 (`light.c:380-399`, `0x4D8590`) | eight times the art's rate, limited to one frame per pass — the flicker of a light depends on the frame rate |

A walking, running or attacking creature does not use the art's rate: its frame time comes from its
Speed (`sub_437990`, `anim.c:15343-15498`; `1000 / rate` clamped to 30–800 ms, `anim.c:10540-10558`).
Because a creature moves by the frame offsets of its art, that rate is its ground speed.

## Events on real time

| Event | Delay | What happens |
| --- | --- | --- |
| Idle fidget | every 4 real seconds (`anim.c:11304-11311`) | one standing creature on screen plays its fidget animation |
| Turn-based sub-turn | 2 ms (`combat.c:3071-3074`) | the turn passes on when the creature has finished |
| Sleeping and waiting | 200 ms a step (`sleep_ui.c:636-655`) | each step is one hour — see below |
| Travel on the world map | 62 ms a step (`wmap_ui.c:3961-3963`) | the party marker moves — see below |
| Interface delays | 50 ms to 5 s (`anim_ui.c:99-116`) | hiding the compact interface, the death and end-game screens, the end of a random encounter |

(See [Idle fidgets](idle-fidgets.md).) The fidget event re-arms itself only when it runs to its end. If it fires during turn-based combat or
while the main menu holds the game, it returns without re-arming (`anim.c:11184-11195`, `0x4300D0`),
and in a single-player game nothing arms it again (`main.c:365` is the only place): from then on
nobody fidgets until the game is started anew.

## Events and objects that are not in memory

An event that names an object fires **at its hour wherever the object is on the current map**. There
is no rule per kind of event and nothing is caught up when a sector is loaded; what differs is the
kind of object (`timeevent_ping` `0x45B370`, `timeevent_recover_handles` `0x45B620`, `sub_443F80`):

| Object | While its sector is out of the cache | Its event |
| --- | --- | --- |
| Creature, item, container, projectile, and anything created at run time (a pool of blood, a junk pile) | stays in the object pool for as long as the map is open; only its lights and shadow are stripped (`sector_object_list_reset`, `0x4F1170`) | runs at its hour, the sector still out |
| Wall, portal, scenery, trap out of a sector's own list | deleted with the sector | the sector is loaded for it (`object_list_location`), then it runs at its hour |

So a body in a far corner of the map is taken away at the end of its day, the things it held get
their two days from that hour, and nobody needs to come by. An event whose object cannot be found —
destroyed meanwhile — is dropped; no event is ever put off for want of its object.

The object is recorded when the event is queued: its id, and for an object of a sector's own list
its place and map (`sub_443EB0`, `object.c:5050`). Nothing is converted when a sector is evicted or
the game saved.

Whatever a handler queues in its turn is counted from the clock at the moment it runs
(`timeevent_add_delay`). Events with the same hour fire newest first (the sorted insert stops at the
first node that is not later, `0x45B959`).

**Leaving a map** (`teleport_process`, `0x4D3460`):

1. Events all of whose objects travel with the party — the player, followers who are not waiting,
   what they carry — are moved to the destination (`timeevent_break_nodes_to_map`, `0x45C7B0`).
2. Animation, spell, AI and combat events are cleared, and every other event that has an object is
   written to the old map's `TimeEvent.dat` in the save (`timeevent_save_nodes_to_map`, `0x45C2F0`).
   An event with an empty object slot counts as not travelling and stays behind too
   (`sub_45C500`).
3. Events without an object go on running.
4. On arrival the new map's file is read back and deleted (`sub_45C580`).

A map's events therefore **cannot fire while the party is elsewhere**. They keep their hours, so on
the return everything overdue fires in the first ping, across the whole map, in the order of the
hours — and what those handlers queue is counted from the arrival. A follower told to wait on
another map stays in the party for as long as the player is away, and leaves in the first moment
after the return if his time ran out.

Sleeping, waiting and travelling on the world map do not leave the map: the clock jumps (below) and
events fire in between.

## Jumps of the clock

Six things move game time and animation time forward by a fixed amount at once
(`timeevent_inc_datetime`, `timeevent.c:1533`):

| What | Amount |
| --- | --- |
| The end of a turn-based round | 1 game second (`combat.c:3322-3330`) |
| A script's fade | the script's operand, in game seconds (`script.c:2459-2463`) |
| A teleport that takes time | the teleport's time, in game seconds (`teleport.c:184-189`) |
| An hour slept or waited | 1 game hour every 200 real ms (`sleep_ui.c:589-655`) |
| Travel on the world map | 1 game hour for every 64 tiles — one sector — covered (`wmap_ui.c:3941-3944`) |
| The cheat key H | 1 game hour (`main.c:517`) |

Sleeping is the only time-driven healing the player's party has: each slept hour heals the player and
every follower, twice as much in a bed (`sleep_ui.c:604-618`). See [Rest, sleep and beds](rest-and-beds.md).

## What reads the hour

| Reader | Rule |
| --- | --- |
| Day or night for scripts, backgrounds, [monster generators](monster-generators.md) | day is 06:00–18:00 (`timeevent.c:468`) |
| Locks that hold by day or by night | "by day" is the hours 7 to 21, so 07:00–21:59 (`object.c:4044`) |
| Lamps and lit scenery | switched by day and night, day being 06:00–18:00 (`light.c:1902`) |
| Ambient sound | each scheme names its own hours (`gsound.c:1190`) |
| Random encounters | night is before 06:00 and from 18:00 (`wmap_rnd.c:1022`) |
| NPCs with a day and a night place | for them day is 06:00–21:00 (`ai_is_day`); in the hours 6 and 21 — the hours the place changes — an NPC sets out only one AI tick in a thousand (`ai.c:2713`) |
