# Scripts, actions and gameplay events

The script VM is an engine-independent assembly. `ScriptVm` evaluates conditions, resolves operands
and object sets, executes control flow, and calls `IScriptHost` for world behavior. `ScriptHost` answers
from the creature or thing it is asked about, the player's story and the tables of the game, and passes
on to the world (`IScriptWorld`) what moves, fights, appears or goes there.

All 142 action types have dispatch handlers, and all 53 condition types have substantive query bodies.
Bad associates, maximum followers and physical breakage use shared ownership, stat and object-state rules.
These counts describe source coverage. Some implemented conditions use limited host queries, and an
action handler may depend on an incomplete engine subsystem.

## Object targets and follower state

`ScriptTargets` implements all 24 focus selectors. ANY and EVERY variants return the same members;
the VM applies the quantifier, and both return false for an empty set. Single-object operands take
the first member; loop actions iterate the resolved snapshot.

| Selector family | Membership |
|---|---|
| Single object | Triggerer, attachee, extra object, local object, current loop object or local PC |
| Followers | Triggerer's ordered direct followers |
| Party | Triggerer alone in single-player, matching the original party selector |
| Team | PC triggerer followed by recursive followers; NPC triggerer alone |
| Group | Direct followers followed by the triggerer |
| Vicinity | Critters, scenery, containers, portals or loose items in an attachee-centered viewport tile rectangle |

Ordered `FollowerOids` are authoritative. Recursive traversal yields the direct list before each
member's descendants. Waiting removes direct membership while retaining the leader. Save records
preserve order, explicit empty lists and unresolved identities. The shared `FollowerRules` also drives
follow admission and capacity queries: only direct, non-forced followers count against the effective
maximum. Bad-associate checks inspect the PC leader's recursive summoned followers, excluding animals,
familiars and switched-off or hidden associates.

`FollowCritter` retains the requested immediate leader, including NPC-led chains. Scripted follow
uses the native forced operation. Ordinary recruitment and unwait share `ai_params` reaction,
alignment and level thresholds plus capacity, with the original mind-control, master-Persuasion,
competing-leader and forced-follower check order.

Dialogue `jo/uw <force> <line>` runs the preliminary admission check, optionally ignoring capacity,
then joins/unwaits and redirects on success. Its seven refusal outcomes select native generated
replies and an acknowledgement that keeps the selected option's original target. The force argument
does not bypass the preliminary reaction, alignment or level tests.

`OBJ_FOLLOWING_PC` compares two singular operands: the first object's immediate leader must equal
the second object. It does not quantify over an ANY/EVERY set or test travelling-party membership.
Waiting and death can preserve that leader pointer while removing direct membership. Death clears
forced status; resurrection tries an unforced rejoin using current admission rules and clears a
failed leader pointer. Save restoration silently rebinds the recorded graph without rerunning these
checks or changing its order.

Vicinity excludes carried, equipped and contained inventory objects; there is no native inventory-set
selector. Corpses and DONTDRAW objects remain eligible. The cached local camera supplies the viewport
size and zoom; the host follows native integer projection and sector ordering. Sets normally stop at
100 objects. Group safely supports the original extra triggerer entry without its buffer overflow.
Discovery currently sees materialized objects with supported art. It does not load missing bodies or
provide the original engine's unloaded-mobile registry or multiplayer party enumeration.

`ObjectBreakage` interprets each object's native broken state: portal/container/scenery/trap flags,
or the destroyed bit on item-type art. A dead critter is not a busted object. Those queries and saved
trap flags are implemented independently of the remaining general material-damage and BUST pipeline.

## Script attachments

`ObjectInstanceReader` and `ObjectProtoInfo` retain all 36 sparse attachment slots, including script
numbers, local flags and four packed counters. `ObjectBuilder.FillScripts` follows whole-array
inheritance: an absent instance array inherits the prototype; a present array replaces it completely.
An explicit empty array clears the attachment list.

`WorldObject.ScriptNumber` and `SetScriptNumber` provide one mapping for dispatch and script replacement.
`ScriptSlot` holds per-object local state. `WorldDeltas`, `ItemSaveMapper` and the player's script
snapshot preserve replacements, explicit zero removals and cleared authored flags/counters. Follower
records preserve the same complete attachments and local state across maps, together with whether the
first heartbeat already ran. Restore reconstructs this state without replaying gameplay events.

## Dialogue hand-off

`CALL_SCRIPT_EX` preserves the selected triggerer when invoking the conversation slot. Only a PC triggerer can open a conversation with `SAT_DIALOG`. The VM flushes local flags and counters before the first node reads them. Returning from the conversation resumes the speaker’s current dialogue attachment.

`FLOAT_LINE` checks the viewport-sized vicinity around the triggerer for a PC and visits every resolved speaker. A missing listener also prevents the line's effects. `PRINT_LINE` uses the attachee and sends the requested message kind to the HUD.

Nested `CALL_SCRIPT` invocations start with the called file's header and share it across the selected pairs. Each timer starts with a fresh header. Its `SAP_USE` attachment point lets the VM identify the event while the object's use slot retains its own flags, counters and script number.

## The game clock and the AI tick

`TimeOfDay` advances the calendar at the original's pace: eight game seconds for each real second
(`TimeOfDay.GameSecondsPerRealSecond`). A game hour is seven and a half real minutes. A new game
starts at the hour the module's `rules/gameinit.mes` names (15:00 in Arcanum). `ClockSpeed` on the
world component multiplies the pace; it is a development knob and is 1 in the game.

Time stands still in two cases, as in the original (see
[`documentation/game-clock.md`](../documentation/game-clock.md)):

| When | What stands | How |
| --- | --- | --- |
| Turn-based combat | the calendar and the simulation; animations go on | `TimeOfDay.Paused`, `WorldSimulation.IsPaused`; each round adds one game second |
| The main menu is open | everything: the calendar, the simulation, animation, movement | `ArcanumSectorDemo.HoldTimeUnderTheMainMenu` sets `Time.timeScale` to 0 and back to 1 |

The clock runs on under every other window and through a conversation. A frame adds a quarter of a
real second at most (`TimeOfDay.MaxFrameSeconds`), so a hitch or a sector streaming in does not
throw the hour forward.

There are two ways to count a delay, and a timed system picks one:

- **On the calendar** (`TimeOfDay.Calendar.TotalMs`, game milliseconds) — anything with a deadline
  that has to survive a save or a night's sleep: locks, delayed script calls, a follower left
  waiting, decaying items.
- **On simulation time** (`WorldSimulation`, real seconds, stopped together with the calendar) —
  per-frame work and short periodic sweeps: spell durations, poison, fatigue, the AI sweeps. A delay
  the original gives in game milliseconds is converted with `TimeOfDay.RealSeconds`.

The original counts an NPC's AI tick — 250 to 5000 milliseconds by its distance from the player — on
the game clock. `ArcanumSectorDemo.AiTickSeconds` converts it to real time (31 to 625 ms), and
everything an NPC does on that tick keeps its own next-tick stamp: heartbeat scripts
(`TickObjectHeartbeats`), day and night places (`TickStandpoints`), looking for someone to attack on
sight (`TickKosPerception`), and a follower's look at its leader (`FollowerController`).

For a live check, approach the stranger at the crash site. His heartbeat reveals him and changes his destination. Watch when he approaches, starts the conversation and returns.

## Inventory and combat callbacks

`InventoryTransactions` is the shared gameplay transfer boundary. Pickup, drop and inter-holder
transfer run the native veto callbacks before changing ownership. Insertion and removal emit the
corresponding wield and inventory notifications in order. Equipment refresh exposes a nested re-wield
state for script queries. `NotifyItemMoved` and `NotifyItemDropped` perform the committed ownership,
rendering and persistence changes and also support silent reconstruction.
Nesting depth fixes an original re-wield bug: retail's global boolean could become false when an
inner refresh returned while outer callbacks were still running.

`Critter.SetAptitudePoints` updates native magick/tech point bases (22/23), clamps to 0..210 and invokes
that refresh even when the clamped value is unchanged. Script adjustments and purchases share it,
including technological skills. Effective points feed aptitude and script stat queries. Explicit bases
persist for PCs, NPC deltas, followers and spawned actors; old PC saves reconstruct missing bases from
known spells, technological degrees and base tech-skill ranks. NPC bases come from authored stats.
Loading and generic effect changes remain silent, matching native reconstruction and effect behavior.
Item-light recalculation during re-wield remains dependent on the missing native lighting service.

`CombatScriptCallbacks` preserves callback roles and ordering. Victim damage callbacks can veto the
whole damage operation, while a recursion guard suppresses nested callbacks without blocking nested
damage. Weapon results and worn armor damage are notifications. NPC ENTER/EXIT_COMBAT follow fighting
state changes; START/END_COMBAT follow AI cycles and subturns rather than global battle transitions.
Followers receive LEADER_KILLING after a credited leader kill.

The opening path handles `UNLOCK`. Throwing, resting and breaking objects dispatch `THROW`, `LEADER_SLEEPING` and `BUST` respectively. `SAP_DIALOG_OVERRIDE` supplies generated text. The executable conversation entry is `SAP_DIALOG`.

## Scripted skills and waiting

`ScriptedSkillController` approaches a live target, takes movement ownership for the action, invokes
the shared `SkillActions` rules once, and restores controller ownership on completion or cancellation.
The rules handle effectiveness, difficulty, rolls and the applicable healing, repair, lock and theft
payloads. Steal-100-coins first verifies the victim's funds and then performs a Pick Pocket attempt.
Committed changes use the same item ownership and save paths as other gameplay.

`FollowerWaitRules` retains leader identity and schedules the native game-time patience deadline.
Waiting flags, leader, deadline and resulting reaction/gold/item changes persist. Pending scripted
approach and animation goals do not yet resume from saves.

Skill checks use the available perception queries. Where the native luminance query is unavailable,
its difficulty contribution is omitted; no synthetic light reading is supplied. This remains a fidelity
limit, along with the broader perception and lock-admission behavior.
Ranged cover uses the existing tile line-of-sight query. Native guard notification after a lock attempt
and skill-result UI feedback remain incomplete.

Gold transfers avoid an original currency-duplication bug: if destruction of an exhausted source stack
is vetoed by its script, the recipient is not credited while that stack remains intact.

## Crafting actor context

`StartSchematicUi` resolves the selected crafter and its local PC UI owner. `CraftingWindow.BindCrafter`
uses that actor's degrees, expertise and inventory throughout. NPCs cannot inherit the player's Found
schematics, and their books reset to the Learned view. Ingredient selection follows authored alternative
order and excludes worn, broken or description-overridden items. Products are created loose and then
transferred normally, allowing pickup and insertion scripts to run. The dialogue `su` service order
uses this same host with the speaking NPC as crafter.

The existing `CraftingWindowBuilder` supplies the layout; these actor-context changes add no serialized
controls and require no prefab regeneration.

## Checking script integration

Run `ScriptVmTests`, `ScriptAttachmentTests`, `ScriptConditionHostTests`, `ScriptTimeEventsTests` and `CombatScriptCallbacksTests`.
Regression suites cover sparse attachment parsing and inheritance, save round trips, callback order
and veto behavior, nested damage and inventory callbacks, actor-specific crafting and skill rules.
These tests do not replace a campaign playthrough.

For an end-to-end check, compare a scripted conversation with a generic greeting. Try an action that a script vetoes and check that the default operation leaves the target unchanged.
