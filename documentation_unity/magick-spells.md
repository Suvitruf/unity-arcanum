# The spell system

Spell mechanics come from the original rules files. The parser preserves the ordered instructions for
Begin, Maintain, End and animation callbacks; the runtime executes those instructions for each selected
target. Players, NPCs, items and scripts share this pipeline.

## Architecture

| Type | Responsibility |
|---|---|
| `SpellRulesResolver` | Loads all 223 native entries; exposes the 80 learnable college spells separately |
| `SpellRulesResolver`, in `SpellComponentResolver.cs` | Parses stage selectors, component order, flags, effect payloads and branches |
| `SpellRules` | Costs, mastery, resistance, duration intervals and maintain capacity |
| `Casting` | Checks admission, pays costs, resolves resistance and executes components |
| `SpellMaintenance` | Tracks invocation identity, target membership, owned mutations and scheduled stages |
| `SpellResources` | Pays with cells, item charges, worn mana reserves and fatigue; recharges worn reserves |
| `SpellHitRules` | Resolves shield hit visuals, Entangle saves and Water Walking removal damage |
| `SpellTargetMatcher` / `SpellGeometry` | Object eligibility and spell traversal through walls, doors and cover |
| `ArcanumSectorDemo` spell partials | Connect casting to world objects, movement, summons, control and presentation |
| `SpellSaveMapper` | Serializes active graphs and restores them without casting again |
| `ItemSaveMapper` / `WorldItemStore` | Preserve item instance data and canonical ownership across ordinary and spell-created items |
| `MaintainedSpellBar` | Displays the five retail HUD slots and dismisses selected maintains |

The rules assembly, `Arcanum.Magick`, has no Unity dependency. Runtime callbacks connect its data to
characters and world objects. See [the original engine documentation](../documentation/magick.md) for
the underlying formats and rules.

## Learning and spell identity

`Advancement.TryLearnSpell` checks Intelligence 5, Willpower, character level, available points
and the next rank. It updates magick points before writing the rank, so equipment scripts see
the prior rank during the change. Slots 0–15 of `WorldObject.SpellTech` hold the ranks. Slot 16
holds one mastered college and slots 17–24 hold technology degrees. NPC script queries can read
the ranks before combat initializes the actor. The spell book binds definitions by ID.

The player save stores known IDs and the separate `spellMastery` field. Loading restores ranks
and mastery without spending points or replaying scripts. An older save without this field has
no mastery. Zero is a valid grant for Conveyance. The script host requires a full college and
refuses a second grant.

## Casting and cleanup

`Cast`, `CastObject` and `CastAt` return a `CastOutcome`. Admission checks include range, target masks,
line of sight, disallowed spell flags and the caster's eligibility. Resource charging precedes the
per-target spell effects. An area cast pays once and each victim receives its own resistance result.
Authored filters determine whether the caster or companions are eligible.

`SpellOrigin` keeps the parent, source and attacker distinct. For instance, a thrown item
can be the parent while the thrower receives credit. `SpellHitRules` checks the parent
for the self exemption both at Begin and on a hit. The save reads the raw magick resistance
array entry. Ordinary damage mitigation uses adjusted resistance. Reflection replaces
the source for one target row and restores it before processing the next row.

A live invocation records every affected object and effect instance. This lets one dismissal, expiry,
dispel or STOP_SPELL operation remove precisely that invocation's changes. Shared spell flags remain
set while another invocation owns them. Temporary transformations retain their original art value.

The critter's sector supplies its aptitude bias. Backgrounds read the clock, terrain
and lighting through the same stat path as learning and concentration. Each invocation
retains source and parent aptitude for delayed effects. The target's aptitude stays live.

The simulation clock drives upkeep and duration stages. `SpellRules.CastCost` calculates the
display price. `SpellResources.CanPay` checks the undiscounted price without draining reserves.
`ChargeCost` rounds up half the base price for a master, then doubles it for a dwarf.
Mastery doubles upkeep and duration intervals.
For timed item effects with a zero base period, `DurationIntervalSeconds` applies
the one-second minimum before stat scaling. Poison has
separate severity and game-time damage and recovery clocks.

Spending the last point of fatigue succeeds and knocks the caster unconscious. The spell's Begin effects still run. The same interruption rule applies to existing spells and the new cast one game millisecond later. It checks the actual source and skips technology and item triggers without upkeep. An instant heal stays applied. A maintained bonus ends.

Each actor has a recovery deadline 80 game seconds after the first fatigue debit. Further spending leaves it in place. At the deadline the simulation reads the current healing rate including modifiers. A clock jump accounts for elapsed intervals in one recovery event and orders it against spell upkeep.

A Summon component supplies a basic prototype number directly or through a list.
The interpreter adds 20 once before loading the physical prototype. The object then owns
its physical number, including in saves. Newly summoned NPCs start hidden until the
program reveals them. The program also controls recruitment and dismissal.

A summon can be dismissed while its opening animation is still running. The reveal callback must complete before the dismissal callback can target the creature. The two animation goals may share a visual slot. Only the final callback retires the invocation in this case.

## Saves

Active spell records contain source and target identities, timers, stages, resistance outcomes,
effects, flags, transformations, summons and visual state. Restoration waits until referenced objects
exist and never pays a cost or rerolls resistance. Independent timed effects are stored with each actor.
Permanent non-item creations that outlive an instantaneous invocation have separate world records.
Ordinary items, including spell-created items and disarmed equipment, use the shared item store. Their
OID identifies the same object in inventories, on the ground and in spell references. A canonical item
record suppresses its old authored location or stale inventory copy, and consumed items leave tombstones.
Restoration retains records whose destination holder or sector has not loaded yet.

The loader reserves invocation slots before resolving objects. A late binding keeps the
same position in the 512-slot table, so a first-match lookup is independent of sector
load order. Older saves without slot numbers use saved list order. The five HUD positions
are separate. A pending projectile retains the elapsed flight time and step count.

Worn mana reserves retain recharge debt and event progress. Player, follower and world-object overlays
also preserve poison, permanent spell flags and timed combat conditions. Older saves remain readable, but cannot recover state
that an earlier version did not record. See [save architecture](saves.md) for item ownership and restore order.

## Effects and interface

All six eye-candy slots use the shipped art and component instructions. Playback supports separate
front/back layers, authored sounds and light masks, reverse/random-start flags and animation callbacks.
Projectiles and damage effects use the same invocation as the resulting gameplay effect.
A projectile turns the way it flies and is drawn among the things of the tile under it, like an arrow. When its target has moved by the time it arrives, it flies on to where the target is then. When the spell has ended on the way, as by the death of the target, it flies on without an effect.
An effect with no modifier row still has an ID and a cause. For example, the temporary
marker for Strong Poison is independent of the character's poison level.

Script operands for spell effects pass through `SpellEyeCandyResolver.Pack`. For example,
236 and 240 select the same slot. The separate script effect file uses the original
operand directly. A stacked animation waits for the current goal. The reverse sound
variant uses slot eight of its group when available.

The [character sheet](character-editor.md) snapshots each college rank on opening. Undo refunds the last purchase
above that rank and clears learned spell bindings. The spell tray rechecks knowledge when
clicked. Its item tab uses the selected object's five spell fields. An item spell hotkey
stores the spell ID and the object's OID, resolved after inventory loading. The two recent
actions are independent of these slots. The sheet and hotkeys use the message window's
temporary spell cards. The rotating tabs show only the name in their own text area.

Rebuild the sheet with **Arcanum → UI → Create Character Sheet Prefab**. After changing `InterfaceHudBuilder`, run **Arcanum → UI → Create Main Interface HUD Prefab**.

`MaintainedSpellBar` shows [spells the local player maintains](../documentation/magick.md#maintained-spells). An automatic interruption clears the slot before the dismissal animation ends. A click keeps the existing icon disabled during dismissal. The builder sets `SpriteSwap` before the buttons first become active so Unity never tints the disabled slots. Only hover and press override the base image. The bar sizes the image after updating those overrides, allowing the same slot to switch between a 32×32 empty square, a 35×35 cover and a spell icon at its native size.

## Integration checks

Use the installed data when checking a component. Several engine paths share the same catalog.

- Compare maintained spells at Intelligence 8 and 20. Check the Strength of Earth and Summon Seether icons and dismiss one spell by clicking its icon.
- Check the archive returned by `DatVirtualFileSystem.TryGetEntry`. When both archives supply
  `rules/spelllist.mes`, `MountGameArchives` selects archive 4 ahead of 3. Compare the body
  forms' End order, Heal Light stacking and Charged Regenerate's cell cost and healing.
- Check the event that initiated a cast. Equipment dispatches wear changes before its
  scripts. Hit events visit the defender's slots first, then the attacker's, and pass
  the actual striking item. Passive triggers consume no action points.
- Verify world effects after a successful cast. Knockout queues interruption for magic sourced by the unconscious actor.
- Test both Fate consumers and effect timing. A forced save seeds 10% reduction before
  the stat save. A successful stat save can raise it. Rest and travel run overdue events once and
  schedule their next interval from the new game time. Item reserves use elapsed time.

EditMode tests cover parsing, rules, target selection, cleanup, script options, poison and
graph restoration. The `TestSpells.unity` scene helps inspect art. Verify projectile timing, visual
ownership and pixel placement in a licensed installation.
