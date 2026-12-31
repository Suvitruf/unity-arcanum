# The data layer (`Arcanum.Formats`)

`Arcanum.Formats` decodes the original *Arcanum*'s shipped data files — archives, sprites, maps, text, dialog,
scripts, object prototypes — into plain C# objects. It's the foundation the rest of the engine is built on:
nothing renders or simulates until this layer has turned the game's bytes into something usable.

The assembly runs without Unity. Readers work on streams or byte arrays. Some formats also provide pure rules such as dialog evaluation, quest state transitions and map pathfinding. The caller supplies game data and applies changes to the live world.

## Sub-namespaces

| Namespace | Decodes | Key types |
|---|---|---|
| `Database` | `.dat` archives (zlib payloads, table-of-contents at the end) + a layered virtual filesystem | `DatArchive`, `DatVirtualFileSystem` |
| `IO` | zlib / DEFLATE inflate | `ZlibInflate` |
| `Text` | `.mes` message tables (`{key}{value}`) — used everywhere for names and strings | `MesReader`, `MesFile` |
| `Art` | `.art` sprites (header, palettes, RLE frames) + art-id → file-path resolvers | `ArtReader`, `*ArtResolver` |
| `Tiles` | terrain tile art-ids + blend / path resolution | `TileArtId`, `TileNameTable`, `TileArtPathResolver` |
| `Objects` | object prototypes (`.pro`) + placed instances via the field engine | `ObjectInstanceReader`, `ObjectProtoInfo` |
| `Dialog` | `.dlg` conversations + the dialog test/effect mini-language | `DlgReader`, `DialogScriptEvaluator` |
| `Script` | compiled `.scr` scripts (opcodes + typed operands) | `ScriptReader`, `ScriptFile` |
| `Quest` | quest metadata, journal text, the XP table | `QuestLog` |
| `World` | sectors (`.sec`), map list / properties, jump points, areas, world map, per-sector terrain grids (`terrain.tdf`), terrain types and their template sectors (`terrain/terrain.mes`), blocked sectors (`map.sbf`), the world map's sector path, random-encounter charts/tables (`wmap_rnd.mes`) | `SectorReader`, `MapList`, `AreaList`, `TerrainGrid`, `TerrainTypes`, `SectorBlockList`, `WmapPath`, `WmapRndData` |

## How the pieces connect

Everything starts at the **virtual filesystem**. `DatVirtualFileSystem` holds the game's `.dat` archives and folders in one ordered list and resolves a virtual path like `art/tile/grass.art` to its raw bytes: the first layer that has the path gives the file whole. `InstallLayers` fills the list from an installation in the order of the original: the module's folder, its patches, its archive, `data/`, the archives `arcanum*.dat` from the last name to the first, `tig.dat`. The readers take those bytes and produce data objects.

A recurring idea is the **art-id**: a packed 32-bit integer that identifies a sprite by *type* plus parameters
(a critter's race/gender/equipment, a tile's terrain + blend edge, a light's facing, …). `ArtId` decodes the
type; a per-type resolver turns the id into an `art/.../*.art` path; `ArtReader` decodes that file.

Critter-like art (paper-doll critters, monsters, unique NPCs) goes through one extra step, as in the
original: before the path is built the id is normalized per animation and checked against a
`MissingArtTable`. The table is built once at boot by `MissingArtTable.Probe`, which asks the virtual file
system which of 19 animation/weapon pairs exist for each body, and is attached to the three resolvers
(`MissingArt`). Gameplay code therefore passes the critter's real art id with the animation it wants — an
armed NPC's walk, a stunned monster, a death animation that a body lacks — and the resolver substitutes the
file the original engine would draw. See `documentation/art-and-graphics.md` for the rules.

The densest part is the **object field engine** (`Objects`). Arcanum objects carry hundreds of typed fields,
stored in a sparse, per-object-type change bitmap. `ObjectInstanceReader` walks that layout exactly (verified
byte-for-byte against the original), so a placed door, NPC, or item decodes into a flat `ObjectInstance` (or
`ObjectProtoInfo` for a prototype).

## Runtime integration

`Arcanum.World` builds sprites and terrain. `Arcanum.Script` executes script actions through a host. `Arcanum.Runtime` binds those operations to the active actors and interfaces. A decoded action can still depend on a partially implemented game rule.

## Testing

Because the assembly is pure data with no Unity dependency, each format is covered by **EditMode unit tests**
that build a synthetic byte buffer to the documented layout and assert the reader produces the right values —
and, for the trickier walks (objects, sectors), that the read cursor lands exactly where it should. No game data
or Play Mode is needed. Run them from the EditMode tab in the Unity Test Runner.
