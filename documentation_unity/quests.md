# Quests

Quests follow the original engine's rules exactly: a record per character, a separate global state
per quest, and a fixed set of side effects when a record changes. How the original works is described
in [`documentation/world-maps-quests.md`](../documentation/world-maps-quests.md#quests--the-journal);
this page says where each part lives in the Unity project and how to test it.

## The pieces

| Part | Type | File |
|---|---|---|
| Quest tables (XP levels, alignment, `Q:` dialog banks, journal texts) | `QuestLog` | `Formats/Quest/QuestLog.cs` |
| A character's records and the rules for changing them | `QuestJournal` | `Formats/Quest/QuestJournal.cs` |
| The global state of every quest | `QuestGlobalStates` | `Formats/Quest/QuestJournal.cs` |
| What a change asks the game to do | `QuestSetResult` | `Formats/Quest/QuestJournal.cs` |
| The player's story (wraps the journal, raises `QuestChanged`) | `CharacterStory` | `Rules/Character/PlayerCharacter.cs` |
| The game's global states | `GameState.Quests` | `Rules/Character/CharacterServices.cs` |
| Applying a change to the world | `ArcanumSectorDemo.OnQuestChanged` | `Runtime/World/ArcanumSectorDemo.cs` |
| Script operations | `ScriptVm`, `RuntimeScriptGlobals` | `Script/ScriptVm.cs`, `Runtime/World/RuntimeScriptGlobals.cs` |
| Dialog conditions and effects | `DialogScriptEvaluator`, `DialogContextAdapter` | `Formats/Dialog/`, `Rules/Character/` |
| The journal page | `LogbookWindow` | `Runtime/UI/LogbookWindow.cs` |
| The logbook button's highlight | `HudButton`, `InterfaceHud` | `Runtime/UI/` |

Everything under `Formats/` is free of Unity types and is tested without the editor.

## How a change flows

1. A dialog `qu` effect calls `CharacterStory.SetQuest(num, state, npc)` with the dialog's NPC; a
   script's `SAT_SET_PC_QUEST_STATE` calls it with the script's attachee.
2. `QuestJournal.Set` applies the engine's rules against `QuestGlobalStates`, writes the record
   (state and game time) and returns a `QuestSetResult`.
3. If the record changed, `CharacterStory` raises `QuestChanged(num, result, npc)`.
4. `ArcanumSectorDemo.OnQuestChanged` does what the result asks:

| `QuestSetResult` | Effect |
|---|---|
| `PayXp` | the quest's XP through `PlayerCharacter.GiveExperience` |
| `Completed` | alignment shift; +10 to the NPC's reaction |
| `Accepted` | the NPC's reaction raised to at least 41 |
| `CompleteSound` | the quest-complete sound |
| `Highlight` | `CharacterStory.LogbookUnread`, which lights the HUD's logbook button |

`PayXp` and `Completed` are separate on purpose: the engine pays as soon as "completed" is requested,
before the global state can turn the change into a botch.

`CharacterStory` is bound to the world when the player spawns
(`BindQuestWorld(GameState.Quests, clock)`), before the save is applied. Subscribe to `QuestChanged`
only **after** the save is applied — restoring records raises no event, and it must stay that way or
a load would pay quest rewards again.

## Scripts

The character operations walk their object operand. A player character uses the journal; any other
object makes the condition read the global state and makes the actions do nothing. A list with no
members stays empty. A single-object operand that resolves to nothing stands for the local player —
the original would read a null handle there, so no shipped script depends on it.

`SAT_SET_QUEST_GLOBAL_STATE` and `SCT_GLOBAL_QUEST_STATE` use `GameState.Quests` and never touch the
player's records.

## Saving

`PlayerSaveData` holds `quests` (number → raw state, a botch being `state | 0x100`), `questTimes`,
`questGlobal` (settled quests only) and `logbookUnread`.

A profile written before the global states existed has no `questGlobal`. On load its plain state 6
becomes "botched while unknown" (the state the quest was botched in was not kept, and such a quest is
hidden in the journal), the global states are derived from the records, and records carry no time, so
the journal shows them without a date.

## Journal tabs

`LogbookWindow` measures the two pages with TextMeshPro. Reopening the window measures the preceding spreads again so changes to the entries cannot leave the reader beyond the last page. A quest change refreshes the open quest tab. The lens uses a second camera focused on the local character. Closing the window disables that camera. Opening the window also centres the world view on the character and leaves it there, as the original does.

Quests and rumors are listed by the time of their last change. The original sorts them with a routine that is not stable, so entries of one time appear in the order that routine leaves; `RetailSort` reproduces it, and two entries of one time list the higher number first. An entry taller than a whole page is cut at its end until it fits, as in the original; the rest is not shown.

## Button lights

Four interface buttons wear a brighter picture while there is something new behind them. The logbook lights on a quest, reputation, blessing or curse change, the map on a newly known area, the character button on a level gained and the inventory button when an item enters or leaves the player's inventory. Opening the window puts its light out, and nothing lights a button while its window is open. `CharacterStory` holds the four flags and a save keeps them. `InterfaceHud` draws them each frame; for the inventory it compares which items the player holds with the frame before.

`PlayerSaveMapper` pairs reputation and rumor IDs with parallel arrays of first receipt times. An older save can have IDs without dates. Such entries remain known and display no date. `CharacterStory.Logbook` holds the kill count, six records and the injury history. Save snapshots copy the injury list. The journal derives strikethrough from the character's current conditions and scar effects. NPC names retain the wording visible when the event occurred.

## What differs from the original

- **Quest notices** — "Quest Accepted" and "+800 XP" floating over the character are an option
  (Options → Quest notices), off by default. The original shows nothing in the world.
- **`J`** opens the logbook; the original has only the button.
- **Removing a reputation** removes the one named. The original's routine has a slip that loses or corrupts another entry unless the removed one is the last.
- An alignment change flags followers for a loyalty check. See [companions](followers.md). Journal text rendered with TextMeshPro can break across pages differently from the original.

## Testing

Run `QuestJournalTests`, `QuestLogTests` and `QuestSaveTests`. In Play Mode, accept a quest through dialog, change maps and reload. Check the entry, timestamp and logbook notification. After completing the quest, reopen the conversation and check that the reward is granted only once.
