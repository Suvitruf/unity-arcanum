# Combat & characters

How the original *Arcanum: Of Steamworks and Magick Obscura* models a character and resolves an attack —
the stat/skill enums, the to-hit and damage math, armour class and resistances, the "damage-taken" HP model,
the effect layer, and level-up. This is a description of **the retail engine**, reconstructed from the
[`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce) decompilation; source references point at
`src/game/<file>:<line>` so each claim can be checked.

**The short version:**

- An attack succeeds when **`difficulty + d100 ≤ effectiveness`** — your skill-based success rate versus an
  accumulated penalty pile that includes the target's armour class.
- Damage rolls a weapon range, adds bonuses, then is reduced by the matching **resistance**. There are **five
  damage types** but the resistance enum lists them **in a different order** (Fire and Poison are swapped), so
  the engine routes each damage type through a small translation table.
- A critter never stores its current HP. It stores **how much damage it has taken** (`OBJ_F_HP_DAMAGE`);
  current HP is always `MaxHp − HpDamage`, and `MaxHp` is recomputed from stats on demand. Death is
  `HpDamage ≥ MaxHp`.
- Stats are one flat enum: eight primary stats (0–7), then derived stats computed from them (carry weight,
  damage bonus, AC adjustment, speed…), with `STAT_LEVEL` at index 17.

---

## Contents

- [The HP model — damage taken, not current HP](#the-hp-model--damage-taken-not-current-hp)
- [Stats](#stats)
- [Skills](#skills)
- [To-hit](#to-hit)
- [Critical hits and misses](#critical-hits-and-misses)
- [Damage, types and resistances](#damage-types-and-resistances)
- [Armour class](#armour-class)
- [Effects](#effects)
- [Level-up](#level-up)
- [Combat mode and the mouse](#combat-mode-and-the-mouse) — the buttons, who acts first, looking,
  [the cursor](#the-cursor), [the action-point bar](#the-action-point-bar)

---

## The HP model — damage taken, not current HP

Arcanum **never stores a critter's current HP**. It stores the field `OBJ_F_HP_DAMAGE` — the *amount of damage
accumulated* — and derives the rest:

```
MaxHp        = object_hp_max(obj)            // computed from stats, see below
CurrentHp    = MaxHp − HpDamage              // object.c:1646
Dead         ⇔ CurrentHp ≤ 0  ⇔  HpDamage ≥ MaxHp   // critter_is_dead, critter.c:608
```

`MaxHp` is recomputed from stats every time it is read (`object_hp_max`, `object.c:1632`):

```
MaxHp = HpAdj + 4·HpPts + ( WP + 2·(STR + LEVEL) + 4 )
        └─ object_hp_adj_get  └─ 4·hp_pts   └─────────── sub_43D630 (object.c:1657) ──────┘
```

The whole thing is then passed through the effect layer (`effect_adjust_max_hit_points`) so buffs/items can
move it. Fatigue mirrors this exactly: `OBJ_F_CRITTER_FATIGUE_DAMAGE` is the wound, and
`MaxFatigue = FatiguePts·4 + FatigueAdj + 2·(LEVEL + CON) + WP + 4` (`critter_fatigue_max`, `critter.c:502`),
with current = max − damage (`critter.c:531`).

**Why store the wound and not the value.** `MaxHp` is derived and changes constantly — every level-up, every
+CON item, every expiring buff shifts it. Storing *damage* means current HP auto-tracks: raise `MaxHp` by 10
and current HP rises by 10 while the injury stays exactly as deep as it was. It also means a `MaxHp` drop
can't silently kill you, because death is checked on a damage/kill event, not on a passive recompute.

**Unconsciousness** is the fatigue analogue of death, but only for the living: a critter is unconscious when it
is **not undead** and its current fatigue is ≤ 0 (`critter_is_unconscious`, `critter.c:583`). Undead never
fall unconscious.

### Health and fatigue on the main interface

The left vial shows health in red. Any positive poison level turns it yellow.
The right vial shows fatigue in blue. Each vial displays a 28×88 pixel opening.
The engine truncates the current percentage to a whole number, then truncates
that fraction of 88 to get the filled height. A zero maximum gives a half-full vial.

The glass and liquid have separate artwork. The liquid moves up and down behind
the opening, with eight rows at its surface overlapping the glass. At full
capacity the surface disappears under the cap. At zero only the clear glass
remains (`src/ui/intgame.c`, `intgame_draw_bar_rect`).

### The 32000 kill sentinel

To kill a critter the engine doesn't compute its `MaxHp` — it simply sets `HpDamage = 32000`
(`critter_kill`, `critter.c:634`; the death path does the same at `critter.c:751`). 32000 is larger than any
critter's possible `MaxHp`, so the corpse reads dead regardless of its stat-derived maximum. This is also how
authored corpses (e.g. pre-placed dead bodies) are baked into a map: give them `HpDamage = 32000` and they
spawn dead without the toolset needing to know their stats.

---

## Stats

Every numeric attribute on a critter — primary, derived, and bookkeeping — lives in one flat `Stat` enum
(`stat.h:9`). The **base** values for the primary stats are stored in the array field
`OBJ_F_CRITTER_STAT_BASE_IDX` (`stat.c:613`). Everything else is either derived from those or stored as its
own field.

| Idx | Stat | Idx | Stat |
|----:|------|----:|------|
| 0 | STRENGTH | 14 | REACTION_MODIFIER |
| 1 | DEXTERITY | 15 | MAX_FOLLOWERS |
| 2 | CONSTITUTION | 16 | MAGICK_TECH_APTITUDE |
| 3 | BEAUTY | 17 | **LEVEL** |
| 4 | INTELLIGENCE | 18 | EXPERIENCE_POINTS |
| 5 | PERCEPTION | 19 | ALIGNMENT |
| 6 | WILLPOWER | 20 | FATE_POINTS |
| 7 | CHARISMA | 21 | UNSPENT_POINTS |
| 8 | CARRY_WEIGHT | 22 | MAGICK_POINTS |
| 9 | DAMAGE_BONUS | 23 | TECH_POINTS |
| 10 | AC_ADJUSTMENT | 24 | POISON_LEVEL |
| 11 | SPEED | 25 | AGE |
| 12 | HEAL_RATE | 26 | GENDER |
| 13 | POISON_RECOVERY | 27 | RACE |

The **eight primary stats are 0–7** (STR, DEX, CON, BEAUTY, INT, PERCEPTION, WILLPOWER, CHARISMA — note BEAUTY
at 3 is distinct from CHARISMA at 7). **Derived stats are 8–16**, computed from the primaries. `STAT_LEVEL` sits
at **17**.

### Effective stat = base + adjustments

Reading a stat (`stat_level_get`, `stat.c:336`) is: take the base value, apply situational modifiers
(background traits, a poison penalty to STR/DEX, Tempus Fugit, …), run it through the effect layer
(`effect_adjust_stat_level`), then clamp to the stat's min/max. A primary stat at effective level ≥ 20 is
**extraordinary** and triggers special-case bonuses below.

### Derived stat formulas

All computed in `stat_base_get` (`stat.c:554`); `X` means the effective value of stat `X`.

| Derived stat | Formula | Source |
|---|---|---|
| CARRY_WEIGHT | `500 · STR` (300–10000) | stat.c:558 |
| DAMAGE_BONUS | `STR − 10`; if < 0 halved; doubled if STR extraordinary | stat.c:560 |
| AC_ADJUSTMENT | `DEX − 10` | stat.c:572 |
| SPEED | `DEX`; +5 if DEX extraordinary | stat.c:575 |
| HEAL_RATE | `(CON + 1) / 3` | stat.c:584 |
| POISON_RECOVERY | `CON` | stat.c:587 |
| REACTION_MODIFIER | table lookup on BEAUTY (−65…+75); `2·(5·BEAUTY − 50)` if extraordinary | stat.c:590 |
| MAX_FOLLOWERS | `CHARISMA / 4` (+1 with expert Persuasion) | stat.c:601 |
| MAGICK_TECH_APTITUDE | `(50·MagickPts − 55·TechPts) / 10` + sector adjustment | stat.c:604 |

`STAT_DAMAGE_BONUS` and `STAT_AC_ADJUSTMENT` are the two that feed combat directly — the first adds to melee
damage, the second to armour class.

---

## Skills

There are two skill families. **Basic skills** are the broadly-available ones; **tech skills** are the
technological tree. Each skill has one governing primary stat, and a skill's effectiveness is driven by its
**skill level** (`= 4 × points invested`, capped per governing-stat level).

**Basic skills** (`skill.h:8`), governing stats from `basic_skill_stats[]` (`skill.c:37`):

| Skill | Governing stat | Skill | Governing stat |
|---|---|---|---|
| BOW | DEXTERITY | SPOT_TRAP | PERCEPTION |
| DODGE | DEXTERITY | GAMBLING | INTELLIGENCE |
| MELEE | DEXTERITY | HAGGLE | WILLPOWER |
| THROWING | DEXTERITY | HEAL | INTELLIGENCE |
| BACKSTAB | DEXTERITY | PERSUASION | CHARISMA |
| PICK_POCKET | DEXTERITY | | |
| PROWLING | PERCEPTION | | |

**Tech skills** (`skill.h:26`), governing stats from `tech_skill_stats[]` (`skill.c:57`):

| Skill | Governing stat |
|---|---|
| REPAIR | INTELLIGENCE |
| FIREARMS | PERCEPTION |
| PICK_LOCKS | DEXTERITY |
| DISARM_TRAPS | PERCEPTION |

**Cost.** Each *skill point* costs exactly **1 character point** to buy (`basic_skill_cost_inc`/
`tech_skill_cost_inc` both return 1; `skill.c:909`, `skill.c:1351`), and each point raises the skill's base
level by 4. (Separately, an NPC charging coin to train a skill in dialog uses `(training+1)·(skillLevel+2)`,
`skill.c:763` — that is a service price, not a character-point cost.)

---

## To-hit

A skill check — including every attack — succeeds when (`skill.c:1569`):

```
HIT  ⇔  difficulty + d100 ≤ effectiveness
```

(`d100 = random_between(1,100)`; a "forced" invocation always succeeds.)

### Effectiveness — your success rate

`effectiveness` is a skill's success rate, driven by its skill level (`basic_skill_effectiveness`,
`skill.c:771`; `tech_skill_effectiveness`, `skill.c:1284`). The combat-relevant bases:

| Skill | Effectiveness |
|---|---|
| MELEE, BOW | `5·lvl + 25` |
| THROWING | `7·lvl + 25` |
| FIREARMS | `5·lvl + 25` |
| DODGE | `5·lvl` |
| HEAL | `5·lvl` |

Then: **+10 if the character's INTELLIGENCE is extraordinary** (`skill.c:821` — note it keys off INT for every
skill, not the governing stat); a PC game-difficulty scale (Easy `+½`, Hard `−¼`); and a **clamp to 95** only
for skills flagged for it — DODGE is clamped, but BOW/MELEE/THROWING/FIREARMS are **not**.

### Difficulty — the penalty pile

`difficulty` starts at the caller's modifier and accumulates (`skill_invocation_difficulty`, `skill.c:2210`):

| Term | Effect | Source |
|---|---|---|
| Weapon to-hit bonus | `− toHit` (weapon bonus + magic) | skill.c:2265 |
| Too weak for weapon | `+ 5·(minStr − STR)` | skill.c:2269 |
| **Target armour class** | `+ effectiveness · (AC/2) / 100` | skill.c:2328 |
| Called shot | `− hitLocPenalty` (head/arm/leg, see below) | skill.c:2312 |
| Out of range | `+ 1000000` | skill.c:2357 |
| Long shot | `+ 5·(dist − PER/2)` | skill.c:2370 |
| Blocked line of fire | `+ 1000000` | skill.c:2382 |
| Darkness | up to `+30 · (255 − light)/255` | skill.c:2425 |
| Target paralyzed/unconscious/asleep | `− 50` | skill.c:2290 |
| Target stunned/knocked-down | `− 30` | skill.c:2295 |
| Target unaware | `− 30` | skill.c:2303 |
| Attacker blinded | `+ 30` | skill.c:2459 |
| Attacker one arm / both arms crippled | `+ 20 / + 50` | skill.c:2466 |
| Attacker both legs crippled | `+ 30` | skill.c:2477 |

The **AC term is the only place armour class enters the to-hit roll** — note it scales with the attacker's own
effectiveness, so a more skilled attacker is penalised *more* (in absolute points) by the same AC, but still
hits more often overall.

---

## Critical hits and misses

After a hit/miss is determined, two further rolls decide whether it was *critical*. Both compare a d100 against
a chance derived from effectiveness, with combat skills using a much harsher divisor than non-combat ones.

**Critical hit** (`skill_invocation_check_crit_hit`, `skill.c:2066`):

```
chance = effectiveness / 20      (combat skills;  / 2 non-combat)
       + |calledShotPenalty| / 5
       + weapon magic crit bonus
       + (2·backstabLevel − targetLevel)   [+20 if backstab master]   — backstab of an unaware target only
CRIT  ⇔  d100 ≤ chance
```

When a strike is a backstab, and which kind, is in [The skill bar](skill-bar.md#in-a-fight).


**Critical miss / fumble** (`skill_invocation_check_crit_miss`, `skill.c:2131`):

```
chance = (100 − effectiveness) / 7   (combat skills;  / 2 non-combat)
       + damaged-weapon%
       + weapon magic fumble bonus
FUMBLE ⇔  d100 ≤ max(chance, 2)      // floor of 2%
```

(A Melee Master never fumbles — gated in the caller, `skill.c:1580`.)

The *outcome* of a critical is computed procedurally, not from a static table. A crit hit
(`combat_process_crit_hit`, `combat.c:2327`) first rolls a bonus-damage tier — `+200%`, `+100%`, or `+50%`
depending on how far under the chance the roll lands (`combat.c:2381`) — then rolls hit-location/body-type
gated effects: stun, knockout, knockdown, cripple an arm or leg, blind, knock off a helmet or weapon, damage
weapon or armour. A crit miss (`combat.c:2503`) can damage the attacker's own weapon/ammo and has a 50% chance
to escalate into a full self-inflicted critical.

**Hit location** is rolled when the attacker isn't aiming at the torso (`combat_random_hit_loc`,
`combat.c:2564`):

| Location | Chance | Called-shot to-hit penalty |
|---|---:|---:|
| Torso | 70% | 0 |
| Leg | 15% | −30 |
| Arm | 10% | −30 |
| Head | 5% | −50 |

Hold comma for the head, period for an arm or slash for a leg when clicking. The engine saves the first held key in that order. Releasing it while approaching has no effect on the ordered attack. The original interface shows a boot for an arm attack and a hand for a leg attack. The armor check uses the gauntlets for period and the boots for slash.

The penalty increases difficulty. Expert and Master firearm users pay two thirds of it, truncated to 33 for the head and 20 for limbs. The critical chance bonus stays at 10 and 6 percentage points respectively (`skill.c` 2086 and 2312).

---

## Damage, types and resistances

### The five damage types

```
DAMAGE_TYPE = { Normal=0, Poison=1, Electrical=2, Fire=3, Fatigue=4 }   // damage_type.h:6
```

Fatigue ("subdual") damage fills the fatigue pool rather than the HP pool, knocking a target out instead of
killing it.

### The damage formula

For each damage type the engine rolls the weapon's range and adds bonuses (`combat_calc_dmg`,
`combat.c:2607`; ranges from `item_weapon_damage`, `item.c:3399`):

```
dam = random_between(weaponMin[type], weaponMax[type])
    + STAT_DAMAGE_BONUS         // melee, on the Normal/Fatigue components only (item.c:3462)
    + backstab bonus            // Normal only: +5·level against an unaware target, else +level (combat.c:2644)
    + weapon magic adjustment[type]
```

Unarmed combat synthesises a range: `max = unarmedDamage + 5`, `min = unarmedDamage − 25` (floored at 1), and
only the Normal and Fatigue components apply (`item.c:3441`). Poison deals nothing to undead, mechanical, or
petrified targets (`combat.c:2636`). A massive-damage cap clamps each component to `3×` its max (`2×` for
unarmed melee).

### Resistance reduction — and the order gotcha

Each component is then reduced by the target's resistance to that type (`combat_apply_resistance`,
`combat.c:2682`):

```
final = dam · (100 − resistance) / 100     // only a positive resistance reduces; no vulnerability
```

The catch is that the **resistance enum is in a different order than the damage enum** — **Fire and Poison are
swapped**, the resistance enum has a *Magic* slot with no matching damage type, and the damage enum has a
*Fatigue* type with no dedicated resistance:

```
RESISTANCE_TYPE = { Normal=0, Fire=1, Electrical=2, Poison=3, Magic=4 }   // resistance.h:4
```

So the engine cannot index resistances with the damage type directly. It routes through
`combat_damage_to_resistance_tbl` (`combat.c:120`):

| Damage type | → Resistance type |
|---|---|
| Normal (0) | Normal (0) |
| Poison (1) | **Poison (3)** |
| Electrical (2) | Electrical (2) |
| Fire (3) | **Fire (1)** |
| Fatigue (4) | Normal (0) |

Two further rules:

- **Fatigue resistance is taken at ¾.** For fatigue damage the resistance value (which is the *Normal*
  resistance, per the table) is scaled `resistance = 3·resistance/4` before the reduction (`combat.c:2704`).
  The ¾ scales the *resistance*, not the damage.
- **CON boosts poison resistance.** When reading poison resistance the engine adds `5·(CON − 4)`, but only if
  positive (`object_get_resistance`, `object.c:1708`). So a CON above 4 grants free poison resistance.

A target's total resistance is its base `OBJ_F_RESISTANCE_IDX` plus the sum of worn-armour resistance
adjustments plus the CON poison bonus, clamped to **0–95** (`object.c:1723`).

---

## Armour class

AC is the defensive number that feeds the to-hit AC term above. It is assembled in `object_get_ac`
(`object.c:1733`):

```
AC = OBJ_F_AC (base)
   + Σ worn-armour AC adjustments
   + STAT_AC_ADJUSTMENT  (= DEX − 10)
   + AC effect adjustments
   clamped to 0–95
```

So a high DEX directly raises AC, and worn armour stacks on top.

---

## Effects

An **effect** is a bundle of attribute modifiers applied to a critter — from worn items, spells, race,
blessings, curses, poison, injuries, and so on. The cause is one of (`EFFECT_CAUSE_*`, `effect.h:14`):

```
Race, Background, Class, Bless, Curse, Item, Spell, Injury, Tech, Gender
```

Each effect carries up to seven *change entries* — a target attribute id, a magnitude, and an operator (add,
multiply, divide, min-clamp, max-clamp, percent) (`Effect` struct, `effect.c:73`). The active effects on a
critter live in `OBJ_F_CRITTER_EFFECTS_IDX`. When a stat / resistance / AC / max-HP is read, the engine walks
those effects and folds in every matching change (`effect_adjust_func`, `effect.c:742`):

| Adjuster | What it modifies | Source |
|---|---|---|
| `effect_adjust_stat_level` | a stat — including AC, which is the `STAT_AC_ADJUSTMENT` stat | effect.c:732 |
| `effect_adjust_resistance` | a resistance value | effect.c:890 |
| `effect_adjust_max_hit_points` | the `MaxHp` total | effect.c:910 |
| `effect_adjust_max_fatigue` | the `MaxFatigue` total | effect.c:920 |

There is no separate AC adjuster: AC is a stat (`STAT_AC_ADJUSTMENT`), so AC-modifying effects flow through
`effect_adjust_stat_level` like any other stat. Because `MaxHp`/`MaxFatigue` are recomputed through these
adjusters every time they are read, gaining or losing an effect re-derives them automatically.

**An effect moves the ceiling, not what the critter has.** When an effect is added or removed, the
engine takes the maximum of the hit points and of the fatigue before and after and adds the difference
to the *damage* (`effect_add`, `effect.c:517-532`; `effect_remove_internal`, `:709-724`; the damage is
never set below zero). So a potion of +2 Strength raises the maximum by 4 and heals nothing — the
character has to rest or be healed up to the new ceiling — and when it wears off the maximum and the
damage both go back, and nothing is lost. A penalty likewise lowers only the ceiling; a healthy
character is simply capped by it. A buff that ends can therefore never kill.

---

## Level-up

### Combat experience

An NPC has separate **experience worth** and an exhaustible **experience pool**. Normal, electrical
and fire damage consume the pool using the following two integer divisions (`combat.c`):

```
damagePercent = floor(100 × damage / maximumHP)
award = min(remainingPool, floor(experienceWorth × damagePercent / 100))
```

Only a direct player-character attacker receives damage XP; an NPC attacker can still deplete the
victim's pool. Fatigue and poison are excluded from this damage ratio. Petrification also suppresses
the damage award, and XP modifiers apply when the player receives it.

A credited death separately awards 20% of the victim's experience worth, rounded down, then clears
that worth (`critter_notify_killed`). A follower's kill is credited to its player leader. The damage
pool and kill bonus are separate, so spending the damage pool does not remove the kill bonus.
Spell-summoned creatures have both values set to zero (`magictech_effect_summon`).

### XP → level thresholds

The XP needed for each level is a table loaded from `rules\xp_level.mes` into `level_xp_tbl[]`
(`level_init`, `level.c:269`): the message numbered `N` holds the cumulative XP required to *be* level `N`
(level 1 forced to 0). XP-to-next is `level_xp_tbl[level] − currentXP` (`level.c:366`). When a critter's
experience changes, `level_recalc` (`level.c:454`) bumps `STAT_LEVEL` while the remaining XP for the next
level is ≤ 0.

### Character points awarded

Each level grants character points (`calculate_bonus_character_points`, `level.c:432`):

```
1 point per level gained, plus 1 extra point on every 5th level
```

So levels 1–5 grant 1,1,1,1,2 = 6 points, and so on. They accumulate in `STAT_UNSPENT_POINTS`.

### Spending points

Both stats and skills cost **exactly one character point per point of increase**:

- **Stats:** `stat_cost` (`stat.c:835`) reads `stat_cost_tbl[]`, which is all 1s (`stat.c:151`). Raising any
  stat from any level to the next costs 1 point. (Stats cap at 20.)
- **Skills:** each skill point costs 1 character point (`skill.c:909`) and raises the skill's base level by 4.

This flat one-point cost is Arcanum's signature character-advancement design: no escalating cost curve — every
improvement, stat or skill, is one of your hard-won points.

### Followers level with the player

A follower never earns experience (`critter_give_xp` returns at once for a non-player). Its level is moved
by the player's: whenever the player's experience is written, `level_recalc` (`level.c:454`) levels the
player and then calls `update_follower_level` (`0x4A6CB0`) for

- every follower in the player's follower list, followers of followers included, and
- every living NPC near the player that waits on the player's order (a waiting NPC is not in the list).

That is the only way an NPC ever gains a level. Joining the party, loading a map and the
"set auto-level scheme" script action change nothing by themselves.

```
new = (follower <= oldPlayerLevel) ? newPlayerLevel + follower - oldPlayerLevel
                                   : newPlayerLevel
new = min(new, 50)
if new > follower:  level = new;  unspent points += points for those levels;  spend them (below)
```

So a follower at or below the player keeps its distance to the player, a follower above the player waits
until the player overtakes it, and nobody is ever lowered. A companion recruited at level 1 by a level-10
player stays nine levels behind for the rest of the game. The points are the same as the player's: one per
level and one more on every fifth. The game shows no message and plays no sound for a follower's level.

### Auto-level schemes

The points are spent by the critter's **auto-level scheme**, a number in `OBJ_F_CRITTER_AUTO_LEVEL_SCHEME`
(field 245):

| Scheme | Source | Names |
|---|---|---|
| 0 | none — nothing is bought, the points stay unspent | `mes\gamelevelname.mes` {0} "No Scheme" |
| 1–49 | `rules\userlevel.mes` | `mes\userlevelname.mes` |
| 50–199 | `rules\gamelevel.mes` (shipped: 50–106) | `mes\gamelevelname.mes` |

A rule is the second brace group of the line: a list of `name value` pairs separated by commas, each
meaning "raise this to at least that value".

```
{91}Virgil   {necro_good 1, Heal 4, MaxHPS 36, Dodge 4, Melee 4, Picklock 4, Dodge 4, Melee 8, necro_good 2, …}
{70}-Standard NPC Scheme   {melee 4, dodge 4, heal 4, maxhps 50, maxfatigue 50, melee 8, …}
```

| Group | Names (case-insensitive) | The value is |
|---|---|---|
| Stats | `st dx cn be in pe wp ch` | the base stat |
| Basic skills | `bow dodge melee throwing backstab pickpocket prowling spottrap gambling haggle heal persuasion` | the skill level 0–20 (4 per point) |
| Tech skills | `repair firearms picklock armtrap` | the skill level 0–20 |
| Spell colleges | `conveyance divination air earth fire water force mental meta morph nature necro_evil necro_good phantasm summoning temporal` | spells known in the college, 1–5 |
| Tech disciplines | `anatomical chemistry electric explosives gun_smithy mechanical smithy therapeutics` | the degree, 1–7 |
| Other | `maxhps maxfatigue` | the effective maximum |

**How a rule is walked** (`auto_level_process_rule`, `0x4A7340`). On every level-up the rule is read again
from its start, left to right. An entry whose value is already reached costs nothing. Every purchase costs
one point. Three outcomes are possible for an entry:

- **bought** — carry on with the next entry;
- **impossible right now** (the stat is at its racial cap, the critter's level is too low for the spell) —
  the entry is skipped and the walk carries on, so a later entry can be bought before an earlier blocked one;
- **out of points** — the walk stops. Leftover points stay in `STAT_UNSPENT_POINTS` for the next level.

When an NPC's own rule is walked to its end, the walk continues with scheme 70, the standard NPC scheme.

**Prerequisites are bought on the way.** A skill point that the governing stat does not allow yet buys one
point of that stat instead and tries again (Dexterity 8 allows skill level 7, so `Melee 8` costs three
points: one skill point, one Dexterity, one skill point). A spell the critter lacks the willpower for buys
willpower; a tech degree it lacks the intelligence for buys intelligence. `maxhps` and `maxfatigue` buy
`OBJ_F_HP_PTS` / `OBJ_F_CRITTER_FATIGUE_PTS`, four hit points or fatigue per point.

**Parser quirks.** The name ends at a space and the value at a comma, read with `atoi`. A missing comma
therefore swallows the next entry — shipped scheme 76 has `dx 20 pickpocket 20`, which is read as `dx 20`
only. A missing space after a comma is harmless. An unknown name ends the walk.

**Stats are bought by their base value.** `auto_level_stat` (`0x4A75E0`) compares the *base* stat with the
target on every step, so an item or effect adjustment on the stat changes nothing about what is bought. The
arcanum-ce decompilation re-reads the *effective* stat after the first step instead; the retail executable
does not (it calls `stat_base_get` at `0x4A763F`, and uses the effective value only for the change log).

---

## Combat mode and the mouse

The mouse has no "attack" button. Whether a click on a creature talks to it or attacks it is decided
by one switch on the player character — **combat mode** (`OCF_COMBAT_MODE_ACTIVE`). References are to
`src/ui/intgame.c` unless a file is named.

### What the buttons do

| Input | Combat mode off | Combat mode on |
|---|---|---|
| Left click on a living creature | Talk: walk to within 5 tiles and start its dialog; a creature with nothing to say gives a stock greeting (3475) | Attack it — with no check of whether it is hostile, friendly or a shopkeeper (3397) |
| … on a follower | Talk | The click passes through the follower; with the left Alt held it is attacked |
| … on a dead creature | Loot | The click passes through; with Alt held it is looted |
| … on a door, a container, scenery | Use or open | The same; with Alt held it is attacked |
| … on an item, on the ground | Pick up; walk there | The same |
| Shift + left click on a creature | — | One attack from where the character stands, with no approach |
| Right click | The character stops what it is doing and turns to face the cursor; a prowling character stops prowling | From a standstill the character leaves combat mode; otherwise it stops and turns (2749) |
| Right click with a spell, skill or item cursor up | Cancels the targeting | The same |

The left button acts when it goes down, the right one when it comes up. Held down, the left button
repeats every 250 ms, which is what keeps a character walking or swinging. In turn-based combat
nothing is heard while it is another creature's turn.

Body of Air prevents an attack order and displays the feedback message from entry 25 of `intgame.mes`. Direct followers can help attack a door, window, chest or piece of scenery without objecting. A deliberate attack requests help. An explicit Attack order also locks their target. An accidental impact does neither.

A plain attack walks into the weapon's range and line of sight and swings once. In real time the **auto attack** option repeats the swing. The retail executable enables it by default (`combat_init` at 0x4B1E0B). The community edition registers a different default in `game/combat.c` at line 224.

One exception to "off = talk": a click on a creature that is, at that moment, attacking the
character or a follower switches combat mode on and attacks it (3308).

### Switching the mode

The mode is switched by the crossed-swords button of the interface, by **R** and by the right click
(`intgame_combat_mode_toggle`, 3189). Entering draws the weapon, closes the map and — with the
turn-based option on — starts turn-based combat on the spot, enemies or not. Leaving sheathes the
weapon, ends turn-based combat and stops the combat music.

The mode **cannot be left** while the character has an attack under way, or while a creature on
screen is fighting the character or a follower (`game/combat.c`:1173). The message window then says
*"You cannot exit combat-mode when under attack."*

The game switches the mode by itself:

| | When |
|---|---|
| On | A creature begins a swing at the character or at a follower; a hostile spell, skill or script hits the character; the character is stunned; the click described above |
| Off | A conversation begins; the character sleeps; the world map opens; the party is taken to another map; the character dies |

A conversation, a sleep and the map are refused instead when the mode cannot be left — the
conversation silently, the others with *"You cannot sleep with enemies near."* and *"You cannot access
the World Map during combat."* Nothing switches the mode off when a fight ends: the character stands
with its weapon drawn until the player stands it down. Followers are not switched with the
character; they enter and leave combat mode through their own AI.

### Who acts first

Drawing the player's weapon with turn-based combat selected gives the player the opening subturn. If a hostile effect first activates combat mode on its target, the attacker gets that turn. A weapon swing against the party normally draws the player's weapon earlier, so the subsequent impact keeps the turn already in progress.

Melee strikes and instant shots alert the intended victim before the hit roll. Even a door blocking a revolver shot can leave the intended victim hostile. A flying arrow alerts a creature when it makes contact.

Switching from real time to turns while already armed starts at the head of the local queue.
The queue includes nearby peaceful critters. The engine visits map sectors in row order, then
moves PCs and NPCs whose ultimate leader is a PC to the back, preserving the order within each
group. Dexterity contributes to Speed and therefore to the number of actions each actor can take.
It does not sort the participants. A hidden or incapacitated participant can be skipped.

| Action | Action points |
|---|---|
| Start a subturn | Greater of 5 and the actor's current Speed |
| Walk or run one tile | 2 to walk, 1 for an eligible run |
| Pick up an item | 1 |
| Use a world object | 2 |
| Cast a spell or use a skill | 4 |
| Attack with a weapon | 1 above speed 24, 2 above 20, otherwise at least 1 and normally 8 minus one third of weapon speed, rounded down before subtraction |
| Throw an inventory item at a tile | The throw goal checks eligibility with a zero AP requirement |

The local player can complete an otherwise unaffordable action with at least one AP and more
than one point of fatigue. It uses the remaining AP and deals two points of fatigue damage.
Other actors require the full cost. The clock advances one game second at a round boundary.

### Reading the turn bar

The twenty positions above the main panel preview the next action. Green shows the pool after the action, orange marks the cost the player can cover and red marks the shortfall. An unreachable destination contributes zero movement cost. Cancelling a spell or skill asks for four points again before the pointer updates the preview. Hovering over an item on the hotkey bar runs its examine script and queries the ordinary pick-up cost.

Starting an attack also describes the target. Health changes can refresh that description independently of the pointer while the attack is active. Moving from an object onto empty ground restores the attack description once and releases that reference. During another actor's turn three green lights travel along the bar. The arrow and the E key pass the local player's turn when idle or fidgeting.

### What an NPC does on a decision

A turn-based decision first runs the NPC's heartbeat script, which can suppress the default action.
Healing checks the NPC first, then the leader and followers. A request to find ammunition, a weapon
or armour can take the NPC out of its attack routine to collect an item. A combatant can select a
summon, a defensive spell or an offensive spell from its eligible spells and items. The base chance
to consider combat magic is 50% when its preferred distance exceeds one tile and 25% otherwise.
The AI packet and current condition of the participants further restrict these choices.

A combatant already backing off tries to restore its preferred distance. An eligible fighter
inside that distance has a one-in-twenty chance to start backing off. A pending grenade check
runs before an ordinary weapon attack. The engine clears the request after examining it. Ordinary
attacks approach a target when required and release at the action frame stored in the attack art.
Always-run defaults to off.

Thrown items execute their throw script and travel to a tile. A failed throw can scatter, and
an intervening obstacle or critter can be struck. At the landing tile the item can run a hit
or miss script and trigger its programmed location spell. For an explosive grenade that spell
selects victims, applies its damage types and destroys the item. The 1.0.7.4 executable returns
zero for the AI safety-radius query when the first item spell slot is populated. The radius in
the spell still applies on impact.

### Targets, witnesses and damaged objects

An NPC keeps a valid opponent. When it loses that opponent, it searches nearby, then checks
who hit it last and its remembered enemies. The normal target search extends twenty tiles.
A fallen target receives a large distance penalty. A hit can also involve both sides' direct
followers. Nearby witnesses consider whom they protect and whether they can perceive the victim.
Silent, ordinary and loud attacks use search radii of two, eight and fifteen tiles.

The weapon's missile art field determines what a miss can hit. A short bow (prototype 6117)
releases a moving arrow that can pass the intended target and strike an obstacle farther on.
The stock revolver (6053) has missile art −1. It resolves against the aimed target or an
intervening obstruction at release. See `combat.c` in `sub_4B3170` at 0x4B3170.

A projectile can hit a door, a container or a creature in its path. A damaging hit on a
door or container first overcomes its material and resistances. At the breaking threshold
the engine invokes any attached trap before resolving the break. A close attacker is the triggerer.
A ranged impact supplies no triggerer. A destroyed door disappears, a breakable window changes
art, and a broken container drops its contents onto the tile. The first loose item can lie
on the ground. Multiple items can share a junk pile.

If the damaged property names a watcher, that NPC and local guards may respond. For scenery
the engine checks local guards. A witness within ten tiles must see or hear the offender.
Its `CATCHING_THIEF_PC` script receives the property and can veto the reaction. A first
warning lowers the awake witness's reaction to the player leader by 20. At or below its
hostility threshold, it attacks the offender. Destruction can provoke an immediate attack.

### How a creature retreats

When an NPC reacts to an attacker, its row in `rules/ai_params.mes` determines whether it fights or
flees. A sufficiently wounded attacker can make the NPC stand its ground. Otherwise, low health,
being outnumbered, or facing a sufficiently higher-level group can trigger flight. For this comparison
the engine counts the group's leader level once for each member. Mind control and the no-flee flag
suppress this decision.

Before surrendering, a fleeing NPC can use one spell or item on itself. Learned spells use their
`AI_Flee` priority in `rules/spelllist.mes`. On 21 of the 100 rolls the engine starts at a random
point in the list. In combat at half fatigue or below it checks inventory first. The spell-flee
flag makes the following decision proceed to retreat. See `ai.c` and `mt_ai.c`.

The NPC then drops its combat focus and tries to put nine tiles between itself and the source of
danger. The goal lies nine tiles from that source in the direction of the NPC. At 60% of carrying
capacity it switches to walking. Gold adds no weight, and ammunition contributes its effective
item weight for each complete group of four rounds. Running costs one action point per tile.
Walking costs two. Concealed critters need master prowling training to run. See
`critter_encumbrance_level_get`, `item_weight` and `anim.c` functions `sub_42B940` and `sub_42EDC0`.

If the route fails, the NPC yields its turn and can gain the no-flee flag. A surrendered NPC remembers
the threat until it disappears, dies or loses consciousness. At 80% health or above it also has
a one-in-500 chance to recover on an AI evaluation.

### How the movement goal chooses tiles

The engine tries to walk straight toward the destination using its eight facing directions. Walls
occupy edges. A door can be part of a plan if that actor can open it in the direction of travel.
The actor opens it upon reaching it. A diagonal move checks the wall edges along both ways around
the corner. Live critters can block a step according to the movement flags.

A spotted trap, a vaultable window or fire that the actor avoids interrupts the direct route.
An untrained concealed actor goes straight to the weighted search. That search uses a 64×64
window for destinations within 32 tiles on each axis and returns up to eight steps at a time.
Ties go to the first tile in row-major order.

| Movement condition | Cost |
| --- | ---: |
| Enter the next tile | 10 |
| Change heading | +1 |
| Vault a window | +50 |
| Enter a trap this actor knows about | +80 |
| Enter fire with fire resistance below 45 and nonzero strength | +80 |
| Untrained prowling, destination over 20 luminance units brighter | +40 |
| Untrained prowling, destination over 20 luminance units darker | −6 |

The party recognizes traps it placed or spotted. Other NPCs recognize traps not placed by the
player. For lighting, the map and the local player's sector select the hourly indoor and outdoor
ambient colors. The terrain ART chooses which ambient color applies at a tile. Light masks at the
tile center modify it before the engine compares brightness. See `path.c`, `object.c`,
`trap_is_spotted` and `light.c`.

As a walker starts a step, finding a previously unknown floor trap interrupts the route
before the walker enters. Walking onto a trap invokes the first trap on the destination
tile and ends the current movement goal. Floating and Body of Air avoid this contact.

### Looking

There is no "examine" click. When the cursor has rested on an object for 35 ms the object's examine
script runs (`SAP_EXAMINE`, with the player character as the one who looks) and, unless the script
returns 0, the message window shows the object's description — a portrait and bars for a creature,
the lock state for a door, and so on (`src/ui/tb_ui.c`:262). It happens again on every rest, at any
distance, with no line-of-sight test; in turn-based combat it also previews the action-point cost of
the click. The window is wiped when the cursor comes onto empty ground.

In combat mode followers and the dead cannot be pointed at without Alt, exactly as they cannot be
clicked.

### The cursor

The cursor shows the mode the interface is in, never the thing under it. There is no talk, door or
attack-target cursor, no wait cursor, and the cost of an action is never drawn at the cursor.

| Mode | Interface art | Size, hot spot |
|---|---|---|
| The world, out of combat mode; every window, a conversation, barter, the map | 0 `cursor.art` | 24×27, (0,3) |
| The world, in combat mode (drawn weapon or fists) | 353 `battlecur.art` | 24×27, (0,3) |
| The same with `,` / `.` / `/` held — the pictures show a head / boot / hand | 818 / 819 / 820 | 32×37, (0,0) |
| A spell being aimed; an item being aimed | 21 `spellcur.art` — seven frames, one every 100 ms | 25×27, (1,3) |
| A technological item being aimed (its complexity is below zero) | 620 `TechCur.ART` | 24×28, (−1,0) |
| A skill being aimed | 352 `skillcur.art` | 26×33, (2,3) |
| On the upper / lower half of the message window, over the plain or the combat cursor only | 498 / 499 | 17×17, (7,0) / (9,16) |
| The view scrolling at a screen edge | 679 + direction (0 up, clockwise); 678 when it can scroll no further | on the edge the arrow points at |

The picture's top-left corner is drawn at the mouse position less the hot spot. Only the spell
cursor is animated; its clock is real time.

**A carried item** is its inventory picture with the cursor drawn over it. Taken out of the pack by
code (a hotkey item, gold, ammunition) the mode's cursor sits two pixels in from the picture's
corner, and the cursor's corner — not its hot spot — is on the mouse. Picked up in an inventory grid
the item keeps the spot it was taken by, shifted two pixels, under the plain arrow. A skill or a
spell dragged to the hotkey bar is its icon alone, held by the middle of its left edge.

The cursor is hidden for the length of a slide show, under the opening splash and while a save
loads from the main menu. A game run in a window uses the system's cursor and ignores all of the
above (`tig_mouse_init`, the `TIG_INITIALIZE_WINDOWED` branch).

### The action-point bar

While turns are taken a bar stands above the bottom panel (interface art 294 at 222,412) with twenty
lights and the end-turn button. On the player's turn the lights are, from the left:

- **green** — the points that would be left after the action the cursor rests on;
- **orange** — the points that action would take;
- **red** — the points the pool is short of.

With nothing asked the whole pool is green; with an empty pool the bar is dark; a pool that would
keep twenty or more points shows no cost at all. The game asks what an action costs whenever the
cursor comes to rest: on an object, for the action a left click would begin there (an attack on a
living creature, a use of a door, a container or scenery — an attack with Alt — picking up an item,
looting a body with Alt); on bare ground, for the walk there; with a spell or a skill being aimed,
always 4. An approach is added at the walking rate: two points a step, one with the "always run"
option, counted over the path to the target's side (to the item's own tile for a pick-up). Spending
points does not change what was asked, so after a step the bar still shows that step's cost in
orange; a new turn starts with nothing asked.

On anybody else's turn three green lights, seven slots apart, run along the bar — one slot every
100 ms.
