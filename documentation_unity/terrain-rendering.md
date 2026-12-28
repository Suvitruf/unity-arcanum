# Terrain rendering — the `Arcanum.World` assembly

How this project turns a sector's ground-tile grid into rendered geometry. The terrain generator is isolated in its
own assembly so it can be reused by test scenes and shipped as a self-contained slice, independent of the rest of
the game.

For the underlying data — the `.sec` tile list, the tile art-id encoding, and how blend edges and mirroring work in
the original game — see [Data formats](../documentation/data-formats.md) and
[Art & graphics](../documentation/art-and-graphics.md). This page is about the **Unity side**.

## Assembly layout

The Unity code is split so that the lowest, reusable layer doesn't depend on gameplay:

| Assembly | Contents | References |
|---|---|---|
| `Arcanum.Formats` | Pure C# file/format readers — no Unity. | — |
| **`Arcanum.World`** | Unity-side art primitives + the terrain/tile generator. | `Arcanum.Formats` |
| `Arcanum.Runtime` | The full game (world controller, combat, UI, …). | `Arcanum.World`, `Arcanum.Formats`, … |

`Arcanum.World` holds the engine-art primitives every sprite needs — `ArtTextureFactory` (decoded ART frame →
`Texture2D`/`Sprite`), `RuntimeSpriteAtlas`, `IsoProjection` (tile ↔ world position), and `GameDataLocator` (finds
your install's `.dat` files) — plus `TileMapRenderer`, the terrain generator. Pulling these *down* out of the
gameplay assembly is what lets a test scene render real terrain while referencing only `Arcanum.Formats` +
`Arcanum.World`. (A few of these primitives keep their original `Arcanum.Runtime.*` namespaces for now even though
they live in `Arcanum.World`; the assembly boundary, not the namespace, is what matters for the slice.)

## `TileMapRenderer`

The generator is a plain class (not a `MonoBehaviour`) — you construct it with the data it needs and call it per
sector:

```csharp
var tileMap = new TileMapRenderer(vfs, tileResolver, facades, pixelsPerUnit);
var resources = tileMap.RenderSector(terrain, offX, offY, root, baseMaterial, sortingOrder, batch: true);
```

- **`vfs`** — a mounted `DatVirtualFileSystem` (the archives holding the tile + facade art).
- **`tileResolver`** — `TileArtPathResolver`, built from `art/tile/tilename.mes`; maps a tile art-id to its `.art`
  path, including the blend/variant search.
- **`facades`** — optional `FacadeArtResolver` (`art/facade/facadename.mes`); large buildings are stored in the
  tile layer as TIG type 11 and decode to a specific frame rather than a terrain tile.
- **`offX/offY`** — the sector's global tile origin. Only matters when stitching adjacent sectors; a standalone
  sector renders at `(0, 0)`.

`RenderSector` parents its output under `root` and, when `batch` is true, produces a single mesh; otherwise it falls
back to one sprite per tile via a caller-supplied `PlaceTileDelegate` (so the host keeps control of depth/Z order).
Keep the returned resource handle with the sector. Call `resources?.Dispose()` when
retiring its root. The handle owns the generated mesh, material and atlas. The pictures of the
tiles are shared by all sectors and live with the renderer, as palette indices of one byte a pixel.

`BlendMisses` / `BlendMissSamples` expose the tiles whose every blend variant was missing (they fell back to the
base tile) — a diagnostic for terrain coverage.

### The batched mesh

The in-game path (`batch: true`) builds **one mesh per sector** instead of 4096 GameObjects:

1. Collect the sector's **distinct** tile pictures and write them into one `Texture2D` atlas. The colours are looked up on the way, so a tile never has a texture of its own. Tiles of different sizes go through `PackTextures`.
2. Emit one quad per tile, UV'd into the atlas and laid around `IsoProjection.TileToWorld`, the middle of the tile and the point where things stand on it. The hotspot of the tile art is not used, as in the original. **Mirror-edge tiles** (the flip edges that reuse a canonical neighbour drawn horizontally swapped) are handled by swapping the quad's U coordinates — no separate texture.
3. Order the quads **back-to-front by isometric depth** (`x + y`) so the diamond tile edges overlap correctly
   within the single transparent mesh.
4. Give every vertex a white colour and, as the third texture coordinate, the kind of its tile (indoors or outdoors). The ground shader multiplies by the first and chooses the light by the second, see [Light and shadows](lighting.md).

The result is one draw call per sector. Terrain does not use the shared runtime sprite atlas: each tile is packed into the *mesh* atlas instead.

For individual textures, `ArtTextureFactory` expands palette indices directly
into the first mip of an RGBA32 texture via `GetPixelData<Color32>`. After `Apply` the
texture lives on the graphics card only, unless the caller asks for `keepsPixels` because
it reads the picture again, as the mouse pointer does with the icon it carries.
The borrowed view lasts only through the write. It must never be cached across
`Apply` or a texture resize. Palette index zero stays transparent, and empty
frames get a cleared, nonzero-sized texture. The optional shared sprite atlas
still accepts a separate managed pixel array for each packed rectangle.

## Streaming in the game

`ArcanumSectorDemo.StreamLoop` asks for sectors around the player's current tile. The game
scene requests a 3×3 square and retains another ring of previously loaded sectors to make
reversals cheap. Crossing an edge can request three more sectors. Crossing a corner can
request five. The renderer receives each sector separately.

On threaded builds the game preloads stored archive payloads for `.sec` files and
`art/tile/` during startup, up to 16 MiB. Loose overrides retain priority. The cache
stores bytes, so it avoids reopening archive streams while keeping the cost of inflation
and decoding separate. Other files and entries outside the budget use normal reads.
Single-threaded WebGL uses the synchronous reader.

On a plotted route the controller looks ahead up to 32 path steps. The streaming loop
can prepare up to five missing sectors for the next square. A worker parses immutable
records. The main thread warms tile pictures and builds inactive scenery in slices of
about 2 ms. A change of direction discards obsolete layers. Only an actual request can
register scripts, activate objects or publish collision data.

`SectorLoader.Load` checks the path, mount generation and overrides before reusing a
prediction. On a miss it prepares the requested data first. It reserves a handle,
registers scripts and builds terrain. The remaining stages publish static objects,
roofs, lights, blocking and mobiles. The sector becomes walkable after the mobile stage.
Saved items follow. A reserved handle alone does not establish
walkability. The same loop serializes jumps and retires up to one sector per frame.

Terrain resolution caches the selected picture by packed ID. Mount changes invalidate
those choices. Loose art disables advance warming and forces a fresh choice on each
build. All 4,096 cells share reusable geometry buffers. A complete grid uses one
precomputed draw order. A grid with missing cells sorts its remaining indices to
preserve the original ordering of ties. Packing and uploading the atlas still happen
on the main thread. The time limit between records cannot interrupt a single decode,
atlas build, activation or retirement.

In the Unity Profiler, expand `Arcanum.Sector.Terrain` into `ResolveTiles`, `PackAtlas`
and `Mesh`. Trace `Read`, `ParseObjects`, `WarmTiles`, `Objects`, `Publish`, `Mobiles`
and `Unload` in surrounding frames. The markers use the `Arcanum.Sector.` prefix.
Some work now precedes the crossing. Include those frames and delayed destruction
when comparing runs. Use the same route, camera scale and party size for the Editor and a standalone development build.

Compare `gc` (bytes allocated during a frame) with `heapUsed` and `heapReserved`
(bytes at a point in time). A large allocation and the subsequent pause can be many
frames apart. Use the main-thread `GC.Collect` and `GarbageCollector.CollectIncremental`
samples to locate pauses. They can overlap. Capture allocation stacks in a separate
run and include the Editor timeline when investigating Editor UI overhead.

## Bogs and sewers

Tiles with the flag *sinkable* change how the things on them are drawn (see [Shallow water](../documentation/art-and-graphics.md#shallow-water)). `ShallowWater` belongs to the loaded map. It is told of everything that is placed on a tile, keeps the flag of the object up to date, and hands the material of whoever stands in water two values: how far down the picture goes and how much of it is under the surface. `WorldSprite.shader` does the rest.

The `Transform` stays where it was, so walking, sorting and reach are not touched. Code that needs the place where the picture is seen, such as a click or a label, should ask for `WorldObject.PictureBounds` and not for `View.bounds`.

## Where it's used

- **The game** — `ArcanumSectorDemo` constructs one `TileMapRenderer` and calls `RenderSector` for each streamed
  sector, passing its lit material and a placement delegate for the fallback path.
- **The test scene** — `TileMapDemo` (`Scenes/TestTerrain`) loads a single real sector and renders it through the
  same `TileMapRenderer`. See [Test scenes](test-scenes.md).
