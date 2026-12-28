# Locks, keys and lockpicks

The rules are the original's — see
[`documentation/locks-and-keys.md`](../documentation/locks-and-keys.md). This page says where they
live in the Unity project.

## The pieces

| Part | Type / member | File |
|---|---|---|
| The flag bits; whether a lock holds at an hour | `ObjectLocks` | `Rules/World/ObjectLocks.cs` |
| Locking, unlocking, jamming; the hour's and the day's events | `ArcanumSectorDemo.SetLocked`, `SetJammed`, `ProcessLockTimers` | `Runtime/World/ArcanumSectorDemo.Locks.cs` |
| A container asked by whoever opens it | `AttemptOpenContainer` (0 = yes, 1–4 = the refusal and its line) | same |
| The player opening and closing a chest | `OpenContainerAsPlayer`, `ContainerClosed` | same |
| Doors: who may pass | `MayUnlockPortal`, `PartyHoldsKey` | `Runtime/World/ArcanumSectorDemo.Traversal.cs` |
| Doors: opening one, by a click or by walking through | `DoorGoal.Open` | `Rules/World/DoorGoal.cs` |
| Doors: the player closing one | `PlayerUse.UseDoor` | `Rules/World/PlayerUse.cs` |
| Doors: the pictures of the swing, and when the way is free | `PortalAnimator` | `Rules/World/PortalAnimator.cs` |
| Doors: shutting themselves after three seconds | `DoorCloser` | `Rules/World/DoorCloser.cs` |
| Aiming an item at a target; the lockpick | `BeginItemTargeting`, `ApplyItemAt`, `UseItemOnObject` | `Runtime/World/ArcanumSectorDemo.ItemUse.cs` |
| The roll and what it does to the lock | `SkillActions.Invoke`, skill 14 | `Rules/Character/SkillActions.cs` |
| The use box in the inventory | `InventoryWindow` (`UseBox`), built by `InventoryWindowBuilder` | `Runtime/UI/InventoryWindow.cs` |
| The key ring: keys go onto it, a ring takes the keys carried; a key's name; the logbook's list | `Packs.RingArrives`, `Packs.KeyArrived`, `ItemRules.KeyRingOf`, `ItemRules.KeysOnRing`, `GameTexts.Key` | `Runtime/World/Packs.cs`, `ItemRules.cs` |

`WorldObject.Locked` is the raw LOCKED bit of the object's flags. Code that wants to know whether
the lock stops somebody *now* asks `ArcanumSectorDemo.IsLocked` (flags and the hour).

Each lock retains its pending deadlines in absolute game time. The first unlock and jam occupy `RelockAtMs` and `UnjamAtMs`. Further transitions use `AdditionalLockEvents`, a list allocated on demand. The world delta saves the list as an optional array. When the sector loads again, all overdue events fire.

Containers use the state frame in bits 14–18 of the art ID. `ObjectBuilder.SpriteOf` reads that frame when placing an object and when rendering a state change. A two-frame chest stays on its open frame until explicitly closed. `chestframes` checks the sprite at each transition.

The use box is in the right column of the inventory window, where the original has it.

## Other item actions

Everything else about using an item — the dispatcher, aiming, traps, kits, charged items — is in
`ArcanumSectorDemo.ItemUse.cs`; the rules are in
[`documentation/using-items.md`](../documentation/using-items.md).

## Testing

`LockTests` (editor Test Runner): flags and hours, picking a lock open, shut and jammed, the two
timers, a container's answers with and without a key.

For a live check, open a locked cabinet with a key, close it and wait until the lock resets. Repeat after saving and loading before the deadline. Compare the result with a jammed lock and a key that belongs to a different door.
