# Combat and AI

The combat mode and the turn order are separate. **R** draws or puts away the player’s weapon. **Tab** switches between real time and turns. A companion draws when it takes a combat goal. Use **Enter** to finish a turn and [Controls](controls.md) to rebind the actions.

## From intent to damage

| Step | Where to look |
|---|---|
| Preview | `ArcanumSectorDemo.ActionPointPreview.cs` estimates the cost under the pointer. `TurnBar` displays the result. |
| Turn | `CombatManager` builds the nearby roster and tracks the current actor, action points and turn sequence. |
| Attack | `ArcanumSectorDemo.WeaponAttacks.cs` handles approach, release and ammunition. `WeaponProjectile` tracks a ranged shot. |
| Resolution | `CombatMath`, `CombatStats` and `ArcanumSectorDemo.WeaponDamage.cs` combine the attacker, weapon, target and damage types. |
| Script response | `CombatScriptCallbacks` dispatches combat notifications. A heartbeat can take over a decision. See [script integration](scripting.md). |

## NPC decisions

`NpcCombatant` owns the current combat goal. The focus code checks orders, remembered opponents and nearby threats. A [companion](followers.md) can remain engaged after losing one target if another is available. The AI checks healing, equipment, movement, [spell choices](magick-spells.md) and grenade use against the actor’s state. The same turn budget applies to player and NPC actions.

To compare modes, start with the same manual save and weapon. Check the preview and the actual cost of approaching and attacking. Repeat with an object in the line of fire. For automated checks, start with `CombatManagerTests`, `CombatScriptCallbacksTests`, `NpcCombatFocusTests`, `FollowerCombatTests` and `WeaponProjectileTests`.
