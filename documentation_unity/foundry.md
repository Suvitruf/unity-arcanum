# Foundry artwork for Modern

Foundry supplies the walnut, brass, enamel and glass controls for **Modern**. The game has two [skin slots](ui-skins.md). Classic remains the default and reads its artwork from the player's installation. **Options → Modern interface** takes effect on the next load. Modern has its own playable HUD. Its ten standalone windows still use the Classic prefabs.

[Layered Aseprite source](../Art/Foundry.aseprite) · [Atlas PNG](../Assets/_Game/Art/UI/Modern/Foundry/foundry.png) · [Slice manifest](../Assets/_Game/Art/UI/Modern/Foundry/foundry.json)

![Foundry controls and brass icons on the exported atlas](../Assets/_Game/Art/UI/Modern/Foundry/foundry.png)

## Play the HUD

Choose **Options → Modern interface** and reload. The original interface remains available by clearing the same checkbox and reloading. The row at the bottom contains the player's portrait, live health and fatigue, item and ability slots, and shortcuts. Click the portrait to open the character sheet. Followers use the lower left. A maintained spell, a message, the action point bar and the dialogue choices only take space when relevant.

| Control | Effect |
|---|---|
| Menu | Opens the undocked actions, recent actions, item spells when available, the clock, money, fate points and layout controls. A brass light indicates a notification on a hidden button. |
| Panels − / + | Requests one to four columns. The default is three. A fraction shows how many fit out of the requested number. |
| Rows | Tap the number for an individual column to cycle its height. The limit is three rows or two in a short view. A button dims when that column has one row and there are no spare groups for another. |
| Double arrow | Turns a single visible row between keys 1–5 and 6–0. Both sets of digit keys work on either page. |
| Quill | Brings back message history. The upper and lower halves of a message step through it. |

Four groups are available. The first two contain the [ten existing hotkeys](hotkey-bar.md). The third has combat, skills, spells, schematics and rest. The fourth has character, inventory, logbook, map and fate. The HUD places groups across the bottom row first, then adds higher rows. Remaining commands move into Menu. A borrowed window temporarily returns the dock to one row so that items can still be dropped on the hotkeys. The stack quantity prompt takes precedence during a transfer.

The panel preferences are local to the device (`ui.foundry.panels` and `ui.foundry.rows.0` through `ui.foundry.rows.3`). They only reposition existing controls.

## Rebuild the prefab

Use **Arcanum → UI → Modern → Foundry → Build Main HUD** after changing the layout or the named bindings. The [builder](../Assets/Editor/FoundryHudBuilder.cs) starts from the same wired controls as Classic in a temporary scene, replaces the fixed bars and vials, and saves an independent [Modern prefab](../Assets/_Game/Prefabs/UI/Modern/MainInterfaceHud.prefab). It refreshes the skin catalog. Edits to the pixels of a slice with the same name only require an atlas reimport.

The [runtime layout](../Assets/_Game/Scripts/Runtime/UI/FoundryHud.cs) reads the safe rectangle and Android display density. The target slot size is 48 dp where it fits. The hero, buttons and tray frames use the atlas. Portraits, spell icons, items, the clock strip and follower detail still come from the installed game. The existing controllers own actions and keep the same save data. Some secondary trays still use their original local coordinates under a scaled parent.

With Modern selected, check that the HUD comes from the Modern folder, that the visible hotkeys take a click, and that an item can be dropped on them with the inventory open. Then switch back to Classic and check that nothing of Foundry is left.

## Edit and export

1. Open `Art/Foundry.aseprite`. The 2048×1024 RGBA document contains one frame, ten layer families and 213 named slices. Expand the family, then the group named after the control. Its layers isolate surfaces, shadows, fittings, bevels or marks as appropriate. All 538 paint layers are embedded. No external material files are required.
2. Edit the artwork inside the matching slice. Use Aseprite's Slice tool to change bounds and the optional nine-patch center. The center is [local to the slice](https://www.aseprite.org/api/slice#slicecenter). Keep the corners and any studs outside the stretching region. Leave every intended layer visible. Save the document.
3. In Unity choose **Arcanum → UI → Modern → Foundry → Export and Reimport**. This runs [the Lua exporter](../tools/export-foundry.lua) in Aseprite's batch mode, checks a temporary PNG and JSON pair, writes the atlas under `Assets/_Game/Art/UI/Modern/Foundry/`, imports it and checks the resulting subassets. The Console reports the sprite count.
4. Expand `foundry.png` in the Project window. Select a child Sprite by name. Use **Reimport and Verify** from the same menu to validate a checked-out atlas without Aseprite. Keep the two exported files and their Unity metadata together with edits to the master.

The editor looks for a full executable path in the `ASEPRITE` environment variable, then a standard Windows installation, then `aseprite` on PATH. The committed atlas works without installing Aseprite. For a standalone export from the repository root, run the following command with the installed executable.

```sh
aseprite -b Art/Foundry.aseprite --script tools/export-foundry.lua
```

On WSL the executable can be `"/mnt/c/Program Files/Aseprite/Aseprite.exe"`. For a preview outside Assets, insert `--script-param output=Temp/FoundryPreview` before `--script`. Unity automatically imports the exported files on asset refresh. Saving the source outside Assets does not launch a watcher.

## Adding a control

- Put new artwork in its own named group. Create a native slice with a unique lowercase name beginning with a letter. Use letters, digits and hyphens. Slice names are the sprite identifiers. The exporter composites visible layers, so reorganizing layer groups is safe. Unnamed space outside the slices is discarded.
- Keep at least two transparent pixels at the sheet edges and four pixels between slices. The exporter extends each slice's outer texels by two pixels to prevent filtering seams. Never include a neighbor in a slice. Leave transparent pixels inside the bounds of differently shaped states so their anchors stay aligned.
- Keep the sheet within 2048×2048. Empty slices, overlapping bounds, invalid centers, duplicate names and extra frames fail export. To keep prefab references, preserve the atlas .meta GUID and existing slice names when moving artwork. A slice rename needs a reference migration.
- Use `Image.Type.Sliced` for the 124 controls with borders. Keep dimensions above the sum of the opposing borders in the chosen layout scale. Use `Simple` with preserved aspect for emblems and marks. Draw lettering, values and shortcuts separately with TextMeshPro. Give small icons a larger independent touch target.

## Component map

| Family | Sprites | Composition |
|---|---:|---|
| Cases and panels | 8 | Use `window-walnut` for an opaque body or `window-frame` over a custom surface. Nest `panel-inset` for inventory or prose. The dialog, tooltip, dropdown menu and two paper backgrounds have independent slices. |
| Buttons | 28 | Primary, secondary, danger, square, round, tab and reply backgrounds each have normal, hover, pressed and disabled states. Put glyphs above square and round buttons. |
| Forms | 24 | Use `checkbox-*` with a centered `mark-check` or `mark-mixed`. Pair `radio-*` with `mark-radio`. Inputs have normal, focus, error and disabled backgrounds. Add `glyph-down` to a dropdown. Use `row-selected` for the chosen option. |
| Plates and selection | 16 | Title, keycap, count and warning badges, selected tab and reply, focus outline, switch track and knob, selection highlight, caret, key capture and End Turn. |
| Rules and navigation | 36 | Three dividers and 33 small glyphs for navigation, editing, zoom, ordering and other actions. |
| Combat and inventory | 43 | Stretch one `hud-tray` per action group. Add `slot-*` backgrounds, dynamic content and a separate outline. Portrait frames have transparent centers. Compose a gauge from track, clipped fill, glass and frame. AP lamps, poison, fatigue and health are distinct. |
| Clock and maps | 11 | Layer the clock face, hand and hub. Position the hand pivot at its axle in the UI hierarchy. Combine map pins, halo, route, stop, player and zoom glyphs. |
| Brass emblems | 16 | Fixed-size character, inventory, journal, map, schematics, magick, rest, time, combat, defence, fate, inspect, travel, lock, key and notes icons. |
| Scrollers and sliders | 19 | Separate track, fill and thumb. Use the plain stretchable thumb for variable height and overlay `glyph-grip`. The short thumbs have baked grip lines and four states. |
| Books and trim | 12 | Spine, paper tabs, page turns, counter, coins, tooltip heading, message well and toast. |

## Unity integration

The [editor importer](../Assets/Editor/FoundryAtlasImporter.cs) targets only `Assets/_Game/Art/UI/Modern/Foundry/foundry.png`. The JSON uses top-left pixel coordinates. Unity's rectangle starts at `(x, atlasHeight - y - h)` and the border vector is `(left, bottom, right, top)`. The importer derives the sprite ID from its name, registers a dependency on the JSON and uses Multiple sprites, Full Rect meshes, centered pivots, 100 pixels per unit, sRGB, uncompressed RGBA, bilinear filtering, clamp wrapping and no mipmaps.

Modern builders can bind these Sprite subassets directly on the generated prefabs. Keep references out of Classic builders and retain the existing `InterfaceHud` or `BaseWindow` root component for catalog pairing. Portraits, world art, item images, spell contents and localized strings remain data-driven.
