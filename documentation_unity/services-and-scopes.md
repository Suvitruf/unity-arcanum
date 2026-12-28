# Services and scopes

How a class of the game gets hold of the devices, the sounds, the saves or the world, and who throws all of that away again. The short answer: it asks for them, in its constructor or in `[Inject]` fields, and a small container called `ApanasikDI` hands them over. There is no `Instance` anywhere, and nothing is looked up in the scene.

## The scopes

A scope is a container inside another one. It asks its parent for what it does not hold itself, and when it is disposed, everything it made goes with it. So nothing has to be cleared by hand, and nothing that belonged to an old game can stay in memory by accident.

| Scope | Made by | Lives | Holds |
|---|---|---|---|
| Application | `GameApplication`, before the first scene | from the start of the program to its end | devices and keys (`GameInput`, `InputMap`), the choices made for this machine (`ClientSettings`), the fader, films and slides, brightness, resolution, frame rate |
| Session | `GameInitializer` in the game's scene | from one load to the next | the game's archives and pictures, the interface, sound, saves, the player, the world |

Inside the session, everything that belongs to one map alone (the things on it, its sectors, houses, jump points and scripts) is held by one object, `LoadedMap`. A change of map makes a new one and lets go of the old. It is a plain object and not a container, since only the world uses it.

A scene without a `GameInitializer`, such as the one that asks for the game data, is served by the application alone.

## Asking for something

A plain class names what it needs in its constructor:

```csharp
public SpellVfxPlayer(IObjectPool<SpellVfx> pool, AudioService audio = null)
```

A component cannot have a constructor, so it marks fields:

```csharp
[Inject] private GameInput _input;
[Inject] private WindowsManager _windows;
```

All components of a scene are served once, after every `Awake` and `OnEnable` and before the first `Start`. **In `Awake` and `OnEnable` of a scene object the fields are still empty.**

If nobody registered what is asked for, that is an error with both names in it: "X is not registered in 'session'. Asked for by Y". A component still gets everything else it asked for.

## Components that are added while the game runs

`AddComponent` alone leaves the `[Inject]` fields empty. Use the factory of the scope, which is a service like any other:

```csharp
[Inject] private ComponentFactory _components;

_components.Add<PlayerController>(body);                  // AddComponent and injection in one
_components.Make<GameBoot>("GameBoot", transform);        // on an object of its own, injected before Awake
```

A test (`ApanasikDiTests.ComponentsThatAskForServices_AreNotAddedByHand`) goes through the sources and fails when somebody forgets.

## Registering something

```csharp
container.RegisterSingleton(world);                       // made elsewhere, and disposed there
container.RegisterSingleton(c => new GameEvents());       // made when first asked for, disposed with the scope
container.RegisterTransient(c => new Something());        // a new one for everybody
container.RegisterPooled(c => SpellVfx.Create(), onReturn: v => v.Recycle(), onDiscard: v => v.Discard());
```

The last made is disposed first, so a service can still use what it was given while it shuts down.

## Rules that ask the world

The rules of magick and combat (`Casting`, `CombatMath`, `CombatStats`, …) are plain functions: they remember nothing, so they are static and need no container. Now and then they have to ask the running game something, for example who stands in the radius of a spell, or tell it that somebody has died. Those questions stand in two interfaces:

| Interface | Reached through | Asks for |
|---|---|---|
| `ICastingWorld` | `Casting.World` | effects and spells by number, targets, what a spell does to the world, its pictures; and what the rules remember from one step to the next (`CastingMemory`) |
| `ICombatWorld` | `CombatScriptCallbacks.World` | scripts of the fighters, their conditions, what is said and shown when a blow falls |

The world of the running game answers both (`ArcanumSectorDemo.Rules.cs`) and takes itself out when it goes. Without a world the rules get neutral answers, so a test can call them as they are. A test or a play-through that wants to answer a single question itself puts a probe in between:

```csharp
Casting.World = new CastingWorldProbe { FindSpell = id => id == 2 ? child : null };
```

## The world and its parts

`ArcanumSectorDemo` is the map that is being played: its creatures and objects and what happens between them. What has data of its own is a service beside it and can be asked for by its type:

| Service | For |
|---|---|
| `GameTexts` | the words of the game: every message file, read when first asked for |
| `GameTables` | its tables: levels, races, backgrounds, effects, spells, maps, quests, schematics, stock |
| `ObjectArt` | which picture belongs to an art number: creatures, things, walls, tiles, roofs |
| `HeroIdentity` | who the player is: race, gender, background, portrait, name |
| `PortraitGallery` | the portraits a race may choose, and their pictures |
| `CharacterCreation` | the way through the pages of a new character |
| `Packs` | the moving of things: from hand to hand, into a cell or a slot, onto the ground, coins and keys |
| `ItemRules`, `ItemPictures` | where a thing may go, how it looks in a pack and on a figure |
| `Trade` | prices, gambling and paid services |
| `Crafting` | the book of schematics and what it makes |
| `RandomEncounters` | the meetings on the way and at rest |
| `ScriptHost` | what a script can ask and order |
| `SectorLoader` | bringing the sectors of a map in, and looking ahead |
| `ObjectBuilder` | making things of the scene out of records and prototypes |
| `ScriptEffects` | the pictures that scripts hang on things |
| `SpellTargets` | whom a spell may be cast at and whom it reaches |
| `SpellCasts` | spells on their way: the queue of a caster, the clip of the hands, the missile |
| `SpellPictures` | the pictures of spells on things and tiles |
| `SpellEffects` | what a spell does to the world |
| `SpellLook` | shape and visibility under spells |
| `Hazards` | fire and ice that hurt whoever stands in them |
| `ActorControllers` | which component moves which creature |
| `HudMessages` | what the message window says, from a plain hint to the price of a spell |
| `Cutscenes` | films, slides, fades, and what must wait for them |
| `TownMapBook` | the maps of towns, their fog, the player's notes |
| `Hotkeys` | the ten slots of the hotkey bar |
| `SectorFiles` | which file a sector comes from, which are closed, ways across the world map |
| `WorldAreas` | the named places of the world map |
| `WorldTravel` | the journey on the world map |
| `FollowerOrders` | orders to followers, and what the player says aloud |
| `PointerTargets` | what the pointer is on, for a look and for a click, with and without an aim |
| `WorldLight`, `WorldMaterials`, `SunShadows` | light, materials and the shadows by the sun |

A window or a control takes the service it needs and not the world. Where a service itself needs the world, it has an interface with only that (`IHotkeyWorld`, `ITravelWorld`, `IFollowerOrderWorld`, `ILitWorld`, `ICreationWorld`, `ICraftingWorld`, `IEncounterWorld`, `IPackWorld`, `IItemWorld`, `ITradeWorld`, `IScriptWorld`, `ISectorWorld`, `ISpellWorld`), so a test can answer in its place.

## Creatures and those who move them

A creature (`WorldObject`) is data and a picture. It does not know who moves it: the world keeps a list of that (`ActorControllers`), with the follower, the fighter and the walker of each creature. The controllers in turn do not get the world but the part of it they need:

| Interface | For |
|---|---|
| `IFollowerWorld` | `FollowerController` |
| `IFighterWorld` | `NpcCombatant` |
| `IErrandWorld` | `ScriptedSkillController` |
| `ITraversalWorld` | `ActorTraversal`, the way a creature moves among walls and doors |
| `IKosWorld` | `AiKos`, who attacks whom on sight |
| `ICameraWorld` | the camera |

So a creature that somebody still remembers keeps itself in memory and not the whole game. The play-through `reach` checks it.

## What may know what

The compiler keeps the layers apart. Each folder under `Assets/_Game/Scripts/` with an assembly definition can only use those above it:

| Assembly | Folder | Holds |
|---|---|---|
| `Arcanum.Formats` | `Formats/` | the files of the original game; no Unity |
| `ApanasikDI` | `DI/` | the container |
| `Arcanum.Magick`, `Arcanum.Script` | `Magick/`, `Script/` | the spells, the script machine; no Unity |
| `Arcanum.World` | `World/` | the ground, see [terrain rendering](terrain-rendering.md) |
| `Arcanum.Rules` | `Rules/` | characters, the fight, the things of the world and how they move, the records of a save; no interface, no sound, no input |
| `Arcanum.Runtime` | `Runtime/` | the running game: the world, the windows, sound, input, saving |

A rule that needs an answer from the running game asks for it through an interface (`ICastingWorld`, `ICombatWorld`, `ITraversalWorld` …) that `Arcanum.Runtime` implements. The classes of `Rules/` have the namespaces `Arcanum.Runtime.Character`, `.Combat`, `.World` and `.Saves`, as they had before they moved there.

Run the tests in the Unity Test Runner under **EditMode**. Most of them need no scene.

## For new code

1. What a class needs stands in its constructor, or in `[Inject]` fields if it is a component. No `Instance`, no search through the scene.
2. Ask for the smallest thing that does the job, not for the whole world.
3. Who subscribes also unsubscribes. Who puts a layer on the input stack also takes it off in `OnDisable` or `OnDestroy`.
4. Static are constants, tables that never change, and functions without memory.

## Where to look

| | |
|---|---|
| The container | `Assets/_Game/Scripts/DI/` |
| What lives as long as the program | `Assets/_Game/Scripts/Runtime/GameApplication.cs` |
| What lives as long as a session | `Assets/_Game/Scripts/Runtime/GameInitializer.cs` |
| What lives as long as a map | `Assets/_Game/Scripts/Runtime/World/LoadedMap.cs` |
| The parts of the world | `Runtime/World/`, one file each, named as the class |
| What the controllers of creatures ask the world | `Rules/World/IActorWorld.cs` |
| What the rules ask the world | `Rules/Character/ICastingWorld.cs`, `Rules/Combat/ICombatWorld.cs`; the probes in `Runtime/Dev/` |
