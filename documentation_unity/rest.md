# Rest, sleep and beds

Resting follows the original's rules, described in
[`documentation/rest-and-beds.md`](../documentation/rest-and-beds.md). This page says where the parts
are in the Unity project, what is missing, and how to test it.

## The pieces

| Part | Type | File |
|---|---|---|
| The rules: when the menu opens, what an hour does, when the party wakes, getting into and out of a bed | `ArcanumSectorDemo` (partial) | `Runtime/World/ArcanumSectorDemo.Rest.cs` |
| The menu (window art 565, eight rows) | `RestMenu`, built by `InterfaceHudBuilder` | `Runtime/UI/RestMenu.cs` |
| The button and the key (`GameAction.Rest`, S) | `InterfaceHud.Rest` | `Runtime/UI/InterfaceHud.cs` |
| What makes a bed | `Interaction.IsBed` | `Runtime/World/Interaction.cs` |
| Using a bed | `PlayerController.Act` → `ArcanumSectorDemo.UseBed` | `Runtime/World/PlayerController.cs` |
| Heal rate | `DerivedStats.HealRate(Critter)` | `Runtime/Character/DerivedStats.cs` |
| What a jump of the clock makes overdue (fatigue, poison) | `WorldSimulation.ClockJumped`, `PoisonEffects.FireOverdue` | `Runtime/World/`, `Runtime/Character/` |

The world owns the state (`RestMenuOpen`, `IsResting`); the HUD only shows the menu while the world
says it is open. While it is open the world takes no clicks.

A bed's verdict comes from its use script through the ordinary script engine, so inns work with no
code of their own: the innkeeper's dialog sets the global variable the bed's script reads.

The player in a bed is hidden (`OF_DONTDRAW`) and marked asleep; a save taken meanwhile stores the
player out of the bed, as the original does.

## NPCs

`SpawnWorldActor` gives a newly created NPC the same day and night standpoint at its requested global tile and enables daytime patrols. Moving it off blocked terrain preserves that home. The first AI event after creation is an ordinary, distance-dependent tick. It uses walking rules and skips the sector activation script. The forced placement pass belongs to map loading. A saved actor keeps its recorded standpoints and patrol index when it returns.

An NPC whose standpoint has a bed on its very tile gets into it on arriving
(`ArcanumSectorDemo.NpcSleep.cs`: `ArrivedAtStandpoint`, `WakeUp`, `SleeperFor`). It tries once per
visit — a bed that is taken leaves it standing. It wakes when its standpoint changes with the hour,
when its patrol begins, when it is attacked, and when a fight breaks out within earshot. A click or
the pointer on an occupied bed means the sleeper.

Patrols come first: an NPC with a waypoint route and the flag for the current part of the day walks
the route (`ProcessWaypoints`) and its standpoint is not looked at.

A sleeper is saved asleep, and its bed names it in the save (`WhosInMeOid`); when the save is loaded,
the two are tied to each other again once both are in the world (`RelinkBedOccupant`). In a save
written before beds were saved, a sleeper claims the free bed its standpoint stands on.

## Not there yet

- The wanderers that keep to the dark (`ONF_WANDERS_IN_DARK`) wander like the others.
- A door is used from the next tile only (the original allows two tiles for scenery and doors;
  scenery is done: `PlayerController.InUseRange`).

Since 2026-12-04: wanderers mill about their standpoint (`ArcanumSectorDemo.Wander`), an attack on a
sleeper wakes it first and is easier to land (`AttackOptions.TurnedOutOfBed`), a barter ends when the
merchant falls asleep, and the sleep menu closes when a window opens over it.

## Testing

Run `RestRulesTests` and `NpcSleepTests`. Compare waiting in town with sleeping outdoors. At an inn, try a bed before and after paying. Follow a guard through a day and night shift change and check the route after loading.
