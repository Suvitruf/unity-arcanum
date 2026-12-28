# Gameplay options and compatibility

The title screen uses the selected options for a new character. Loading an existing character restores `CharacterSaveData.Gameplay`. The fields below are in `Runtime/Saves/GameplaySettings.cs`. Key bindings, volume, the [interface skin](ui-skins.md) and the window size are separate preferences. Options → Display chooses the resolution and fullscreen on desktop players. `DisplaySettings` keeps the choice in `PlayerPrefs` and applies it at startup.

| Field | Default | Effect when enabled |
|---|---|---|
| `AlwaysRun` | Off | Run by default. Control reverses the movement choice. |
| `AutoAttack` | On | Repeat attacks in real time. |
| `CombatTaunts` | On | Allow companion comments on critical results. |
| `FollowerSkills` | On | Use a qualified party member for locks and trap disarming. Hold Control to act personally. |
| `GroundItemLabels` | On | Reveal loose item names with Alt or the left trigger. |
| `ExtraCombatHud` | Off | Add health bars, initiative and controls to the classic display. |
| `CreditScriptedKills` | Off | Give the triggering character credit for scripted kills. |
| `QuestNotices` | Off | Show floating quest, experience and recruitment notices. |
| `PlayerMapNotes` | Off | Allow writing and editing map notes. |
| `WorldMapZoom` | Off | Enable mouse wheel zoom on the world map. |
| `WideMapLens` | Off | Widen the map lenses and smooth the overland image when scaled. |

## Other differences from the original

- Dialog supports number keys for replies. Dragging with the right mouse button pans maps. Clearing a spell or skill from the hotkey bar persists across loads.
- Arm and leg attacks show the cursor matching the chosen body part. A destroyed leader releases direct followers, preserving their own groups. Idle animations can resume after a pause or a reload.
- Removing a waypoint rebuilds the next leg. Detours skip the stale direction byte found in the original path buffer. Encounter parsing retains the limits after a misspelled creature field.
- Item services charge for the selected item and show a refusal when funds run out. Party payments collect each member's available gold up to the remaining balance.
- The Illuminated Decoy schematic corrects the shipped product ID only when the original erroneous value is present. The script action for opening a schematic book is available to modules. The shipped follower dialog uses its own book action.
