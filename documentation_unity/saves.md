# Saves and item ownership

The Unity implementation saves character and world state in JSON. Authored objects load from the game
data and receive saved field differences. Items also have full instance records because they can move
between maps and owners, or be created during play without an authored source object.

## Starting and resuming a game

The title opens before the first sector loads. Choose Single Player to create a character, browse saved games or resume the latest save. Options on the title set the gameplay choices for a new character. Loading a saved game restores that profile’s choices. Cancelling character creation leaves the previous save intact.

**Difficulty** is one of those choices: a three-step slider on the Options page (Easy, Moderate, Hard; Moderate by default). Easy adds a half to the experience the character is given, to the effectiveness of its skills and to the hit point damage it deals; Hard takes a quarter away from each. Nothing else changes, and the setting can be moved at any time. The original keeps this option in its settings file, one value for all games; here it travels with the profile.

**No level limit** is another one, off by default. The original stops at level 50. With the option on, levels go on past the last row of `rules/xp_level.mes`, each costing 4 % more than the one before it and 412 experience on top, which is [the rule of the original table](../documentation/combat-and-characters.md#xp--level-thresholds). Followers go on with the player. `LevelTable` holds the table and its continuation.

**Choose follower schemes**, off by default, opens the fourth page of a follower's sheet to the player: a click on a row gives the companion that [level scheme](../documentation/combat-and-characters.md#auto-level-schemes) from the next level on. In the original only the player's own character has the choice. The scheme is saved with the follower, with the option on or off.

**Brightness** and the three volumes belong to the machine and not to the profile. They are kept in PlayerPrefs. Brightness has ten marks as in the original. Mark 0 leaves the picture as it is, and each further mark adds a tenth to every colour, up to white. The original changes the gamma of the monitor, `ScreenBrightness` multiplies the finished picture instead.

Quick saves, periodic saves and the final snapshot share `character.json`. Manual slots use `Slot0000.json` through `Slot9998.json` in the same folder. Each file contains a full profile, including its gameplay options. The name entered by the player is stored inside the JSON. The list pins Auto-Save to the top and sorts manual slots by modification time. Last Save compares all slots by date. These files use the Unity profile format and cannot be loaded by the original game.

In play, Load Game validates the selected file before restarting the scene. The new scene receives the snapshot directly. Saving waits until world restoration finishes. Confirming Quit Game saves the session and returns to the title. Death and ending slides return there without saving the outgoing world.

## Storage

| Component | Saved state |
|---|---|
| `SaveSystem` | Profile serialization and atomic file replacement, with a backup |
| `WorldDeltas` | Per-map changes to authored objects, indexed by OID — or by sector and place in the sector's list for an object that has none |
| `WorldItemStore` | Current owner or ground location, instance payload, or removal tombstone of each item that is no longer as the map data laid it |
| `ItemSaveMapper` | Shared item payload for player, follower, world and spell-owned inventories |
| `SpellSaveMapper` | Active spell identities, effects, timers, owned mutations and creations |

The session records the current map, player position and clock. Character, follower and world records
also preserve the supported combat, script and spell state. State is captured before sector unload and
through `SaveSystem.OnBeforeSave`, so quicksave and autosave use the same world snapshot path.
Stored object deltas and item records are replaced, never edited, so the snapshot given to the writer thread shares them with the live stores. An object or item that has not changed since the last save is recognised and skipped. New records are made a few at a time in the frames before a timed save, and the save compares the whole world again in its own frame, so a file never mixes two moments. A field added to `WorldDeltas.Flush` or `ItemSaveMapper.Capture` belongs in `IsUntouched` or `IsCurrent` as well; the tests go through all of them.

The timed save waits until travel or a map transition ends (`SaveSystem.HoldAutoSave`). A quick save during travel closes the window, lands the party and then takes a snapshot. The landing, calendar and changes to blocked sectors (`WorldSaveData.SectorBlocks`) survive loading. The remaining waypoints belong to the current map window. Reopening it in the same session keeps them. Loading starts a fresh route at the saved location.

Each actor's status can store `FatigueRecoveryRemaining` in game seconds. This preserves a pending recovery even if the actor has already healed to full. Loading an older record with fatigue damage and no timer starts an 80-second interval. The simulation and calendar wait for the initial sector and party restoration to finish, so actors loaded in different frames keep their relative deadlines.

The save stores the last map arrival time in `WorldSaveData.MapEnteredAtMs`, the sectors of active clocks in `ClockSectors` and the locations of delayed script participants in `ScriptCalls`. The [timer system](timed-systems.md#timers-of-objects-that-are-away) uses this information to resume distant events and recover missing addresses in older saves.

## Doors, scenery, walls and traps

The objects a sector file stores itself have no object id. The original identifies such an object in
a saved game by its place in the sector's object list (see
[`documentation/data-formats.md`](../documentation/data-formats.md), "A sector's objects in a saved
game"); so does this implementation: its key is the sector's id and that place, written
`s1488000581.26` (`WorldDeltas.SectorObjectKey`).

Only an object that differs from the map data gets a record, and the record holds only what differs:
an opened door is 38 bytes of JSON, a removed trap 36, a door unlocked for an hour 61. Thousands of
untouched walls and trees cost nothing. Animation frames, lamps going on at night and walls faded to
show a room are not saved state here — the original writes a record for each of those.

To check world persistence, open one door, unlock another, break scenery and remove a trap. Save, leave the map and reload. Check all four objects again.

## Items retain their identity

An item's OID remains stable when it moves from a chest to a player, from a player to an NPC, or onto the
ground. `WorldItemStore` holds its canonical disposition. This includes ordinary containers, merchant
stock, NPC equipment and items created by crafting, scripts or spells.

An item that nobody has touched needs no record, for its sector brings it back as it was. When an item is made of the map data, `WorldItemStore.NotePlacement` notes where it lies and in what state. The save compares the two and stores the item only when they differ. From the first record on it is always the record that brings the item back. Three kinds of items are stored even if untouched, because nothing else would restore them: those with the party, those of a creature that has a record of its own, and those in a bag that has one.

A record leaves out every value that is zero. If it lacks a value for another reason, which happens in saves of older versions, it names that value in its `Unknown` list, and the item takes it from its prototype. An older save shrinks as its places are visited: when an item is made of the map data and its old record says nothing else, the record is dropped.

`NotifyItemMoved` and `NotifyItemDropped` synchronize inventory membership, transform ownership,
sector lifetime, object lookup and the saved disposition. `NotifyObjectConsumed` removes those live
references and writes a tombstone. A later capture cannot turn a tombstone back into a live item.

`ItemSaveMapper` records the instance state represented by the runtime: names and art, inventory slot,
quantities, charges and mana recharge, flags, complexity, damage, written references, script state,
and weapon and armor overrides. Arrays and dictionaries are copied from the live item so later gameplay mutations do not
change an existing snapshot.

## Restoration

Things made in play that are not items, such as a pool of blood, a junk pile or a laid charge, are written down when their sector unloads and stand again when it returns. Creatures made in play stay loaded.

The loader checks the item store and live object registry before creating an item. This prevents a second copy when its original sector loads or an inventory lists the same object twice. Player, follower and spell inventories share the same check.

The outer world item ID takes precedence if the nested item names a different ID. When the outer ID is missing, the loader uses the nested ID. If a transfer saved the new owner but lost the item data, the loader can recover that data from an earlier record or a matching player or follower inventory. The item still goes to the saved destination. A removal record takes precedence over any surviving copy. Legacy inventory entries with no ID each receive a new one.

Held items wait for their owner and ground items wait for their map sector. A bag can appear first and receive its contents on the next pass. An ownership cycle has no starting point, so its records stay in the save without creating live objects. Missing owners, unavailable prototypes and incomplete records also survive the next save. Spell restoration binds to the same objects without repeating casts or resource payments.

Script attachments preserve all 36 slot numbers and their local flags/counters, including explicit
removals and clearing authored nonzero state to zero. The player has a separate script snapshot;
cross-map follower records also retain complete attachments, local state and first-heartbeat state.
Inventory and combat callbacks are not replayed during reconstruction. Follower wait records retain
leader identity and absolute game-time patience deadlines. Committed skill outcomes, item mutations
and purse gold persist through the ordinary character/item stores.

## Encounter actors

`WorldSaveData.Actors` records each created NPC by its own ID. Ordinary ambush creatures remain on their map. If terrain blocks a slot during travel, `RandomEncounters.CaptureDeparture` preserves candidate tiles at departure in global coordinates. Placement uses those tiles after the arrival sector loads, even if the old sector is outside the streaming window. The record stores the actual position separately from the requested home tile.

`SAT_CREATE_OBJECT` marks NPCs with `OcfEncounter`. On sector unload the world retains the body and its inventory until the next eligible AI tick. A same-map jump restores any pending bodies by ID before restoring held items. An actual map change leaves the actors on the old map. When an actor expires, `ConsumePersistedObject` runs the destroy script, removes owned items and marks the actor removed so it cannot return on a reload. A script can veto destruction.

## Compatibility and limits

Older saves remain readable. Missing optional item fields retain prototype defaults, and existing
player/follower inventory records seed canonical ownership when no newer record exists. A save cannot
recover an item or mutation that the version which wrote it never recorded.

Saves written before December 2026 hold nothing for the objects a sector file stores itself (doors,
scenery, walls, traps): loaded, those objects are as the map data has them.

Pending scripted approach and animation goals are not serialized. A save during an approach records
the existing world state but does not resume that in-progress goal after loading.

Nothing is saved in the middle of a conversation, as in the original: the quick-save key and the menu's
Save Game do nothing while one is open, the timed autosave waits for its end, and quitting from the
menu ends the conversation first. A conversation is never part of a save.

Nothing is written either while one map gives way to another, or when a film or a scripted show is about to begin. Whoever
closes the program at such a moment finds the save before it.

"Game saved" appears when the file is on the disk. If a save fails, the timed one included, the message window says "The game could not be saved.", and if it was the last one before the title, the title says it. The save before it stays. Every file keeps the one before it beside it as `.bak`. When a save turns out to be damaged, that one is loaded in its place, and both the load page and the message window say so. On phones the game also saves when it goes to the background.

A save whose place cannot be read, because a data file is damaged or locked, does not begin somewhere else. The loading
screen gives the reason, the save stays as it is, and any key leads back to the title. A destination on the way that cannot
be read is refused, and the party stays where it is. A single object that cannot be placed is left out and reported in the
log; its saved state is kept.

Every save names the archives and folders it was played with (`DataSet`, the field `files`). When they differ from those of now, the page Load Game says what is missing, new or changed, and Last Save leads to that page first. The player may go on all the same. An Auto-Save is copied to a slot of its own before that, because the game writes over it within a minute.
