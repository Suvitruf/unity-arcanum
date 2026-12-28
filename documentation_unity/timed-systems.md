# Timed systems

Systems of the original that run on [the game clock](scripting.md#the-game-clock-and-the-ai-tick) and
were added one by one. Each section names the original's rules page, the code, and what differs.

## Weight and encumbrance

Rules: [`documentation/weight-and-encumbrance.md`](../documentation/weight-and-encumbrance.md).

A critter's load is weighed against its carry weight into one of seven levels. `Encumbrance`
(`Rules/World/Encumbrance.cs`) holds the rules and has no state of its own:

| Member | What it answers |
|---|---|
| `TotalWeight`, `Level`, `LevelFor` | the load, and the level it makes of a carry weight |
| `PenaltyCount`, `FatigueDelay`, `UpperBound` | what a level costs, and where it ends |
| `Arm`, `Tick` | the fatigue timer of the three heaviest levels |

The level is always computed on demand (`CritterMovement.CanRun` is "level below 4"). What a critter
*carries* is the consequence of the last change of level: the speed penalty — effect 158 of
`rules/effect.mes`, once per level — in its `CritterEffects`, and the pending fatigue tick in its
`CritterStats`. Both are set in one place, `ArcanumSectorDemo.ReweighLoad`, which the world calls

- after an item went into or out of an inventory (`InventoryTransactions` reads the level before the
  change and reports it), and
- when `WorldSimulation` notices that a critter's effective strength is no longer the one its load was
  weighed against.

`ReweighLoad` also shows the player the original's message for the new level. An item that would take
the load over the carry weight is refused in `Packs.Transfer` with "The item is too heavy."

The fatigue tick is advanced by `WorldSimulation` with the rest of game time (eight game seconds a
real second, one game second per round of turn-based combat, the whole hour when an hour is slept).

The save records the time remaining and elapsed wait for encumbrance. After a load, the existing interval continues. Change the carried weight near a threshold and compare the speed display and fatigue drain before and after loading.

## Generated inventories and restock

Rules: [`documentation/generated-inventories.md`](../documentation/generated-inventories.md).

`InvenSourceTable` reads `rules/InvenSource.mes` exactly as the original tokenizes it, and
`EngineRandom` is the original's random generator — the two together reproduce the original's rolls
number for number (a chest that spawns its loot once is seeded from its tile and the character, so
it matters).

`ArcanumSectorDemo.Restock.cs` holds the three routines:

| Routine | When |
|---|---|
| `GenerateInventory(obj)` | empties the object of everything not marked persistent and rolls its set |
| `ArmRestock(obj)` | the inventory window opened on it (`OpenLoot`, `InventoryWindow.OpenBarter`): restock in twelve game hours |
| `ConsiderRestock(obj)` | a restock fell due, or the object was just created at run time: an NPC is rolled; a store in view is put off; a store out of view is rolled when its keeper is near |

An object keeps its set number (`WorldObject.InventorySource`) and the time of its pending restock
(`RestockAtMs`); both are saved in the world deltas, and a store whose sector was unloaded is tracked
again when it comes back. A restock that fell due meanwhile is decided then as the original decided
it at its hour — nobody was watching, so the store is rolled if its keeper is near, even when the
party comes back straight into view of it (see "Timers of objects that are away" below).

Differences from the original: an item is never refused for want of room; "in view" is the real
camera view rather than an 800×600 window.

To check restocking, compare a shop’s stock before and after its deadline. Leave the area during a second interval and revisit the merchant.

## Dead bodies

Rules: [`documentation/death-and-decay.md`](../documentation/death-and-decay.md).

`ArcanumSectorDemo.Decay.cs`. A death in the game (`KillCritter`) stamps the body with the game time
a day ahead (`WorldObject.DecayAtMs`) unless the creature is flagged never to decay; when the death
animation ends a pool of blood (scenery prototype 4048) is put under it with two days of its own.

The pool carries `OSCF_NO_AUTO_ANIMATE`. `ShowPoolOfBlood` plays the spread once and removes the
animator when it finishes. The object stores the final frame in `ArtId` from the start, so loading a
save during the animation shows the settled pool. A pool saved with frame zero by an earlier build
also loads on the final frame.

`ProcessDecay` runs on the simulation twice a second: a body whose time has come has everything it
holds laid on its tile — through the same routine that scatters the contents of a broken chest, so
two things make a junk pile and each gets two days — and is then removed. Raising the dead clears the
stamp and removes the pool.

The stamp is saved with the object (world deltas for placed creatures, the dynamic-object record for
those made at run time), and an object is tracked again when its sector or map is loaded, so a body
that was due meanwhile goes then — as of the hour its day ended (below).

Differences from the original: the scripts of a body taken away while its sector was not loaded run
when the sector comes back; bodies from older saves have no clock.

Compare a corpse left behind on a different map with one kept in view. Check the inventory when returning to the area.

### Timers of objects that are away

The [original game](../documentation/game-clock.md#events-and-objects-that-are-not-in-memory) runs events on the current map even when their owners are far from the player. Unity keeps mobile participants and their inventories registered while their clocks run. A waiting follower can leave the party and a poisoned actor can take damage after the surrounding terrain has been unloaded.

When a delayed script needs a missing object, the simulation collects sector requests for all due calls on the current map. Shared sectors load once. The streaming loop finishes one sector at a time, including its objects and inventories, before the queue dispatches the batch. Equal deadlines keep the newest call first. A call left on another map waits for the party to return.

The save records absolute sector IDs for script participants and groups active clock sectors by map. Older saves can recover missing addresses from saved placements, inventory ownership, the map's mobile index and the sector keys of static objects. An unknown object without an address waits for materialization. A missing object in a fully restored sector cancels its call.

Decay and restock can run when an object returns. A pool of blood has nothing to leave behind, so its record is simply dropped at its hour, on whatever map it lies. `ArcanumSectorDemo.TimedEvents.cs` computes the effective time of a delayed handler from its deadline and the last arrival on this map.

```
fired at = min(now, max(due, arrival of the party on this map))
```

A handler schedules follow-up events from `EventNowMs`. For example, a body left unseen for thirty hours has disappeared when the player returns and its dropped items have forty-two hours left. A teleport within the same map preserves the arrival time. A save without an arrival timestamp uses the time of loading.

## Dynamite and the time bomb

Rules: [`documentation/laid-explosives.md`](../documentation/laid-explosives.md).

`ArcanumSectorDemo.Explosives.cs`. A charge is recognised by its data (`TimedExplosiveSpell`: a
generic item flagged as a trap device whose second item spell is set). It is aimed through the same
item mode as a lockpick; a click on an object lays it at once from where the player stands, a click
on the ground walks the player to within a tile first (`PlayerController.ApproachTileThen`) and puts
the lit scenery there. Either way a `PendingBlast` is queued 88 game seconds ahead; `ProcessBlasts`
casts its spell on the tile with no caster when the time comes and removes the lit object.

Each saved charge in `WorldSaveData.Blasts` belongs to a map. When its fuse expires there, `BlastAreaReady` requests every sector touched by the spell's initial targeting radius. A charge at a corner can reach four sectors. The spell collects targets once the full area is ready. A charge on another map waits for the party to return. NPCs do not lay charges yet.

Try two charges with different deadlines and reload while both are armed.

## Monster generators

Rules: [`documentation/monster-generators.md`](../documentation/monster-generators.md).

`MonsterGenerators` (`Runtime/World/MonsterGenerators.cs`) is the engine-free half: `GeneratorInfo`
unpacks a generator's orders, and the class keeps the byte per id that all generators share — alive
count and off switch — and decides how many creatures a generator makes now (`HowMany`).

`ArcanumSectorDemo.Generators.cs` is the world's half. The heartbeat sweep hands a generator to
`TickGenerator` instead of running any script on it; within thirty tiles of the player it runs
`RunGenerator` and waits the generator's interval, further off it looks again in five game seconds.
`CloneGenerator` spawns a creature of the generator's prototype, lets it take over everything the
generator was authored with (`WorldObject.CopyAuthoredStateFrom`) and a copy of each item, switches
it on, marks it as generated and rolls its inventory set. `KillCritter` frees the place of a
generated creature that dies.

Saved: the shared bytes with the world, a generator's running total in its world delta, and each
copy as a dynamic object that names its generator — on load the copy is built from the generator
again and its saved state laid over it.

Differences from the original: a copy may appear on any free tile within five tiles, not only one a
short path leads to; its standing animation is its prototype's.

Inspect the number of active spawns around a generator before and after a sector reload.

## Idle fidgets

Rules: [`documentation/idle-fidgets.md`](../documentation/idle-fidgets.md).

`SpriteFrameAnimator` knows from a clip's art id whether it is a creature's standing animation, and
holds such a clip on its first frame unless the creature is in combat mode or flagged to animate on
its own. `ArcanumSectorDemo.Fidgets.cs` runs the original's timer: every four real seconds it lists
the creatures in view that stand idle and can show a fidget, takes one at random — not the one that
fidgeted last — and has its animator play the standing frames once with the creature's fidget sound.
A fidget is not "busy": whatever the creature does next replaces it.

If the timer fires during a turn or under the main menu, the game skips that fidget and schedules the next one. This keeps idle animations running after a pause or a reload.
