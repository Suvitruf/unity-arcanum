# Art & graphics — how Arcanum stores and draws sprites

*Arcanum: Of Steamworks and Magick Obscura* draws everything — terrain, walls, roofs, buildings,
critters, items, lights — from a single sprite format (`.art`) addressed by a single 32-bit handle (the
**art-id**). The art-id is not an index into a list; it is a **packed bitfield** whose layout changes per
art *type*, and the engine turns it into a file path on disk through a chain of per-type lookup tables
(`.mes` files). This page describes that format, the bit layouts, the path resolution, and how the world
layers (tiles, walls, roofs, facades, lighting, day/night) are composited.

Source references point at the `arcanum-ce` decompilation of the retail engine and its low-level library
**tig** so claims can be checked — chiefly `first_party/tig/src/art.c` (the art-id and `.art` reader) and
`src/game/name.c` + `src/game/a_name.c` (path resolution), plus `tile.c`, `wall.c`, `roof.c`, `light.c`
for drawing.

---

## The `.art` sprite format

An `.art` file is an **8-bits-per-pixel, palette-indexed** sprite. It holds a header, **up to four
palettes** (each 256 colours), and the pixel data for one or more **rotations**, each with one or more
**frames**.

### Interface palettes

The interface combines several local palettes in a single view. The 800×41 top strip (`inttop.art`) and 800×159 bottom strip (`intbotom.art`) surround a 400-pixel work area. In inventory, the 358×400 equipment panel (`pdoll.art`) and 442×400 pack (`inventor.art`) fill that width exactly. The cutouts in these frames let other layers show through.

The most frequent visible colour depends on what fills the panel. In the first frame of the Steam edition's pack, palette entries with index zero excluded, #080808 accounts for 65.2% of pixels. In the reply panel (`dialoguewindow.art`), #040008 covers 82.7%. The map frame (`mapmain.art`) instead gives 8.9% to the brown #4A3929, also prominent on the character sheet and schematic book. The open logbook (`book_main.art`) has grey-brown pages, while the schematic sheet (`schematic_base.art`) has brighter yellow grid paper. These are background samples before text and controls are drawn.

### Header

The file opens with a fixed header (`art_read_header`, `art.c:5958`):

| Field | Size | Meaning |
|---|---|---|
| `flags` | 4 | bit `0x01` marks a *single-rotation* sprite (only one direction stored — UI, items, tiles, roofs…) |
| `fps` | 4 | playback rate for animated frames |
| `bpp` | 4 | bits per pixel — **always 8**; the loader rejects anything else (`art.c:5760`) |
| palette presence ×4 | 4×4 | one dword per palette slot; a **non-zero** value means "this palette is present in the file" |
| `action_frame` | 4 | the frame at which an animation's effect fires (e.g. the swing connects) |
| `num_frames` | 4 | frame count, the same for every rotation |
| (frames table, pixel table) | 2×32 | on-disk pointer placeholders, **skipped** when reading |

### Palettes — 8-bit indexed, index 0 is the colour key

After the header come the palettes that were flagged present, **256 × 4-byte colour** each
(`art.c:5780`). A pixel byte is an **index** into the palette; the engine looks the byte up to get the
real colour. **Palette index 0 is the transparent colour-key** — `tig_art_anim_data` reports the
sprite's transparent colour as `palette->colors[0]` (`art.c:1191`), so any pixel that indexes entry 0 is
drawn as nothing.

Holding **up to four palettes in one file** lets Arcanum recolour a sprite without duplicating its pixels. Two bits in the art ID select a header slot. If only slots 0 and 2 are present, the second stored table still belongs to slot 2. Selecting an absent alternate palette falls back to slot 0 (`art.c:1112–1117`, `1181–1188`, `5774–5781`).

### Frames, rotations and direction mirroring

After the palettes, for each stored rotation, the file has a **frame table** (`num_frames` ×
`TigArtFileFrameData`) followed by the pixel data (`art.c:5812`). Each frame record is
(`art.c:119`, `tig/art.h:301`):

| Field | Meaning |
|---|---|
| `width`, `height` | frame pixel dimensions |
| `data_size` | size of this frame's pixel stream (used to detect RLE — see below) |
| `hot_x`, `hot_y` | **hotspot**: the anchor pixel that lands on the object's screen position |
| `offset_x`, `offset_y` | per-frame draw offset |

A sprite can carry up to **8 rotations** (`MAX_ROTATIONS = 8`) — the eight isometric facings. Two
economy measures apply:

- **Single-rotation art** (`flags & 0x01`) stores just one direction and reuses it for all eight; this is
  the norm for tiles, roofs, items, interface and other non-directional art (`art.c:5585`).
- **Mirroring**: for critters, monsters and unique NPCs the engine stores only **5 of the 8 rotations**
  and produces the other three by **flipping horizontally** at draw time (`art.c:5588`,
  `start = 4, num_rotations = 5`). So east-facing and west-facing frames share one set of pixels.

- **Walls and portals** of the rotations 2, 3, 6 and 7 are mirrored too, by the lowest bit of their art-id. Their hotspot then lies at `width − hot_x − 2`, not at the exact mirror point `width − hot_x − 1` that creatures use. Only so do the walls of all four directions cover the same columns; one that is off by those pixels shows as a bright line at the corners.

Missiles need finer steps: an arrow has 32 directions, in four arts with numbers in a row and eight rotations each ([Missiles in flight](combat-and-characters.md#missiles-in-flight)).

### Pixel rows are top-down

Pixel rows are stored **top row first** (top-down). The reader walks frames in order and lays their pixels
out contiguously, row by row from the top (`art.c:5841`).

### Compression — per-frame RLE

Each frame is stored either raw or run-length-encoded, decided **per frame** by comparing its `data_size`
to `width × height` (`art.c:5842`):

- If `data_size == width × height`, the frame is **uncompressed** — read it straight through.
- Otherwise it is **RLE-encoded**. The stream is a series of control bytes: the low 7 bits are a length
  `len`; if the high bit (`0x80`) is set, the next `len` bytes are **literal** pixel indices; if it is
  clear, the **next single byte** is a colour index repeated `len` times (`art.c:5862`).

Because pixels are indices, RLE runs of the colour-key (index 0) collapse the large transparent borders
of an isometric sprite very cheaply.

---

## The art-id — one 32-bit handle for every sprite

Everything the engine draws is named by a 32-bit **art-id**. The **top nibble** (bits 28–31) is the
**art type** (`tig_art_type` = `art_id >> 28`, `art.c:668`). The remaining 28 bits are a packed record
whose meaning depends entirely on that type.

### Art types (bits 28–31)

| Value | Type | Value | Type |
|---|---|---|---|
| 0 | TILE | 8 | MISC |
| 1 | WALL | 9 | LIGHT |
| 2 | CRITTER | 10 | ROOF |
| 3 | PORTAL | 11 | FACADE |
| 4 | SCENERY | 12 | MONSTER |
| 5 | INTERFACE | 13 | UNIQUE_NPC |
| 6 | ITEM | 14 | EYE_CANDY |
| 7 | CONTAINER | | |

(`tig/art.h:25`.)

### Fields shared by most types

Several fields sit at the **same bit position across most types** (the generic layout, `art.c:16`):

| Field | Bits | Notes |
|---|---|---|
| **palette index** | **4–5** | selects which of the file's up-to-4 palettes to use (`ART_ID_PALETTE_SHIFT = 4`) |
| rotation | 11–13 | the facing (0–7); LIGHT and EYE_CANDY put rotation at bit 9 instead |
| frame | 14+ | which frame of the animation |
| num (generic) | **19** | the object/art number, masked to 512 (`ART_ID_NUM_SHIFT = 19`, max 512) |

The **palette index at bits 4–5** is the recolour selector for the whole engine: it is read identically
for every type (`tig_art_id_palette_get`, `art.c:1029`) and picks one of the four in-file palettes.

### The per-type "num" shift — a subtle trap

The "num" of a sprite (its number within its type's lookup table) is **not** at the same shift for every
type. `tig_art_num_get` (`art.c:674`) switches on type:

| Type | num location | Max |
|---|---|---|
| ITEM | `(art_id >> 17) & 0x7FF` | 2000 |
| UNIQUE_NPC | `(art_id >> 20) & 0xFF` | 256 |
| INTERFACE | `(art_id >> 16) & 0xFFF` | 4096 |
| everything else (generic) | `(art_id >> 19) & 0x1FF` | 512 |

Reading an item or unique-NPC id with the generic `>> 19` shift silently returns the wrong number and
resolves the wrong art — the shift **must** be chosen by type.

### Critter / monster / unique-NPC paper-doll layout

Critters are the richest layout because their on-screen look is assembled from many independent pieces —
the "paper doll". `tig_art_critter_id_create` (`art.c:1739`) packs:

| Field | Bits | Range / meaning |
|---|---|---|
| type (=2) | 28–31 | CRITTER |
| gender | 27 | 0 female, 1 male |
| body type | 24–26 | human / dwarf / halfling / half-ogre / elf |
| armour | 20–23 | armour appearance class (underwear, leather, chain, plate, robe…) |
| shield | 19 | 0 none, 1 carrying a shield |
| frame | 14–18 | animation frame |
| rotation | 11–13 | facing 0–7 |
| anim | 6–10 | animation id (stand, walk, run, attack, death variants…) |
| **palette** | **4–5** | recolour |
| weapon | 0–3 | drawn weapon class (dagger, sword, axe, mace, pistol, bow, staff…) |

**Monsters** (`art.c:1768`) replace gender+body-type with a single **specie** field at bit 23 (wolf,
spider, orc, skeleton, …; 32 species) plus a 3-bit armour at bit 20, keeping the same shield/frame/
rotation/anim/palette/weapon positions. **Unique NPCs** (`art.c:1795`) replace those identity bits with a
**num** at bit 20 (the named-character index) and keep shield/frame/rotation/anim/palette/weapon. The
anim field for all three is read the same way (`(art_id >> 6) & 0x1F`, `art.c:1820`).

So a single critter art-id encodes "male human, in plate, holding a sword and shield, walk animation,
frame 3, facing NE, palette 0" — and the engine resolves that to a specific `.art` file *and* a frame
within it.

### Item layout

Items pack a different set of descriptors (`tig_art_item_id_create`, `art.c:2127`):

| Field | Bits | Meaning |
|---|---|---|
| type (=6) | 28–31 | ITEM |
| num | 17–27 | item art number (`>> 17`) |
| armour coverage | 14–16 | torso / shield / helmet / gauntlets / boots / ring / medallion |
| disposition | 12–13 | **ground / inventory / paperdoll / schematic** — which "view" of the item |
| destroyed | bit 10 (`0x400`) | destroyed-state art |
| subtype | 6–11 | weapon/ammo/armour sub-category |
| palette | 4–5 | recolour |
| type field | 0–3 | weapon, ammo, armour, gold, food, scroll, key, …, generic |
| damaged | bit 11 (`0x800`) | damaged-state art |

The **disposition** is important: the same logical item has different art depending on whether it is lying
on the ground, sitting in the inventory grid, worn on the paper doll, or shown as a crafting schematic —
and disposition selects which lookup table (and therefore which `.art`) is used (see resolution below).

The item "num" range even depends on the item: weapons, ammo and torso armour cap at 20 variants, while
other items allow up to 1000 (`sub_502830`, `art.c:737`).

### Facade, roof, light layouts (briefly)

- **Facades** (large buildings living in the tile layer) split their num oddly: low 8 bits at bit 17 plus
  +256 if bit 27 is set; a **frame** at bits 1–10 (which 78×40 building piece), a **walkable** flag at bit
  0, and type/flippable bits (`tig_art_facade_id_create`, `art.c:516`/`88`).
- **Roofs** carry a 13-piece **piece** field (corners, edges, centre), a **fill** bit (13) that takes the roof away while the player is under it, and a **fade** bit (12) that makes it translucent while the player is behind the building (`tig/art.h:264`, `art.c:82`).
- **Lights** put rotation at bit 9 and a frame at bit 12 (`art.c:78`); light sprites are the animated
  glow/flame art.

---

## From art-id to file path

The engine never stores file paths in data — it **derives** the path from the art-id at load time, via
`name_resolve_path` (`name.c:856`, registered as tig's art file-path resolver). Resolution depends on the
type; most types funnel a number through a per-type **`.mes`** lookup table (a `{number}{filename}` map),
all under `art\`:

| Type | `.mes` table | Path pattern |
|---|---|---|
| SCENERY | `art\scenery\scenery.mes` | `art\scenery\<name>` |
| INTERFACE | `art\interface\interface.mes` | `art\interface\<name>` |
| CONTAINER | `art\container\container.mes` | `art\container\<name>` |
| MONSTER | `art\monster\monster.mes` | `art\monster\<name>\<name><armor><shield><weapon><anim>.art` |
| UNIQUE_NPC | `art\unique_npc\unique_npc.mes` | `art\unique_npc\<name>\<name><shield><weapon><anim>.art` |
| EYE_CANDY | `art\eye_candy\eye_candy.mes` | `art\eye_candy\<name>_<F\|B\|U>.art` |
| ITEM | item `.mes` (per disposition) | `art\item\<name>` |
| TILE / WALL / PORTAL / ROOF / LIGHT / FACADE | dedicated tables (see below) | various |

These tables are loaded once at startup (`name.c:244`).

> **The name tables contain dead entries.** Thirteen entries across the shipped tables reference art that
> doesn't exist in any archive, so the retail engine can't draw them either: three `scenery.mes` typos
> (`SmtihBench4`, `device_filp`, `torture09_filp` — the correctly-spelled `.art` files exist), two
> `portal.mes` entries pointing at never-shipped *damaged* variants (`in5f5cd0`, `wi2f3ad0`; the undamaged
> `…u0` art exists), and eight pieces of cut content (goddess pedestal pair, `rug_flat_L/R`,
> `CinderBlock`, the halfling-god altar piece, facade `EQT_03`, `Vendigroth-Arm`). A resolver that
> "fails" on these matches retail behaviour.

### Scenery and interface — number into a table

The simplest cases: take the art-id's num and look it up. Scenery uses a **composite key**:
`1000 × scenery_type + num` (`name.c:938`), because scenery is grouped by category (trees, plants, metal,
stone, light-sources, beds…) and the number restarts within each category. Interface uses the plain num
(`name.c:945`). Both just prepend the directory to the looked-up filename.

### Critters — pure string composition (no `.mes`)

Critter art is the one type whose path is **built from the bitfields directly**, with no lookup table
(`name.c:887`). The body type, gender, armour, shield, weapon and animation are mapped to short codes and
concatenated:

```
art\critter\<body><gender>\<body><gender><armor><shield><weapon><anim>.art
```

The code tables (`name.c:118`):

- **body** — `HM` human, `DF` dwarf, `GH` halfling, `HG` half-ogre, `EF` elf
- **gender** — `F`, `M`, `X` (plate armour forces `X`, a shared unisex set)
- **armour** — `UW` underwear, `V1` villager, `LA` leather, `CM` chain, `PM` plate, `RB` robe, `PC`
  plate-classic, `BN` barbarian, `CD` city-dweller
- **shield** — `X` none, `S` shield
- **weapon** — `A` none … `C` dagger, `D` sword, `E` axe, `F` mace, `G` pistol, `H` two-handed sword, `I`
  bow, `K` rifle, `N` staff …
- **anim** — the animation index expressed as a letter (`'a' + anim`)

So art-id "male human, plate, shield, sword, attack" composes to `art\critter\HMX\HMXPMSDu.art` —
directory from body+gender, filename encoding the whole paper doll. Monsters and unique NPCs are the same
idea but pull the base name from their `.mes` table first (`name.c:978`/`1006`). One special case: a
two-handed sword carried *with* a shield is drawn as a one-handed sword (`name.c:914`).

#### The id is normalized first

The path is not built from the raw art-id. `name_resolve_path` first passes it through
`name_normalize_aid` (`name.c:648`), which rewrites the weapon and shield according to the animation —
because most animations were only drawn for a few poses:

| Animation | Rewrite |
|---|---|
| explode (24) | armour, shield and weapon cleared; the file is the genderless gibs set (`XX` armour, `X` gender) |
| stunned (23) | weapon = bare fists (`B`), no shield |
| run … severed leg (6–19) | no weapon (`A`), no shield — falls, get-ups, pick-pocket, throws and the bloody deaths are all drawn sheathed |
| walk (1) | no shield |
| stealth walk (3), conceal fidget (5) | bare fists become no weapon |

The same step applies two body remaps for the paper doll: a female elf uses the human female body, and in
plate armour an elf uses the human body and a halfling the dwarf body.

#### The missing-art table

Even after that rewrite many combinations do not ship — only the human body has an explosion, the low
attack exists only for fists and the bow, walking with drawn fists was never drawn. Rather than hard-code
this, the engine **measures** it. At start-up `name_missing_art_init` (`name.c:411`) probes 19
(animation, weapon) pairs for each of the 10 paper-doll bodies (gender + 2 × body type), every monster
specie and every unique NPC, and stores one bit per pair that has no file:

| Bit | Probed pair | Substituted animation |
|---|---|---|
| 0 | walk, fists | walk |
| 1 | run | walk |
| 2 | stunned | stand |
| 3 | stand, no weapon | stand |
| 4–13 | low attack with fists, dagger, sword, axe, mace, pistol, two-handed sword, bow, rifle, staff | attack |
| 14–16 | decapitation, blown-out chunk, severed leg | fall down |
| 17 | explode | fall down |
| 18 | stealth walk | walk |

`fix_missing_art` (`name.c:824`) then runs before the rewrite above: if the requested animation is flagged
missing it is replaced by the substitute (the low attack is matched per weapon; every other pair by
animation alone). Two extra rules pick the weapon: a substituted **walk** drops to no weapon when bit 0 is
set, and a substituted **stand** with no weapon switches to bare fists when bit 3 is set. This is why an
armed critter walks with its weapon put away — for a shipped human body bit 0 is set, so every walk
resolves to the `…XAb` file.

The table is cached in `art\missing.dat`: an `int32` count of the `.art` files under `art\critter`,
`art\monster` and `art\unique_npc`, followed by one `uint32` per body (10 critters, then the monsters, then
the unique NPCs — 82 rows in the shipped game). If the stored count no longer matches the installed files
(a patch or a mod added art) the engine discards the cache, re-probes and rewrites it.

### Items — disposition picks the table

Item resolution (`a_name_item_aid_to_fname`, `a_name.c:1061`) computes a key from `num`, `subtype`,
`type` and armour coverage, then looks it up in **one of four** `.mes` tables chosen by **disposition** —
ground, inventory, paperdoll, or schematic. That is what lets one item show a dropped-on-the-floor sprite,
a grid icon, a worn-on-the-doll sprite, and a schematic drawing, all from one logical item.

### Tiles, walls, roofs, lights, facades, portals

These have their own name tables and composition rules (`a_name.c`):

- **Tiles** — `art\tile\…`; tile names come from `art\tile\tilename.mes`, split into indoor/outdoor and
  flippable/non-flippable sets, and the filename encodes the tile pair and a couple of variation letters.
- **Walls** — `art\wall\<name><piece><damage><variation>.art` (`a_name.c:1635`); the **piece** code (one
  of ~46 — corners, edges, doorways `d…`, posts `p…`) and a **damage** code (`0x400` → fully destroyed,
  `0x80` → damaged) select the right segment. The wall's `<name>` (a 3-char code from
  `art\wall\wallname.mes`) is picked per **structure**: `art\wall\structure.mes` maps a structure number
  to its interior and exterior wall names, chosen by the art-id's rotation. Note the file's two blocks:
  keys **below 1000 are the structures**, keys **1000+n are structure n's editor display name** — the
  engine stops parsing structures at key 1000 (`a_name.c:1490`) and reads `1000+n` only for names
  (`a_name.c:1772`); treating the name block as structures yields ~45 phantom entries.
- **Roofs** — `art\roof\<name>.art` (`a_name.c:1912`).
- **Lights** — `art\light\<name>.art`, or `art\light\<name>_s<n>.art` when the light has a directional
  variant (`a_name.c:1865`).
- **Facades** — `art\Facade\<name>.art` (`a_name.c:1146`); names from `facadename.mes`.
- **Portals** (doors and windows) — `art\portal\…` (`a_name.c:1216`). Bit 10 of the art id tells the kind: 0 is a window, 1 a door. The name comes from `portal.mes` under the art number, plus 1001 for a window (`0x4EC8F0`). Frame 0 is shut. A window has one other frame, 1; a door swings through frames 1 to 3 at rotations 2 and 4, and 4 to 6 at rotations 0 and 6.

### Terrain flags & footstep sounds

A `tilename.mes` entry is more than a name. Its full value is `name[/flags] [sound]`: the first three
characters are the terrain code that builds the `.art` filename, an optional `/`-suffix carries **terrain
flags**, and a trailing integer is the tile's **footstep sound id** (`load_tile_names`, `a_name.c:460–503`).
The table is split by key range — `0–99` outdoor-flippable, `100–199` outdoor-non-flippable, `200–299`
indoor-flippable, `300–399` indoor-non-flippable (keys ≥ 400 hold a separate edge/blend adjacency graph).

The flag suffix is a run of single letters (engine `TF_*`, `a_name.c:8`):

| Letter | Flag | Meaning |
|---|---|---|
| `b` | BLOCK | impassable terrain |
| `f` | BLOCK + FLYABLE | blocked on foot, but flagged flyable (levitation/flight crosses it) |
| `s` | SINKABLE | shallow water: bogs and sewers. Whatever stands there is drawn [knee-deep](#shallow-water) |
| `i` | SLIPPERY | ice: [who walks there may fall](combat-and-characters.md#ice) |
| `n` | NATURAL | natural ground rather than built/paved |
| `p` | SOUNDPROOF | blocks sound propagation |

So a plain grass tile is just `name + sound`; a bog or a sewer carries `/s`, an impassable mountain `/b`,
and an icy patch `/i`. Note that `f` sets **both** BLOCK and FLYABLE, not FLYABLE alone.

### Blend tile edges & mirroring

Where two terrains meet, a tile is a **blend** — part terrain A, part terrain B — and a **4-bit edge code**
(0–15) says which of the diamond's four corners belong to each terrain. The filename concatenates the two
terrain codes, an edge character and a variant letter: `art\tile\<A><B><edge><variant>.art`
(`build_tile_file_name`, `a_name.c` `0x4EAF70`). A fixed ordering keeps one canonical file per pair (the
lower-ordered terrain goes first; otherwise the names swap and the edge becomes `15 − edge`), and the edge
index maps to its filename character through the constant string `06b489237ea5dc10`. Edges `0` and `15` are
the degenerate "all one terrain" cases and resolve to that terrain's base tile (`<name>bse…`).

**The game ships only half the edge art.** Four of the sixteen edge patterns — **2, 9, 12, 13** — have *no
file of their own*. Each is the exact **horizontal mirror** of one of **8, 3, 6, 7**, so the game stores only
the latter and draws it flipped left-to-right to produce the former — halving the blend art for those edges.
The pairing comes from two 16-entry remap tables in the art library (`tig art.c` `dword_5BE880` /
`dword_5BE8C0`):

| "Flipped" edge (no file) | Canonical partner (has file) |
|---|---|
| 2 | 8 |
| 9 | 3 |
| 12 | 6 |
| 13 | 7 |

A mirrored tile is marked with a flip flag in its art-id; the engine resolves the **canonical** partner's
filename and mirrors it at draw time. Every other edge ships its own file and draws as-is.

> **Gotcha.** A sector routinely stores tiles whose displayed edge is one of `2/9/12/13`. Build the filename
> straight from that edge and you ask for a file that doesn't exist — you get a hole (a flat base tile where a
> blend belongs, and a hard seam at the terrain boundary). You must map the edge to its canonical partner,
> resolve *that* file, and draw it **horizontally mirrored**, which reproduces the original edge exactly.
> These mirrored edges are common — on the order of 6–12% of an outdoor sector's tiles.

---

## Drawing the world

Arcanum's world is **isometric** and composited in layers, drawn back-to-front so that nearer things
overwrite farther ones (painter's algorithm). The grid is a diamond of 78×40-pixel tiles.

### Isometric projection

A map cell `(x, y)` projects to screen position (`location_xy`, `location.c:135`):

```
screen_x = origin_x + 40 * (y - x - 1)
screen_y = origin_y + 20 * (y + x)
```

Each tile spans **78 px wide × 40 px tall**, with the cell centre at the tile's mid-point (`+40, +20`).
The inverse maps a screen click back to a cell by dividing the rotated coordinates by 40.

### Where the character stands on the screen

The view is not centred on the middle of the screen. Between the bars of the normal interface the world has an area 400 pixels high, from row 41 to row 441. The engine takes the middle of that height but counts it from the top of the screen, so the view is centred on the point (400, 200). There it puts the top corner of the tile it is centred on. The character's feet are in the middle of the tile, at row 220 of 600, a little above the middle of the world that can be seen. A speaker therefore has room for the speech bubble above the head, and the replies at the bottom of the view cover the ground in front of the character.

With the full-screen interface (F10) the area is the whole screen, and the view is centred on row 300.

The round lens in the corner of the big windows shows the 178×178 pixels from (311, 96). Its middle is at row 185, so the character stands a little below it.

### Tiles — the ground layer

Terrain tiles are drawn first, in the iso pass (`tile_draw_iso`, `tile.c:628`). Each tile is an **78×40** frame laid one pixel to the right of the cell's screen position, so that its middle is the middle of the cell. The hotspot stored in the frame, (39,39) in most of them, is not used. Tiles are single-rotation art (no facing). A sector's ground is a grid of tile art-ids; **facade** tiles (large buildings) live in this same grid but carry a FACADE art-id, so a building cell renders a 78×40 *facade* frame instead of a ground tile — which is why a building has no terrain beneath it and sits behind every object as a flat backdrop.

### Walls, scenery, objects

Above the ground, walls, scenery, items and critters are drawn as ordinary sprites at their cell's screen position plus (40, 20), the middle of the cell, minus the sprite's hotspot. The cells are drawn row by row, y growing, and inside a row with x growing (`object_draw`), so a critter correctly interleaves between the wall behind it and the wall in front. The order is not that of the isometric diagonal `x + y`: of two cells on one diagonal, or even with a smaller sum, the one with the greater y covers the other. Wide pictures such as stairs and trees show the difference. Walls are segmented art (the **piece** field picks corner/edge/doorway pieces) so a long wall is built from many small `.art` segments, and damaged/destroyed walls swap to alternate art via the damage bits.

### Roofs — gone when you walk under, see-through when you walk behind

Roofs are drawn last, over everything (`roof_draw`, `roof.c:216`). A piece belongs to a block of 4×4 cells. Its hotspot lies 120 pixels to the left of the screen position of cell (2, 2) of the block and 200 above it (`roof_xy`, `roof.c:403`), which puts the piece 120 pixels above its block. The last four of the 13 pieces are the first four mirrored, and a mirrored piece takes the second palette of its art (`0x504880`). Only `br2` and `br3` have one, darker than the first. Two bits of a roof's art id change how a piece is drawn:

- **Fill.** When the player steps under a roof, the engine sets this bit on the whole roof (`roof_recalc`, `roof.c:504`), and a roof that has it is not drawn at all. There is no slow fade: the roof is there on one step and gone on the next. The bit spreads from block to block and stops at the edge pieces, so a house next door keeps its roof. The roof returns when the player crosses its edge.
- **Fade.** When the player stands behind a building, the walls that would cover the player turn see-through (`wallcheck.c`), and the roof pieces above those walls get this bit. Such a piece is blended with a **per-corner alpha ramp**; which corner gets which value depends on the roof **piece** (`roof.c:272`). The three values are in `art\roof\roofshade.mes`: 255, 200 and 80 in the shipped game. A wall of rotation 0, 1, 6 or 7 under such a piece is left out altogether (`object_draw`).

Whatever stands indoors under a roof that has not been taken away is not drawn (`roof_is_covered_loc`, `roof.c:668`).

The engine sets both bits in memory only: no roof in the shipped sectors has them, and a saved game does not hold them.

### Objects — flat ones first

Objects are not simply drawn from back to front. `object_draw` (`object.c`, `0x43B390`) sorts them into layers, and the tile order holds only inside a layer:

1. underlays (the lower half of an effect);
2. objects flagged `OF_FLAT`: things on the ground, corpses, rugs, pools of blood; scenery flagged `OSCF_UNDER_ALL` comes first on its tile;
3. shadows, which flat objects do not cast;
4. everything that stands;
5. overlays (the upper half of an effect).

So a corpse never covers a person standing behind it, however large its picture is. The half of an effect that lies behind a body belongs to the fourth layer, also when the body is flat: it is drawn right before a body that stands, and before everything that stands on the tile of one that lies.

The objects of one tile are kept in a list and drawn from its head. What stands is sorted by its offset from the middle of the tile, along the y axis of the map first and then along x (`sub_4F20A0`, `sector_object_list.c`); what is flat lies in the order in which it came. Walls and doors stand at the edge of a tile and count as −20 pixels at the two far edges (rotations 0, 1, 6 and 7) and as 19 at the two near ones (`sub_4F2230`). A person on the tile of a wall is therefore drawn over the wall behind and under the wall in front. In a door at a near edge one stands under the lintel, and a bush may cover the feet of whoever walks through it. The list has two rules more: a door goes right after the first wall of its tile, and what is flat goes before all that stands. Whoever walks is put into the list anew with every frame. The sector files hold the objects of a tile almost in this order; the engine sorts them while it reads a sector, and on 33 of the 37,080 tiles with more than one object the order comes out another. Objects from `.mob` files come after those of the sector file, from the last file name to the first, and of two with the same offset the later one is drawn over the earlier.

### Lighting and day / night

Everything in the world is drawn as *picture × light*. The light of a point is the ambient colour of the hour, plus the lights that reach the point, minus the dark lights, each channel cut at 255 (`light.c`).

**The ambient colour** comes from a light scheme: `rules/lighting schemes.mes` names the files, and each gives 24 pairs of colours, one for outdoors and one for indoors. The hours in between the written ones are interpolated. The scheme of the sector the player stands in counts, or the map's if the sector has none. The colour changes **once a game hour, in one step**. Some values of the default scheme, outdoors:

| Hour | Red, green, blue |
|---|---|
| 05 | 143, 131, 160 |
| 06 | 212, 182, 222 |
| 12 | 254, 254, 255 |
| 18 | 248, 188, 150 |
| 19 | 161, 134, 124 |
| 20 to 04 | 74, 80, 98 |

Indoors it is 74, 80, 98 at every hour. Most cave maps name the scheme "Dungeon", in which the outdoor colour is black. Whether a spot is indoors depends on the art of its tile: bit 8 of a tile's art id, bit 25 of a facade's.

**A light is a picture**, a mask from `art/light/`: an ellipse of 95×48 to 450×225 pixels, a quarter of one for a lamp at a wall, or stained glass. The bytes of the mask are the brightness, its size is the reach. Lights come from two places:

- the **light list of the sector**, 48 bytes for each light: tile, offset, flags, art id, and the colour in the order **r, b, g**;
- **objects** that carry a light (lamp posts, braziers, some people).

The flags of a light:

| Flag | Meaning |
|---|---|
| off | The light is out. It goes with the "off" flag of its owner. |
| dark | The mask is taken away instead of added. Six of seven object lights are dark, nearly all of them the **shade under a tree**. |
| indoor, outdoor | The light has the ambient colour of the hour, such as daylight that falls through a window and fades in the evening. |

Three of the masks of tree shade have a single empty pixel, the one the trunk stands on. That is how a tree keeps its full colour in the middle of its own shade.

**What takes its light where:**

| Drawn thing | Its light |
|---|---|
| Ground | At the points of a grid of 40×20 pixels, blended between them |
| Creature, scenery, item | One colour for the whole picture, taken at its feet |
| Door, window | One colour, taken at the middle of the edge of the tile it stands on |
| Wall | Along its foot, only from lights on the side that is seen |
| Roof | The outdoor colour alone |
| An object marked "don't light" | None: drawn in its own colours |

### Shadows

A creature's shadow is a **drawn picture** (`shadow_apply`, `light.c`), not a projection of the body: a soft spot of about 62×31 pixels under the feet, the same at any hour and beside any lamp. It is taken away from the ground, by 0.4 of the brightness of the ambient colour. Lying and concealed creatures have none.

There is no shadow by the sun. Trees and statues have their shade as dark lights; buildings have none.

The engine also has a setting for shadows by lamps, off by default and not in the options of the game. With it a creature gets up to four more shadows, one for each lamp near by. The place of the lamp is looked up in a prepared map (`shadowmap.bmp`), which chooses the turn and the frame of the shadow picture.

### Colours of a state

Three states change the colours of a body, on top of the light that falls on it (`object.c`, `0x442520`). Only spells bring them about.

| State | Flag | Look |
|---|---|---|
| Turned to stone | `OF_STONED` | all colours become greys of the same brightness |
| Frozen | `OF_FROZEN` | multiplied by (0, 128, 255): blue |
| Raised from the dead by a spell | `OF_ANIMATED_DEAD` | multiplied by (0, 255, 0): green |

Somebody both frozen and raised is blue. Pictures that add their light to the ground, such as elementals, take none of these.

### Shallow water

A creature that steps onto a tile with the flag `s` gets the object flag `OF_WADING`, and loses it on the next dry tile. While it has it, the picture is drawn 15 pixels lower, and of its lowest 15 rows only 36 % (92/255) is left, so the feet disappear under the surface. The shadow, the effects on the body and the place where the pointer finds it move along. `OF_WATER_WALKING`, given by the spell, takes the look away. A thing that is dropped there sinks as well, while the scenery of a map only does if its author set the flag. `OF_DISALLOW_WADING` keeps an object out of it for good; no shipped object has it.

It is a matter of looks alone: walking through water is no slower.

### Animated scenery and the nocturnal cycle

A scenery object whose current art has **more than one frame auto-animates in place** (campfires,
fountains, flames) at the art's `fps` — the flame *is* the object, perfectly positioned by definition,
with no separate overlay. Lamps that light up at night are a **separate "nocturnal" object**: the engine
switches nocturnal scenery **off during the day and on at night** (`light.c`, the 06:00–18:00 test; indoors it is always on), so by
day you see a static unlit lamp and after dusk its lit, animated variant switches on at the same spot.
Many lamps and **all candles** are single-frame art, so they render static — their lit look is painted
into the sprite rather than animated.

### Blend modes and size

How a picture is laid over the ground is a property of the **object**, not of the art. Three fields say it, and an object that does not store one takes it from its prototype (`object_setup_blit`, 0x443170):

| Field | Meaning |
|---|---|
| `OBJ_F_BLIT_FLAGS` (9) | `0x10`: the colours are added to those behind. `0x40`: multiplied with them. `0x100`: seen through. The first that is set counts, in this order |
| `OBJ_F_BLIT_ALPHA` (11) | How much is left of a picture with `0x100`, of 255 |
| `OBJ_F_BLIT_SCALE` (12) | The size in percent |

`OBJ_F_BLIT_COLOR` (10) is stored too, but nothing reads it.

A picture that is added, multiplied or seen through is drawn in its own colours: the light of the place does not matter to it. Dark pixels of an added picture add nothing, so only the bright ones glow.

| Mode | What has it in the shipped maps |
|---|---|
| Added | 1,729 pieces of scenery: torches, camp fires, braziers, halos of lamps, spider webs. 187 creatures: ghosts, elementals, wisps. The floor traps |
| Multiplied | 222 pieces of scenery: footprints, the smoke of lamps |
| Seen through | One NPC, the ghost of Bessie Toone (95 of 255) |

**The size** is used for creatures: 1,619 of those placed on the maps are not drawn at 100 percent, and that is how one picture serves for several animals. Rats have 50 or 75 percent, snakes 50, small wolves 75, monkeys 25 to 45 of the picture of an ape. The shadow and the effects on the body are scaled with it, the marks under the feet are not. The spell Shrink halves the result once more.

The art number of an effect (type 14) has a bit of its own for "added" (bit 8). It counts for effects and overlays, and for an object whose art is an effect.

---

## Quick reference

| Thing | Value | Source |
|---|---|---|
| Art type field | `art_id >> 28` | `art.c:668` |
| Palette index | bits 4–5 | `art.c:1029` |
| Generic num shift | `>> 19`, max 512 | `art.c:689` |
| Item num shift | `>> 17`, max 2000 | `art.c:685` |
| Unique-NPC num shift | `>> 20`, max 256 | `art.c:683` |
| Interface num shift | `>> 16`, max 4096 | `art.c:687` |
| Palettes per file | up to 4 | `art.c:110` |
| Rotations | up to 8 (critters mirror 5→8) | `art.c:5588` |
| Pixel depth | 8 bpp, palette-indexed | `art.c:5760` |
| Transparent colour | palette index 0 | `art.c:1191` |
| Pixel rows | top-down | `art.c:5841` |
| Frame compression | per-frame RLE (`0x80` literal / repeat) | `art.c:5862` |
| Tile size | 78 × 40 px | `tile.c:667` |
| Iso projection | `40·(y−x−1)`, `20·(y+x)` | `location.c:138` |
| Daytime | hour ∈ [6, 18) | `light.c:1903` |
