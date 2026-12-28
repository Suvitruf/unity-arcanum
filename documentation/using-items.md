# Using an item

"Using" an item is one routine in Arcanum, whatever the item: a scroll, a potion, a bandage, a
lockpick, a book, a trap, a stick of dynamite. It decides by the item's data alone what happens — and
in a fixed order, so that for instance a trap is set before the item's own script is even asked.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. Item numbers are prototype ids.

## How an item comes to be used

Only an item flagged as usable (`OIF_CAN_USE_BOX`, 0x80) can be used at all. Weapons, armour, keys,
money and ammunition are not; a staff with charges is wielded and casts through the spell interface.

| The player does | The game calls | Notes |
| --- | --- | --- |
| drops the item on the inventory's **use box** | use, with **no target** — or, with Shift, on the player | an item flagged as thrown-when-used (grenades) starts a throw instead |
| **right-clicks** it in the inventory | use **on the player itself** | plain inventory only; not for an item that is worn or could be worn |
| presses its **hotkey slot** | as the use box | |
| clicks in the world while the item is **aimed** | use on that object, or that tile | see "Aiming" |

In a turn-based fight all of these work on the player's own turn only (`inven_ui.c:1660`, `:2053`).

## The order of the routine

`item_use_on_obj(user, item, target)` (`item.c:1415`, `0x462CC0`):

1. **A scroll needs wits.** A user with an Intelligence below 5 reads "The scroll requires an
   Intelligence of 5 or more to use." (`item.mes` 113). Nothing is spent.
2. **No target, and the item needs one** (`OIF_NEEDS_TARGET`, 0x100): the item is **aimed** — the
   interface waits for a click.
3. **A trap device** (a generic item with flag 0x4) is set, or laid. This comes *before* the item's
   script and *before* any action points: setting a trap costs neither.
4. **The item's own use script** runs. A script that answers "skip the default" has done everything:
   four action points, and that is all. The magic healing potions, the shovel and the vial of
   dragon's blood work this way.
5. **An item with a mana store** casts — see "Charged items". The cast takes its own action points.
6. Everything else costs **four action points**, and then, by the kind of item:

| Item | What happens |
| --- | --- |
| written (book, note, newspaper, schematic) | it is read |
| lockpick | on a door or chest: the user walks up and rolls Pick Locks — see [Locks](locks-and-keys.md); on anything else nothing, without a word |
| healing kit (flag 0x8) | the user walks up and rolls Heal — see below |
| food with no spell | "You feel no effect." (`item.mes` 201), and it is gone |
| scroll with no charge | it is gone |
| any other generic item | nothing |

Used on a **tile** (`item_use_on_loc`, `0x462FC0`) the order is the same without steps 1 and 4: no
script runs for a use on the ground.

## Aiming

`item_ui_activate` (`item_ui.c:72`, `0x571AA0`). An aimed item puts the interface into its item mode:
the left button picks the target and the right button gives up. A click on something the item does not take changes nothing: the item stays aimed (`intgame.c:3020`). The inventory closes as soon as an item is aimed, or used on its owner without aiming.

What may be clicked:

| Item | Targets |
| --- | --- |
| with a mana store | whatever its first spell may be cast at; a spell that takes only its caster is used at once, with no aiming |
| trap device | any object, or the ground |
| anything else (lockpick, bandages, plain food) | any object |

The mode does not begin without the four action points the use will cost. The cursor is the
"technological" one (interface art 620) for an item of negative complexity — lockpicks, traps, tech
potions — and the spell cursor otherwise.

On the click (`item_ui_apply`, `0x571CB0`):

- an item that **may be used from afar** is used from where the player stands — a charged one only
  within its spell's range. The lockpick and the kit then make their own walk with the skill;
- an item flagged `OIF_NO_RANGED_USE` (0x100000) — the spike trap, the bear trap, the shovel — and a
  charged item whose target is beyond its spell's reach are **carried to the target first**;
- on the ground, a trap device is carried to within a tile of the place; a charged item is used on
  the place at once.

A healing spell aimed at somebody unhurt is refused: "The target is already fully healed."
(`spell.mes` 606). The item stays aimed, so the next click can pick somebody else.

A click on a follower's portrait counts as a click on the follower, for an item as well as for a spell or a skill (`sub_54EA80`, `0x54EA80`).

## Charged items

An item with a mana store (`OBJ_F_ITEM_SPELL_MANA_STORE`) holds up to five spells. Two things can
happen on use, by how each spell is marked in the spell list (`item.c:1456`, `mt_item.c:516`):

- A first spell with **no trigger** is cast outright, with the item as its source: the 83 scrolls,
  and two drugs.
- Spells marked **`Item_Used`** go off as *friendly* casts **on what the item was used on**: all the
  technological potions and salves, and the Trap Springer.

Afterwards food and scrolls are destroyed; anything else stays. One positive charge is spent per
cast; a negative store never runs out.

So a Healing Salve (spell "Heal Light": 20 points, range 2) right-clicked heals the player; dropped on
the use box it is aimed, and heals whoever is clicked — at once within two tiles, after a walk from
further away. It is a spell: nothing is rolled.

No use of an item asks whether it is identified, and none refuses a character for its magickal or
technological aptitude — aptitude only changes what the cast does.

## Healing kits

Two items are healing kits: **Bandages** (15199, 10 uses) and the **Medical Kit** (15226, 60 uses).
A kit is the Heal skill's tool (`skill.c`, Heal case at `0x4C79DF`):

- four action points, then the walk to the patient; no animation, no sound, **no message**;
- effectiveness `5 × Heal level`, plus 10 for an Intelligence of 20, at most 95; a blinded healer
  +30 difficulty, a crippled arm +20, both +50;
- **success** heals `1…level` hit points — `level × 1.5` for the trained; a critical success, and
  every success of a Master, heals the maximum and cures one injury (blindness first, then crippled
  arms, then legs);
- a use is spent whatever the outcome; a **critical failure** spends five and hurts nobody — and an
  Expert has none;
- when the uses are gone, so is the kit.

Nothing stops a kit being used on the undead, on a machine or on a chest; the use is spent all the
same. No follower takes the player's place for it.

## Traps that are set

The **Spike Trap** (15100) and the **Bear Trap** (15120) are trap devices like dynamite, but with no
second spell: they are *set* (`trap.c:314`, `0x4BC2E0`; `:366`, `0x4BC480`). There is **no skill, no
roll, no failure and no action points** in setting a trap — the skill Disarm Traps only ever meets
the trap afterwards.

| Used on | Result |
| --- | --- |
| a door or a container with no script of its own | the device's script moves onto it: opening it springs the trap |
| any other object, a creature, the player | "You cannot trap that!" (`trap.mes` 2); the device is kept |
| the ground | a trap object ("Mechanical Trap", 26021) is made there with the device's script; nothing else is asked of the tile |
| ground that holds a trap object already | "There is already a trap there." (`trap.mes` 3); kept |

What a trap does is in its script's counters: the spike trap deals 15–25 damage; the bear trap 5–10
and casts "Snare", which holds its victim.

A trap the player sets is marked as the player's and as known. The party sees it and walks round it;
**other creatures know exactly the traps that are *not* the player's** — they avoid the map's traps
and walk straight into this one (`trap.c:209`). Damage it does counts as the player's.

## Where arcanum-ce differs from the retail game

| Where | Retail | arcanum-ce |
| --- | --- | --- |
| An item used at once from the aiming routine (`item_ui.c:104`) | goes through the item's own apply (`0x571C4C`) | calls the spell interface's apply |
| Plain food used by a creature that is not a player (`item.c:1502`) | destroyed, without the message (`0x462F00`) | not destroyed |
