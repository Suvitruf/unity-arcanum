# World, maps & quests

How *Arcanum: Of Steamworks and Magick Obscura* lays out its game world, moves the player between
maps, draws the overland world map, and tracks quests in the journal. Reconstructed from the
[`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce) decompilation of the retail engine and
cross-checked against the shipped game data. Source references point at files/lines so claims can be
verified.

In short: the world is a set of maps, each map is a grid of 64×64-tile **sectors**, and you move
between maps by stepping on invisible **jump points** or using scripted **teleporter** objects. The
**world map** is a separate overland screen for long-distance travel between known **areas**; town
maps overlay a fog-of-war minimap that unfogs as you explore. **Quests** advance through a fixed
seven-value state ladder; the journal shows every quest you've heard of, sorted by when its state
last changed.

## Contents

- [World & map structure](#world--map-structure)
- [The map index (`MapList.mes`)](#the-map-index-maplistmes)
- [Map transitions](#map-transitions)
  - [Jump points (`map.jmp`)](#jump-points-mapjmp)
  - [Scripted teleporters & doors](#scripted-teleporters--doors)
- [The world map](#the-world-map)
  - [Known areas](#known-areas--how-locations-appear-on-the-map)
  - [Random encounters (`wmap_rnd`)](#random-encounters-wmap_rnd)
- [Town maps & fog-of-war](#town-maps--fog-of-war)
- [Quests & the journal](#quests--the-journal)
- [Newspapers](#newspapers)

## World & map structure

A **map** is a single playable space — a town, a dungeon level, a wilderness encounter, or the
overland continent. On disk a map is a folder under `maps/<name>/` holding the sector files, the
map's jump points, and its properties.

Every map is a rectangular grid of **sectors**. A sector is a fixed **64×64 tile** block stored in
its own `.sec` file. The map's `map.prp` records the map's full size in tiles, which is always a
whole number of sectors:

```
/* 0x00 */ int32  base_terrain_type   // default terrain fill
/* 0x08 */ int64  width               // map width  in TILES  = sectorsWide × 64
/* 0x10 */ int64  height              // map height in TILES   = sectorsHigh × 64
```

Source: `MapProperties` in `arcanum-ce src/game/map.c:82`, read in `map_open` (`map.c:621`).

A **location** is a single tile, packed into a 64-bit integer as global X/Y tile coordinates
(`location.h:38`):

```
x = loc & 0xFFFFFFFF
y = (loc >> 32) & 0xFFFFFFFF
```

A tile's sector is found by dividing both coordinates by 64 (a right-shift of 6):

```
sector_x = x >> 6
sector_y = y >> 6
```

Source: `sector_id_from_loc` (`sector.c:592`, `LOCATION_GET_X(loc) >> 6`). The low 6 bits of each
coordinate (`& 0x3F`) are the tile's position *within* its 64×64 sector. The engine streams sectors
in and out as the player moves. Recently visited sectors can remain in memory.

A map's default entry tile is read from an optional `startloc.txt` (two text lines, x then y) when
the map is opened (`map_open`, `map.c:631`); it is not part of `map.prp`.

### How sectors stay resident

The engine keeps 16 sector slots. A request for a resident sector increments its lock count
and updates the time of its last use. Releasing the lock lets the engine reuse the slot later.
On a miss with all slots occupied, it saves and clears the oldest unlocked sector before
loading the requested one. Returning to a nearby sector can therefore reuse its contents.
The map-opening path can warm a 3×3 square by locking and releasing the sectors around
the destination (`sector.c`, `sector_lock` and `map.c:835–872`).

The map owns mobile objects separately. Loading a sector reads its static records and
changes, then finds mobile objects at those locations. When a sector leaves the cache,
the engine can drop a mobile object's drawing state while retaining its identity. With
town-map information and art caching enabled, it also collects and sorts art IDs to warm
each distinct resource once (`map.c:1413–1497` and `sector.c:1717–1724,2208–2232`).

Scrolling has a smaller unit of work. The engine can shift the existing image and redraw
the exposed strips. The tile renderer clips against those regions (`scroll.c:442–497`,
`tile.c:675–713`). Entering a sector has separate gameplay effects, including changes to
lighting and music and a sector script event (`sector_object_list.c:680–730`).

## The map index (`MapList.mes`)

Maps refer to each other by a small integer **map id**, not by folder name. The translation from id
to folder lives in `rules/MapList.mes` (`map_list_info_load`, `map.c:2003`). In the shipped data this
holds 81 maps.

The engine reads `.mes` keys starting at **5000**, incrementing by one and stopping at the first gap.
The **1-based position** in that consecutive run is the map id — so map id 1 is key 5000, map id 2 is
key 5001, and so on (`map_id = key − 4999`). Each value is comma-separated:

```
Name, x, y [, Type: <T>] [, WorldMap: <N>] [, Area: <N>]
```

For example:

```
{5000}{Arcanum1-024-fixed, 92958,82592, Type: START_MAP, WorldMap: 0}
```

- `Name` is the map folder under `maps/` (matched case-insensitively; folder names contain spaces and
  irregular casing, e.g. "Bates Mansion Lev 1").
- `x, y` is the map's location on the overland.
- `Type: START_MAP` marks the overland continent map (map id 1, `Arcanum1-024-fixed`).
- `WorldMap: <N>` keys the map to a world-map definition.
- `Area: <N>` links the map to an overland **area** (a town or landmark). Many sub-maps share one
  area — e.g. Tarant's town map, its sewers, and Bates Mansion all carry the same `Area:` id.

The folder is resolved from an id by `map_get_name` (`map.c:880`).

## Map transitions

There are two ways the player crosses from one map to another: passive **jump points** baked into the
map, and active **teleporter** objects triggered by use or script.

### Jump points (`map.jmp`)

Each map folder carries a `map.jmp` file listing **jump points**. A jump point is a single trigger
tile plus a destination (a map id and a tile). When the player's object lands on a jump-point tile,
the engine teleports them to the destination map and tile.

Source: `map_process_jumppoint` (`map.c:1002`) looks up the player's tile via `jumppoint_get`, fills
a teleport request with `{ loc = dst_loc, map = dst_map }`, and calls `teleport_do`. The destination
folder is resolved through `MapList` and loaded from `maps/<name>/`.

The file format (`jumppoint.c`, struct in `jumppoint.h`, 32 bytes per entry):

```
int32   count
count × JumpPoint:                 // 0x20 = 32 bytes each
  /* 0x00 */ uint32  flags         // always 0 in shipped data
  /* 0x08 */ int64   loc           // trigger tile (packed location)
  /* 0x10 */ int32   dst_map       // 1-based MapList id; -1 ⇒ same map
  /* 0x18 */ int64   dst_loc       // destination tile (packed location)
```

Jump points are **invisible** — the engine only draws them in the editor; in-game they are silent
tile triggers. A real-world transition is usually a small cluster of adjacent trigger tiles all
pointing at the same destination, so the doorway is a 2–3 tile band rather than a single pixel.
For instance, Bates Mansion Lev 1 has six jump-point tiles (across columns 109–110, rows 92–94) all
warping to map 1 at tile (61976, 65664) — i.e. stepping out of the mansion drops you onto the
overland.

Most maps' `map.jmp` files are empty (`count == 0`); that is normal, not an error. The overland
START map itself has no jump points — you leave it by clicking the world map or entering an area's
edge.

### Scripted teleporters & doors

Some transitions are not baked into the map grid but driven by **scripts** attached to objects —
typically doors, stairs, ladders, and trapdoors. When the player uses such an object, its `SAP_USE`
script fires and runs a teleport action that moves the player (and the script carries the destination
map and tile). The engine flags these triggers with `SF_TELEPORT_TRIGGER` (`script.h:93`) and the
teleport action is `SAT_TELEPORT` (`script.h:196`). Critters also carry built-in teleport-destination
fields (`OBJ_F_CRITTER_TELEPORT_DEST` / `OBJ_F_CRITTER_TELEPORT_MAP`, `obj.h:253`) used by scripted
follow-the-player transitions.

The underlying move is the same `teleport_do` path used by jump points, so scripted doors and
passive tiles end up at the same place: tear down the current map, load the destination, and warp the
player to the target tile.

## The world map

The **world map** is a scrolling picture of the continent, drawn 1:1, with a marker for each known
location. The player plots a route of waypoints on it and the party travels along it. It is a separate
screen from the in-map view (`wmap_ui.c`, `area.c`); its window, views and scrolling are described under
[The map window](#the-map-window).

**Data files:**

| File | Purpose |
|---|---|
| `WorldMap/WorldMap.mes` | layout: `numHor, numVer, chunkBase, ZoomedName, MapKeyedTo`. Shipped overland: `8, 8, SmallMapChunks, MapKeyedTo: 1`. |
| `WorldMap/SmallMapChunks001…064.bmp` | overland image tiles, 8-bpp palettized BMP, 250×250 px each. |
| `WorldMap/Map_Zoomed.bmp` | a single 365×365 continent-overview image. |
| `mes/gamearea.mes` | the overland **areas** (locations). |
| `rules/MapList.mes` | maps; map 1 is the `START_MAP` overland. |

**The overland image** is assembled from `numHor × numVer` (8×8) chunks of 250 px each into a single
2000×2000 image. Chunks are 1-based and row-major, with chunk 001 at the top-left
(`index = row × numHor + col + 1`).

**Coordinate conversion** between overland tiles and image pixels (`wmap_ui.c:1643,1756`, with map
pixel width 2000):

```
px_x = 2000 − tileX / 64      (x is flipped)
px_y =        tileY / 64      (y is not)
```

Both divisions are whole (a shift by 6): one map pixel is one sector. The way back
(`sub_561800`) gives the centre of the sector: `tileX = (2000 − px_x) × 64 + 32`,
`tileY = px_y × 64 + 32`.

**Areas** are the clickable locations. `mes/gamearea.mes` (`area_mod_load`, `area.c`) holds 82
entries:

```
{id}{tileX, tileY, labelXoff, labelYoff /Name/Description[/Radius:n]}
```

The leading four fields are comma-separated; the name/description are slash-separated. The optional
trailing `Radius:n` is the area's detection radius **in sectors** (default 5; converted to tiles as
`radius × 64` in `area.c:242`). A radius of `−1` means the area is never auto-discovered by travel.
Area 0 is the "unknown" placeholder used for open wilderness (`AREA_UNKNOWN`). Areas are points on the
overland, not separate maps; one area maps to many sub-maps via each map's `Area:` field.

**Travel.** The engine moves the player as overland travel rather than an instant jump: the party's
cross walks a route of waypoints across the continent, **one sector every 62 ms** of real time (the
first step after 50 ms; `wmap_ui_bkg_process_callback`, retail 0x564C20), whatever the terrain or the
party's load. One world-map pixel is one sector of 64×64 tiles. Each step:

1. the cross moves to the next sector of the leg's path — on the leg's last step, onto the waypoint
   itself;
2. the area whose radius holds the centre of that sector becomes **known** (`sub_564A70`);
3. **one game hour passes** — except on the step that ends a leg, so a leg of N steps costs N − 1
   hours (`sub_564EE0`, retail 0x564D84). The jump of the clock is the same one an hour of sleep
   makes: whatever was due meanwhile happens, the random-encounter check included.

When the journey sets out, and again at every waypoint it passes, every spell the player keeps up is
let go (`magictech_demaintain_spells`). While it lasts the player's object is switched off, the lens
of the map window goes black and `sound\music\arcanum.mp3` plays.

**The path of a leg** (`wmap_path_make`, `path.c:782`). A waypoint is accepted only if a path over
sectors leads to it. The walk is greedy — every step goes straight towards the destination, diagonally
unless one of the two distances is under half the other. A sector is **closed** when it is on the
map's blocked list, or when it has no sector file of its own and its terrain is blocking. Meeting a
closed sector, the engine follows the same straight line to the first open sector and looks for a way
round to it inside a 16×16 block of sectors (it gives up when the two are 8 or more sectors apart on
either axis). No way round: "Your path is blocked. You must locate either a bridge, pass or means of
transportation…" (line 601 of `mes/WorldMap.mes`), and no waypoint. In practice a route along a
coast or a mountain range needs a waypoint or two inland first.

- **Blocked sectors — `map.sbf`** in the map's folder: an `int32` count and that many `int64` sector
  ids (`x | y << 26`). The overland ships 73 of them, in twelve clusters at the passes and bridges —
  19 round Shrouded Hills, the rest at Hardin's Pass, Gorgoth Pass, the Gateway to the Wastes, the
  Land Bridge and others. Scripts open and close them with `SAT_TOGGLE_SECTOR_BLOCKED` (34 uses in
  the shipped scripts) and test them with `SCT_SECTOR_IS_BLOCKED`; the changed list is kept in the
  save. A blocked sector closes the world map's path and refuses the map window from inside it
  ("The World Map is not available.", line 605) — it never stops anyone walking.
- **Blocking terrain — `terrain/terrain.mes`**: entries 0…31 name the terrain types, and a trailing
  `/b` marks water and the five kinds of mountains as blocking. A sector's terrain id (from the map's
  `terrain.tdf`) blocks when its base type or its second type is flagged — so the coast and the foot
  of a range block as well. 2.43 million of the overland's 4 million sectors are blocking terrain;
  the 277 of them that have a hand-made sector file (the passes, the mountain towns) are open.

**Sectors without a file.** Only 621 sectors of the overland have a `.sec` file. Any other sector is
loaded from a **template** chosen by its terrain id (`terrain_sector_path`, `terrain.c:367`): a plain
terrain has four variants, `terrain/<name>/{0, 1, 67108864, 67108865}.sec` picked by the id's two low
bits; a border between two terrains is one of the pieces of `terrain/<from> to <to>/`, picked by the
id's 4-bit edge pattern. That is what open country is made of — the party can stop anywhere a path
leads. The same rule holds for every map: an interior whose terrain grid is larger than its
hand-made sectors is surrounded by template sectors of its base terrain.

If the template is absent, `terrain_fill` populates all 4,096 positions with indoor non-flippable tile number 7. Both names match, so the blend reduces to edge zero. The shipped tile resolves to `art/tile/illbse0a.art`.

**Leaving a journey.** Reaching the end of the route, the travel button, the right mouse button or
`Delete`, either view button, closing the window, a quick save and an ambush all end a journey
through the same routine (`wmap_ui_state_set`, retail 0x56170C). Where the party is put down
depends on which of two requests comes first, because only the first teleport asked of the player
in one turn of the main loop is made (`teleport_do`, retail 0x4D3380, refuses a second while one is
pending):

| The journey | Asked first | The party lands |
|---|---|---|
| is walked to the end of its route (`wmap_ui.c:3921-3929`) | `sub_5649F0`: the location of an area whose radius holds the cross (a place that travel never reveals counts with a radius of one sector); the cross is moved onto it | on the area's own location — or under the cross when no area is near |
| is broken off — the button, the keys, a close, a quick save, an ambush (`wmap_ui.c:1725-1727`) | the teleport to the cross | at the centre of the sector under the cross, **also inside an area's radius**; the cross stays where it was |

An ambush puts the party at the centre of the sector under the cross. Closing and reopening the map in the same game keeps the remaining waypoints. A quick save interrupts the journey and records the landing and elapsed time. Loading that save clears the route, as do starting a new game, finishing the route and choosing a Teleportation destination. The load routine resets the map window before restoring its notes. The save contains no waypoints or step index.

### Known areas — how locations appear on the map

The map draws (and snaps waypoints / Teleport-spell picks to) only areas the player **knows**.
Known-ness is per-PC state (`area.c:57` — a flag byte per area, bit `0x1`), and **nothing is known
at a fresh start** (`area_reset` zeroes everything). An area becomes known in these ways:

1. **Stepping into a sector that carries a town map** (`wmap_ui_notify_sector_changed`,
   `wmap_ui.c:4006`) — on any change of sector, on arrival on a map, and once when a game is loaded.
   The test is not "the town's area": it is the nearest area whose radius holds the **origin tile of
   that sector**. So Tarant is learned from 24 of its 28 sectors (the four on its west edge are too
   far from its anchor), and Bedokaan Village — an area travel never reveals — is not learned by
   walking into it. This is why the starting area is on the map immediately. Walking *near* a place
   that has no town map reveals nothing.
2. **World-map travel** — every step of a journey tests the centre of the sector under the cross the
   same way (`area_get_nearest_area_in_range`, `area.c:549`; the larger of the two axis distances,
   strictly inside the radius). A `Radius:-1` area can never be discovered this way.
3. **Dialog** — the `mm` effect code ("mark map"), and the "mark it on my map" service of the
   directions option.
4. **Scripts** — the `SAT_MARK_MAP_LOCATION` action (it marks only for a player character).
5. A developer cheat: `D` on the world view at cheat level 3 marks everything.

### Random encounters (`wmap_rnd`)

Encounters are driven by a repeating **game-time event** re-armed every `random(300..700)` game
minutes — about 5 to 11⅔ game hours (`wmap_rnd_schedule`, `wmap_rnd.c:1444`). Because travel passes
an hour per sector, that works out to a check every ~5–12 sectors of travel; the same event also
fires while simply walking the overland or **sleeping** (the rest interface being up multiplies the
encounter chance ×5). The check runs only on the overland, and only while the party stands in no
area — which there means: in a sector that carries no town map (`area_of_object`).

The data lives in **`Rules/WMap_Rnd.mes`** (`wmap_rnd_mod_load`, `wmap_rnd.c:371`; comma-separated
fields; a malformed file silently disables encounters):

| Keys | Content | Entry format |
|---|---|---|
| 10000+ | **frequency chart** — encounter % per region | `{x, y, radiusTiles, percent}` |
| 20000+ | **power chart** — `none`/`easy`/`average`/`powerful` per region | `{x, y, radiusTiles, name}` |
| 30000+ | **table-override chart** — force a specific table | `{x, y, radiusTiles, tableIdx}` |
| 49999 | number of extra "user" tables beyond the 54 fixed ones | |
| 50000 + 100·t | **encounter table `t`**, up to 99 entries | see below |

Charts are squares tested by the larger of the two axis distances, and the smallest one that holds
the spot wins. They are sorted by radius with the C runtime's `qsort`, which is not stable: squares
of **equal** radius stand in a fixed but scrambled order, and where two of them overlap that order
decides (retail 0x58A548). A table entry reads:

```
{weight%, First: <proto>, <min>[-<max>], … Fifth: …,
 [MinLevel: v] [MaxLevel: v] [GlobalFlag: v] [TriggerCount: v]}
```

— a relative pick weight, up to five monster slots (count range + a **basic prototype number**: the
creature made is prototype `number + 20`, like everything the engine creates by basic number), and
optional gates: PC level band, a script global flag that must be set, and a lifetime cap on how many
times the entry may ever fire (the per-entry fire counts are the only state `wmap_rnd_save` keeps).
The entry is read strictly left to right: the list of creatures ends at the first word that is not
the next slot's name, and the gates must follow in the order shown. Four shipped entries (50606,
50607, 50805, 50806) spell the third slot `Thrid:`, so the engine reads two creatures and none of
the gates written after it.

**The roll** (`wmap_rnd_check`, `wmap_rnd.c:979`, in order): frequency-chart lookup (default 5%,
sleeping ×5) vs a d100 → power lookup (default *average*; *none* aborts) → night = hour < 6 or
≥ 18 → suppressed when the sector rolled for carries a town map → terrain check → table selection → weighted entry pick among
eligible entries → per-slot count rolls. The 54 fixed tables are indexed
`(terrain − 1)·6 + (power − 1)·2 + night` — **9 terrains × 3 power tiers × day/night**.

**Terrain gating** uses the per-sector terrain grid (`terrain.tdf` — see the data-formats doc): the
sector's base and composite terrain types must both map to an encounter terrain
(`wmap_rnd_terrain_clear`). Water and all mountain types have **no encounters**; the rest map
grasslands→1, plains/broadleaf/deforested→2, swamps→3, elven forest→4, jungle→5, desert→6,
forest→7, snow plains→8, void plains→9.

**Encounter placement.** The game creates ordinary NPCs on the overland map. It starts six tiles west or north of the roll, with equal probability. Each group starts the offset sequence again at `(0, 1)`. For every subsequent member `k` the offset is `(⌊(k−1)/3⌋+1, k mod 3)`. The NPC faces the roll location. Its faction, aggression flags and AI rules determine whether it attacks.

Only blocked terrain triggers a second placement attempt. A tree on an otherwise clear tile does not. The game picks one direction from the player, plots a path six tiles out ignoring other creatures and checks for a free tile from the starting tile onward. A path of eight steps or more, a failed search or direction 8 leaves the starting tile as the only candidate. A visible creature, even a corpse, occupies its tile. A hidden creature does not. If the chosen tile is still blocked or occupied, the game discards that NPC.

During a journey the encounter roll follows the cross, but the player is still hidden at the point of departure. A displaced NPC can therefore appear on the very tile the party left. It retains the day and night standpoints of the original request. A travelling ambush closes the map and prevents reopening it for four real seconds. An encounter while the map is open also closes it and starts the same delay. An open rest menu closes on an encounter.

**Temporary creatures.** The script action `SAT_CREATE_OBJECT` sets `OCF_ENCOUNTER` on NPCs. Random world-map encounters do not set it. Outside turn-based combat an AI event can remove a flagged creature when its sector has left the cache and it is dead or more than 30 tiles from the local player. A follower able to catch up with its leader does so first. Changing maps clears the old map's AI events.

**Where the world map is available.** The map window opens almost anywhere
(`wmap_ui_open_internal`, `wmap_ui.c:1137`, tests in this order): the player must be alive and
conscious (else nothing happens); no encounter in the last four seconds (line 602); the party's
sector must not be blocked (line 605); the party must not be under attack (line 600 — otherwise the
player just leaves combat mode). A **route**, though, can be plotted only when the party is on the
map the world map is keyed to and stands in a sector without a town map: to travel out of a town
you walk out of it first. The map shows only areas the player already **knows** (`area_is_known`).

## Town maps & fog-of-war

Inside a town or a dungeon the map button opens a **town map** instead of the world map: a
pre-rendered, scaled-down picture of the area that is uncovered as the player explores it.

### Data files

| File | Purpose |
|---|---|
| `rules/townmap.mes` | The index: `{id}{Name}` or `{id}{Name [w:1]}`. The name is also the folder and file stem under `townmap/`. Id 0 is "none". 145 entries ship. |
| `townmap/<Name>/<Name>.tmi` | The layout, 48 bytes (below). 114 ship. |
| `townmap/<Name>/<Name>NNNNNN.bmp` | One tile of the picture, `NNNNNN` = `column + row × columns`, six digits. 8-bit, 64×32 pixels. Tiles of empty ground are simply absent; about 57,500 ship. |
| `<Name>.tmf` (in the save) | The fog: one bit per tile. |
| `<Name>.tmn` (in the save) | Notes pinned to the map. |

A sector points at its town map through the `townmap_info` field of the `.sec` file
(`townmap_get`, `townmap.c:197`), so one map can belong to a town and several maps can have none.

The `[w:1]` flag has two effects: the player may **wait** there without a bed — pass the time; in a
town-map sector without the flag the rest button answers "You cannot wait here.", and sleeping is a
matter of beds either way (`townmap_is_waitable`, `townmap.c:568`, read by `sleep_ui_toggle`) — and
**the map is drawn without any fog**. Towns such as Tarant, Shrouded Hills and
the crash site carry it; most dungeons do not.

### The `.tmi` layout

| Offset | Type | Field |
|---|---|---|
| 0x00 | int32 | version, must be 2 |
| 0x04 | int32 | unused |
| 0x08 | int32 | map id — not reliable in the shipped files (eight say 0, and `Vendigroth Underground 1.tmi`, map 54, says 58). The engine asks for a file by the `townmap.mes` id but keeps the one it read last under THIS number (retail 0x4BE4F9): a request for map 58 right after map 54 is answered with map 54's layout |
| 0x0C | int32 | width of the pictured area, in full-size screen pixels |
| 0x10 | int32 | height of the pictured area |
| 0x14 | int32 | number of tile columns |
| 0x18 | int32 | number of tile rows |
| 0x20 | int64 | the tile at the centre of the picture (x in the low half, y in the high half) |
| 0x28 | float | scale from screen pixels to map pixels — 0.25 in every shipped map |

One tile bitmap is `width / columns × scale` by `height / rows × scale` pixels, which is 64×32 for
every shipped map. Tarant is 140×140 tiles, an 8960×4480 picture.

### Tile and pixel conversion

A world tile becomes a map pixel in three steps (`townmap_loc_to_coords`, `townmap.c:338`):

1. Its isometric screen position: `sx = 40 × (y − x − 1)`, `sy = 20 × (y + x)`.
2. The same for the centre tile; the difference is shifted by half the picture's width and height.
   A result outside `0 … width` / `0 … height` means the tile is not on this map.
3. Multiply by the scale.

`townmap_coords_to_loc` (`townmap.c:371`) is the inverse and is what turns a click on the map into a
walking waypoint.

### Fog

The known state is a bit array, one bit per tile (`townmap.c:59`). Each time the player's character
moves to a new world tile, the **single map tile** that pictures it is marked known
(`townmap_mark_visited`, `townmap.c:398`, called from the object-moved hook) — there is no radius.
A script can reveal a whole map at once (`SAT_UNFOG_TOWNMAP` → `townmap_set_known`,
`townmap.c:459`). A map with no saved state starts fully unknown (`townmap.c:687`).

A tile counts as known only if its bit is set **and** its bitmap exists (`townmap.c:639`). When the
map is drawn (`townmap_tile_blit_info`, `townmap.c:483`):

| Tile | Drawn as |
|---|---|
| Known | A plain copy |
| Unknown, but one of its eight neighbours is known | Shaded: full brightness at the corners that touch a known tile, fading to black at the others |
| Unknown with no known neighbour | Not drawn — the viewport stays black |

### The map window

The world map and the town map are one window with three modes (`wmap_ui.c`): **world**,
**continent** (a single 365×365 overview) and **town**. It takes over the game view only — screen
rectangle {0, 41, 800, 400} — so the top and bottom bars of the interface stay in use.

| Element | Where (800×600 screen) | Notes |
|---|---|---|
| Background | 0, 41, 800×400 | One image; the compass rose, the waypoint ornament and the two black coordinate boxes are painted into it |
| Map viewport | 150, 52, 501×365 | Town and world maps are drawn 1:1; there is no zoom |
| Player lens | 25, 65, 89×89 | A live view of the surroundings; clicking it closes the map |
| "Map View" button | 20, 206 | Town map if the player stands in one, else world map |
| "Continent View" button | 19, 308 | The overview |
| Navigate button | 375, 388, under a brass cover at 294, 382 | Hold and move the mouse off its centre to scroll; a plain click re-centres on the player |
| Travel button | 698, 353 | Walks the plotted route |
| Coordinate boxes | 707, 200 and 707, 232, 60×18 | `"<n> W"` and `"<n> S"` — the sector under the mouse on the world map. The town map never follows the mouse: at every switch of view the boxes are rewritten from the last world-map cursor position, with the width of the CURRENT map in sectors ("2000 W / 0 S" at first) |

The window has no close button. Every opener is a toggle — the interface's map button and the map
key (`W`) close a map that is up; so do a click on the lens, opening another of the big windows,
entering combat mode, a quick save (the map is closed first, then the game is saved) and a random
encounter. `Esc` does not close it in the retail game: it brings up the in-play menu, without Save
and Load, over the map.

**The three views.** The window always opens in the world view and switches at once to the town view
when the player stands in a sector that belongs to a town map (`wmap_ui_open_internal`, `0x5607E0`).

| From | Input | Goes to |
|---|---|---|
| any | "Continent View" button | continent |
| any | "Map View" button | world; **town** when the player stands in a town |
| world, town | `Z` (on release) | continent |
| continent | `Z` (on release) | world; **town** when the player stands in a town |
| continent | left click on the picture | world, centred on the clicked spot — nothing happens in a town |

`Z` does nothing while the party is travelling; the two view buttons call the journey off first.

So from inside a town the world view cannot be reached at all: the player sees the town map and the
continent overview, and has to walk out of the town to travel. The one exception is choosing a
destination for the Teleportation spell, which always uses the world view.

Where the party is drawn depends on the map it is on (`wmap_ui_create`, `0x560FA0`). On the overland
it is the party's own position. On any other map (a cave, a building) it is the position of the area
that map belongs to (`Area:` in `rules/MapList.mes`); a map whose area is `-1` has no place on the
world map and the window refuses to open ("The World Map is not available."). A route can be plotted
only when the party is on the map named by `MapKeyedTo:` and outside every town map; otherwise the
world view is for looking only and the travel button is hidden. The travel button is always hidden in
the continent view.

**Scrolling** (world and town views; `wmap_ui_scroll_internal`, `0x563790`). The view moves in whole
pixels, in multiples of 5, and stops at the edges of the picture. There is no zoom and no dragging.

| Input | Step | When |
|---|---|---|
| Arrow keys, alone or two at once | 20 px | the window's own polling, at most every 10 ms (`wmap_ui_handle_scroll`, `0x563610`); opposite keys cancel out |
| Arrow keys | 40 px | the game's keyboard scrolling, redirected to the map: at most every 28 ms, up before down and left before right (`handle_keyboard_scroll`, `0x402010`) |
| Arrow keys | 20 px | once more on every key message — when the key goes down and again when it comes up (`wmap_ui_scroll_with_kb`) |
| Mouse on the outermost pixel of the screen | 40 px | the game's edge scrolling, redirected to the map, on the same 28 ms tick (`wmap_ui_scroll`) |
| Navigate button, held | 40 px | when pressed and every 250 ms while held — the pace at which a held mouse button repeats; the direction is the mouse against the 10×12 box at 391, 403 in the middle of the button |
| Navigate button, pressed inside that box and released on the button | — | re-centres on the player |
| `Home` | — | re-centres on the player |
| Left button still down after plotting a waypoint (world view) | 50 px | on every mouse move, and on the 250 ms repeat, while the mouse is inside the viewport and within 23 px of its edge |

The three arrow-key rows add up, which makes the keys by far the fastest way to scroll. The 28 ms tick
is the game's scroll rate: 35 steps a second, set at startup (`scroll_fps_set(35)`; the `-scrollfps:`
command-line switch changes it).

The navigate button has a bug. When it is released over itself the button code consumes the mouse
event and the map window is never told, so it stays in its "navigating" state: the next click on the
map scrolls instead of plotting a waypoint, the area descriptions stop appearing and the travel button
does nothing — until another click reaches the window or a view button is pressed.

**Waypoints** (world view). A left press on the map plots a waypoint, 30 at most — the 31st is refused
without a word (the "maximum allowable number of waypoints" line belongs to the town map's seventh).
A press on an existing waypoint's mark selects it instead; the leg that ends at the selected
waypoint — the newest one while plotting — is drawn dark blue, the others red, all dashed. The
destination of a waypoint plotted within five sectors of a known area is that area (the path is made
to it at once; the mark moves onto it when the button comes up). Releasing the right button, or the
`Delete` key, removes the selected waypoint — the last one when none is — in either view, and, while
the party is travelling, calls the journey off.

Re-centring (`sub_563590`, `0x563590`) puts the player's pixel in the middle of the viewport (250
pixels from its left, 182 from its top) and stops at the left and top edges of the picture. It does
not stop at the right and bottom ones — the test compares against the whole picture size — so near
those edges the viewport shows black beyond the picture until the next scroll step pulls it back.
While the party travels, the view re-centres on it after every step.

**The continent view** (`sub_565230`, `0x565230`). The viewport is filled black and the overview
picture named by `ZoomedName:` (365×365) is drawn in its middle, at 218, 52. On top of it:

| Mark | Size, colour | Where |
|---|---|---|
| Every note of the world map — that is, every known area (but see the bug below) | 2×2, red | the note's map pixel × 365 / 2000 |
| The area learned last and not yet visited | 5×5, yellow | the same, one pixel up and left |
| The party | 3×3, green | the same scaling of the party's map pixel |

The coordinate boxes follow the mouse over the picture (`sub_563B10`: picture pixel × 2000 / 365).
Pointing within 20 map pixels (about 4 on the picture) of a known area writes its description to the
message window. Without a `ZoomedName:` the view is refused with "The World Map is not available."

Where the boxes of two areas overlap, the area with the lower number answers (the window lists the
areas from the highest number down and searches that list from its end). Thirteen pairs of the shipped
areas overlap in this view, three in the world view, where the box is 9 pixels.

Two bugs show in this view:

- **Only some red dots are drawn.** The loop checks whether a note's kind is switched on, but looks the
  answer up by the note's position in the list instead of its kind. The table has eight entries; beyond
  them the test reads unrelated memory and fails. The result is a red dot for the eight known areas
  with the highest numbers only (and for the 70th in the list, where the stray value happens to be 1).
- **Inside a cave or a building everything is misplaced.** The view scales by the size of the map the
  party is on instead of the world map's 2000. A dungeon is a dozen sectors wide, so all dots land
  outside the picture, the coordinate boxes count "12 W … 1 W", and a click on the picture opens the
  world view at its corner.

The "area learned last" is one number kept per player (`area_last_known_area`, saved with the game):
`area_set_known` sets it when an area becomes known, and it is cleared when the party reaches that
area — travelling into its radius, stepping into a sector of its town map, or teleporting there. The
world view marks the same area with interface art 814 on top of its marker.

On the town map a red cross marks the player and each follower. A left click adds a walking waypoint
(six at most, each reachable from the previous one), a right click removes the last, and the travel
button sends the party walking the route while the map closes.

### Map notes

The shipped game has one kind of note the player ever sees: a **question mark on the town map for
every sign they have looked at**. The note editor that the strings and art hint at was never wired up.

**Sign marks.** Scenery flagged `OSCF_MARKS_TOWNMAP` (`0x8` in `OBJ_F_SCENERY_FLAGS`) marks the town map
when its description is shown, that is when the player points at it (`intgame_examine_scenery`,
`intgame.c:7505` → `wmap_ui_mark_townmap`, `0x564AF0`). The shipped data has 129 such objects, all of them
prototypes 4031, 4037-4041 and 4047 on the main map (signs such as "General Practitioner").

- Nothing happens unless the sign and the player are on the same town map.
- The note is placed at the sign's map pixel (`townmap_loc_to_coords`).
- If a note already lies within 9 pixels on both axes, no second one is added.
- The text is the sign's displayed name. The note is a system note (flag `0x2`) of type *quest*.

**On the town map** every note is drawn as the quest icon (interface art 143, 11×14) with its top-left
corner 5 pixels left of and 7 above the note's pixel, whatever its type. No label is drawn. Moving the
mouse within 9 pixels of a note writes its text to the message window of the interface; the text is not
wiped when the mouse leaves. Notes ignore the fog: one on an unseen tile is still drawn.

**On the world map** the only notes are the markers of known areas (art 205, with the area's name next
to it), rebuilt from the known-area flags each time the map opens. Pointing at one (same 9-pixel box)
writes the area's description to the message window; moving off wipes it. On the continent overview
every area is a 2×2 red square (see [The map window](#the-map-window)).

**Marker kinds** (`wmap_note_type_info`, `0x5C9160`):

| # | Kind | Art | Label colour | Used by the shipped game |
|---|---|---|---|---|
| 0 | Note | 142 | white | no |
| 1 | Skull | 144 | red | no |
| 2 | Chest | 141 | yellow | no |
| 3 | Quest | 143 | green | sign marks on town maps |
| 4 | Cross | 204 | grey | the player and followers |
| 5 | Location | 205 | `WorldMap.mes` 655 (254, 248, 236) | known areas |
| 6 | Waypoint | 206 | grey | route points |
| 7 | New location | 814 | — | the last discovered area |

**The `.tmn` file.** Town notes are kept in `Save\Current\<town map name>.tmn`. The file is written
when the player leaves the town maps, when another town's notes are needed, and whenever the map
window closes. It is read — over whatever is in memory — on **every** change of sector inside a town
map, as long as the file exists (`wmap_ui_notify_sector_changed`, retail 0x564FD0). So a sign looked
at after the last write is forgotten at the next sector border, unless the map window was opened and
closed in between. All
values are little-endian 32-bit integers:

| Field | Meaning |
|---|---|
| `count` | Number of notes (at most 199 — adding is refused beyond that) |
| `nextId` | Id the next note will get; ids start at 200 (lower ids are world-map areas) |
| per note: `id`, `flags` | Flag `0x2` = made by the game; `0x4` is a runtime bit that leaks into the file |
| `x`, `y` | Map pixel |
| `x`, `y`, `222`, `50` | The label rectangle, derived from the position |
| `type` | Marker kind from the table above |
| `length`, then `length` bytes | The text, one byte per character, no terminator (the buffer holds 249) |

World-map notes would go into `data2.sav` (a count, then the same per-note records), but the count is
always 0: area markers are never saved, and the world list is cleared every time the map opens.

**The unused note editor.** The executable contains a complete editor that nothing can start: no code
ever enters the map's *editing* state, the map window has no button for it, and its strings in
`WorldMap.mes` (500 "Message Quill", 520-523 marker-view toggles) are never read. Everything else is
there — code, art and layout — so the design can be read off the executable:

- **The editing state** exists on the world map only. Entering it changes the cursor to interface art
  21; the right mouse button or the travel button leaves it.
- **A left click** on the map starts a new note at that point, of the kind last chosen. If the point is
  within 320 tiles of the player, the note is put on the player's position instead. A click on an
  existing note (the usual 9-pixel box) reopens it, unless the game made it (flag `0x2`) — the area
  markers are such notes, so clicking one does nothing.
- **The panel** is a face of the interface's rotating window, in the place of the message window: frame
  art 200 (`MpWt_Rot`, 410×107) at 196, 492; a text frame at 262, 508, 303×24; *Clear* (art 201) at
  396, 550, *Cancel* (202) at 511, 550 and *Done* (203) at 281, 549; and three radio buttons choosing the
  kind — note (art 146) at 213, 509, skull (148) at 213, 536, chest (145) at 213, 563.
- **The text field** holds 49 characters. Left and right move the cursor, up and down jump 40
  characters, `Home` goes to the start, `Insert` toggles overwriting, `Delete` and `Backspace` erase.
  The text is drawn in the map's label font (art 840) in white on black, followed 3 pixels later by a
  `*` — always after the end of the text, wherever the cursor is. *Clear* empties the field, *Cancel*
  puts back the text the editing started from, *Done* or `Enter` accepts.
- **Accepting** a text with anything but spaces in it adds the note (a reopened note already holds the
  new text: it is edited in place). An empty or blank text removes the note.
- **On the map** a note is its icon centred on its position, with its text to the right: the label
  starts 12 pixels right of and 10 above the position, wraps at 200 pixels and is at most 50 high, in
  the colour of its kind over a one-pixel shadow.
- The four "Toggle … Marker View" strings belong to switches that would hide one kind of marker each;
  the per-kind *enabled* flag they would flip is honoured by the drawing code but nothing ever clears it.

## Quests & the journal

A quest progresses through a fixed ladder of seven states (`QuestState`, `quest.h:8`):

| # | State | Meaning |
|---|---|---|
| 0 | `Unknown` | Never heard of. Not shown in the journal. |
| 1 | `Mentioned` | Heard about it, not yet undertaken. First state shown in the journal. |
| 2 | `Accepted` | Taken on; objective active. |
| 3 | `Achieved` | The objective is done, but not yet turned in. The journal shows it as "Accepted". |
| 4 | `Completed` | Finished successfully by this character. |
| 5 | `OtherCompleted` | Finished, but by someone else. The journal calls it "Done by rival". |
| 6 | `Botched` | Can no longer be completed. |

### Two states per quest

The engine keeps two things for every quest.

**The character's record** (`PcQuestState`, `quest.h:25`; the array field `OBJ_F_PC_QUEST_IDX`) is the
state and the game time of its last change. A botch does not replace the state: it sets a flag bit,
`0x100`, on top of it, so the state the quest was botched in survives underneath. Anything that reads
the state (`quest_state_get`, `quest.c:337`) sees a flagged record as `Botched`.

**The global state** (`quest_gstate`, `quest.c:66`) is one value per quest for the whole game, and it
has only three values: `Accepted` — the default, even when nobody has taken the quest — `Completed`
and `Botched`. It is saved with the game. For an object that is not a player character,
`quest_state_get` answers with the global state.

### Changing a character's state

`quest_state_set(pc, quest, state, npc)` (`quest.c:366`) is what the dialog `qu` effect and the script
action `SAT_SET_PC_QUEST_STATE` call:

1. Nothing happens if the character's quest is already `Completed`, `OtherCompleted` or `Botched`, or
   if the requested state is not higher than the current one. A quest never moves back.
2. If the requested state is `Completed`, **the quest's XP is paid now** — before step 3.
3. The global state decides what is stored (`quest_state_set_internal`, `quest.c:398`):
   - while the global state is the default, a request for `Completed` or `OtherCompleted` makes the
     global state `Completed`, and a request for `Botched` makes it `Botched`;
   - once the global state is `Completed`, any request is stored as `OtherCompleted`; once it is
     `Botched`, any request is stored as a botch.
4. The record is written (a botch only adds the flag) and stamped with the current game time.
5. If the stored state is `Completed`: the character's alignment shifts by the quest's adjustment
   (clamped to −1000…1000) and the quest-complete sound plays.
6. If an NPC was passed: a stored `Accepted` raises that NPC's reaction to **at least 41**; a stored
   `Completed` adds **10**. The NPC is the dialog partner for `qu`, the script's attachee for the script
   action.
7. For the local player, unless the state under the flag is `Unknown`, the logbook button is lit.

Because the XP is paid in step 2 and the global state is consulted in step 3, a character can be paid
for a quest that then ends up botched. The shipped game uses this. In the Willenbecker quest (1113),
Mrs. Rolland's death script sets the *global* state to `Botched`; the character's own record stays
`Achieved`, so the firearms master still takes the report and asks whether she is safe. Telling the
truth leaves it there. Lying sets the quest to `Completed`: the 8500 XP is paid and the journal shows
the quest as botched, with no alignment shift and no reaction bonus.

### Scripts and the global state

`SAT_SET_QUEST_GLOBAL_STATE` (`quest_global_state_set`, `quest.c:533`) writes the global state only —
no character's record changes until that character's quest is next set. Only `Completed` and
`Botched` are ever stored, any other value is ignored, and a quest that is already settled stays as
it is. Shipped scripts use it for destroyed quest items and dead quest characters.

`SAT_SET_PC_QUEST_UNBOTCHED` (`quest_unbotch`, `quest.c:478`) works only on a quest that is botched
*globally*: the global state returns to the default, the flag is removed from the character's record
— which is therefore back in the state it was botched in — and the record is restamped. Two
resurrection scripts use it.

The script operations that take a character (`SCT_PC_QUEST_STATE`, `SAT_SET_PC_QUEST_STATE`,
`SAT_SET_PC_QUEST_UNBOTCHED`, `SAT_GIVE_QUEST_XP`) act on player characters only. Given another
object, the condition compares the global state and the actions do nothing. Given a list (for example
"every follower"), the condition needs every member to match, or any member for the "any" lists; an
empty list never matches.

### Dialog

| Token | Kind | Meaning |
|---|---|---|
| `qu N S` | condition | the character's quest `N` is in state `S` |
| `qb N S` | condition | … is in state `S` or lower |
| `qa N S` | condition | … is in state `S` or higher |
| `qu N S` | effect | `quest_state_set` with the dialog's NPC |
| `xp L` | effect | pay the XP of level `L` from `xp_quest.mes` |
| `Q:N` | reply line | replaced by the dialog line the quest's metadata names for its current state |

For `Q:`, the metadata holds three banks of seven line numbers, one per state (`quest_dialog_line`,
`quest.c:307`): the low-intelligence bank when the character's Intelligence is 4 or lower, else the
bad-reaction bank when the NPC's reaction is **below 20**, else the normal bank. `−1` means the reply
is not offered. (The WorldEd manual says "20 or lower"; the code tests `< 20`.) Only four shipped
quests use it, all in King Praetor's dialog.

### Data files

| File | Loaded | Content |
|---|---|---|
| `rules/xp_quest.mes` | once, at engine start | XP per **level** (1–50: 800 … 25500), not per quest |
| `rules/gamequest.mes` | with the module; optional | per quest (keys 1000–1999): XP level, alignment adjustment, then the three `Q:` banks of seven numbers — 23 numbers separated by spaces |
| `mes/gamequestlog.mes` | with the module, only if the file above exists | the journal text of each quest |
| `mes/gamequestlogdumb.mes` | same | the journal text for a character of Intelligence 4 or lower |

A quest number with no `gamequest.mes` row still has the default XP level 1. The shipped module
defines 162 quests, 1000–1164 with gaps; 98 of them shift the alignment, by −500 to +500.

### The journal page

`quest_get_logbook_data` (`quest.c:576`) collects every record whose state under the botch flag is
not `Unknown` — so a quest botched before the character heard of it is never listed — and sorts them
by the time of their last change, oldest first. A quest therefore moves to the end whenever its state
changes.

Each entry (`logbook_ui_format_quest`, `logbook_ui.c:1541`) is the time stamp, the state label and,
on the next line, the description:

```
Jan 13, 1885  6:20am    Accepted
King Praetor wants you to find his daughter.
```

The stamp format is `"%s %d, %d  %d:%.2d%cm    "` with a twelve-hour clock; month names and state
labels come from `mes/logbk_ui.mes` (7–18 and 19–25). Accepted and achieved quests are blue,
completed ones green and struck through, botched and "done by rival" ones red and struck through, a
mentioned quest plain black.

The logbook button on the interface switches to its highlighted picture (`log_on.art`, interface art
560) when a known quest changes, and also when a reputation, blessing or curse is gained or lost. It
is not lit while the logbook is open, opening the logbook puts it out, and the state is saved with
the game. The same button closes an open logbook and does nothing while the character is dead
(`logbook_ui_open`, `logbook_ui.c:510`). The book reopens on the tab and page it was closed on.

### Other journal tabs

Rumors appear in order of first receipt. Each shows its date above the text from line `20 × rumor number` in `mes/game_rd_npc_m2m.mes`. Intelligence of 4 or lower selects `game_rd_npc_m2m_dumb.mes`. A missing line leaves the date alone. A disproved rumor stays in the list with a line through it. Reputations follow acquisition order. Losing and regaining one moves it to the end. Blessings and curses share a chronological list with blessings first when the times match.

Kills & Injuries shows a total and six records. The highest and lowest level victims take the first two places. Positive and negative alignment and magical and technological aptitude each have a separate record. Zero qualifies for neither side of a pair. A tie goes to the latest kill. The injury history starts on the facing page and lists the attacker for blindness, a crippled arm, a crippled leg or a scar. Only the latest entry for each active condition is left unstruck, even when both arms are crippled.

The background page contains the body of the background description, split at word boundaries. The keys page lists the contents of the key ring. Holding left Ctrl and left Alt when opening the journal replaces Rumors & Notes with Bloopers & Quotes for that visit. The text comes from `mes/quotes.mes` and the title from line 100 of `mes/logbk_ui.mes`.

### Quirks

- A quest paid for through a botched "completion" is paid again if it is later unbotched and
  completed.
- The alignment adjustment of a quest is not reset when another module is loaded, although the rest
  of the metadata is (`quest_mod_load`, `0x4C4670`).
- Two shipped dialog effects lack a space, `qu10361` and `qu10961` (meant as quests 1036 and 1096,
  state 1). They read as quest 10361 / 10961 with state 0 and do nothing, so a low-intelligence
  character does not get those quests noted at that point.
- In arcanum-ce the low-intelligence texts are read from the wrong file handle (`quest.c:168`), which
  leaves them equal to the normal ones. The retail executable reads the right file.

## Newspapers

The Tarantian is a small world system of its own (`newspaper.c`): a queue of issues that advances once
a day, fed by the story, sold by newsboys.

**The queue** is 25 numbers. Slots 0–3 are the last four *story* papers that have had their day (0 the
oldest, −1 = none), slot 4 is **today's** issue, slots 5+ are lined up for the following days. A new game
starts with no back issues and the generic paper 5000 as today's.

**Paper numbers** are keys of `mes/gamenewspaper.mes`. A number below 5000 is a *story* paper (shipped:
1000 and 1020–1310, in steps of 10); 5000 and up are *generic* filler issues (5000–5180, 19 of them).
Key `N` is the headline and `N+1 … N+9` are the article's paragraphs.

**Queuing.** A script (`SAT_QUEUE_NEWSPAPER`) or a dialog effect (`np <paper> <priority>`) enqueues a
paper. With priority it becomes *tomorrow's* issue and everything already queued moves back a day; without,
it joins the end. A story paper that is already anywhere in the queue is not added twice.

**Rotation.** A time event fires at every game midnight (first at the first midnight of a new game, then
every 24 hours):

- if today's paper was a generic one it simply disappears, and tomorrow's becomes today's;
- if it was a story paper it moves into the back issues (the oldest of the four falls off);
- if nothing is queued, today becomes a random generic issue — any of the consecutive headline keys
  5000, 5010, 5020, … (it may repeat yesterday's).

**Buying one.** Newsboys sell through the generated `p:` sub-dialog (see
[dialog.md](dialog.md#response-tokens--generated-dialog)): today's paper, its headline read aloud, or one
of the back issues, for 2 coins (more if the newsboy dislikes the buyer). The item is always the *Tarant
Newspaper* prototype with the paper number stored as its text line — which is all the reading screen needs.
Shops never stock papers; the two newsboys in Tarant are the only source besides hand-placed quest items.
Their street cry is a script action (`SAT_FLOAT_NEWSPAPER_HEADLINE`): today's headline, a full stop if it
lacks one, and a generated "extra, extra!" line (NPC generic 4100–4199).

**Reading one.** The newspaper screen (`written_ui.c`) draws the masthead, the headline in its box, then
flows the article through four columns. Space left over is filled with stock filler articles (keys 10–25
of the same file), cycling until the columns are full; a paper with no article gets no filler. The
Vendigroth Times is the same screen with a different masthead and background, selected by the item's
prototype.

### The newspaper page

**A page is composed, not stored.** The game ships no picture of any newspaper. Every time a paper is
opened the engine typesets the page from text and draws it, glyph by glyph, over a blank sheet. Three
kinds of data go into it:

| Ingredient | Where it lives | What it is |
|---|---|---|
| The text | `mes/gamenewspaper.mes` | The masthead strings (keys 0–5), the stock filler articles (keys 10–25) and the issues: headline at key `N`, article paragraphs at `N+1 … N+9` |
| The fonts | Interface art (`art/interface/*.art`) | One art file per typeface, one frame per character. The clip art is a font too: its "letters" are pictures |
| The sheet | Interface art 487 (817 for the Vendigroth Times) | The empty page: paper texture, rules, the two "EXTRA!" boxes and the column separators |

Nothing else is needed, so a new issue is only new text: add entries `N … N+9` to `gamenewspaper.mes`,
put `N` on a newspaper item (or queue it), and the page appears with the masthead, the columns and the
fillers in place. The layout itself — the positions, the column order, the filler rule — is fixed in the
executable and described below.

The reading window is its own 800×400 window at screen position 0, 41 — exactly the game view between
the two bars of the interface, which stay visible. Coordinates below are inside that window.

| Part | Where | Notes |
|---|---|---|
| Sidebar | 0, 0, 132×400 | Art 494. Its 89×89 hole at 25, 24 is the *lens*: a half-scale live view of the 178×178 middle of the game view under ring art 231. Clicking it closes the window; so does `Esc` |
| Background | 132, 0, 668×400 | Art 487, or 817 for the Vendigroth Times. The rules, the two "EXTRA!" boxes and the column separators are painted into it |
| Headline | 186, 97, 255×90 | Entry `N` |
| Columns 1–4 | 188, 196, 120×175 · 328, 196, 120×175 · 460, 103, 120×270 · 592, 103, 120×270 | Filled in this order |

**The masthead** is six fixed one-line elements, each placed by its measured width (left at `x`, centred
on `x`, or ending at `x`):

| Text (file key) | Font | Anchor | Alignment |
|---|---|---|---|
| `EXTRA!` (0) | 485 | 216, 44 and 689, 44 | centred |
| `[ THE TARANTIAN ]` (1) — Vendigroth: `[ THE VENDIGROTH TIMES ]` (4) | 484 — Vendigroth: 815 | 453, 41 | centred |
| `Price 2 Coins` (2) | 482 | 194, 76 left; 712, 76 right | |
| The motto (3) — Vendigroth: (5) | 482 | 449, 76 | centred |

**Every paragraph names its own font.** An entry starts with a prefix such as `490c ` or `483l `: the
interface art number of the font, then `c` for centred lines (anything else: left), then exactly one
character that is skipped. A tab or line feed after that is part of the text. All print is pure black.

| Font | Art | Line height | Used for |
|---|---|---|---|
| 490 | `Swiss921Font` | 37 | Headlines (all 50 shipped papers) |
| 492 | `Zurich16Font` | 17 | Sub-headings. Its `_` glyph is 120 pixels wide — a full-column rule, which is why they are written `_ TITLE _` |
| 483 | `Garmond9Font` | 10 | Body text. A tab advances 25 pixels: the paragraph indent |
| 488 | `NewsIconsFont` | 81 | Clip art: the "characters" `0`–`6` are 80×81 pictures |
| 484 / 815, 485, 482 | | 33, 24, 10 | The masthead |

**Bitmap fonts.** A font is an interface art with one frame per character: the frame number is the
character's byte value minus 31. The pen advances by the frame's hot-spot x, and every frame of a font
has the same height, which is the line height — there is no extra leading. A pixel's coverage is the red
channel of its palette colour; the colour itself comes from the caller.

**Line breaking** (`tig/font.c`, `0x535C40`). A line breaks at a space (not counted in the line's
width) or after a hyphen, and always at a line feed. A line may fill its column exactly. Centred lines
are shifted by half the spare width. A word wider than the column that offers no break is not drawn at
all.

**Flowing the text** (`written_ui_refresh`, `0x56C050`):

1. The headline goes into its rectangle; what does not fit is dropped.
2. Without an entry `N+1` the page ends here.
3. Each article paragraph is measured in what is left of the current column. If it fits it is drawn and
   the column shrinks by its height — nothing separates paragraphs. If not, the longest beginning that
   ends before a space or a line feed and still fits is drawn, and the rest continues at the top of the
   next column **starting with that very space or line feed**: a continued column begins with a 3-pixel
   indent or an empty line.
4. After the article the stock articles follow in the same way, starting at key `N / 10 + 10`, wrapped to
   10 when that is past the last one. Every shipped paper has `N` ≥ 1000, so it is always key 10: the
   fillers are the same on every paper, in the same order.
5. The page is finished when the fourth column overflows; the overflow is dropped.

**Prototype numbers.** The engine refers to stock objects by *basic prototype* number (`BP_GOLD` 9056,
`BP_TARANT_NEWSPAPER` 14064, …). The prototype object's own id — the number in its `.pro` file name — is
the basic prototype number **plus 20**.
