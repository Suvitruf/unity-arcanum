# The schematic book and the message window

The rules are the original's — see [`documentation/crafting.md`](../documentation/crafting.md) and
[`documentation/message-window.md`](../documentation/message-window.md). This page says where they
live in the Unity project.

## The pieces

| Part | Type / member | File |
|---|---|---|
| The schematic records | `SchematicTable`, `SchematicInfo` | `Formats/World/SchematicTable.cs` |
| The book: pages, readiness, the answers | `CraftingWindow` | `Runtime/UI/CraftingWindow.cs` |
| Opening the book, the search of the pack, the combine step | `ArcanumSectorDemo` (`ToggleSchematicUi`, `StartSchematicUi`, `FindCraftComponent`, `CraftSchematic`) | `Runtime/World/ArcanumSectorDemo.Schematics.cs` |
| Degrees, the buy rule, expertise | `Advancement` (`TryRaiseTechDegree`, `TechLevelPct`) | `Runtime/Character/Advancement.cs` |
| Learning a paper | `ArcanumSectorDemo.ReadWrittenItem` | `Runtime/World/ArcanumSectorDemo.cs` |
| An engine button: frames by state, the two sounds, press and release | `UiArtButton` | `Runtime/UI/UiArtButton.cs` |
| The message window's memory: kept messages, the hint rule | `HudMessageLog`, `HudMessage`, `UiMessageKind` | `Runtime/UI/HudMessage.cs` |
| The message window on the screen | `HudMessageWindow` | `Runtime/UI/HudMessageWindow.cs` |
| Sending a message; the wording of each kind | `InterfaceHud.ShowMessage`, `ArcanumSectorDemo.ShowHudMessage` / `ShowHudWarning` / `ShowHudText` and the `…Message` builders | `Runtime/UI/InterfaceHud.cs`, `Runtime/World/ArcanumSectorDemo.Messages.cs` |
| The prefabs | `CraftingWindowBuilder`, `InterfaceHudBuilder.AddMessageWindow` (menu *Arcanum → UI*) | `Assets/Editor/` |

## The book

`CraftingWindow` is a big window like the inventory or the logbook: one is up at a time, and it opens
through `ArcanumSectorDemo.ReturnToMainMode`, which closes the others and drops a spell, a skill or an
item being aimed. `ToggleSchematicUi(crafter, viewer)` is the engine's one entry; the bar's button and
the key pass the player twice, the dialog action `su` passes the NPC and the player.

The window keeps the page list of the current tab and view (`RebuildPages`) and draws it (`Render`).
`Render` also works out the *readiness* — ready, items missing, expertise missing — and COMBINE acts
on what the last drawing found, as in the original.

The buttons are `UiArtButton`s rather than Unity `Button`s, because the original's windows tell a
press from a release: the arrows, the tabs and the Learned / Found pair act as the button goes down,
COMBINE as it comes up. A tab is a radio button: `SetLatched` holds the current one on its pressed
frame, and a latched button does not report a press. The art's frame for a state comes from
`UiSpriteProvider.GetButtonSprite`, which applies the engine's rule that a frame the art lacks is
frame 0.

The pictures of the disciplines are glyphs of two of the engine's fonts;
`UiSpriteProvider.GetGlyphSprite` cuts one out as a sprite. The lens in the corner is a
`LocalMapView` — a second camera rendering into the hole of the book's art.

### Combining items

`CraftingWindow` checks the current crafter's expertise and ingredients when drawing the page. `ArcanumSectorDemo.CraftSchematic` searches that inventory again on release. A companion may have equipped a weapon since the page was drawn. If a component has become unavailable, the book redraws and spends nothing. `FindCraftComponent` respects the order of alternatives and the inventory list. `InventoryTransactions.SetLocation` moves a manually repositioned item to the end of the list. `SchematicInfo.ProductFor` maps the selected alternatives to a product for both crafting and diagnostics.

The method records the crafter's tile before running destruction scripts. `TryCreateItemFor` reports whether creation succeeded, even when pickup was refused or a stack merge consumed the new instance. A missing icon uses the one-cell footprint. A missing product prototype stops the batch after consumption. The book clears its diagnostic answer on each press and preserves the HUD's message history. When only part of a batch fits, the remaining items stay in the world and the player can read the inventory warning one entry behind the success message.

## The message window

`InterfaceHud.ShowMessage(HudMessage)` is the one way in:

- a **hint** (`HudMessageLog.IsHint`) is drawn only if the log allows it — more than three seconds
  after the last kept message — and only while the message tab is in front;
- any other kind is **kept**: `HudMessageLog.Keep` stores it, the spell and skill trays give way,
  `HudMessageWindow.Draw` lays it out and the sound of its kind is raised.

`ShowText` draws a plain centred string; `SetRollover` draws the description of the thing under the
pointer and, given nothing, wipes the window. Nothing is wiped by time.

A sender does not hand over a string but a `HudMessage` — the kind, and the rows already put into
words. The world builds the ones that need its tables (`SchematicMessage`, `TechMessage`,
`DegreeMessage`, `LevelMessage`, `BlessCurseMessage`, `PrintedMessage` for a script's line);
`HudMessage.Plain(kind, text)` covers an exclamation or a hint. To add a message, pick the kind the
original sends it as — `ShowHudWarning` for an exclamation, `ShowHudMessage(UiMessageKind.Feedback, …)`
for a hint.

## Who an NPC is

An NPC's race, class and gender are effects on its object (`WorldObject.AuthoredEffects` /
`AuthoredEffectCauses`, read from the prototype and the placed object). `WorldObject.EnsureCritter`
lays them on when it builds the critter, through `WorldObject.AuthoredEffectFactory`, which the world
sets once `rules/effect.mes` is read. They are marked `Effect.IsAuthored` and are not written to a
save — the next build lays them on again. Everything else on a critter is saved
(`SpellSaveMapper.CaptureEffects`), including what an item's script laid on, which is how a technical
manual's expertise survives a load.

## Checks

`SchematicTableTests`, `SchematicUiTests`, `HudMessageLogTests` and `AuthoredEffectsTests` run in EditMode. They cover parsing, matching, expertise, item creation, transfer and script vetoes, notifications and the message history.

In Play Mode, select a schematic with components in the player’s pack. Combine it, then repeat with a companion who has the necessary expertise. Verify which pack lost each component and received the product. Repeat with a full pack and inspect the message history for the reason the action was refused.
