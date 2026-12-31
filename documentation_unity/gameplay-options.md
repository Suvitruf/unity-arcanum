# Gameplay options and compatibility

The title screen uses the selected options for a new character. Loading an existing character restores `CharacterSaveData.Gameplay`. The fields below are in `Rules/Saves/GameplaySettings.cs`. The options are on the pages **Options** and **Display**.

| Field | Default | Effect when enabled |
|---|---|---|
| `AlwaysRun` | Off | Run by default. Control reverses the movement choice. |
| `AutoAttack` | On | Repeat attacks in real time. |
| `CombatTaunts` | On | Allow companion comments on critical results. |
| `FollowerSkills` | On | Use a qualified party member for locks and trap disarming. Hold Control to act personally. |
| `GroundItemLabels` | On | Reveal loose item names with Alt or the left trigger. |
| `ExtraCombatHud` | Off | Add health bars, initiative and controls to the classic display. |
| `Difficulty` | Normal | Scale the experience, the skills and the damage of the player's character. |
| `AutoSwitchWeapons` | Off | Take the best weapon of the pack when the one in hand breaks, is knocked away or has no ammunition left. |
| `ViolenceFilter` | Off | Everybody dies by the ordinary fall and leaves no blood. |
| `CreditScriptedKills` | Off | Give the triggering character credit for scripted kills. |
| `NoLevelLimit` | Off | Go on gaining levels after 50. See [saves](saves.md). |
| `FollowerSchemes` | Off | Choose the level scheme of a companion on the companion's sheet. |
| `QuestNotices` | Off | Show floating quest, experience and recruitment notices. |
| `PlayerMapNotes` | Off | Allow writing and editing map notes. |
| `WorldMapZoom` | Off | Enable mouse wheel zoom on the world map. |
| `WorldViewZoom` | On | Zoom the view of the world in whole steps with the wheel, a swipe or the keys `=` and `-`. Off gives the one scale of the original. A profile saved while the default was off keeps it off. |
| `WideMapLens` | Off | Widen the map lenses and smooth the overland image when scaled. |
| `ProjectedShadows` | Off | Creatures, houses, trees and posts cast shadows by the sun, creatures also by lamps. See [lighting](lighting.md). |
| `SmoothDaylight` | Off | Change the daylight by the minute in place of once an hour. |
| `SmoothRoofs` | Off | Fade [roofs and near walls](roofs-and-walls.md) in and out. |

Preferences of the machine are kept in PlayerPrefs, not in the save: the key bindings, the volumes, Brightness, the [interface skin](ui-skins.md), [whose letters draw the texts](ui-skins.md#the-originals-fonts), the [language](languages.md), the duration of texts and the choice for [touch screens](controls.md#touch-screens). The Display page also sets the resolution and full screen. `ScreenModes` applies them with Unity's own preference, so the window opens as it was left.

## Other differences from the original

- Dialog supports number keys for replies. Dragging with the right mouse button pans maps. Clearing a spell or skill from the hotkey bar persists across loads.
- Arm and leg attacks show the cursor matching the chosen body part. A destroyed leader releases direct followers, preserving their own groups. Idle animations can resume after a pause or a reload.
- Removing a waypoint rebuilds the next leg. Detours skip the stale direction byte found in the original path buffer. Encounter parsing retains the limits after a misspelled creature field.
- Item services charge for the selected item and show a refusal when funds run out. Party payments collect each member's available gold up to the remaining balance.
- A door without pictures to open does not hold up those who walk through it.
- Missiles whose path the original loses arrive. A missile that a critical miss turns on its thrower hits the thrower.
- With a spell or an item being aimed, the thing that lights up under the pointer is the one that would be hit. The original describes the picture on top, whatever the aim takes.
- Everybody who stands in shallow water is drawn wet, also those the map was saved with.
- A save that fails is reported, and a damaged one gives way to the one before it.
- A save names the archives it was played with, and Load Game says when they differ from those of now.
- The title has an entry for [mods](mods.md). An `arcanum*.dat` or a patch that cannot be opened is left out and named at the title.
- The Illuminated Decoy schematic corrects the shipped product ID only when the original erroneous value is present. The script action for opening a schematic book is available to modules. The shipped follower dialog uses its own book action.

## Corrections to the game data

The installed game is never changed. A few records of the English 1.0.7.4 data contradict the game itself: a quest that cannot be finished, a reward that is paid twice, a description that names another number than the item has. The loaders replace these records in memory. `RetailTextCorrections`, `RetailDialogCorrections` and `RetailScriptCorrections` under `Assets/_Game/Scripts/Formats/` hold the complete list, each with the original value. A record is only replaced while it reads exactly as in that version, so a translation or a mod keeps its own data.
