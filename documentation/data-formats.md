# Data formats — how Arcanum stores its game data

*Arcanum: Of Steamworks and Magick Obscura* keeps almost all of its content in a handful of binary
formats packed into a few `.dat` archives. Everything an installation ships — sprites, text, prototypes,
maps, dialog, scripts — lives inside those archives and is read through one virtual file system. This
page describes the **container** (`.dat`), the **text tables** (`.mes`), the **object model** that
underpins prototypes and map objects (`.pro`, `.sec`, `.mob`), the per-sector **terrain grid**
(`terrain.tdf`), and how an object's typed fields are laid out on disk. The sprite, dialog, and script formats are mentioned where they fit but documented in detail
elsewhere — see the [Art & graphics](art-and-graphics.md), [Dialog](dialog.md), and
[Scripting](scripting.md) pages.

The big idea to hold onto: Arcanum has a single, general **object record** format. A *prototype* and a
*map object* are the same kind of record — the only difference is whether the record stores **every**
field of its type or **only the fields that were changed** away from a prototype.

Source references point at the [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce) decompilation of
the retail engine and its low-level library **tig**, so claims can be checked — chiefly
`first_party/tig/src/database.c` (`.dat`), `src/game/mes.c` (`.mes`), `src/game/obj.c` /
`obj_private.c` (the object/field engine), `src/game/sector.c` + `sector_object_list.c` (`.sec`), and
`obj_file.c` / `obj_id.c` (`.mob` and object IDs).

---

## `.dat` archives — zlib entries with a table of contents in the footer

A `.dat` is a flat archive of files. Each entry may be stored **plain** or **zlib-compressed**, and the
**table of contents lives at the end of the file**, not the start — so a reader seeks to the footer first,
learns where every entry is, then seeks back to pull bytes out.

### Reading the footer

The very last bytes of the file form a fixed footer. A reader seeks to **12 bytes before EOF** and reads
(`tig_database_open`, `database.c:53`):

| Field | Size | Meaning |
|---|---|---|
| magic (`id`) | 4 | FourCC. `' TAD'` = a plain archive; `'1TAD'` = an archive carrying a 16-byte GUID |
| name-table size | 4 | total bytes of all entry name strings in the TOC |
| entry-table offset | 4 | distance, measured back from EOF, to the start of the entry table |

If the magic is `'1TAD'`, a **16-byte GUID** and a repeat of the magic sit just before those 12 bytes
(read from 24 bytes before EOF, `database.c:90`); a `' TAD'` archive simply has a zero GUID. The reader
then seeks to `EOF − 4 − entry-table-offset` and reads a 4-byte **entry-table size**, followed
immediately by the **entry count** (4 bytes). The base offset at which the *actual file data* begins is
computed as `file-size − entry-table-size − entry-table-offset` (`database.c:142`), and every entry's
stored offset is relative to that base.

### The entry table

Then come `entry-count` records, each (`database.c:160`):

| Field | Size | Meaning |
|---|---|---|
| name length | 4 | length of this entry's name string (taken from the name table) |
| name | *name length* | the path, e.g. `art\interface\interface.art` |
| *(reserved)* | 4 | skipped |
| flags | 4 | `0x01` = stored plain, `0x02` = zlib-compressed; `0x400` = directory |
| size | 4 | uncompressed size in bytes |
| compressed size | 4 | bytes actually stored (equals `size` for plain entries) |
| offset | 4 | start of this entry's data, relative to the data base computed above |

Names are stored Windows-style (backslashes) and the engine lowercases them and converts separators on
load, so lookups are case-insensitive and slash-agnostic. A compressed entry is a raw zlib stream that the
engine inflates on the fly through a small streaming buffer (`database.c:646`); a plain entry is copied
verbatim. Directory entries (flag `0x400`) exist only so the archive can answer "list this folder".

Multiple archives can be mounted at once; lookups walk the open archives, so a patch archive can shadow
files in a base archive. An archive can also carry an "ignore list" that hides specific entries.

**A module and its patches.** The game mounts `modules/<name>.dat`, then up to ten patches beside it, `<name>.patch0` to `<name>.patch9`, each over the last, and finally the loose folder `modules/<name>` over them all. The shipped game has one, `modules/Arcanum.PATCH0`: it limits most of the random encounters to parties below a certain level, corrects the text of one quest and changes single objects of the maps through `rules/map.patch`.

`rules/map.patch` is a text file with one object a line, named by its id and followed by attributes: `G_49794656_F91D_4271_8EF8_8A697F9EA583: item_flag OIF_NO_NPC_PICKUP`. A `!` before a flag takes it away. The game applies the file at the end of every map load, over what the saved game says, and also to things the party carries.

| Attribute | Sets |
|---|---|
| `internal_name`, `known_name` | the object's script name, its description |
| `alignment`, `origin`, `faction`, `level_scheme` | the critter's numbers of that name |
| `notify_npc` | whom a door or a chest calls |
| `magic_hit_adjust`, `magic_tech_complexity` | a weapon's magical bonus to hit, an item's place between magick and technology |
| `obj_flag`, `portal_flag`, `item_flag`, `critter_flag`, `npc_flag` | one flag |
| `training` *level* *skill* | training, one step up at a time |
| `script` *point* *number* | the script at an attachment point; a number without a script is ignored |
| `daystand`, `nightstand` *x* *y* | where an NPC stands by day and by night |

---

## `.mes` message tables — number → string

A `.mes` file is a plain-text lookup table: a list of **`{number}{string}` pairs**, used everywhere a
number needs to map to a human string or a filename. The art-id resolver, descriptions, UI labels, name
lists — all read `.mes` files.

The grammar is brace-delimited and forgiving (`parse_field` / `parse_entry`, `mes.c:516`):

- A **field** is whatever sits between a `{` and the next `}`. Everything outside braces — whitespace,
  newlines, comment-ish text between records — is skipped.
- A **record** is two consecutive fields: the first is the **number** (parsed with `atoi`; the first
  character is expected to be a digit), the second is the **string value**.

So a line looks like:

```
{169}{char_but}
{5000}{The lever won't budge.}
```

Strings are read literally, including any internal punctuation, up to the closing brace; a `{` seen while
reading a value is flagged as a probably-missing `}`. Text is 8-bit (Latin-1). After loading, entries are
sorted by number and looked up by binary search (`mes.c`), and duplicate numbers are reported. A value can
span lines, since newlines inside a field are just part of the string. The engine opens the file as text, so a carriage return and a line feed reach it as one character.

Some `.mes` files are pure data tables where the *value* itself is structured (tab- or slash-separated
columns the caller splits further) — the `.mes` layer only ever sees "number → one string"; any internal
structure is the caller's convention.

---

## The object model — one record format for prototypes and map objects

Everything placeable in the world — a wall, a door, a chest, a sword, a townsperson — is an **object**.
An object is a typed bag of **fields**. The set of fields an object has is fixed by its **type**, and the
on-disk record can be written in two modes: a **prototype** writes *every* field of its type, while an
**instance** (a map object) writes *only the fields it overrode*, leaning on its prototype for the rest.

### Object types

The object's type (`ObjectType`, `obj.h:351`) picks which fields it has. The values are:

| # | Type | # | Type | # | Type |
|---|---|---|---|---|---|
| 0 | WALL | 7 | ARMOR | 14 | GENERIC (item) |
| 1 | PORTAL | 8 | GOLD (money) | 15 | PC |
| 2 | CONTAINER | 9 | FOOD | 16 | NPC |
| 3 | SCENERY | 10 | SCROLL | 17 | TRAP |
| 4 | PROJECTILE | 11 | KEY | 18 | MONSTER |
| 5 | WEAPON | 12 | KEY_RING | 19 | UNIQUE_NPC |
| 6 | AMMO | 13 | WRITTEN | | |

Types 5–14 are the **item** family; PC and NPC are the **critter** family.

### Fields are organised into per-type groups

The field enum (`ObjectField`, `obj.h:10`) is divided into **groups** bracketed by `*_BEGIN` / `*_END`
sentinels. Every object, whatever its type, starts with the **common** group (`OBJ_F_BEGIN … OBJ_F_END`):
location, the current art-id, render offsets, flags, name and description ids, armour class, hit-point
fields, material, the scripts array, the sound-effect id, and so on. After the common group, an object
carries the group(s) for its type:

- An item subtype carries the shared **ITEM** group *plus* its own group. A weapon, for example, gets
  `OBJ_F_ITEM_BEGIN … ITEM_END` followed by `OBJ_F_WEAPON_BEGIN … WEAPON_END`
  (`object_proto_enumerate_fields`, `obj.c:4676`). Armour gets ITEM + ARMOR, ammo gets ITEM + AMMO, and
  so on.
- A critter carries the shared **CRITTER** group plus PC or NPC (`obj.c:4757`).
- Simple world objects (WALL, PORTAL, CONTAINER, SCENERY, PROJECTILE, TRAP) carry the common group plus
  their single own group.

Because the layout is "common group, then type group(s), in enum order", an object's fields always occupy
the **same positions** for a given type — which is what lets the change bitmap below address them by bit.
The `*_BEGIN`/`*_END` sentinels are layout markers only and are never written as data; the engine
iterates `begin+1 … end` (`obj.c:4614`). Each group also reserves a few padding slots so the layout has
stable, future-proof positions.

### Field data types

Each field has a data type (`ObjDataType`, `obj_private.h:11`) that decides how it is encoded on disk:

| Type | On-disk encoding |
|---|---|
| `INT32` | 4 raw bytes, **no presence flag** |
| `INT64` | 1 presence byte; if set, 8 bytes follow |
| `STRING` | 1 presence byte; if set, a 4-byte length then *length + 1* bytes (text + NUL) |
| `HANDLE` (object reference) | 1 presence byte; if set, a 24-byte **ObjectID** (see below) |
| array types (`INT32_ARRAY`, `INT64_ARRAY`, `UINT32_ARRAY`, `UINT64_ARRAY`, `SCRIPT_ARRAY`, `QUEST_ARRAY`, `HANDLE_ARRAY`) | 1 presence byte; if set, a sparse-array blob (below) |

The per-field type table is `object_fields[]`, populated field-by-field in `obj.c` (e.g. `LOCATION` is
`INT64`, `OVERLAY_*` are `UINT32_ARRAY`). Only `INT32` is written bare; every other type carries a leading
presence byte so an absent value costs a single zero byte.

### Array fields are sparse

Array-typed fields (overlays, the per-stat tables, the scripts list, the quest table…) are stored as a
**sparse keyed array**: a small header `{ size, count, bitset_id }` followed by `size × count` bytes of
**compactly packed** data, followed by a **bitset** marking which logical keys are actually present
(`sa_write_file`, `sa.c:110`; bitset = a 4-byte count then that many 32-bit words, `obj_private.c:1403`).

The crucial consequence: the data is dense, so a logical index is **not** `data + key × size`. To find a
key's slot you test its bit in the bitset, and the physical slot is the **rank** of that bit — the
popcount of set bits *before* it. This matters for anything that reads an array field by index (the
scripts array indexed by attachment point, the per-stat arrays, etc.): walk the bitset, don't multiply.

### Prototype vs instance — the field-48 change bitmap

This is the heart of the format. Both kinds of record begin the same way (`obj_read`, `obj.c:1233`):

```
[ int32 version = 119 ]
[ ObjectID oid (24 bytes) ]
```

What follows is decided by the object's **prototype id**. A **prototype** has a "blocked" prototype id
(type tag −1) and writes the *full* field set; an **instance** references a real prototype and writes
*only its overrides*. The reader branches on that tag, not on any explicit "is-proto" flag (`obj.c:1246`).

**Prototype record** (`obj_proto_write_file`, `obj.c:2892`), after the version + oid:

1. `int32 type`
2. the **available mask** — a bitmap (one bit per field, 32 fields per 32-bit word) saying which fields
   this prototype declares
3. **every field** of the type, in enum order, with no per-field gate

**Instance record** (`obj_inst_write_file`, `obj.c:2988`), after the version + oid:

1. `int32 type`
2. `int16 num_fields` — how many overridden fields follow
3. the **change bitmap** (the field the engine calls `field_48`) — one bit per field, set for each field
   this instance overrode
4. **only the overridden fields**, in field order, each gated by its bit in the change bitmap

So an instance stores the common preamble, its change bitmap, and then a **densely packed** run of just
the values it changed; every unset bit means "use the prototype's value". The packed value at logical
field *N* lives at the rank (popcount) of bit *N* within the change bitmap — the same sparse-rank trick as
array fields, applied to the whole record. When the engine reads a field whose change bit is clear, it
resolves the read against the object's prototype.

This is the single most important thing to get right when reading map data: an instance does **not** store
its fields at fixed offsets and does **not** store placeholders for unchanged fields — it stores a bitmap
and a compact list, and everything else is inherited.

> A subtle point for the **loose `.pro` files** specifically: prototypes store *every* field, so a field
> being present does not mean it holds a meaningful value. Several item fields (notably weight and worth)
> are written as **sentinels** (e.g. −1) in the shipped protos and are filled in by the engine at load
> time from internal default tables (`set_item_defaults`, `obj.c`), not read from the proto. Reading the
> raw field gives you the sentinel, not the real number.

### Object prototypes — `.pro`

A prototype is one object record in the prototype mode above, stored as a **loose file** under the
archive's `proto\` folder. The filename encodes the prototype's numeric id and its name:
`proto\%06d - %s.pro` (`proto.c:300`) — a zero-padded 6-digit number, a space-dash-space, then the name,
e.g. `proto\000146 - Plate Gauntlets.pro`. The number is the prototype's **"A" id** (the 32-bit id form
described below). Map objects reference their prototype by id, and at load the engine resolves that to the
matching `.pro`.

---

## Object IDs — the 24-byte OID

Every object record carries an **ObjectID** ("OID"), a fixed **24-byte** structure
(`static_assert(sizeof == 0x18)`, `obj_id.h:34`):

```
int16  type                  // which kind of id this is
int16  (padding)
int32  (padding)
union (16 bytes) {           // interpreted per type
    int64   handle;          // a live in-memory handle
    int32   a;               // an "A" id (the proto-file number)
    Guid    guid;            // a 16-byte GUID
    struct  { int64 location; int32 temp_id; int32 map; } p;   // positional id
}
```

The `type` tag tells you how to read the 16-byte payload (`obj_id.h:13`):

| Tag | Name | Meaning |
|---|---|---|
| −2 | HANDLE | a live runtime handle; never a persistent identity |
| −1 | BLOCKED | marks a **prototype** record (drives the proto-vs-instance branch) |
| 0 | NULL | no id |
| 1 | A | a single 32-bit value — used for prototype file numbers |
| 2 | GUID | a 16-byte GUID — the durable global identity of an instance |
| 3 | P | a *positional* id `{ location, temp_id, map }` — identifies a static sector object by its map, tile, and load-order index |

The OID is written as a plain 24-byte struct (no per-field encoding) right after the 4-byte version at the
start of every object record (`obj.c:1242`). The positional (type 3) id's `temp_id` is the object's index
within its sector's load order, assigned while the sector's object list is read (`sector_object_list.c:166`).

---

## `.sec` sectors — terrain plus a list of objects

A sector is a **64 × 64 = 4096-tile** square of the world. Its file is named after a packed 64-bit
coordinate id rendered as a decimal string — `<id>.sec` (`sector.c:1465`) — where the low 26 bits are the
sector's X and the next 26 bits its Y (`sector.h:84`). The world tile origin of a sector is its
coordinates shifted left by 6 (64 tiles per side).

A `.sec` is read as a sequence of sections in a fixed order (`sector_load_game`, `sector.c:1453`):

1. **Light list** — placed lights
2. **Tile list** — the 4096 ground-tile art-ids
3. **Roof list** — roof art
4. a 4-byte **version/placeholder** word in the range `0xAA0000 … 0xAA0004`, which gates the optional
   sections that follow (older sectors stop earlier)
5. **Tile-script list** (if the version is past the base)
6. **Sector-script list** (version ≥ `0xAA0002`)
7. **townmap-info**, **aptitude adjustment**, **light scheme** (three 4-byte ints), then the **sound
   list** (version ≥ `0xAA0003`)
8. **Block list** — per-tile blocking (version ≥ `0xAA0004`)
9. **Object list** — always last

### The light list

The first section is a 4-byte **count**, then that many fixed **48-byte** light records
(`LightSerializedData`, `static_assert(sizeof == 0x30)`, `light.c:46`):

| Offset | Size | Field | Notes |
|---|---|---|---|
| 0x00 | 8 | `obj` | owning object handle (runtime; not a persistent identity) |
| 0x08 | 8 | `loc` | a full **LOCATION** — x = low dword, y = high dword; the sector-local tile is the low 6 bits of each (`LOCATION_GET_X/Y`, `light.c:1156`) |
| 0x10 | 4 | `offset_x` | sub-tile pixel offset of the light |
| 0x14 | 4 | `offset_y` | |
| 0x18 | 4 | `flags` | light flags (rotation/type bits) |
| 0x1C | 4 | `art_id` | the light sprite's art-id |
| 0x20 | 1 | `r` | colour — **stored on disk as r, b, g**, not r, g, b |
| 0x21 | 1 | `b` | |
| 0x22 | 1 | `g` | |
| 0x24 | 4 | `tint_color` | packed tint (`tig_color`) |
| 0x28 | 4 | `palette` | palette index |
| 0x2C | 4 | *(padding)* | |

Two gotchas: `loc` is a **full LOCATION**, not a packed tile id — the sector-local Y comes from the high
dword (masked to 6 bits), not from shifting the low word; and the three colour bytes are in **r, b, g**
order on disk.

### The object list and its trailing count

The object list is a run of full object records — **same format as every other object record** — but the
**count is written at the very end of the file**, after all the records. To read it (`objlist_load`,
`sector_object_list.c:115`): remember the current position, seek to **4 bytes before EOF**, read the
32-bit **object count**, seek back, then read exactly that many objects with `obj_read`. As a sanity check
the count is read a second time (now reached sequentially at EOF) and compared. On save, the writer
streams out each *static* object, counting as it goes, and writes the single 4-byte count last
(`objlist_save`, `sector_object_list.c:306`).

Only **static** objects (walls, scenery, fixed containers) are persisted in the sector. Movable and
dynamic objects are handled separately, as `.mob` files.

### A sector's objects in a saved game — the `.dif` file

A saved game does not copy a sector. For every sector in which something changed it keeps a
**difference file**, `<sector id>.dif`, in the save's `maps\<map name>` folder
(`sector_save_game`, `sector.c:1916`; the save folder is then archived into the slot file). The file
begins with a flags word naming the sections that follow — lights, tiles, roofs, scripts, blocking,
and, last, the object list (flag `0x8`).

The objects a sector holds itself — walls, scenery, portals, traps — have **no object id**. In the
difference file such an object is identified by **its place in the sector's object list**: the n-th
object the game visits is the n-th record of the `.sec`. The list is run-length coded
(`objlist_save_with_dif`, `sector_object_list.c:361`):

```
{ int32 run }*        // bit 31 clear: `run` objects are unchanged — nothing follows
                      // bit 31 set:   `run` changed objects — that many records follow
```

The runs always add up to the sector's object count. An unchanged object costs nothing; a changed one
is written as a difference record (`obj_dif_write`, `obj.c:1314`):

| Bytes | Content |
|---|---|
| 4 | version, `119` |
| 4 | start marker `0x12344321` |
| 24 | the object's id |
| 4 × N | bitmap of the fields changed since the sector was loaded (N = 3 for walls, scenery, portals and traps) |
| … | the changed fields only, in field order, each in the usual field encoding |
| 4 | end marker `0x23455432` |

So a record is **48 bytes plus its changed fields**: 52 for one changed integer (a door's new frame),
77 for a bed that names its sleeper. A field counts as changed the moment it is written, even with
the value it already had — the engine does not compare.

An object is never removed from the list: a destroyed one stays, with the *destroyed* flag set, so
the places of the others do not shift. An object created during play (a dropped item, a summoned
thing) is not in the sector's file at all; it is dynamic, gets a GUID, and is saved whole with the
map's other mobile objects.

**When an id-less object must be named** — a timer that will lock a door again, an animation that
runs on a fire — the game gives it a *positional* id (type 3 above): its location, its place in the
sector's list, and the map number (`objid_id_perm_by_load_order`, `obj_id.c:24`). After a load the
object is found through that id: the sector at the location is brought in and the object with that
place in the list is taken (`obj_pool_perm_lookup`, `obj_pool.c:526`).

**What ends up in a difference file without the player doing anything:** every animated piece of
scenery (each animation step writes the art field), every lamp that is switched off by day and on by
night (the *off* flag), and every wall that was faded to show the room behind it. A retail save made
at the crash site holds three such files — 128, 64 and 64 bytes — whose only content is two burning
fires at a new animation frame and their positional ids.

---

## `.mob` objects — one mobile object per file

A `.mob` file is a **solitary object record**: exactly one object, written and read with the same
`obj_write` / `obj_read` used everywhere else (`objf_solitary_write` / `objf_solitary_read`,
`obj_file.c:16`). Each mobile object — a critter, a droppable item, anything dynamic — lives in its own
file named after its OID string (`obj_file.c:149`), and a companion `.del` marker file records deletions.

This split mirrors the static/dynamic divide: the `.sec` holds the fixed scenery embedded in its object
list, while the surrounding mobile objects are individual `.mob` files keyed by OID. (For a finished,
shipped map these per-object `.mob` files are consolidated into a single file that begins with a 16-byte
GUID and then runs object records back-to-back until EOF.)

## `terrain.tdf` — one terrain id per sector

Each map folder carries a `terrain.tdf` giving every **sector** a 16-bit terrain id (`terrain.c`;
`terrain_open` at `terrain.c:198`). The world-map random-encounter system reads it to decide which
monster table a location uses — see the [world doc](world-maps-quests.md#random-encounters-wmap_rnd).

The header is **0x20 bytes**:

| Offset | Type | Field |
|---|---|---|
| 0x00 | float | version — must be `1.2` |
| 0x04 | uint32 | flags — bit 0 = rows are compressed |
| 0x08 | int64 | width in sectors |
| 0x10 | int64 | height in sectors |
| 0x18 | int32 | base terrain type (+ 4 bytes padding) |

Uncompressed (flags bit 0 clear), the payload is `width × height` little-endian `uint16` ids,
row-major. Compressed — which the shipped overland is (2000×2000 sectors) — each **row is an
independent zlib stream** prefixed by an `int32` byte length; the engine inflates rows on demand
through a 4-row cache (`sub_4E9410`), so random access never decompresses the whole grid.

A terrain id packs two 5-bit terrain types: the **base** type at bits 11–15 and the **composite**
(transition) type at bits 6–10 (`sub_4E8DC0` / `sub_4E8DD0`). A map with no terrain file behaves as
if every sector held the map's base terrain type (from `map.prp`).

---

## See also

- `.art` sprites and the art-id bitfields — **[Art & graphics](art-and-graphics.md)**.
- `.dlg` conversations — **[Dialog](dialog.md)**.
- `.scr` scripts and the object heartbeat — **[Scripting](scripting.md)**.
