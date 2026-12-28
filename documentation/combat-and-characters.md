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
| Cover on the line of fire | `+ cover`: 20 or 40 for a living creature in between, 100 for a way of 1000 pixels or more ([Whether there is a line of fire](#whether-there-is-a-line-of-fire)) | skill.c:2386 |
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

### Before the roll: aptitude

Two checks come before the attack is rolled. Neither applies to throwing or to bare hands.

- **A technological weapon in a magickal hand fails outright.** The chance is `complexity × aptitude / 100` percent, counting the size of the weapon's technological complexity and the wielder's magickal aptitude. The result is a critical miss, also against a door or a chest.
- **A target of the opposite aptitude cancels the weapon.** A magickal melee weapon then strikes as plain steel: its magickal bonuses to hit, damage and criticals are left out for that blow. Any other weapon misses, and the miss is neither a dodge nor a critical.

### What a critical hit does

Only creatures take critical wounds, and only from creatures. Every chance below is a d100 roll against a base called *severity*: the weapon's magickal critical effect adjusted by the attacker's aptitude, changed by the attacker's effects, plus 10 for a called shot. Most weapons have a severity of 0. Several results can come from one blow.

| Result | Chance (severity +) | Conditions |
|---|---|---|
| Damage ×3, else ×2, else ×1.5 | 10, 30, 60, each a new roll | not for an NPC striking a player |
| Stun | 5, +10 crushing or electrical, +10 bare head | a failed Constitution check at −5 |
| Knocked out | the same again | after a stun; never a player |
| Crippled arm or leg | 1 | the place struck; a failed Constitution check at −5 |
| Blinded | 1, or 0 through a helmet | head, not by a crushing weapon, not an NPC striking a player; a failed Constitution check |
| Helmet knocked off | 5 | head, crushing weapon |
| Scar | 5 | players only |
| Knocked down | 5, +5 crushing, +10 leg | two-legged bodies |
| Weapon damaged | 10 | the target holds one |
| Weapon dropped | 10 | the target holds one; not an NPC striking a player |
| Armour damaged | 10 | the piece over the place struck |

If nothing at all comes up, the blow does one and a half times its damage. The damage bonus applies to normal, electrical and fire damage after resistances and difficulty.

The body limits the wounds. Shapeless creatures take none of them. Snakes have no limbs to cripple and birds no arms. The undead cannot be stunned, crippled, blinded or scarred, but can be knocked down.

A damaged item loses 10 points and breaks at zero. A crippled arm also makes the creature let go of whatever it can no longer hold. Dropped gear lands two to four tiles away. Fire damage, and some weapons, damage armour without any critical.

### What a critical miss does

The blow lands on the one who dealt it. Half of the time that is all. Otherwise it is also a critical hit on its own attacker, with these risks added:

| Result | Chance (severity +) | Weapons |
|---|---|---|
| Weapon destroyed | 1 | any held weapon |
| Weapon explodes and is destroyed | 1 | explosive, fire and electrical |
| All ammunition destroyed | 1 | those that use it |
| Five shots of ammunition lost | 11 | those that use it, when none was destroyed |

That goes for blows and for weapons that fire no missile, such as guns. An arrow or a thrown thing never gets to its owner, by [a mistake of the code](#missiles-in-flight).

Severity here comes from the weapon's critical miss effect. The table of critical hits is rolled twice on a self-inflicted critical: once when the miss is decided and once when the damage lands.

### Wear of the striking weapon

A melee blow that takes hit points also costs the weapon some, by the material of what it struck. Throwing, shooting and spells wear nothing.

| Material struck | Points |
|---|---:|
| Metal, fire | 5 |
| Stone | 4 |
| Brick | 3 |
| Wood | 2 |
| Plant | 1 |
| Glass | 5, bare fists only |
| Flesh and the rest | 0 |

A magickal or technological weapon wears less, by as many percent as its complexity. An axe then loses two points less, a mace or a staff one less. Bare fists pay from their owner's hit points, down to one at the least. A blow that breaks a door or a chest leaves the weapon unharmed.

### On the ground

A creature that is knocked down plays its fall, lies for a fifth of a second and gets up. A creature that runs out of fatigue falls the same way, whatever tired it out, and lies until some fatigue is back. In turn-based combat getting up costs five action points when it is the creature's own turn. Out of its turn, stunned or paralysed, it is on its feet at once for nothing.

A creature that dies on the ground stays as it lies: it plays no death animation and makes no sound. The same goes for a blow that knocks down and kills at once.

### Ice

The ground can knock somebody down as well. On every tile of ice a walker rolls a d20 (`anim.c`, `0x430D23`). When the roll is higher than Dexterity + 6, the walker falls, gets up after a moment and has forgotten where it was going. A Dexterity of 14 and more never slips, with 8 it happens on three tiles out of ten.

The rule is the same for the player, companions and strangers, walking or running. Who floats or is a body of air does not touch the ground. A flag of the creature (`OCF2_NO_SLIP`) would keep it safe, but no creature of the game has it.

Only the ground `ICE` of `art/tile/tilename.mes` is slippery. The shipped maps have 1,868 tiles of it, all on the main map and in four places: 1,218 around (82600, 45620), 315 around (83600, 48200), 215 beside Stillwater at (76050, 47960) and 120 around (103060, 90330).

### The manner of death

The blow that kills decides how the body falls. It goes by the hit points that blow took, after resistances and bonuses:

| Killing blow | Animation |
|---|---|
| 20 points or fewer, or an effect that kills outright | the ordinary fall |
| more than 20, to the head | decapitation |
| more than 20, to a leg | a severed leg |
| more than 20, anywhere else, spells and traps included | a hole blown through the body |

The three bloody ones come with the creature's "gruesome" death sound. Only some bodies have the art for them; the others play the ordinary fall, but still with the gruesome sound. With the **Violence Filter** option on (it is off by default), everybody dies by the ordinary fall and no pool of blood appears.

The player dies the same way, and the death slides begin when the body has fallen.

### The lines over the heads

What a blow does is told in short lines that rise over the creature it happened to: "Critical hit", "Stunned", "Dodge!", the result of a skill. Lines of one blow follow each other. Red lines are the player's, yellow the followers', white everybody else's. A creature that dies says only what is already on the screen.

Two options govern them. **Floats** has three levels: *never*, *minimal* (the default) and *verbose*. Only the verbose level tells the points: "5 HT 3 FT" is five hit points and three points of fatigue, and a green line gives the new poison. Over a door or a chest the order is the other way round, "HT 5". **Float Speed** runs from 0 to 10 and is 2 by default.

### An empty gun

The engine does not look at the ammunition before an attack. The attack animation runs and the action points are spent, and only at the moment of the shot does the weapon turn out to be empty. It then plays its out-of-ammunition sound: a click for pistols and rifles, nothing for bows. A player keeps the empty weapon in hand, and with Auto Attack on goes on clicking. A companion clicks once, then looks for another weapon and for ammunition. NPCs outside the player's party never run out.

With the **Auto Switch Weapons** option on (it is off by default), a player whose weapon breaks, is knocked away or has no ammunition left takes the best remaining one from the pack.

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

### Game difficulty

The Difficulty option has three steps, named in `mes\OptionsDifficulty.mes`: Easy (0), Moderate (1, the default) and Hard (2). It is a setting of the game (`difficulty` in the settings file), not part of a saved game, and can be changed at any moment. The executable reads it in exactly four places, and all four concern the player's character only. Monsters, followers and the damage the player takes are untouched.

| What is scaled | Easy | Hard | Where |
|---|---|---|---|
| Experience given to a player character, from any source | + ½ | − ¼ | `critter_give_xp`, 0x45F110 |
| Effectiveness of the local player's basic skills | + ½ | − ¼ | `basic_skill_effectiveness`, 0x4C62E0 |
| Effectiveness of the local player's technological skills | + ½ | − ¼ | `tech_skill_effectiveness`, 0x4C69F0 |
| Hit point damage dealt when the attacker is a player character | + ½ | − ¼ | `combat_dmg`, 0x4B4390 |

All four use whole-number arithmetic: `value + value / 2` and `value − value / 4`.

- **Experience** is scaled first, and the character's experience effects (a background, a blessing) are applied to the result. The retail executable takes a quarter away on Hard (0x45F15A). The arcanum-ce decompilation shows a half there, which the executable does not do.
- **Skill effectiveness** is scaled after the bonus for extraordinary Intelligence and before the cap at 95, so a capped skill on Easy is still 95 at most. Since to-hit, haggling, healing, lock picking and every other skill roll start from effectiveness, the setting reaches all of them.
- **Damage** is the single amount made of normal, electrical and fire damage after the target's resistances. It is scaled before critical bonus damage (+50 %, +100 %, +200 %) is applied, and for doors and containers before the material's reduction. Fatigue and poison are not scaled. The same amount then feeds the damage share of combat experience, so on Easy a hit both does more and earns more. The attacker is whoever the damage is attributed to in the damage routine: a weapon attack or a spell of the player counts, a trap or a script's damage does not.
- A spell that deals "full" or "death" damage sets the amount to the target's current hit points before this step. Read literally, on Hard such a spell from the player leaves a quarter of them. This follows from the order of the code and has not been observed in play.

### XP → level thresholds

The XP needed for each level is a table loaded from `rules\xp_level.mes` into `level_xp_tbl[]`
(`level_init`, `level.c:269`): the message numbered `N` holds the cumulative XP required to *be* level `N`
(level 1 forced to 0). XP-to-next is `level_xp_tbl[level] − currentXP` (`level.c:366`). When a critter's
experience changes, `level_recalc` (`level.c:454`) bumps `STAT_LEVEL` while the remaining XP for the next
level is ≤ 0.

**The last level is 50.** The file has 51 rows, and row 51 is a ceiling rather than a level: at 1,380,000 XP the total is put back to row 50's 1,300,000 and the level stays (retail 0x4A6A47–0x4A6A81; arcanum-ce differs in detail).

**The table follows a rule.** Each level costs 4 % more than the one before it, plus about 412 XP, and the totals are rounded to a hundred:

| Level | Total XP | Cost of this level |
|---|---|---|
| 2 | 2,100 | 2,100 |
| 10 | 38,300 | 6,700 |
| 20 | 146,700 | 14,700 |
| 30 | 356,800 | 26,800 |
| 40 | 717,100 | 44,600 |
| 50 | 1,300,000 | 71,000 |
| (51) | 1,380,000 | 80,000 |

A curve of this kind, `A + B·L + C·1.04^L`, passes within 60 XP of every row from 1 to 50. Row 51 is outside it: the rule would give a cost of about 74,300. A comment in the file says that only rows 1 to 50 are valid, and that all values are a quarter of what was planned.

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

The player chooses a scheme for the own character on the fourth page of the character sheet. The sheet of a follower shows the page too, with the name of his scheme, but nothing on it can be clicked. A follower keeps the scheme of his data unless a script sets another.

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

### Whether there is a line of fire

Before an attacker swings or shoots, the game follows the straight line to the target and adds up what stands in between (`0x4ADE00`). Whoever finds the target out of range, the way blocked, or 26 points of cover or more goes nearer instead (`0x429960`). The game looks a second time on the frame on which the blow falls or the shot is let go (`0x5A7DD0`, states 4 and 13). If the target has got away by then, or has been switched off, the swing is broken off, and no arrow is spent.

| On the line | Counts as |
|---|---|
| A wall, or a thing that nothing can be shot through | blocked |
| A living creature | 20 points, or 40 behind a corner (see below). All creatures of the game are flagged so that one can see and shoot past them, and that they give cover (0x4030). |
| A thing that can be shot through, but not seen through | 50 points |
| A corpse, and the creatures and things on the tile of the target | nothing |
| A way of 1000 pixels or more on the screen | 100 points. That is 13 tiles straight to the left or right, and 25 straight up or down or along an axis of the map. |

So one creature in the way usually makes a shot harder by 20, and at a target behind two of them nobody shoots.

Corners are the exception. Where the line goes from one tile to another across the corner between them, the game asks four times instead of once: from the tile to each of the two beside the corner, and from each of these to the tile behind it (`0x43FE26` to `0x440028`). What stands on the tile behind the corner is met twice, so a creature there counts 40 and stops a shot alone. One on either tile beside the corner counts 20, although the line does not touch that tile. Straight up and down the screen, and straight to the right, the line crosses a corner with every tile. Straight to the left and along an axis of the map it crosses none. Of all 624 ways within twelve tiles 197 have such a corner somewhere, worked out from the code.

A spell is refused only from 100 points (`0x456BC0`). Boomerangs and chakrams are refused like shots. Whatever else is thrown never is, the points only make the throw harder.

### Missiles in flight

An arrow, a thrown knife and the bolt of a Tesla gun are objects of the game for as long as they fly (`combat_create_projectile`, `0x4B24F0`). Such an object is drawn with whatever stands on the tile under it: a wall or a tree nearer to the viewer covers it, and under a roof it is not seen from outside. Where it passes the middle of a tile it is drawn over whoever stands there (`0x4F21B4`). It throws no shadow and is given no height. The height is part of the picture: in the arts made for missiles the hotspot lies below what is drawn.

| | |
|---|---|
| Picture | The missile art of the weapon. A thrown thing without one flies with the picture it has on the ground. |
| Direction | One of 32, set once when the missile is let go (`0x4B6A00`): 0 is up the screen, the others follow clockwise. Four arts with numbers in a row hold eight of them each (`0x4B6B10`). The missiles of the boomerangs, the Aerial Decapitator, the Tesla guns and the Grenade Launcher have only one picture for all directions, and so has whatever flies as it looks on the ground. |
| Speed | The way is a straight line on the screen with a sample every ten pixels along its longer axis. Every 35 milliseconds the missile goes on by four samples: by two for boomerangs, chakrams, Azram's Star and the Aerial Decapitator, by one for Bronwyck's gun. These are the `Proj Speed:` of `rules/WeaponEyeCandy.mes`, key (basic prototype − 6029) · 10 + 3. The picture goes on by one frame with every sample. An update that comes late is not made up for. |
| What it strikes | It is tested on every tile that it leaves (`0x4B2870`). One that is bound to hit passes everybody on the way to its target. One that misses can strike anybody else on the way who is alive, one time out of three each. Walls, shut doors and things that nothing can be shot through stop it behind its aim, and a throw at the ground from the start. A gate and a barred window count as shut doors here, though one can see and aim through them, and so does a curtain, at which nobody shoots (50 points) but which a throw can hit. |
| Behind the aim | A missile that hits nobody there goes on along the same line, up to the range of the weapon (`0x4B2E3E`), the distance the thrower can throw, or 20 tiles for the arrow of a trap. |
| The way back | A boomerang turns where it is at the end of its step, keeps its picture and flies past everybody to where its owner stands by then (`0x435A00`). |
| Size | Whatever comes from a weapon keeps its size. A thrown thing that is no weapon, and the arrow of a trap, grow on the first half of the way and shrink on the second, as if they flew in an arc (`0x4B2870`): 200 − 150 · \|D − 2p\| / D percent, where D is the length of the way in tiles and p what is left of it. Until they leave the first tile they have their full size. |
| Light | A missile is lit like everything around it. Those of weapons flagged `OWF_TRANS_PROJECTILE` (0x20: the Tesla guns, the Grenade Launcher and Bronwyck's gun) are added to the picture and shine in the dark. |

The missile of a spell is drawn in the same way, but it follows its target and strikes nothing on the way: [Magick](magick.md).

Three mistakes of the original belong to these flights. They were read in the executable, not seen in play.

- **Too long a way.** A path holds 100 samples (`0x420330`), one for every ten pixels, so there is none for 1000 pixels or more. Shots and spells are refused then, but a throw is not: the thing drops at the thrower's feet. A boomerang that is so far away when it turns is gone.
- **The aim after the first leg.** When a missile has reached its aim, the aim goes on with it. The code takes the first step of the way to the side, in pixels, for one of the eight directions (`0x42F9AB`), so on ways that lead 5 to 40 degrees to the right of straight up or down the screen the aim lands on a neighbouring tile, whichever that number names. It counts from the next group of samples. Worked out for a bottle and all 624 tiles within twelve tiles of the thrower, 578 are hit, 39 are flown past and in 7 cases it comes down beside. A returning boomerang goes on by two samples at a time and can pass its owner in the same way, on 104 of the 624 ways, straight up and down among them. Then it flies to the edge of the map, for its range is not tested (`0x4B2A9E`).
- **A missile aimed at the tile where it starts** is at its end before it strikes (goal table `0x5A9DD0`, `0x424D90`). So a critical miss, which turns the missile on its owner, hurts nobody, and what else it would cost, the weapon or the ammunition, is not lost either, for only the missile carries that (`0x4B2523`). The arrow that was shot is spent all the same (`0x4B3219`). A failed throw at a neighbouring tile goes one tile aside, one time in eight to the thrower's own; a grenade does not go off there.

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
a one-in-500 chance to recover on an AI evaluation. Until it recovers it stays where it ran to:
it returns to its daily post, patrols and wanders only when it is in no danger.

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

The shipped maps have 2,063 objects of the type trap (1,998 traps and the 65 sources from which the arrows of a trap fly): 900 in the castle of S'nel N'fa, 388 in the Tulla battle in the air, 262 in the Black Mountain Clan, 149 on the main map. Each is an object of its own type with the prototypes 26020 to 26027, whose script (30000 to 30007) decides the kind of damage. A trap has `OF_DONTDRAW` until the party spots it. Then it is seen as one frame of a visual effect, laid flat on the ground and [added to it](art-and-graphics.md#blend-modes-and-size). `OBJ_F_TRAP_DIFFICULTY` is added to the difficulty of disarming it. Only 56 traps of the trap school in Caladon set it, from 10 to 50.

### Looking

There is no "examine" click. When the cursor has rested on an object for 35 ms the object's examine
script runs (`SAP_EXAMINE`, with the player character as the one who looks) and, unless the script
returns 0, the message window shows the object's description — a portrait and bars for a creature,
the lock state for a door, and so on (`src/ui/tb_ui.c`:262). It happens again on every rest, at any
distance, with no line-of-sight test; in turn-based combat it also previews the action-point cost of
the click. The window is wiped when the cursor comes onto empty ground.

In combat mode followers and the dead cannot be pointed at without Alt, exactly as they cannot be
clicked.

### What the cursor is on

`sub_43D9F0` (`0x43D9F0`, `src/game/object.c`) goes through the tiles of the view from the nearest one and through the objects of each, and takes the first whose picture is drawn at that point. A bare pixel (palette index 0) and a shadow pixel (index 1) do not count. It leaves out objects with `OF_CLICK_THROUGH` and the walls that are seen through, and it finds nothing where a roof is drawn. For somebody in a bed it answers with the sleeper.

What it finds is then tested as a target (`sub_4F28A0`, `0x4F28A0`). A wall is none. The objects behind it are not looked at. Instead the first valid object on the tile under the cursor counts, and failing that the tile itself.

The routine has two slips:

- **The tolerance never works.** It is told to look up to two pixels around the point when nothing is drawn right there, but it overwrites that number with the flags of the first object (`0x43DBB5`).
- **Mirrored walls, doors and roofs are asked unmirrored.** The function that reads the pixel (`sub_502FD0`, `0x502FD0`) mirrors creatures only, so at the edges of such a piece it answers for the other side.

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
