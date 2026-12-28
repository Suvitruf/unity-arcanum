# Followers

See [companions in the original game](../documentation/followers.md) for admission, orders and loyalty. This guide follows the same operations through the Unity components.

## Spell ownership and death

A summon keeps its spell owner through kill attribution. Death queues interruption for the next simulation step and releases the icon immediately. Ordinary possessions drop before dismissal. The caster receives credit for a companion’s kill without an alignment penalty for the caster’s own summon.

## What is implemented

| Part | Where | Engine counterpart |
|---|---|---|
| Leader pointer and the leader's ordered follower list | `WorldObject.LeaderOid`, `WorldObject.FollowerOids` | the leader field and follower array |
| Who may join | `FollowerRules.CheckFollow`, `ArcanumSectorDemo.CheckFollowerAdmission` | `ai_check_follow` |
| Joining and leaving | `ArcanumSectorDemo.FollowCritter`, `DisbandCritter` (`…FollowerLifecycle.cs`) | `critter_follow`, `critter_disband` |
| Waiting and its patience timer | `FollowerWaitRules` | `ai_npc_wait`, the wait-here time event |
| Re-checking the leader: warning, then leaving | `FollowerRules.CheckLeader`, `ArcanumSectorDemo.CheckFollowerLoyalty`, called from `FollowerController` | the idle tick at `0x4AC380`, `ai_check_leader` |
| Walking after the leader | `FollowerController` | `anim_goal_follow_obj` |
| Fighting alongside the leader, objections | `ArcanumSectorDemo.FollowerCombat`, `NpcCombatant` | `ai_attack` relay, `ai_check_upset_attacking` |
| Fleeing | `ArcanumSectorDemo.ShouldFlee` | `ai_should_flee` |
| Group orders on F1–F6 and named speech | `FollowerOrders.GiveToAll` and `Broadcast` | `broadcast_msg` |
| Hover over a portrait to examine and highlight the companion. Folding and scrolling persist with the current save. | `FollowerPanel`, `HoverController`, `WorldSaveData` | `follower_ui_message_filter`, `follower_ui_save` |
| Orders to one follower: the portrait's command menu, and the wait for a Walk or Attack target | `FollowerPanel`; `FollowerOrders.GiveToOne`, `Aim`, `AimAt`; `Targeting`; `PlayerPointer.ClickOn` | `follower_ui_message_filter`, `follower_ui_execute_order`, `broadcast_msg` |
| Remarks in a fight: near death, the player's critical hits and misses ("Combat taunts" option), fleeing | `ArcanumSectorDemo.CombatScripts` (`SayNearDeath`, `TauntPcCritical`, `CryOutFleeing`) | `ai_npc_near_death`, `ai_npc_witness_pc_critical`, `sub_4AABE0` |
| Follower skills for disarming traps and picking locks | `SkillActions.PickBestFollower`, `ArcanumSectorDemo.PickSkillUser`, `GameplaySettings.FollowerSkills` | `skill_pick_best_follower` |
| Levelling with the player | the auto-level schemes; `GameplaySettings.FollowerSchemes` lets the player choose one | `level.c`; the choice is ours |
| Portraits | `FollowerPanel`, built by `InterfaceHudBuilder` | `follower_ui.c` |
| Dialog orders `jo` `lv` `wa` `uw` `sc` `so` | `DialogScriptEvaluator`, `IDialogHost` | `dialog.c` |

## How loyalty works here

1. A change of the player's alignment (`CharacterStory.Alignment`, which every writer goes through)
   raises `AlignmentChanged`; `ArcanumSectorDemo.OnPlayerAlignmentChanged` marks each direct follower
   with `OnfCheckLeader` and the direction. `AdjustReaction` does the same for a follower whose
   reaction to its leader was lowered.
2. `FollowerController` runs `CheckFollowerLoyalty` when the follower stands idle, at the engine's AI
   tick interval (0.25 s beside the leader, 5 s at 30 tiles).
3. `CheckFollowerLoyalty` runs the admission check again. A follower that would not join any more
   leaves, is marked jilted and floats its "won't follow" line. Otherwise, if it was marked, it
   floats a warning when the leader is near the limit.

Lines are taken from the follower's own override dialog when it has one, else from the shared
`gd_npc_*` tables, as the engine does.

## Membership, movement and combat

`Broadcast` shows the PC's words in green and matches commands using `mes/broadcast.mes` and `rules/broadcastrules.mes`. A leading `#` addresses every direct follower within ten tiles. A name addresses the first matching follower within that radius. The command must match a complete word or phrase after leading spaces. This also applies to the text sent by the portrait and group shortcuts. For example, the shipped F6 line says “Follow” without an address, so it only produces speech.

`Party.Members` includes the whole active group. Use `DirectFollowersOf` for orders or script events that address only one leader's own followers. For example, a kill by a companion's follower can affect the player, but only the player's immediate followers receive `Sap.LeaderKilling`. A scripted teleport checks unconsciousness at the first level, then carries each travelling member's group recursively.

Destroying a leader releases the direct followers, including those waiting. Their own followers stay with them. A rejected destroy action leaves the branch alone. A destruction record lets the loader distinguish permanent removal from temporary absence. A dismissed summon needs this record only if the save already tracks the actor or a saved follower still refers to it.

When a companion rejoins, `FollowerController.SetLeader` starts from the actor's current tile and drops the former walk order. `DetachLeader` removes effects shared by the previous leader. Restoring a saved link bypasses admission and preserves the order of the leader's list.

`TryIdlePickup` selects an item and `ScriptedSkillController` walks to it. `PickupDestination` resolves the current pile or ground tile from the item itself, so another actor can take a different item and collapse the pile without cancelling the walk. Opening the inventory pauses collection.

`NpcCombatant` owns the next targeting decision when a companion loses its opponent. `EndCombatIfNoEnemies` gives the companion time to check nearby and remembered enemies before leaving combat. A deliberate attack by the leader can lower the companion's reaction and trigger a loyalty check.

Drawing the player’s weapon leaves idle companions at ease. A companion draws when it acquires a combat goal. Scripted travel clears the old target and enemy memory. A jump on the same map preserves a travelling actor’s remaining action points. If an NPC sends the party away on its own turn, the player starts a fresh turn. Moving to a different map ends combat.

An NPC that crosses a sector boundary takes its equipment to the destination sector. A mobile record stores the new location and suppresses a duplicate at the original placement. A companion can retain a target while the old sector unloads.

## Checking companions

| Check | What to inspect |
|---|---|
| Membership | `FollowerLifecycleTests` and `FollowerMembershipTests` exercise nested leaders, disbanding and waiting. |
| Combat and travel | `FollowerCombatTests` and `FollowerSectorTests` cover combat state and loaded or missing destinations. |
| Portraits | Hover to examine, left-click to target and right-click to give orders. Fold the panel and load a save to check its position. |
| Pursuit | Follow a moving enemy beyond its original sector. Return to the area and check for a duplicate and missing equipment. |
| Collection | Order two companions to collect the same item. Only one should receive the object. |
