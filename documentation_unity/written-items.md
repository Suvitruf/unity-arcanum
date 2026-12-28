# Written items and the newspaper page

How this reimplementation shows books, notes, telegrams, plaques and newspapers, and how the newspaper
page is typeset at runtime with the original game's bitmap fonts. For the original game's layout rules
— rectangles, fonts, line breaking, the filler articles — see
[`documentation/world-maps-quests.md`](../documentation/world-maps-quests.md#the-newspaper-page).

## The short version

A newspaper is not an image. When the reading window opens, the page is laid out from the text of
`mes/gamenewspaper.mes`, each glyph is copied out of the game's font art into one transparent 800×400
texture, and that texture is shown over the blank sheet art. The result matches the original line for
line, because the line breaking and the column flow are ports of the engine's own routines and the
glyphs are the engine's own pixels.

Newspapers are the only written type drawn this way so far. Books, notes, telegrams and plaques use the
same window but still render their text with TextMeshPro stand-in fonts.

## Pipeline

```
gamenewspaper.mes ──► NewspaperLayout.Draw ──► (font, char, x, y) per glyph ──► TigTextCanvas ──► RawImage
                            │                                                        ▲
                            └── TigFontLayout (line breaks, measuring)               │
interface art (fonts) ──► TigFont (metrics + coverage) ──────────────────────────────┘
```

| Step | Type | Assembly | Role |
|---|---|---|---|
| Layout | `NewspaperLayout` | `Arcanum.Formats` | The page: the two masthead tables, the headline rectangle and the four columns, the article flow and the filler loop. Emits one callback per glyph and draws nothing itself |
| Text engine | `TigFontLayout` | `Arcanum.Formats` | The engine's text routines: `LineBreak`, `MeasureHeight`, `MeasureLine`, `Write`, and `Paragraph` (fit a paragraph into a rectangle, or the longest beginning that fits) |
| Font | `TigFont` | `Arcanum.Formats` | Wraps one interface art as a font: character → frame, pen advance, line height, and the coverage of each palette index |
| Surface | `TigTextCanvas` | `Arcanum.Runtime` | A `Color32` buffer behind a point-filtered `Texture2D`; `DrawGlyph` blits one glyph in a given ink colour |
| Window | `WrittenWindow` | `Arcanum.Runtime` | Opens on a written item, picks the background, and for a newspaper runs the pipeline and assigns the texture |

The layout and text code is pure C# with no Unity dependency. It depends on a font only through
`ITigFontMetrics` (width, height and advance of a character), so it is unit-tested with synthetic fonts
and can be run headless.

## Step by step

1. **Opening.** Using a written item calls `ArcanumSectorDemo.UseItemOnObject`, which opens `WrittenWindow` with
   the item's subtype and its text start line — for a newspaper, the issue number. The Vendigroth Times is
   chosen by the item's prototype. `WrittenWindow.Open` loads the matching `.mes` file once and caches it.
2. **Fonts.** `UiSpriteProvider.GetInterfaceFont(artNum)` resolves the art number through
   `art/interface/interface.mes`, reads the `.art` file from the installed game and wraps it in a
   `TigFont`. Fonts are cached per art number. A missing art yields `null`: a masthead element or the
   headline in that font is skipped, and the column flow stops at the first paragraph that needs it.
3. **Layout.** `NewspaperLayout.Draw(mes, issue, vendigroth, fonts, sink)` walks the page in the engine's
   order — masthead, headline, article paragraphs, fillers — and calls `sink(font, character, x, y)` with
   the top-left corner of every glyph frame, in window pixels. Each paragraph's font and alignment come
   from its text prefix (`WrittenText.ParsePrefix`).
4. **Drawing.** The window's sink is `TigTextCanvas.DrawGlyph`. For each pixel of the glyph frame it looks
   up the coverage of the palette index (the red channel of the palette colour, index 0 empty) and writes
   the ink colour — pure black for print — with that coverage as alpha. Where glyphs overlap, the higher
   coverage wins. Glyphs are clipped to the surface.
5. **Showing.** `TigTextCanvas.Apply` uploads the buffer; the texture goes to the `NewsGroup/Page`
   `RawImage`, which covers the whole window 1:1 above the sheet art. Point filtering keeps the glyphs as
   sharp as in the original.

The page is composed once per `Open`, not per frame. The canvas is created on first use, reused for later
papers and destroyed with the window.

## The window prefab

`Assets/Editor/WrittenUiBuilder.cs` generates `Prefabs/UI/Classic/WrittenWindow.prefab`
(menu **Arcanum/UI/Create Written Window Prefab**). Points worth knowing:

- **Position.** The original window is 800×400 at screen y = 41, between the two interface bars. Window
  roots here are parented to a small space centred on the 800×600 screen, so the builder anchors the root
  at the centre with its pivot at the top edge and offsets it by 300 − 41. `BigWindowFrame.Apply` does
  this for every window of that kind (the character sheet, the inventory, the logbook and the schematics
  use the same rectangle).
- **The lens.** The sidebar art has a keyed hole. A `RawImage` with a `LocalMapView` behind it shows a
  live, half-scale view of the area around the player, under the ring art; clicking it closes the window.
- **The page.** `NewsGroup/Page` is the `RawImage` the newspaper texture is assigned to. It has no texture
  in the prefab — no game art is baked into the project.

## Checking it

Run `TigFontLayoutTests` for line wrapping and measurement. In Play Mode, read a note, a book and a newspaper. Check page breaks, navigation, body text and the last visible line at different display scales.
## Reusing the text engine

`TigFontLayout` and `TigTextCanvas` are not specific to newspapers. Any text the original draws with a
bitmap font can be reproduced the same way: get the font with `GetInterfaceFont`, lay the text out with
`TigFontLayout.Write` or `Paragraph`, and blit through a canvas of the right size. The remaining written
types are the first candidates; a book additionally needs the engine's page-splitting routine, which
breaks a paragraph across two pages.
