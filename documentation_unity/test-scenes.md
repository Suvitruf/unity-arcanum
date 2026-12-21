# Test scenes & game-data setup

This project runs on the **original Arcanum's own data files** — it bundles none of them, so the first thing any
scene needs is to know where your installed game lives. This page covers that setup and the **test scenes** that
exercise one subsystem at a time.

## Pointing at your Arcanum data

For gameplay, open `Assets/_Game/Scenes/DataBoot.unity`. Select the install folder when prompted. The data gate validates the archives and starts `ArcanumSector.unity`. Keep both scenes enabled in that order in the build profile.

For the individual galleries, set **Data Roots** on the existing `Assets/_Game/Configs/Resources/GameDataConfig.asset`. Use the directory containing the archives or its parent if that directory is named `Arcanum`. Keep local path changes out of commits. With **Search Common Locations** enabled you can also use the ignored `GameData/` directory in the project root.

The minimum set for the game is `arcanum1.dat`, `arcanum2.dat` and `modules/Arcanum.dat`. Include `arcanum3.dat` and `arcanum4.dat` from your installation when available. Preserve the module folder when setting up the galleries.
## Inspecting a gameplay session

For a complete startup listing of spells, visual effects, races and backgrounds,
enable **Log Data Catalogs** on `ArcanumSectorDemo` before loading the world.
Leave it off during performance measurements. Each entry can add its stack
to the Editor log and the Unity Search index. Data loading and missing-file
diagnostics work with either value.

## Test scenes

Test scenes exercise **one subsystem in isolation** — handy for eyeballing a feature, catching regressions, and
shipping a small self-contained slice. Each is a single **driver `MonoBehaviour`** on an otherwise empty scene:
press Play and it mounts the data (via `GameDataLocator`), builds its content, and frames the camera itself. No
manual scene wiring.

**Their interface.** A test scene builds whatever it shows on screen in code, with two small helpers:

- `PlainUi` (`Assets/_Game/Scripts/Runtime/UI/`) — a UGUI kit with no art: a canvas, panels that stack their
  children in a column or a row, labels, buttons, toggles, text fields, scrolled lists. It also makes the event
  system an empty scene lacks. So a scene needs no prefab, sprite or font set up by hand, and its buttons work
  with a mouse, a touch screen and (later) a controller like the game's own. The developer panels, the name
  label at the pointer and the data screen shown before the game use the same kit.
- `WorldLabels` (`Assets/_Game/Scripts/Runtime/Demo/`) — text that follows a point of the world: the name under every cell of a gallery. A label keeps
  one size on screen whatever the zoom.

Input goes through `GameInput` like everywhere else (see [controls.md](controls.md)): the pointer's primary button
drags a view, the wheel zooms it.

### Character art gallery — `Scenes/TestCharactersArt`

Driver: **`CharacterArtGallery`**. Renders every **player race × gender** as a grid of critter sprites, each a
small **turntable**: it turns through all eight isometric facings and plays the idle animation, so you can check a
character from every side. Labels under each cell name the race and gender.

It's built straight from the game's own art pipeline — the critter art-id is assembled from race/gender/equipment
bits, resolved to a `.art` file, and decoded to sprites — so the grid doubles as a check on the **paper-doll
composition** and its documented fallbacks: female critter art exists only for the **human** body (a non-human
female falls back to the race's male body), and the small races share the **halfling** body.

Inspector knobs (serialized fields): the archive to read, starting facing and
turntable speed, the **armour**/**weapon** codes (e.g. armour `0` = the base "UW" body, which shows race/gender
most clearly), pixels-per-unit, and the grid spacing.

Open the scene, make sure your data is configured (above), and press Play.

### Tile gallery — `Scenes/TestTiles`

Driver: **`TileGallery`**. Reads the tile-name table (`art/tile/tilename.mes`), takes the unique terrain codes
across its four buckets (outdoor/indoor × flippable/non-flippable), and shows each terrain's **base tile** as a
labelled grid. It's a quick way to confirm that every terrain type **resolves and decodes**, and to spot any that
are missing a base tile — the Console logs `TileGallery: N terrain types (M without a base tile)`, and a missing
one appears as an empty labelled cell.

A "base tile" is the non-blended, full tile of a terrain (engine `<name>bse0a` — edge 0, variant a); the blended
edge/corner variants that stitch two terrains together aren't shown here. Inspector knobs (all `[SerializeField]
private`): the archive to read, the column count, cell size, and pixels-per-unit.

As with the character gallery, configure your data and press Play.

> The gallery shows each terrain's base tile in isolation. To see **real, blended terrain** assembled the way the
> game draws it, use the terrain demo below — it runs the actual in-game generator over a real sector.

### Object art gallery — `Scenes/TestObjects`

Driver: **`ObjectArtGallery`**. Browses the **static-object art tables** in one place, stacked as labelled
sections you fly over with a free camera: **walls** (one base piece per `art/wall/structure.mes` entry),
**doors** and **windows** (`art/portal/portal.mes` — animated, so doors actually swing), **containers**
(chests, barrels, …), **roofs**, **facades** (one representative piece — a facade frame is the 78×40 sliver
the engine draws per tile, not the whole building), and **scenery** (the biggest table; toggleable).

![The doors section, swinging through their frames](https://cdn.arcanum.aapanasik.com/github/demo-doors.gif)

Every entry is enumerated from your install's own name tables and decoded, so this doubles as a coverage
check: an art that fails to resolve or decode shows as a ✗-labelled empty cell, and the Console logs each
section's `decoded / missing` counts. Oversized sprites are scaled down into their cell so tall trees and
wide pieces don't bury the grid.

Controls: **WASD/arrows** or **middle/right-mouse drag** to pan, **scroll** to zoom, **L** toggles the
per-cell labels (they also auto-hide when zoomed far out; section headers always show). Inspector knobs:
columns, cell size, a per-section cap (`MaxPerSection`, 0 = everything — anything dropped is logged), and
the scenery toggle.

### Terrain / sector demo — `Scenes/TestTerrain`

Driver: **`TileMapDemo`**. Loads one real Arcanum **sector** (a 64×64 patch of the world, a `.sec` file from the
module archive) and renders its ground layer through **`TileMapRenderer`** — the *exact* terrain generator the full
game uses. So unlike the gallery, this exercises the whole path end-to-end: tile art-ids resolved through the
blend/variant routing, the mirror-edge tiles (the flip edges that reuse a canonical tile drawn horizontally
swapped), facade tiles (large buildings stored in the tile layer), and the **batched mesh** — all 4096 tiles packed
into one atlas + one draw call, depth-ordered so the diamond edges overlap correctly. Drag to pan, scroll to zoom;
the Console logs the tile count and any blend misses.

![Switching sectors live with the Sector Browser](https://cdn.arcanum.aapanasik.com/github/test-scene-terrain.gif)

See [terrain rendering](terrain-rendering.md) for the renderer shared by the gallery and the game. The Inspector controls the two source archives, the sector path, the **Batch Terrain** toggle (off = one `SpriteRenderer` per tile, the
heavy fallback), pixels-per-unit, and the background colour.

Configure your data and press Play.

#### Switching sectors — the Sector Browser

You rarely want to hand-type sector paths. The `TileMapDemo` inspector has a **Browse sectors…** button that opens
a **Sector Browser** window (as shown above):

- It enumerates every `maps/<name>/<id>.sec` in the demo's module archive and lists them with a **search** box —
  type part of a map name to filter (e.g. `bates`, `shrouded`). **Refresh** re-scans.
- Each row has a **Load** button; the currently rendered sector is highlighted and marked `◀ current`.
- In **Play mode**, Load renders the picked sector immediately and re-frames the camera — so you can walk the whole
  world's terrain a sector at a time without leaving Play. In **edit mode**, Load just writes the choice to the
  **Sector Path** field (it renders on the next Play).

Under the hood the archives are mounted once and the resolvers/sprite caches are reused, so switching sectors is
fast. The browser is editor-only (`TileMapDemoEditor` + `SectorBrowserWindow` in the `Arcanum.Editor` assembly); the
runtime `LoadSector(path)` method it calls is public, and `TileMapDemo` also has its **own** in-scene sector list
(the "Sectors" button, top-left in Play/builds: a search field and the first 200 matches) so you can switch sectors
without the editor window.

#### Running in a browser (WebGL) — bring your own data

A browser has no access to your disk, so `GameDataLocator` can't find the install; instead the player supplies
their own `.dat` files at runtime. In a WebGL build, `TileMapDemo` shows an **upload gate**: a "Choose .dat files…"
button that opens the native file picker. Pick at least **arcanum2.dat** (tile art) and **Arcanum.dat** (from the
install's `modules` folder — the maps). The `ArcanumFileUpload.jslib` bridge writes them into the browser's virtual
filesystem under `/arcanum/`, `TileMapDemo` mounts them with the normal `MountFile`, and the sector browser + render
proceed exactly as on desktop. **Nothing is uploaded to a server** — the bytes stay in the player's browser (they
live once in the WebGL heap; `DatArchive` streams entries from there, so it isn't double-copied). Never bundle or
host the `.dat` files — they're copyrighted; the upload-your-own-copy model is the point.

In the **WebGL-platform editor** the upload gate is skipped and `GameDataLocator` reads your install directly, so
you can test the whole flow in-editor before building. Two build gotchas for GitHub Pages hosting: enable
**Decompression Fallback** (or set Compression = Disabled) in Player Settings → WebGL → Publishing, since Pages
can't set the `Content-Encoding` headers Brotli/Gzip need; and add a `.nojekyll` to the published output.

### Dialog & script test bench — `Scenes/TestDialogs`

Scene: **`Scenes/TestDialogs`** (driver **`DialogScriptGallery`** on a single GameObject). A standalone conversation runner that wires the real `Arcanum.Formats.Dialog`
and `Arcanum.Script` assemblies with **no world dependency** — so it's both a way to eyeball any NPC's dialog and
the smoke test for those layers before a release.

Enter an NPC's **dialog number** (Virgil = `1324`) and press **Talk**. It runs that NPC's `SAP_DIALOG` script
through the real VM, whose `SAT_DIALOG` action decides which dialog line to open — exactly the engine flow (talking
runs the script, the script picks the branch) — then opens the conversation. Click options to walk the tree; on
end it resumes the `SAP_DIALOG` script (the response-number hand-off), which may open a follow-up line.

The value is the **live, editable game-state** on the left — everything a `.dlg` test reads or effect writes:
Intelligence (the IQ gate), PC gender (gender gate + speech variant), race, gold, alignment, persuasion, NPC
reaction, **met-before** and **following** toggles, and quest/flag setters. Change any value and the option list
re-filters instantly, so you can *see* a gate open or close. The right panel shows the conversation and a running
**trace** — which conditions the SAP_DIALOG script evaluated and which effects each pick fired (`qu 12 → 3`,
`re +5`, `jo (NPC joins)`, …). Effects mutate the same store the conditions read, so it stays coherent.

**Decode** dumps the `SAP_DIALOG` script's entries in readable `if <condition> THEN <action> ELSE <action>` form —
the quickest way to understand why a conversation opened where it did (e.g. Virgil's chain of "if special state →
special dialog" checks ending in the unconditional first-meeting line).

World side-effects that need the full game (teleport, spawn, real combat) are logged rather than performed — this
is a pure logic bench. Configure your data and press Play (it defaults to Virgil).

#### Picking a dialog — the Dialog Browser

You rarely want to hand-type dialog numbers. The `DialogScriptGallery` inspector has a **Browse dialogs…** button
(also at **Arcanum ▸ Test ▸ Dialog Browser**) that opens a searchable window listing every `dlg/*.dlg` in the
install by number and name. Type part of a name (`virgil`, `merchant`) or a number to filter; in **Play mode** the
**Talk** button opens that dialog in the running bench immediately (the currently-open one is marked `◀ open`). The
list works in edit mode too — only Talk needs Play. Dialogs are enumerated straight from the archives, so no extra
configuration beyond your game-data path.

### Spell gallery

Open `Assets/_Game/Scenes/TestSpells.unity` to inspect spell visuals against the installed data. Check flight, impact and sustained effects in the game as well.

## Running tests

Open **Window → General → Test Runner**, select **EditMode** and choose **Run All**. Tests use synthetic inputs and temporary profiles. They do not require a local game installation.

For a gameplay check, start from `DataBoot`, create a character, talk to a companion and open the inventory. Save in a separate manual slot, change maps and reload. Check the party, items and journal before entering combat.
