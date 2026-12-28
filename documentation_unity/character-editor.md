# Character creation in Unity

The identity screen and the character sheet are separate UGUI windows. Point allocation
during creation, advancement during play and inspection of another character all use the
same `CharacterSheetWindow`. The shop reuses `InventoryWindow` in barter mode.

## Who opens each window

| Entry | Route |
|---|---|
| New profile | `ArcanumSectorDemo.InitWorldSystem` creates the player data with five points, then waits for acceptance before streaming the first sector. |
| Picker | `MainMenuWindow` reuses art 329 and binds the first three commands to `mainmenu.mes` 420–422. Cancel reaches menu options with Save and Load locked. |
| Pre-generated | `CharacterCreationWindow` uses art 766 and disables editing. Accept applies the prototype scheme and inventory, sets the story flags and goes directly to the world. |
| Identity | `CharacterCreationWindow` changes the draft and tells `CharacterCreation` to go on or back (`Navigate`). |
| Allocation | `CharacterCreation` owns a temporary strip (`CreationBar`) and an `AdvancementSnapshot`. Back rebuilds the PC and preserves the name. Next opens the shop. |
| Shopping | `CharacterCreation` finds the shopping map and inventory source, builds a temporary keeper and store and calls `InventoryWindow.OpenBarter`. Back reopens allocation. Closing retires the temporary store. |
| HUD or C | `InterfaceHud.OpenCharacter` toggles the local player's sheet. This route has no pregame strip. |
| Follower, dialog or Read Aura | `CharacterSheetWindow.Open` supplies the subject and Passive mode before the first refresh. Hiding clears the reference. |

The first female PC prototype and its art control whether eight or twelve choices
are available. `CharacterCreation.ShowPregen` reads the draft identity from the chosen PC file.
Only its acceptance spends the level-one budget, generates stock, clears the source
and equips items. The save keeps the prototype number and age.

The draft owns its inventory and effects. The world clock and simulation pause while
the creation screens are open. Only after acceptance does `SpawnPlayer` attach the
controller and renderer to the same body. Once the initial map is ready,
`SaveSystem.AcceptCharacter` enables snapshots and queues the first save. Until then
manual requests, timed saves, fixture export and shutdown cannot capture the draft.
An existing profile follows the restoration path directly.

## Character data and display

`RaceArt.BodyType` maps eight races to five bodies. Use the character's race for rules.
The art alone cannot distinguish a human from a half-elf or half-orc. `BackgroundLibrary`
reads names, descriptions, effects, conditions and money. `ArcanumSectorDemo` replaces
the race and background effects on the character. Name and portrait stay on the
draft until acceptance. The picker uses `CharacterIdentity` to skip unsupported
race and gender combinations in both directions. `BackgroundLibrary` applies the
authored conditions. The default block is selected on a fresh draft and on identity
changes. Loading an older save with no background leaves it unset. Effect 330 is
reapplied from the installation for a female PC without changing her saved base stats.
`PortraitCatalog` filters stock and optional user portraits in ID order within each
group, and serves the same selection to the party UI.

`CharacterSheetWindow` opens on Skills. Create clears damage on entry and exit.
Revisit keeps the same opening values, so spells learned before the shop can still
be refunded. Active takes a new snapshot on each visit. Passive allows browsing
without spending. The menu processes Escape on release and Return in allocation
and shopping. The quantity tray owns both keys while entering a count.

During play, `OpenGameplaySheet` checks the local player, releases the previous
interface mode and opens the shared sheet. A click on the 89 × 89 lens closes it.
The active camera follows the inspected body until close. `LocalMapView` uses a
second camera for the lens while visible. Attack repeats and automatic retaliation
are suspended without changing the saved option. Only the local player's direct
followers can be cycled. Each change resets the selected page and reads a new subject.

The fourth page lists named rules in ID order, with 15 visible rows. Game and user
tables share the same range split for names and rules. Selection changes the saved
`AutoLevelScheme` ID. It leaves the current points alone. `LevelTable` calls the
player spending path once for each level gained. An absent ID means manual allocation.
Players learn spells through the normal book and retain unspent points at completion.
Followers keep their own college levels and continue with the standard NPC rule.
On a sheet in Passive mode the rows cannot be clicked. The exception is a follower with
the option **Choose follower schemes** on: `ArcanumSectorDemo.CanChooseScheme` decides.

The Educator biography reacts to successful training and to player level changes
after follower advancement. `EducateFollowers` visits direct followers in party order.
`Advancement.EducateFollower` checks eligibility at each tier, then the world saves
changed ranks through the standard growth record. Restoring packed skills is silent.

When extending the shared sheet, keep the following dependencies in view.

- Both windows read derived values through `StatLevels.Of`. The armor
  row is the AC adjustment. `SheetAdjustment` excludes innate causes from the tint.
  Skill bars use the effective level and training. A refund checks the paid ranks.
- The sheet resolves the examined portrait through `PortraitGallery.Examine` and renders
  instrument arts 254 and 255 using effective alignment and aptitude. The technology
  page reads the same recipes as the schematic book and names each first alternative.
- The player save stores base stats, CP, skills and training, spells, degrees, damage
  and identity. `hpPoints` and `fatiguePoints` store purchased ranks separately from
  damage. A missing counter reads as zero. Each rank adds four before effects.
  A refund checks the proposed effective stat against skills, spells and degrees.
  The technology aptitude setter also reevaluates the effects of worn items.
- Inventory source and biography entries hold basic prototype numbers. The game adds
  the file-number offset once when creating an item. Restored records already contain
  file numbers. `CharacterCreation` rebuilds the pack and purse on every shop
  visit, including size-appropriate clothing and items for paid Heal and Pick Locks.
  The menu discards the temporary keeper and its stock. On acceptance it fills empty
  weapon and armor slots. The first snapshot records the accepted inventory.

## Building and checking the windows

Edit the builders in `Assets/Editor/`. The [skin catalog](ui-skins.md) resolves the
generated Classic assets by root type and supplies the Classic fallback for a missing
Modern window.

| Builder | Unity menu command |
|---|---|
| `CharacterCreationBuilder.cs` | Arcanum → UI → Create Character Creation Window Prefab |
| `CharacterSheetBuilder.cs` | Arcanum → UI → Create Character Sheet Prefab |

Test identity → allocation → shop → Back before checking the HUD sheet and a passive
inspection in the same session. Check the displayed name, inventory, CP balance, active
page and undo controls after each transition. A reused window can show the right type
with the wrong subject or a stale page.

Start one game with a pre-generated character and another with a custom character. Load each save and compare the portrait, equipment, purchased spells, unspent points and background. Check the passive sheet for a companion before returning to the player. `AdvancementTests`, `AptitudePointsTests`, `BackgroundLibraryTests` and `AutoLevelTests` cover the underlying rules.
