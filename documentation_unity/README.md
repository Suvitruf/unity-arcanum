# Working on the Unity engine

Start with [setup and test scenes](test-scenes.md). For normal play the first scene is `DataBoot`. It validates the player's archives before loading `ArcanumSector`, where `GameInitializer` builds the [services](services-and-scopes.md) and starts the game. The [original game reference](../documentation/README.md) explains the formats and rules that these classes implement.

## Assembly map

| Assembly | Responsibility |
|---|---|
| `Arcanum.Formats` | [Archive readers and data rules](formats.md) for art, objects, text, quests, terrain and scripts |
| `Arcanum.Script` | [Script VM](scripting.md), execution contexts and host interfaces |
| `Arcanum.Magick` | [Spell definitions](magick-spells.md), components, targeting flags and effect tables |
| `Arcanum.World` | [Terrain rendering](terrain-rendering.md), game data discovery, sprite and atlas resources |
| `ApanasikDI` | Service registration, injection and prefab construction |
| `Arcanum.Rules` | Characters, combat, the things of the world, how they move, and the records of a save. No interface, sound or input |
| `Arcanum.Runtime` | The running game: the world, menus, input, saving and [audio](audio.md) |
| `Arcanum.Editor` | [UI prefab builders](ui-skins.md) and gallery inspectors |
| `Arcanum.Formats.Tests` | EditMode tests for the assemblies above, including the gameplay and UI rules |

## Following a change through the game

- [Character creation and levelling](character-editor.md) feed the [character save](saves.md). [Gameplay options](gameplay-options.md) travel with the character.
- [Controls](controls.md) route actions to a window, the [hotkey bar](hotkey-bar.md), the [skill bar](skill-bar.md) or the world.
- [Inventory](inventory.md) handles ownership and worn slots. [Barter](barter.md), [crafting and messages](crafting-and-messages.md) and [written items](written-items.md) build on that state.
- [Combat](combat.md), [fate points](fate-points.md) and [companions](followers.md) share the world, actors and action point budget.
- [Light and shadows](lighting.md), [roofs and near walls](roofs-and-walls.md) and [terrain](terrain-rendering.md) make the picture. [Films](movies.md) play before a new game and at turns of the story.
- [Maps and travel](world-travel.md), [rest](rest.md), [locks](locks.md) and [timed systems](timed-systems.md) use the game clock. [Quests and the journal](quests.md) record changes from dialog and scripts.
- [Mods](mods.md) lie over the files of the install and can bring stories of their own. A [language](languages.md) replaces their words.

## Building and checking

Use the [project setup](../README.md#run-in-the-unity-editor) for desktop builds. The [Android guide](android.md) covers storage access and the separate device and emulator targets. Source assemblies live under `Assets/_Game/Scripts/`. Open the Unity Test Runner in **EditMode** to run `Assets/_Game/Tests/EditMode/`. To check a window change, rebuild the prefab with its **Arcanum → UI** menu command and test the window from the game scene.
