# The skill bar

The rules are the original's — see [`documentation/skill-bar.md`](../documentation/skill-bar.md).
This page says where they live in the Unity project.

## The pieces

| Part | Type / member | File |
|---|---|---|
| The tab with its four buttons and caption | `SkillTray`, built by `InterfaceHudBuilder` | `Runtime/UI/SkillTray.cs` |
| What a button does | `ArcanumSectorDemo.PressSkillButton` | `Runtime/World/ArcanumSectorDemo.SkillBar.cs` |
| What is being aimed: one thing at a time, be it a skill, a spell, an item, a throw or an order | `Targeting` | `Runtime/World/Targeting.cs` |
| What the pointer is on, for a look and for a click, with and without an aim | `PointerTargets` | `Runtime/World/PointerTargets.cs` |
| Disarm Traps: the click in the world | `ApplySkillAt`, `HandleTrapDisarm` | `Runtime/World/ArcanumSectorDemo.SkillBar.cs` |
| Repair: the click in the inventory | `AimRepair`, `ApplyRepairTo` | same |
| Repair inside the inventory window | `InventoryWindow.TakesRepairAim`, `FollowAim`, `PickForRepair` | `Runtime/UI/InventoryWindow.cs` |
| Pick Pocket: the click on a creature, the gate, the walk and the attempt | `ApplyPickPocketAt`, `OpenStealWindow`, `BeginTheft`, `NotifyCaughtStealing` | `Runtime/World/ArcanumSectorDemo.PickPocket.cs` |
| The steal window | `InventoryWindow.OpenSteal`, `AttemptTheft` (`Mode.Steal`) | `Runtime/UI/InventoryWindow.cs` |
| Prowling: the flags, the pose, what ends it, the hover line, the backstab's conditions | `ToggleProwling`, `SetConcealed`, `RevealAttacked`, `ProwlingStateLine`, `BackstabOn` | `Runtime/World/ArcanumSectorDemo.Prowling.cs` |
| What an NPC sees and hears | `AiKos.SeeShortfall`, `HearShortfall`, `Perceives` | `Rules/Combat/AiKos.cs` |
| Lines through the world: sight, cover, the cost of sound | `SpellGeometry.Trace`, `SoundCost` | `Rules/Combat/SpellGeometry.cs` |
| Backstab and "unaware" in the attack roll | `CombatMath` (`Backstab`, `AttackOptions.TargetUnaware`) | `Rules/Combat/CombatMath.cs` |
| The rolls and their outcomes | `SkillActions.Invoke` (skill 5 Pick Pocket, 12 Repair, 15 Disarm Traps) | `Rules/Character/SkillActions.cs` |
| What the world does for a roll (messages, the trap, the lock) | `SkillActionEnvironment`, filled by `CreateSkillEnvironment` | `Runtime/World/ArcanumSectorDemo.Actions.cs` |

## Two kinds of aim

One thing is aimed at a time, and `Targeting` holds it: taking up a skill puts away the spell, the item or the order that waited for a click before. Every button but Repair also closes whatever window is open.

A skill aimed at something **in the world** (Disarm Traps, `AimMode.Skill`): the player controller hands the next click to `ApplySkillAt`, and opening any window drops the aim.

Repair is aimed at an item **in a window** (`AimMode.Repair`) and lives while the inventory is open. The inventory window watches the aim every frame (`FollowAim`), and does the same for a spell cast at a carried item:

- when the aim begins, the window rebuilds its items as targets — they cannot be dragged, and a
  click on one calls `ApplyRepairTo`;
- the secondary button anywhere but on an item gives the aim up;
- when the aim ends, for whatever reason, the window closes — as the original's does. Repair ends with the item that was picked. A spell does not end with its cast: it waits for the next item.

Closing the window by hand ends the aim (`OnHide`).

A broken item is tinted red in the grid and on the paper doll.

## The steal window

Pick Pocket is aimed in the world like Disarm Traps; its click opens the inventory window in its
steal mode. That mode is the companion's view — the creature's pack or what it wears on the left, by
the two buttons above the panel, the player's pack on the right — with one difference: nothing moves
across. A drag to the other side, or a secondary click, calls `ArcanumSectorDemo.BeginTheft`, which
sends the player to the creature (`PlayerController.ApproachThen`) and closes the window; the roll is
made on arrival.

A creature's money is shown there as the object it is (`Packs.ShowMoney`), although the same purse is
hidden in every other mode of the window.

The original's window is laid out differently (the loot screen with the creature's portrait, and a
doll-or-pack switch on the player's side too); ours keeps the port's two-panel layout.

## Prowling and perception

Concealment is two bits of `WorldObject.CritterFlags` (`OcfConcealed`, `OcfMovingSilently`); the
world sets them for a critter and its followers together (`SetConcealed`). The standing clip of a
concealed critter is the crouch: `PlayerBody.Stand` and `FollowerController.SetClip` swap the
stand animation for `Concealment.StandAnimOf(body)`; the gait while moving comes from
`CritterMovement.Gait`.

Nothing is rolled. `AiKos.SeeShortfall` and `AiKos.HearShortfall` are the original's two tests and
return 0 for "perceived", else how many tiles short. For a concealed target they ask the world for
`ProwlingAdvantage(prowler, observer, seeing)` — effectiveness less
`SkillActions.ProwlingDifficulty` — and take that share off the observer's Perception.

Everything that asks "does this NPC notice that one" goes through these two: the kill-on-sight scan,
witnesses of an attack, property guards, the scripts' "can see" / "can hear" conditions, the gate of
the loot and steal windows, the hover line. Since they are called for many NPCs on every AI tick, the
two line walks (sight blocking, sound cost) are skipped when the observer is more than four tiles
short anyway.

## Not there yet

- NPCs that stand in the crouch by their data (a few dormant monsters) do not stand up before acting.
- Planting money (the player's purse is not shown in the window).

While a skill waits for its target, `CursorArt` selects the skill pointer.

## Testing

- `SkillActionsTests` (editor Test Runner): the Repair cases — the outcome whatever the roll, the wear
  by training, the refusals, the Master and a broken item; the Pick Pocket cases — taking, planting,
  who is caught, the alignment.
- `ProwlingTests`: the difficulty of being seen and heard, sound through walls, the backstab.
- In Play Mode, target a damaged item with Repair, then try Pick Pocket on a nearby NPC. Verify cancellation, range and the selected actor before applying either skill.
