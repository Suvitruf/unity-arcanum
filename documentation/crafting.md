# Schematics and crafting

A technologist makes things by *combining* two components along a schematic. There is no roll and no
cost in time: with the schematic, the two components and the expertise, the product is made. What a
character needs is knowledge — degrees in the eight technological disciplines, and schematics found
in the world.

Sources are files and lines of [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce); addresses
(`0x…`) are in the retail executable. The data counts are from the shipped game files.

## Disciplines and degrees

There are eight disciplines — Herbology, Chemistry, Electric, Explosives, Gun Smithy, Mechanical,
Smithy, Therapeutics — and in each a character holds a degree from 0 (Layman) to 7 (Doctorate)
(`tech.c`; the degree is stored in `OBJ_F_CRITTER_SPELL_TECH_IDX`, slots 17–24).

| Degree | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Name | Layman | Novice | Assistant | Associate | Technician | Engineer | Professor | Doctorate |
| Costs (character points) | — | 1 | 1 | 1 | 1 | 1 | 1 | 1 |
| Minimum Intelligence | — | 5 | 8 | 11 | 13 | 15 | 17 | 19 |
| Expertise | 0 | 10 | 20 | 35 | 50 | 65 | 80 | 100 |

- **Buying a degree** takes one character point and the next degree's minimum Intelligence, counted
  with everything that raises or lowers it. It also adds one *tech point*, which moves the
  character's aptitude towards technology.
- **Each degree teaches one schematic** — seven for each discipline, 56 in all.
- **Expertise** is what the schematic book tests. It is the figure of the degree held — but while the
  character's Intelligence is below what a degree asks, that degree does not count and the one below
  is used (`tech_degree_level_get`, `0x4B00B0`). A technologist whose Intelligence has dropped keeps
  his pages and loses the expertise to use the later ones. Effects add to the figure: a *technical
  manual* (below), the background that gives +20 in Explosives.
- A degree bought on the character sheet can be given back there, with both points, until the sheet
  is closed.

Elsewhere in the game — in combat, when an item is used or identified, in shops — a technological item
is judged by the character's *aptitude*, never by degrees.

## Technical manuals

Eight books, one for each discipline. While a character carries one, his expertise in its discipline is
higher by **his Intelligence** — a point for each. The book's script lays the bonus on when the book
enters a pack and takes it off when it leaves (scripts 30017 / 30018, effects 168–175). Any character
can carry one, a follower too, and the bonus is saved with the character.

## Schematics

`rules/schematic.mes` holds 126 records of seven lines each: the numbers of the name and the
description in `mes/schematic_text.mes`, the drawing, the first component, the second component, the
product, and how many are made.

| Records | Keys | What they are |
| --- | --- | --- |
| 56 learned | 2000 + 200 × discipline + 10 × (degree − 1) | what the degrees teach |
| 62 found | 4000 … 5440 | what papers teach |
| 8 title pages | 6000 + 10 × discipline | the page of a discipline with nothing in it |

- The item numbers in the file are *basic prototype numbers*; the prototype is the number plus 20.
- A component or product line may hold up to three alternatives. Five schematics use that: armour
  made from a jacket or a mail of any of the three sizes yields the product of the same size.
- Most schematics make one thing; 25 make more, up to five (Healing Salve × 5). A schematic that makes
  ammunition makes that many *stacks of ten* in one stack: "Charges × 5" is 50 charges.

**A found schematic** comes from a paper — 58 kinds of them, sold in shops, found in chests or given in
quests. Using the paper teaches the schematic and destroys the paper; there is no requirement of any
kind. Using a paper for a schematic already known says so and keeps the paper. The message window
shows the schematic's name over "You have learned a new schematic!", and keeps it. Only a player's
character can learn one, and nothing else in the game teaches a schematic.

Two slips in the shipped file: the found schematic "Illuminated Decoy" (5050) names the product of the
record before it and so makes a Medical Arachnid; and "Wheel Clan Spectacles" (5200) makes a thing with
no discipline, so its page sits under Herbology and asks for no expertise.

## The book

The schematic book opens with the button under the fatigue meter or with **T**
(`schematic_ui.c`). It fills the middle of the screen; the game goes on underneath, and the book
costs nothing to open, even in a fight — but not during somebody else's turn in turn-based combat, when
the interface takes no input at all.

- **Tabs** down the right edge choose the discipline; the current one stays pressed. Two buttons on the
  left switch between the schematics *learned* from degrees and those *found*; the book remembers the
  discipline and page of each view.
- **A page** shows the discipline's picture, the name, the description, the drawing, and the two
  components. A found schematic is filed under the discipline of its *product*.
- **A component slot** shows the item with a background that tells whether the crafter holds it. In
  its corner are the picture of the discipline the component belongs to and the expertise it asks for
  — a found schematic often asks for expertise in a discipline other than its page's. Without that
  expertise the item is drawn gray and tinted, with no background.
- **The lamp** by the COMBINE button says where things stand: ready, an item missing, or expertise
  missing. Expertise is tested before the items.
- Pointing at a tab describes the discipline, pointing at a component describes the item — in the
  message window.

## Combining

The book checks expertise and ingredients when it draws the page. A failed expertise check takes priority over a missing ingredient. Either refusal leaves the inventory alone. There is no random roll, experience award, time cost or action point cost.

When the player presses COMBINE on a ready page, `schematic_ui_process` (0x56E720) proceeds in this order.

1. Find both ingredients again in the crafter's inventory. If either is gone, stop before spending anything. Try alternatives in file order. For each alternative, skip worn, broken and renamed items. Prefer the first ordinary copy in inventory order to the last matching hotkey copy. Manually moving a copy to another cell puts it at the end of the list.
2. Select the corresponding product. If the first ingredient used an alternative other than the default, its index wins. Otherwise the second ingredient selects the product. All five armour recipes with alternatives use that second slot for size.
3. Remember the crafter's position and consume both components. Fuel and charges supply one unit each. An empty stack supplies nothing and remains in place. A script can veto an item's destruction without cancelling the rest of the recipe.
4. Create each product at the remembered position, then try to transfer it to the crafter. If creation fails, stop without a success message. Spent ingredients stay spent and any earlier products remain. If the transfer fails because of weight, lack of space or a pickup restriction, the product stays on the ground and the batch continues.
5. Redraw the page. A completed batch counts as a success even if every item had to stay on the ground. The success message follows any inventory warning.

## A follower's book

Five companions who are technologists — Magnus, Vollinger, Franklin Payne, Sebastian and Jayna Stiles
— will open their own book when asked in conversation (the dialog action `su`). It shows what *they*
can make: their degrees, their expertise, components from their pack, products into their pack. A
follower has no found schematics.

The script language also has an action to open the book (`SAT_START_SCHEMATIC_UI`), but it is not
connected to anything in the shipped game and no script uses it.

## Where expertise matters

For every schematic a degree teaches, the components ask for no more expertise than that degree gives.
So the expertise test only bites for found schematics, for a technologist whose Intelligence has
fallen below what his degrees ask, and for followers.
