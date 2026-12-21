# Saves and item ownership

The Unity implementation saves character and world state in JSON. Authored objects load from the game
data and receive saved field differences. Items also have full instance records because they can move
between maps and owners, or be created during play without an authored source object.

## Starting and resuming a game

The title opens before the first sector loads. Choose Single Player to create a character, browse saved games or resume the latest save. Options on the title set the gameplay choices for a new character. Loading a saved game restores that profile’s choices. Cancelling character creation leaves the previous save intact.

Quick saves, periodic saves and the final snapshot share `character.json`. Manual slots use `Slot0000.json` through `Slot9998.json` in the same folder. Each file contains a full profile, including its gameplay options. The name entered by the player is stored inside the JSON. The list pins Auto-Save to the top and sorts manual slots by modification time. Last Save compares all slots by date. These files use the Unity profile format and cannot be loaded by the original game.

In play, Load Game validates the selected file before restarting the scene. The new scene receives the snapshot directly. Saving waits until world restoration finishes. Confirming Quit Game saves the session and returns to the title. Death and ending slides return there without saving the outgoing world.

## Storage

| Component | Saved state |
|---|---|
| `SaveSystem` | Profile serialization and atomic file replacement, with a backup |
| `WorldDeltas` | Per-map changes to authored objects, indexed by OID — or by sector and place in the sector's list for an object that has none |
| `WorldItemStore` | Each item's current owner or ground location, instance payload, or removal tombstone |
| `ItemSaveMapper` | Shared item payload for player, follower, world and spell-owned inventories |
| `SpellSaveMapper` | Active spell identities, effects, timers, owned mutations and creations |

The session records the current map, player position and clock. Character, follower and world records
also preserve the supported combat, script and spell state. State is captured before sector unload and
through `SaveSystem.OnBeforeSave`, so quicksave and autosave use the same world snapshot path.
The timed save waits until travel or a map transition ends (`SaveSystem.HoldAutoSave`). A quick save during travel closes the window, lands the party and then takes a snapshot. The landing, calendar and changes to blocked sectors (`WorldSaveData.SectorBlocks`) survive loading. The remaining waypoints belong to the current map window. Reopening it in the same session keeps them. Loading starts a fresh route at the saved location.

Each actor's status can store `FatigueRecoveryRemaining` in game seconds. This preserves a pending recovery even if the actor has already healed to full. Loading an older record with fatigue damage and no timer starts an 80-second interval. The simulation and calendar wait for the initial sector and party restoration to finish, so actors loaded in different frames keep their relative deadlines.

One more thing of the world record exists because objects here live only while their sector is
loaded: the game hour the party arrived on the current map (`WorldSaveData.MapEnteredAtMs`) bounds
the hour an overdue timer of that map is deemed to have fired at (see
[timed systems](timed-systems.md)).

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

`NotifyItemMoved` and `NotifyItemDropped` synchronize inventory membership, transform ownership,
sector lifetime, object lookup and the saved disposition. `NotifyObjectConsumed` removes those live
references and writes a tombstone. A later capture cannot turn a tombstone back into a live item.

`ItemSaveMapper` records the instance state represented by the runtime: names and art, inventory slot,
quantities, charges and mana recharge, flags, complexity, damage, written references, script state,
and weapon and armor overrides. Arrays and dictionaries are copied so later gameplay mutations do not
change an existing snapshot.

## Restoration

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

`WorldSaveData.Actors` records each created NPC by its own ID. Ordinary ambush creatures remain on their map. If terrain blocks a slot during travel, `CaptureEncounterPaths` preserves candidate tiles at departure in global coordinates. Placement uses those tiles after the arrival sector loads, even if the old sector is outside the streaming window. The record stores the actual position separately from the requested home tile.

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
