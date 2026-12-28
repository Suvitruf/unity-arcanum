# Magick — Arcanum's spell system & eye-candy data

Arcanum groups **80 learnable spells into 16 colleges**. A character pays with fatigue after
drawing on worn mana reserves. The same interpreter runs 143 other programs including effects from
equipment, consumables, scripts and technology. Each program combines targeting rules, a sequence
of instructions and up to six visual slots.

The mechanics below describe the English 1.0.7.4 release. The function names follow arcanum-ce
(`magictech.c`, `animfx.c`, `spell.c` and `name.c`). Where the two versions differ, the addresses
identify the instructions in the original executable.

## The 16 colleges

Spells are grouped into 16 colleges, declared in order (`spell.h:6`):

| # | College | # | College |
|---|---|---|---|
| 0 | Conveyance | 8 | Meta |
| 1 | Divination | 9 | Morph |
| 2 | Air | 10 | Nature |
| 3 | Earth | 11 | Necromantic (Black) |
| 4 | Fire | 12 | Necromantic (White) |
| 5 | Water | 13 | Phantasm |
| 6 | Force | 14 | Summoning |
| 7 | Mental | 15 | Temporal |

Each college holds exactly **5 spells**, ordered by level (1–5). The mapping is purely positional
(`spell.h:142`):

```
COLLEGE_FROM_SPELL(spell) = spell / 5
LEVEL_FROM_SPELL(spell)   = spell % 5
```

So spell 0 is Conveyance level 1, spell 4 is Conveyance level 5, spell 5 is Divination level 1, and
so on up to spell 79 (Temporal level 5). The full ordered list of the 80 spell identifiers is in
`spell.h:28` — e.g. Conveyance runs Disarm / Unlocking Cantrip / Unseen Force / Spatial Distortion /
Teleportation; Necromantic White ends at Resurrect; Temporal ends at Tempus Fugit.

The internal table has 223 entries (`MT_SPELL_COUNT`). IDs 0–79 form the learned book, IDs
80–139 cover additional magick programs, and IDs 140–222 occupy the technological block.

The engine stores one rank per college. A character knows all the spells up through that rank.
A normal purchase costs one character point and raises the rank and the character's magick points
by one. It requires the next spell in sequence, Intelligence 5, the spell's Willpower requirement
and the minimum character level. The five tiers normally require WP 6, 9, 12, 15 and 18 and
character levels 1, 1, 5, 10 and 15.

A separate slot at index 16 (`SPELL_MASTERY_IDX`) starts at −1. A script can award mastery of one
college after the character reaches rank five. Learning its fifth spell only makes the character
eligible. The grant checks both the rank and the empty mastery slot (0x4B1C70).

In unmodified 1.0.7.4 the Summoning instructor can offer a trial too early.
On a return visit, dialog 1984, reply 39 checks for 30 magick aptitude and
an available trial. It omits the Summoning rank check. Completion script
2698 grants reputation 1040 before requesting mastery of college 14.
Reputation alone therefore cannot prove mastery. Learn all five Summoning
spells before taking the trial and check that no other college was mastered.

## Casting cost and concentration

The number in a spell description, the amount needed to start casting and the final charge can
all differ. For an ordinary learned spell with base cost 5 in a mastered college, a human sees
2, needs resources for 5 and pays 3. A dwarf sees 5, needs resources for 10 and pays 6.

| Step | Calculation in the original executable |
|---|---|
| Display (`spell_cast_cost`, 0x4B1660) | Double for a dwarf, then halve for mastery with integer truncation. |
| Affordability (0x4508A0 and 0x450940) | Check the base cost with dwarf doubling, before any mastery discount. At this stage the character keeps the reserves and fatigue. |
| Begin payment (0x4507D0) | For mastery, halve and round up using the original cost's low bit at 0x45082B–450838. Then double for a dwarf. A spell can defer the debit, as Teleportation does until the destination is confirmed. |
| Upkeep | Double the amount for a dwarf. Mastery doubles the interval between payments. Resistance can cause an additional charge. |

Ordinary payment draws from worn mana stores in equipment order, then applies the balance as
fatigue damage. The balance must leave current fatigue **above −15**. A further check happens
after the debit. Negative fatigue can fail a maintained spell or one with a zero duration period,
even though resources have been spent. A charged item has its own payment path. Some devices use
cells through explicit program instructions.

Take a human casting Hellgate at its ordinary price of 30 with no reserves
or other modifiers. With 15 fatigue left, the game refuses the payment and
takes nothing. At 16 it deducts 30, leaves −14, knocks out the caster and
returns failure. At exactly 30 the payment succeeds, but reaching zero still
causes unconsciousness and a request to interrupt spells. With 31, one point
remains. Even a master paying 15 must pass the initial check against 30.

When both source and parent are characters, the engine tests current IN and WP again at Begin
and on upkeep (`sub_452F20`). Losing concentration can end a spell the character still knows.
In turn-based combat an ordinary spell costs four action points. Checking whether the character
can aim, spending action points on the casting animation and charging fatigue are separate steps.

## Aiming

A spell that needs a target puts the interface into its spell mode (`spell_ui_activate`, `ui/spell_ui.c:115`, `0x57BC70`). One that takes only its caster, no target at all or all things within a radius is cast at once. One that may be cast on a creature is cast on the caster at once when Shift is held, and stays aimed for the next click (`0x57BF26`).

| Input in spell mode | What it does |
| --- | --- |
| Left button on something the spell takes | Casts it (`spell_ui_apply`, `0x57C110`). **The spell stays aimed**, and the next click casts it again |
| Left button on anything else, or on nothing | Nothing. The spell stays aimed. Only a healing spell says why: "The target is already fully healed." |
| Right button | Ends the mode (`spell_ui_cancel`, `0x57BFF0`) |

The mode also ends when another one begins: a skill, an item or another spell is taken up, a window opens, a conversation starts. A spell aimed at a carried thing, Divine Magick, waits in the inventory window, and the right button beside an item ends the mode and closes the window with it: leaving a spell or a skill always leaves the mode below it too (`intgame_mode_set`, `0x551A80`). Over an item the button belongs to the item, and the spell goes on waiting.

An item that is aimed behaves otherwise: it is used once and the mode is over (`item_ui_apply`, `0x571CB0`).

## From a cast order to the effect

A spell order occupies its caster until the casting animation finishes. In real time up to four more orders can wait behind it. The oldest waiting order goes first. Turn-based combat refuses a second order while the first is running. An effect triggered by an item event takes a separate path and skips the ordinary checks to stand up and leave concealment.

For an ordinary spell with casting art, the action frame releases the spell once. A direct spell enters BEGIN at release. A missile has its own flight and enters BEGIN on arrival. The end of the casting animation frees the actor even if the missile is still moving or the spell continues under maintenance. Interrupting the attempt before release charges the spell and discards its pending effect.

## The rules table: `rules/spelllist.mes`

Every spell's mechanics live in `rules/spelllist.mes`. Each magictech `n` owns a **50-key block**
starting at `1000 + 50·n` for IDs 0–139 and `3000 + 50·n` for IDs 140–222
(`magictech.c sub_450090`). The latter IDs are technological entries. The lines:

| Key | Line | Contents |
|---|---|---|
| +0 | targeting | `AoE:` flag list, plus per-action lists (`[Begin]AoE:`, `[End]AoE:`, `[Callback]AoE:`) and `Radius:`/`Count:`. The plain `AoE:` list is OR'd into **every** action; the `[Begin]` list ORs into the BEGIN action — their union is what the targeting cursor uses. |
| +1 | header | `IQ:`, `Cost:`, `Maintain: (cost @ period)`, `Duration: (period @ stat)`, `DurationStatInfo: (level @ modifier)`, `DurationTriggerCount:`, `Resist: (stat_name @ value)`, `Range:` in tiles (default 99; all 80 spells of the book keep it; a cast beyond it is refused without a word, `0x4564E0`), `Info: neutral/friendly/aggressive/may_be_aggressive`, `Disabled:` |
| +2 | animation | `CastingAnim:`, `Missile:`, per-action caster/target fx pairs (`[Begin]Caster:` …), `Is_Tech:` |
| +3 | stacking | `No_Stack:`, `Cancels_SF:`, `Disallowed_SF/TSF/TCF:`, `ItemTriggers:` |
| +4 | AI | `AI_Offensive:`, `AI_Defensive:`, …, `No_Resist:`, `No_Reflect:` |
| +5…+48 | components | up to 44 effect components (see below) |

Numeric pairs use the parenthesised `(a @ b)` form; `Resist:` pairs a stat **key name** from
`stat.c stat_lookup_keys_tbl` ("stat_strength" … "stat_charisma") with a save modifier that is almost
always negative. If the header omits `IQ:`, the willpower requirement defaults by spell level to
`{6, 9, 12, 15, 18}` (`magictech.c sub_457580`, `dword_5B0DE0`); the minimum *character* level per
spell level is `{1, 1, 5, 10, 15}` (`spell.c spell_minimum_levels`).

The loader stops at the first missing component key. For example, entries 115–120 have an
EyeCandy line after a gap that the loader never reaches. The 223 definitions in this release
supply 1,009 contiguous instructions. Of these, 431 belong to the 80 learned spells.

### Components — the effect mini-language

Each component line is `"[Action], <targeting overrides>, Type: <name>, <fields>"`, where the action
is one of `[Begin] [Maintain] [End] [Callback] [EndCallback]` and the `Type:` name resolves through
`rules/magictech.mes` keys 10–34 (NoOp, AGoal, …, Damage=16, Effect=19, EyeCandy=21, Heal=22,
Summon=28, …). The ones that carry most spells, with real examples:

```
{3755}{[Begin], Type: Damage, DmgType: Dmg_Normal, Dmg: 3-40, Dmg_Flags: Scaled}     // Harm
{4005}{[Begin], Type: Heal, Dmg: 5-30, Dmg_Flags: Scaled}                            // Minor Healing
{1755}{[Begin], Type: Effect, 161, Add, Count: 4}                                    // Strength of Earth
{1757}{[End],   Type: Effect, 161, Remove, Count: 4}
{2108}{[Begin], AoE: Tgt_Tile_Empty, Type: Summon, Proto: 4050}                      // Fireflash
```

- `Dmg: min-max` is a range; `DmgType:` is one of `Dmg_Normal, Dmg_Poison, Dmg_Electrical, Dmg_Fire,
  Dmg_Magic, Dmg_Acid`.
- `Type: Effect, <n>, Add, Count: c` applies entry `n` of `rules/effect.mes` **c times** (Strength of
  Earth is four stacked +1 ST effects, not one +4); the `[End]` action removes them again.
- `Type: EyeCandy, <t>, Add` attaches eye-candy slot `t` of the spell (see below) to each target;
  `Remove` detaches it. This is how a buff's glow starts and stops.

For a Summon instruction, the stored number is a **basic prototype**. Direct numbers and choices
from a summon list pass through the same conversion. Add 20 to get the numbered prototype file.
Call Air Elemental requests 28310 and uses file 28330. A visual flag can also have consequences
outside the program. For instance, Disintegrate requests an object destruction animation goal,
and Wall of Fire creates scenery that deals damage through its own animation.

### Scaled amounts

`Dmg_Flags: Scaled` (present on most damage/heal spells) means the amount is **deterministic**,
walked along the range by the caster's magick aptitude (`MTComponentDamage_ProcFunc`,
`magictech.c:2270`):

```
amount = min + aptitude · (max − min) / 100     // aptitude ≤ 0 ⇒ just min
```

A technologist casting Harm from a scroll does 3 damage; a 100%-aptitude mage does 40 — no roll at
all. Only *unscaled* components roll `random_between(min, max)`.

## Maintained spells

Summoning mastery halves average upkeep by doubling the time between charges.
These amounts are for a human without other adjustments. The casting columns
show actual charges. The original interface rounds down on odd prices, so
a mastered Guardian Ogre displays 7 and costs 8.

| Summoning spell | Cast | Mastered cast | Normal upkeep | Mastered upkeep |
|---|---:|---:|---|---|
| Plague of Insects | 3 | 2 | 1 every 10 s | 1 every 20 s |
| Orcish Champion | 10 | 5 | 2 every 10 s | 2 every 20 s |
| Guardian Ogre | 15 | 8 | 3 every 10 s | 3 every 20 s |
| Hellgate | 30 | 15 | 6 every 10 s | 6 every 20 s |
| Familiar | 60 | 30 | None | None |

These are gross charges in unpaused real time. Natural recovery, other
active spells and worn reserves affect the net change. The elemental summons
belong to the elemental colleges. Summon Undead belongs to Black Necromancy.
Neither receives a discount from Summoning mastery.

**53 of the 80 learnable spells have upkeep.** Strength of Earth costs one fatigue every ten
seconds at ordinary rates. The caster can dismiss it or lose it after a failed payment, loss of
concentration or knockout. An invocation with no source uses a separate countdown.

Partial resistance adds a separate charge to each upkeep payment. For a base fee of two and a reduction of 50%, the second charge is three, for a total of five. Losing concentration skips the ordinary fee but still attempts the second charge before ending the spell. A failed payment takes precedence over the concentration warning.

The scheduler checks how many non-tech spells the parent maintains against the integer part of
Intelligence divided by four (`sub_4545E0` and `sub_450B90`). When the count exceeds the limit, the
invocation attempting to schedule ends. The interface has five slots and saves each slot's
invocation number and occupancy. Mastery doubles both upkeep and duration intervals.

Consuming a scroll removes the item that would have paid for upkeep. The caster remains the parent of the spell and the scheduler checks the parent's mastery again at each deadline. For example, a master of Summoning who uses an Orcish Champion scroll gets twenty seconds between ticks. The spell has a finite trigger budget and the parent pays no upkeep.

The five squares on the top bar track spells the local player maintains, regardless of whom the spell affects. A spell cast on the player by someone else, a timed effect without upkeep or a technological effect leaves these slots alone. Each four points of current Intelligence open one slot, up to five. A new spell takes the first free slot. Hovering over its icon identifies the spell and highlights the target, summoned creature or caster in that order. Clicking the icon ends that spell and leaves the other icons in place.

An automatic interruption releases the slot immediately, even when the spell still has a dismissal animation to play. Clicking the icon disables it until the spell finishes. These paths use `magictech_interrupt_delayed` and `spell_ui_maintain_click` respectively.

The interface draws an empty slot with art 188–192 and a closed slot with art 628–632. Each college spell has its own icon. Other maintained magick, including Summon Seether from an item, uses the generic magick icon 36 (`spell.c`, `spell_icon`).

## Durations and the ×8 time base

Timed spells schedule `TIMEEVENT_TYPE_MAGICTECH` events on **game time**, which advances at **8×
real time** (`timeevent.c:829`: `datetime_add_milliseconds(&game_time, 8 * delta)`). The magictech
scheduler multiplies its delays by 8 (`magictech.c sub_453FA0`) — the two cancel, so **spelllist.mes
periods are effectively real-time seconds**.

For a stat-based duration the engine first converts a zero base period to one at 0x45A966.
It then adds the stat term (0x4542F1–4543AE) and applies mastery if eligible. Usually the parent
supplies the stat. A run with no parent type can use a character target instead.

```
seconds = max(1, period) + max(0, DurationStatInfo.level − stat) × DurationStatInfo.modifier
```

IDs 157–163 and 173 use a zero base with Constitution, level 21 and modifier 180. At CN 8 the
interval is 2,341 seconds. The four elemental body forms use upkeep. The only learned spells with
a fixed duration are Flesh to Stone and Flash, both ten seconds before mastery. A positive
`DurationTriggerCount` schedules extra Maintain ticks before the final End.

## Magick/tech items and aptitude

An item's leaning is its **complexity** — `OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY`, positive for magickal,
negative for technological, 0 for neutral. A character's leaning is the derived
**magick/tech aptitude** stat (same sign convention). How well a character drives an item is the
average of the two, clamped to the item's own band (`item_effective_power`, `item.c:0x4614A0`):

```
power = (complexity + aptitude) / 2
magick item (complexity > 0):  clamp power to [0, complexity]   — a tech-y owner gets 0
tech item   (complexity < 0):  clamp power to [complexity, 0]   — a magickal owner gets 0
```

Two derived quantities the engine uses everywhere:

- **Effectiveness %** — `100 · power / complexity` (100 for neutral items;
  `item_effective_power_ratio`, `item.c:0x461540`). This ratio is used by item mechanics and cell charging; spell damage/heal
  components use the parent caster’s aptitude directly. Scripts read the ratio through `SAT_GET_MAGICTECH_ADJUSTMENT_EX`
  (result = `(value · effectiveness + 50) / 100`).
- **Counter-aptitude resistance** — how much a *target's opposing* aptitude shrugs off an item's
  effect (`sub_461620`, `item.c:0x461620`): a magick item against a tech-y target (aptitude < 0)
  resists by `−targetAptitude`, softened to `−targetAptitude · (100 − sourceAptitude) / 100` when
  the wielder is magickal; mirrored for tech items against magickal targets; 0 when the leanings
  don't oppose. Scripts read it through `SAT_GET_MAGICTECH_ADJUSTMENT`
  (result = `value · (100 − resistance) / 100`).

## Resistance & saving throws

At Begin the engine tests protection and resistance once for each target entry before individual
instructions can redirect their recipient. The save routine is `sub_4537B0`. AI uses a separate
failure estimate at 0x453B20. Technology and unresistable invocations bypass this roll. An
explicit immunity flag can block Disintegrate before a Fate point is consumed.

1. For a target other than the parent, read the object's magick resistance from array field 31,
   index 4. The executable reads this field directly. When target aptitude is negative and the
   spell is not maximized, use `100 − (100 − resistance) × (aptitude + 100) / 100`.
2. Roll from 1 to 100. A roll strictly below resistance gives a partial reduction equal to the
   difference. For instant non-damaging spells this can reject the spell outright if there is
   no stat save. Otherwise each full ten points supplies one point of adjustment to that save.
3. For an eligible character with a stat save, WP of 20 or more rejects WP-based spells before
   the d20. Otherwise compute `threshold = modifier + targetStat − adjustment`. If positive, roll
   a d20. A roll at or below the threshold succeeds. Add the margin to the reduction.
4. A successful stat save against damage gives at least 50% reduction. A non-damaging spell
   without upkeep fails. A maintained spell can continue at a higher cost.

**Save against magick** skips the d100 and seeds the invocation's reduction with 10. A later
stat save can still change it. The separate global set to 100 at 0x4538C9 is not the field used
by damage (0x451A3D) or upkeep (0x45323F). For example, an incoming Harm for 40 becomes 36 before
ordinary damage mitigation.

Entangle can trigger a separate save on a hit. Both save paths compare the victim to the
invocation's parent (0x4537B0 and 0x459C10). When a thrown item is the parent, the thrower
can be affected and must still make a save. A self-cast with the character as parent skips
the roll. On a hit, Save against magick bypasses the d100 but still reaches the check for
a stat save. A successful escape schedules the end of Entangle after one millisecond.

The hit routine uses the object type left by the last spell stage to decide whether to roll against Strength. Entangle initially targets a creature, so this roll is possible. Its empty upkeep stage clears the remembered type. A hit after that stage skips the Strength roll until a spell stage selects a creature again. A different spell can change the result.

## Effects without modifiers and item recharge

A critter keeps parallel lists of effect numbers and causes. Adding an effect appends to both
even when the number supplies no modifiers. Removing one by number affects the first match.
Strong Poison on food 10095 applies poison separately from its temporary effect 359. The
English 1.0.7.4 tables have no modifier entry for that number.

The Recharge instruction adds to the target item's spell charge store up to an authored
maximum. It leaves values at or above the cap alone. Definition 103 specifies one charge
up to 40, but its Begin selector asks for a critter. The presence of this instruction
alone does not establish a usable way to recharge a staff.

## The eye-candy (visual-effect) data chain

Every spell can show up to **six** distinct visual effects — one per phase of the cast. The phase is
the **eye-candy type** (`magictech.h:27`):

| Value | Type | When it plays |
|---|---|---|
| 0 | `CASTING` | on the caster as the spell is cast |
| 1 | `PROJECTILE` | the travelling missile, caster → target |
| 2 | `DESTINATION` | at the target where the spell lands |
| 3 | `SECONDARY_DESTINATION` | a second effect at the destination |
| 4 | `SECONDARY_CASTING` | a second effect on the caster |
| 5 | `DAMAGE` | when the spell deals damage |

Resolving a spell phase to a sprite is a **three-file lookup**:

| File | Key | Yields |
|---|---|---|
| `mes/spell.mes` | spell number (used directly) | the spell's display name |
| `rules/SpellEyeCandy.mes` | `spellNumber * 10 + fxType` | an entry string `"Art: N, Palette: …, Scale: …, Blend: …, Sound: …"` |
| `art/eye_candy/eye_candy.mes` | art num `N` | a base name → the sprite path `art/eye_candy/<name>_<F\|B\|U>.art` |

### 1. Spell number → name (`mes/spell.mes`)

The engine reads the name straight off the message file by the spell number — no arithmetic
(`magictech.c:1281`):

```
char* magictech_spell_name(int num) {
    mes_file_entry.num = num;            // key = the spell number itself
    mes_get_msg(magictech_spell_mes_file, &mes_file_entry);
    return mes_file_entry.str;
}
```

### 2. Spell + phase → eye-candy entry (`rules/SpellEyeCandy.mes`)

`rules/SpellEyeCandy.mes` is loaded as an *animfx list* with these parameters (`magictech.c:785`):

```
path       = "Rules\SpellEyeCandy.mes"
num_fields = 6     // six fx types per spell
step       = 10    // each spell's block of keys is 10 apart on disk
```

Because each spell owns a block of keys spaced **10 apart on disk** but only the first **6** are used
(one per fx type), the on-disk key for a given phase is:

```
mesKey = spellNumber * 10 + fxType
```

So spell 5's CASTING entry is key 50, its PROJECTILE entry is key 51, its DESTINATION entry key 52,
and so on; keys 56–59 in that block are unused padding before spell 6's block begins at key 60.
(Internally, after loading, the engine packs these into a dense array indexed `spell * 6 + fxType`,
since only 6 of every 10 slots carry data — see `magictech.c:6193`.)

A spell missile moves in groups of ten-pixel path samples. The first group moves on the next animation update. Further groups are spaced 35 milliseconds apart. The missile pauses for one art frame at its destination before the effect begins. A shot within the same tile needs no flight. The 200-byte path holds 100 pairs of offsets.

The missile is an object like [the arrow of a bow](combat-and-characters.md#missiles-in-flight). It flies from the middle of the caster's tile to the middle of the target's, is drawn with whatever stands on the tile under it, and takes one of 32 directions from four arts with numbers in a row, beginning at the `Art:` of its entry. Stone Throw (entry 161), Disintegrate (341) and entry 1221 have the same picture for all directions. In the entries 1161 to 1201 the slot of the missile names the lights of runes, and the four numbers from there are four different runes. The `Scale:` of the entry is not used for it, only for effects that hang on a body, so it has its full size. It carries the light of its entry and is not lit itself.

Nothing on the way stops it (`0x42F390`). A target that has moved is followed: at the end of the way the missile sets out again from there to the tile where the target is by then, without turning its picture, and the effect begins only when it has caught up (goal table `0x5A8DD0`, `0x42A180`). Nobody casts at a target 1000 pixels or more away on the screen, because there is no path so long (`0x456BC0`).

Much can happen to the target in the meantime. When it dies, the spell is over at once and is paid for (`0x45DA20`, `0x456FA0`), and the missile flies on to the body and vanishes. And when the missile arrives, the flags of the target of BEGIN are asked for once more, though not the spell flags (`0x456A90`). If they do not fit any more, because the target has been switched off or needs no healing by then, nothing begins and nothing is paid. The same goes for a target that gets 1000 pixels away from the missile (`0x426840`).

The quick-save key is available in flight on the player's turn. During another actor's turn the game refuses a quick save with message 5065. The animation save records path progress and the next update time.

Each entry is a comma-separated string parsed field-by-field (`animfx.c:1088`):

| Field | Meaning |
|---|---|
| `Art:` | the **eye-candy art number** `N` (required; without it there is no sprite) |
| `Palette:` | palette index applied to the sprite — **0–3**, despite the file's own comment saying 1–4 |
| `Scale:` | scale keyword (one of 50/62/75/87/100/125/150/200%; marks the effect auto-scalable) |
| `Blend:` | blend mode (`none, add, sub, mult, alphC, alphA, alphS`); anything but `none` renders translucently |
| `Sound:` | sound file number (if absent, derived from the CASTING entry's sound + a per-type offset `{0, 43, 24, 44, 32, 62}`) |
| `Flags:` | overlay flags — layer + animation behaviour (table below) |
| `Light:` + `Light Color: (r @ g @ b)` | an attached overlay light from `art/light/light.mes` |
| `Proj Speed:` | projectile speed — path steps advanced per anim tick (PROJECTILE entries; default 4) |

The `Flags:` tokens (`animfx.c:56`, table `off_5B76A8`):

| Token | Meaning |
|---|---|
| `overlay_f` | foreground overlay — drawn in front of the target (`<name>_F.art`) |
| `overlay_b` | background overlay — drawn behind the target (`<name>_B.art`) |
| `overlay_fb` | BOTH layers — the art ships two files, `_F` and `_B`, drawn around the target |
| `underlay` | flat under the object (`<name>_U.art`) |
| `animates` | play the clip once |
| `anim_forever` | **loop the clip until explicitly removed** — this is the visual of a maintained buff: the `[End]` action's `EyeCandy … Remove` component stops it when the spell drops |
| `tinting` / `can_autoscale` | colour-tint / allow scaling |

The `Art: N` value is handed to `tig_art_eye_candy_id_create` (`animfx.c:1145`) to build an
**eye-candy art id**, with the overlay/underlay type chosen from the parsed flags. An entry with no
`Art:` field produces no sprite (it may still carry just a sound).

### 3. Art number → sprite path (`art/eye_candy/eye_candy.mes`)

Finally, resolving an eye-candy art id to a file looks the art **number** up in
`art/eye_candy/eye_candy.mes` to get a base name, then appends an overlay-type suffix
(`name.c:1031`):

```
art\eye_candy\<name>_<F|B|U>.art
```

The suffix is the **overlay type** baked into the art id (`name.c:172`):

| Code | Overlay type |
|---|---|
| `F` | Foreground overlay (drawn above the scene) |
| `B` | Background overlay |
| `U` | Underlay (drawn beneath) |

So a CASTING entry of `Art: 12` with a foreground overlay flag becomes, after the name lookup,
something like `art/eye_candy/spell_cast_glow_F.art`.

## Not every spell has every phase

The six fx slots are a maximum, not a requirement — many entries are simply blank. The important
consequence is **instant and touch spells have no PROJECTILE entry**: nothing flies through the air,
so only the CASTING effect on the caster and the DESTINATION effect on the victim are populated. Harm
(internally "Cause Light Wounds") is the canonical example — it fills CASTING and DESTINATION but
leaves PROJECTILE empty. The engine reflects this directly: it only attempts a missile when a
PROJECTILE entry actually resolves for the spell (`magictech.c:6193`).

## Source references

- Colleges, level math, mastery index — `spell.h:6`, `:26`, `:142`
- Spell identifiers (80 player spells) — `spell.h:28`
- Fatigue cost / overexertion gate — `magictech.c:1644`–`:1660` (`sub_450420`)
- Displayed cost — `spell.c:359` (`spell_cast_cost`). Actual mastery rounding — 0x45082B–450838.
- spelllist.mes block layout & line parsers — `magictech.c:1375` (`sub_450090`), `:5649` (`sub_4578F0`,
  header), `:5717` (`sub_457B20`, anim/missile), `:5569` (`magictech_build_aoe_info`), `:5877`
  (`magictech_build_effect_info`)
- Per-spell defaults (IQ `{6,9,12,15,18}`, range 99, trigger count 0) — `magictech.c sub_457580`
- Scaled damage/heal formula — `magictech.c:2270` (`MTComponentDamage_ProcFunc`),
  `MTComponentHeal_ProcFunc`
- Resistance / saving-throw roll — `magictech.c sub_4537B0`; the estimator variant
  `magictech_cast_spell_fail_chance` `:3447`
- Maintenance scheduling & slots — `magictech.c:3643` (`sub_453FA0`), `sub_450B90` (INT/4),
  `ui/spell_ui.c spell_ui_maintain_add` (5 slots)
- Duration scaling (mastery ×2) — `magictech.c:4306` (`sub_455250`); game time = 8× real —
  `timeevent.c:829`
- Spell-name lookup (key = number) — `magictech.c:1281`
- Eye-candy list params (`step=10`, `num_fields=6`) — `magictech.c:785`
- Fx-type enum (CASTING…DAMAGE) — `magictech.h:27`; component fx id = `6·spell + type` —
  `MTComponentEyeCandy_ProcFunc` `magictech.c:2505`
- Entry string parsing (`Art:`/`Palette:`/…/`Flags:`/`Proj Speed:`) — `animfx.c:1061`–`:1160`; flag
  token table `animfx.c:56`
- Art number → `<name>_<F|B|U>.art` path & overlay codes — `name.c:1031`, `:172`
- Missile only when a PROJECTILE entry resolves — `magictech.c:6193`

## Invocation lifetime and persistence

A spell invocation records its source, parent, targets, summoned objects, owned flags, partial resistance
and scheduled stage. The five actions are Begin, Maintain, End, Callback and EndCallback. Components
execute in order for each target; Apply selectors can redirect a component to the source or the most
recently summoned object. No_Stack compares the spell and target after the casting cost has been paid.
STOP_SPELL interrupts the first matching invocation, including one found through a secondary target.

`No_Resist:` and `No_Reflect:` are enabled by the presence of a parseable key, even with a zero value.
Unresistable runs bypass the normal duration/upkeep scheduler and take the completion path. Permanent
objects created by a completed invocation can survive independently of that invocation.

Exit (#218) takes the caster and accompanying followers to the entrance of the current area on the starting map. The caster can be an NPC. This teleport skips the rule that would tell unconscious direct followers to wait. Followers already waiting stay behind.

Map travel ends a run if any referenced object is not teleporting. A complete teleporting graph can be
saved and reconstructed with its object identities and scheduled event. Ordinary save/load records the
run; it does not cast the spell again or repeat its payment and resistance rolls.

Worn mana reserves are separate from an item's spell charges. Casting drains reserves in equipment-slot
order before fatigue, records recharge debt and schedules a recharge after 480 game seconds. Recovery
is twice the number of whole 120-second periods elapsed, with a minimum of one period and a cap
at the outstanding debt. Further spending adds to the debt without restarting the pending event.


The dragon's damage script 3087 transforms Kerghan at 50 HP or less and casts spell 209. The resulting shell has the near-invulnerability flag. Only a weapon marked `OIF_UBER` bypasses that protection. A weapon hit that reaches the spell hit effects with zero health damage can play an independent effect from entry 2095 in addition to the owned shield effect.

Shield and Magnetic Inversion hit effects belong to the invocation that set their flag. Entangle can
break on a fresh stat save when the target is hit, including a hit that deals no damage. Losing Water
Walking removes its object flag and applies anonymous full damage when the underlying terrain is
blocking; objects standing on the tile do not make the terrain itself blocking.
