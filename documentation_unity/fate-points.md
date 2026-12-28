# Fate points

The rules are the original's — see [`documentation/fate-points.md`](../documentation/fate-points.md).
This page says where they live in the Unity project.

## The pieces

| Part | Type / member | File |
|---|---|---|
| Arming, switching off, using up | `FateRules` (`Activate`, `Deactivate`, `Resolve`), `Fate` | `Rules/Character/FateRules.cs` |
| The points and the armed fates | `PlayerCharacter.Story.FatePoints`, `ArmedFates` | `Rules/Character/PlayerCharacter.cs` |
| The window | `FateWindow`, built by `FateWindowBuilder` (menu *Arcanum → UI → Create Fate Window Prefab*) | `Runtime/UI/FateWindow.cs` |
| The button, the counter, the key | `InterfaceHud.OpenFate`, `FateText`; `GameAction.OpenFate` (F, rebindable) | `Runtime/UI/InterfaceHud.cs` |

## Where each fate is asked for

A fate is used up by `FateRules.Resolve(critter, fate)`, called where the original calls
`fate_resolve`:

| Fate | Call site |
|---|---|
| the six skill fates | `SkillActions.Invoke`, after the critical has been rolled |
| critical hit, critical miss | `CombatMath.ResolveAttack`, after the roll, the critical and the dodge |
| force good reaction | `ArcanumSectorDemo.ApplyFateToConversation`, as a conversation opens |
| spell at maximum | `Casting.ExecuteStage` — the caster counts as having an aptitude of 100 for that casting (`MaintainedSpell.ParentAptitude`) |
| save against magick | `Casting.RollResist` |

`Resolve` answers false for anybody but a player's character, so the call sites need no test of
their own. `PlayerCharacter.FateResolved` tells the window to let a button up.

## Testing

Run `FateRulesTests`. In Play Mode, spend a point, cancel an unused selection and confirm that the point returns. Reopen the window after a fate resolves and check that its button is no longer pressed. Test Space and Escape separately.
