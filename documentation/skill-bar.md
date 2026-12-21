# The skill bar

Four skills are *used* by the player rather than applied by the game on its own: **Prowling**, **Pick
Pocket**, **Disarm Traps** and **Repair**. They sit on the skill bar — the tab of the main interface
opened by the Skills button or the **K** key. Every other skill either works by itself (Dodge, Spot
Trap, Haggle, the weapon skills) or is used through an item (Heal through a bandage, Pick Locks
through a lockpick).

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. Where the two disagree the executable is followed, and the
difference is listed at the end.

## The bar

| Button | Position (800×600) | Art | Skill | What a press does |
| --- | --- | --- | --- | --- |
| Prowling | 288, 514 | 279 | 6 | hides the party, or ends its hiding |
| Pick Pocket | 351, 514 | 280 | 5 | waits for a creature to be clicked; then the steal window |
| Disarm Traps | 414, 514 | 282 | 15 | waits for an object to be clicked |
| Repair | 477, 514 | 278 | 12 | opens the inventory and waits for an item to be clicked |

The bar's background is interface art 274 at (196, 492); the caption under the buttons names the one
under the pointer (`mes/skill_ui.mes` 100–103). The tables are at `skill_ui.c:37-66` (`0x5CB220`).

A press does nothing when the character is dead or unconscious (`0x579FA0`), during a conversation,
and in turn-based combat outside the player's own turn (`intgame.c:1848`, `:1865`).

While a skill waits for its target the interface is in its *skill mode*: the cursor is interface art
352, the left button picks the target and the right button gives the skill up. Pressing a button of
the bar while a skill is waiting drops that skill first.

## Prowling

Prowling hides a character and its followers. **Nothing is rolled**: there is no moment of success or
failure, no critical failure, nothing is remembered. A prowler is simply harder to see and to hear —
each time somebody looks or listens, its skill takes away a share of that observer's Perception.

### The state

Concealment is two flags of the character, always set and cleared together — "is concealed", which
sight asks, and "moves silently", which hearing asks (`critter_set_concealed`, `critter.c:1682`,
`0x45EE30`) — and a pose: the crouch while standing, the stealth walk while moving.

- The button toggles it, for the character **and every follower**. It costs nothing, needs nothing,
  and works in a fight. It drops whatever the character was doing.
- A body that has no crouching art cannot be concealed: the flag is not set (`0x45EFA0`). All nine
  humanoid bodies have it; most monsters do not.
- A concealed character casts no shadow (`light.c:833`). It is not drawn translucent or tinted.
- A follower that joins takes its leader's state; one that leaves stops hiding.
- The state is saved with the character and nothing clears it on a map change, on sleeping, or when
  a fight starts or ends.

### What ends it

| Event | Who is revealed |
| --- | --- |
| The button again | the party |
| A right click on the world, out of combat mode, while doing nothing (`intgame.c:2766`) | the party |
| Starting a conversation (`dialog_ui.c:195`) | both speakers |
| **Being attacked** — any swing, shot or hostile spell aimed at the character or at one of its followers, hit or miss (`ai_attack`, `ai.c:957`, `0x4A97F2`) | the whole party |
| Leaving the party | the departing character and its followers |

The player stays hidden when attacking, casting, using items, opening locks or picking pockets. A crouching NPC stands up before moving, attacking or starting a normal cast. It keeps its concealment if its immediate leader is hidden. Friendly casts skip this step.

### Moving

| Training | Gait while concealed (`sub_42EDC0`, `0x42EDC0`) |
| --- | --- |
| None, Apprentice | the stealth walk — slow, and silent: no footstep sounds |
| Expert | the ordinary walk |
| Master | may run |

An **untrained** prowler's paths avoid the light: a step onto a tile more than 20 brighter costs 40
extra, one onto a tile more than 20 darker 6 less (`path.c:484`).

### Being seen

`ai_can_see` (`ai.c:4008`, `0x4AF260`). An observer sees a target when all of this holds:

1. the observer is not asleep, blinded, stunned or unconscious;
2. the target is not invisible — or the observer has a Perception of 20, or detects the invisible;
3. the target is within the **front five of the eight directions** the observer can face;
4. the target is within `clamp(Perception, 1, 10)` tiles;
5. nothing stands in the straight line between them — a wall, a shut door, a thing that cannot be
   shot through.

A living creature between the observer and the target can block the line just like other objects. A corpse or a creature on the destination tile does not. A creature that allows shots through gives 50 cover if opaque, 20 if transparent and flagged as cover, otherwise zero.

For a **concealed** target the Perception in step 4 is first reduced:

```
share       = clamp(effectiveness − difficulty, 0, 100)        in percent
Perception  = Perception − Perception × share / 100
```

Even a share of 100 leaves one tile: an observer that faces a prowler from the next tile sees it.

### Being heard

`ai_can_hear` (`ai.c:4081`, `0x4AF470`). Hearing works in every direction:

```
reach = (loudness − 2 + clamp(Perception − 4, 1, 10)) / 2  −  what is in the way
```

- Loudness is 2 for something silent, 8 for something ordinary, 15 for something loud. NPCs listen
  for a concealed critter as for something **silent**, for anybody else as ordinary.
- A sleeper hears with half its Perception; one stunned or unconscious hears nothing.
- In the way, along the straight line (`sub_4AF640`, `ai.c:4138`): **2 for every wall** crossed,
  **1 for a shut door**, **8 for every step onto a soundproof floor**.
- For a target that moves silently the Perception is reduced by the share, as for sight.

| Perception after the reduction | sees at | hears something silent | ordinary | loud |
| --- | --- | --- | --- | --- |
| 5 or less | that many tiles (1 at least) | 0 | 3 | 7 |
| 6 | 6 | 1 | 4 | 7 |
| 8 | 8 | 2 | 5 | 8 |
| 10 | 10 | 3 | 6 | 9 |
| 14 or more | 10 | 5 | 8 | 11 |

So a prowler is not heard from the next tile once the observer's Perception is brought down to 5.

### The share: effectiveness less difficulty

**Effectiveness** is the contest of the prowler's skill level against the observer's Perception, by
the same table as Pick Pocket (`0x5B7044`): 47 when they are equal, 100 from ten above, 0 from ten
below; plus 10 for an Intelligence of 20. It is not capped at 95. The stat behind the skill is
**Perception**, not Dexterity.

**Difficulty** (`skill_invocation_difficulty`, `0x4C8430`) is what the moment adds:

| Circumstance | Seen | Heard |
| --- | --- | --- |
| The observer is paralysed, unconscious or asleep | −50 | −50 |
| The observer is knocked down or stunned | −30 | −30 |
| The prowler is blinded | +30 | +30 |
| Both legs of the prowler are crippled | +30 | +30 |
| **Light on the prowler** — untrained prowlers only | 0 in the dark to +30 in daylight | — |
| …for an observer with dark sight | the other way round: +30 in the dark | — |
| **Nothing along the line to hide behind** — below Expert | +50 | — |
| Cover along the line | −20 for each thing that gives cover, −50 for each that can be shot but not seen through | — |
| Something stands in the line | the whole difficulty is −100 | — |
| **Each piece of armour worn** | — | minus its silent-move adjustment; halved from Apprentice on |

Armour's silent-move adjustment is negative for noisy armour — from 0 for cloth to −90 for plate —
so plate adds 90 to the difficulty of going unheard (45 for the trained).

Distance, speed and standing still play no part; facing does, but in the sight test itself.

### Training

| Training | What it gives |
| --- | --- |
| Apprentice | the light no longer counts; armour is half as noisy |
| Expert | no +50 in the open; the ordinary walk |
| Master | may run; and an NPC that **cannot see** a concealed Master gives it up as its target (`ai.c:2133`) |

### Who looks, and when

Each NPC scans on its own AI tick (`ai_find_target`, `ai.c:1906`): everybody within its sight radius,
nearest first, is noticed if heard or seen. A concealed player that is noticed without being
attacked is **turned to**. Followers are tested one by one, each with its own skill, armour, light
and cover — and the first swing at one that is noticed reveals the party.

The same two tests answer the scripts' "can see" and "can hear", tell who witnesses an attack or a
lock being picked, and decide whether the loot and steal windows open.

### What the player is shown

While the player is concealed, the line under an NPC's name that normally gives its reaction reads
`Prowling state:` and one of five words (`mes/intgame.mes` 37–42; `intgame.c:6448`, `0x554181`):

| Tiles the player is outside the nearer of the NPC's sight and of its hearing of something silent | Word |
| --- | --- |
| 4 or more — or the NPC is not looking this way and cannot hear | Safe |
| 3 | Risky |
| 2 | Dangerous |
| 1 | Perilous! |
| 0 | Aware!!! |

A sleeper within reach reads "Perilous!", never "Aware!!!".

### In a fight

- **Backstab** needs: any level of the Backstab skill; a melee weapon in hand — a dagger, or from
  Expert on a sword, an axe or a two-handed sword; and a target that **does not face** the attacker
  (`critter_can_backstab`, `0x45F9D0`). It adds **one point of damage for each level of Backstab**.
- If the target, besides, cannot hear the attacker as something silent — which next to it means a
  Perception brought down to 5 — the backstab is the greater kind: **five points a level**; a trained
  backstabber's strike ignores the target's armour class; the chance of a critical hit grows by two
  for each level less the target's level, and by 20 more for a Master (`combat.c:370`, `:2644`;
  `skill.c:2100`, `:2326`). This is where Prowling pays: armour that is heard gives it away.
- A target that is not in combat mode and neither sees the attacker nor hears it at ordinary
  loudness is 30 easier to hit (`skill.c:2298`). Ordinary hearing never falls short of three tiles,
  so this is a bonus for shots from afar.
- Concealment gives no other bonus to hit, and none to Pick Pocket.

## Repair

Repair mends a damaged item at the price of some of the item's **maximum** hit points. How much is
mended depends on the skill; how much is lost depends on the training.

### Using it

1. The button opens the inventory — or leaves it open — and puts the skill mode over it
   (`skill_ui_preprocess`, `0x57A0A0`).
2. A left click on an item uses the skill on it: an item on the character's body or in the pack, or,
   when a chest or a body is being looted, an item on the other side (`inven_ui.c:1551`,
   `:2669`). Nothing is dragged while the skill waits.
3. The skill mode ends with that click, whatever the outcome — and **the inventory closes with it**.
   Leaving the skill mode steps back twice, through the inventory to the main interface
   (`intgame_mode_set`, `0x551A80`). The same happens when the skill is given up: the right button
   on empty space, Esc, another press of a bar button. One press of Repair mends one item.

A right click *on an item* is the inventory's own: it uses the item, and the skill keeps waiting.

Repair costs no action points, takes no game time, plays no animation and no sound. No follower does
it in the player's place: the "Follower Skills" option covers Disarm Traps and lockpicks only
(`0x57A43B` makes no call to the follower pick).

### What can be mended

Any item at all is accepted by the click. The skill itself has one test (`skill.c:1880`,
`0x4C7C55`): an item with **no damage** is refused —

> That is not in need of repair. (`skill_ui.mes` 505)

A **broken** item has its damage set to zero when it breaks (`object.c:2635`), so it reads as
undamaged and is refused with the same line — except to a **Master** of Repair, the only one who can
mend a broken item.

### The outcome

Effectiveness is `4 × skill level`, plus 10 for an Intelligence of 20 or more, at most 95
(`skill.c:1276`). The retail game then **always** counts the repair as a success: the roll is made,
but its result is overwritten as the Repair case begins (`0x4C7BDC`). Difficulty, a blinded eye, a
crippled arm and the chance of a critical failure change nothing.

```
mended   = effectiveness × max hit points / 100        (at least 1 if effectiveness > 0)
damage   = max(0, damage − mended)
max hit points −= lost % of max hit points
```

| Training | Lost from the maximum, each attempt | A broken item |
| --- | --- | --- |
| None | 10 % | refused |
| Apprentice | 5 % | refused |
| Expert | 1 % | refused |
| Master | nothing | mended whole; 5 % lost |

- The loss is taken on every attempt, also when almost nothing was mended. With **no skill at all**
  (effectiveness 0) nothing is mended, the tenth is lost all the same, and this is the only case the
  game calls a failure: "You fail." (`skill_ui.mes` 501). Otherwise: "You succeed." (500).
- The division rounds down, so an untrained hand costs nothing on an item of fewer than 10 maximum
  hit points, an Apprentice nothing under 20, an Expert nothing under 100.
- Nothing stops the maximum from falling below the damage that is left.
- Example: a 100-point item with 60 damage, skill level 8 (effectiveness 32), no training → 28
  damage left, maximum 90: it shows 62/90.
- A fate point spent on "critical success: Repair" mends the item whole (`skill.c:1897`). The fate is
  used up by the click even when the item needed no repair.

The messages go to the message window and float over the character — white for success, red
otherwise — and only for the player's own character.

A smith repairing for money in a conversation uses the same arithmetic with his own skill and
training, and cannot fail; see [Dialog](dialog.md).

## Pick Pocket

Pick Pocket takes an item out of a creature's pockets, or slips one in. It is done in three steps:
the skill is aimed at a creature, a window shows what the creature carries, and reaching for one item
sends the character to try.

### Choosing the victim

The button puts the interface into its skill mode with creatures as targets. A click on anything else
— or on an **animal** — is ignored and the skill keeps waiting (`target.c:463`). A click on a
creature ends the skill mode (`skill_ui_activate`, `0x57A4AC`), and then:

| The creature is | What happens |
| --- | --- |
| turned to stone | nothing |
| a summoned familiar, or mechanical | "You cannot pickpocket this creature." floats over the character (`skill_ui.mes` 525) |
| dead | its body is looted, from where the character stands |
| the character itself | nothing |
| anyone else — asleep, a follower, a merchant | the steal window opens |

The window opens only if the character **sees** the creature: it turns to face it, and the creature
must be within the character's sight — Perception in tiles, ten at most — with nothing in the way
(`sub_572370`, `inven_ui.c:520`). There is no message when it does not. No action points are spent
yet, and nobody walks anywhere.

No follower picks pockets for the player: the "Follower Skills" option does not reach this skill.

### The steal window

The window is the one used to loot a body, without its "take all" button (`inven_ui.c`, mode 3). It
shows the creature's own things — a shopkeeper's stock, kept in a chest, is not in his pockets:

- everything loose, **including money and ammunition**;
- what the creature wears, on a second page reached by a small button;
- not the items that are switched off or marked as hidden.

Looking into a creature's pockets starts the restock timer of its stock, as bartering does.

Nothing changes hands in the window. Dragging an item to the other side — or a right click on it —
gives the character the order to try, and **closes the window**. One opening, one item.

| Drag | Meaning |
| --- | --- |
| from the creature to the character | steal it |
| from the character to the creature | plant it |
| within one side | rearranging; free, and without risk |
| onto a worn slot of the creature | plant: allowed if the slot is empty and the item would fit there; the item lands in the pack all the same |

### The attempt

The character walks up to the creature. Beside it four action points are spent (in turn-based combat)
and the skill is rolled, **once, for that item** (`sub_42A2A0`, `0x42A2A0`). The pick-pocket animation
is played only by a thief whose roll failed.

**Effectiveness** is a contest of the thief's skill level against the victim's Perception
(`skill.c:771`, table at `0x5B7044`):

| Level − Perception | −10 or less | −9 | −6 | −3 | 0 | +3 | +6 | +9 | +10 or more |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Effectiveness | 0 | 13 | 22 | 34 | 47 | 61 | 72 | 81 | 100 |

plus 10 for an Intelligence of 20 or more; at most 95.

**Difficulty** (`skill.c:2210`):

| Circumstance | Difficulty |
| --- | --- |
| The victim is paralysed, unconscious or asleep | −50 |
| The victim is knocked down or stunned | −30 |
| Size of the item: 5 for every inventory cell it takes | + 5 × width × height; halved for an Expert |
| The item is worn: helmet / a ring / medallion | +50 / +30 / +30 |
| The item is worn: weapon or shield | +70 |
| The item is worn: armour, gauntlets, boots | +1000 — out of reach |
| The thief is blinded | +30 |
| One arm crippled / both | +20 / +50 |

Standing behind the victim, the dark and Prowling do **not** help: the code would ease the roll for a
victim that neither sees nor hears the thief, but a creature always hears what stands next to it
(`ai_can_hear`, `ai.c:4081`). Weight plays no part.

The roll succeeds when `d100 + difficulty ≤ effectiveness`. A second d100 decides a critical outcome:
after a success within half the effectiveness, after a failure within half of what is left to 100
(2 at least).

### The outcome

**Success:** the item changes hands — from a pile of money 100 coins at most, from a stack of
ammunition 20, anything else whole. If the receiver cannot take it (too heavy, no room, its script
refuses) the attempt fails, unnoticed. A theft marks the victim as robbed and may cost the thief
alignment: robbing a good victim costs a fortieth of the victim's alignment, and nothing below an
alignment of 40 (`sub_45DC90`, `0x45DC90`). Planting costs nothing.

**Failure:** nothing changes hands, and the thief may be **caught**:

| Training | Caught when |
| --- | --- |
| None | the failure is critical, **or** a roll of 1 to 20 comes up no higher than the victim's Perception |
| Apprentice, Expert | the failure is critical |
| Master | the same when stealing; never when planting |

A caught thief is dealt with in this order (`skill.c:1689`, `0x4C76B4`):

1. the thief's own script is told (script point 33);
2. the victim's script is told (script point 11) and may settle the matter itself — this is how the
   merchants of Tarant count the thefts and hand out the "Thief of Tarant" reputation at the tenth;
3. otherwise — and unless the victim is the thief's own follower — the victim treats it as an
   **attack**: it wakes, turns on the thief, its opinion of a thieving player falls to the level at
   which its kind attacks, and those nearby who saw or heard take sides.

Either way the player reads "You succeed." or "You fail." (`skill_ui.mes` 500, 501). There is no
message for being caught.

A fate point spent on "critical success: Pick Pocket" makes the roll a success whatever the
difficulty — worn armour included.

Stolen goods carry no mark: the "stolen" flag that makes honest merchants refuse an item is set by
scripts and data only, never by this skill.

### When the player is the victim

Scripts can have a creature try to steal 100 coins from the player with the same roll. The player
learns of a success only at the next opening of an inventory window: "You notice something is
missing! You have been pick pocketed!" (`inven_ui.mes` 7).

## Disarm Traps

A click on an object spends four action points and rolls at once, from where the character stands;
the skill keeps waiting for the next trap. See [Followers](followers.md) for the "Follower Skills"
option, under which the best of the party makes the attempt.

## Where arcanum-ce differs from the retail game

| Where | Retail | arcanum-ce |
| --- | --- | --- |
| Repair's outcome (`skill.c:1876`) | forced to a success as the case begins (`0x4C7BDC`) | the line is gone: a failed roll reports a failure, and lets a Master's critical failure cost 1 % |
| Planting an item that is not the planter's (`skill.c:1711`) | fails (`0x4C7759`) | the success stands |
| The alignment a thief can fall to (`critter.c:777`) | −100 less the victim's alignment (`0x45DCE2`) | the victim's alignment less 100: a good thief robbing the good loses nothing |
| Opening the steal window on a creature out of sight (`inven_ui.c:547`) | the character stays turned to it | the character's facing is put back |
| Who may backstab (`critter.c:2287`) | any LEVEL of the Backstab skill (`0x45F9D0`) | any TRAINING in it |
| A press of a bar button (`skill_ui.c:149`) | refused for a dead or unconscious character, the player's included (`0x579FE8`) | tested only for characters other than the player's |
