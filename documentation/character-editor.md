# Character creation and the character sheet

A custom character passes through three screens before the adventure starts. The first
collects identity, the second spends character points, and the third opens a shop.
The second screen is also the character sheet used throughout the game. A pre-generated
character takes a shorter route from the preview directly into the adventure.

## Choosing an identity

The custom page and the pre-generated preview share the drawing routine for the portrait,
race, gender, background and initial stats. The custom page adds a name field and selectors.
Its Next button rejects a missing name and the exact localized name prompt. It uses
`mes/mainmenu.mes` entries 500 and 506 for the prompt and refusal.

The standard character starts with eight base attributes of 8, five character points
and background 0, *No significant background*. Race, gender and background can change
the effective numbers. The female effect in `rules/effect.mes` entry 330 exchanges
one point of Strength for one point of Constitution.

| Character | Available races |
|---|---|
| Male | Human, Dwarf, Elf, Half-Elf, Gnome, Halfling, Half-Orc, Half-Ogre |
| Female | Human, Elf, Half-Elf, Half-Orc |

When race or gender changes, the game clears the background and seeks a compatible
portrait. The first three characters of a portrait filename identify its race and gender.
`HUF` means a female human and `HGM` a male half-ogre. `ANY` works for everyone.
The game checks stock portraits in `portrait/gameport.mes` and can also read user
portraits from `portrait/userport.mes`. The creation page draws a 128 × 128 portrait.

Each background occupies five fields at offsets 0 through 4 from ten times the background
number in `rules/backgrnd.mes`. These specify a description, an effect, eligibility,
starting money and a list of starting item numbers. The description in `mes/gameback.mes`
holds the name on the first line and the biography below it. An empty eligibility field,
`ANY` or the matching three-letter code admits a custom character. The shipped
79 blocks include 12 biographies reserved for pre-generated characters.

## Selecting a pre-generated hero

The first choice is basic prototype 16067. The presence of 16075 and its current
art extends the list from eight entries to twelve. The PC file supplies the name,
portrait, background and advancement scheme. In the English release the first
entry is Merwin Tumblebrook, with portrait 1017, background 39 and scheme 76.

Acceptance initializes level one and spends points through that scheme. The game
generates the starting pack from the inventory source, clears the source and equips
the best items. `mes/mainmenu.mes` entries starting at 551 identify the story flags.
Only the chosen entry has its flag set.

## Spending points

The character sheet opens on Skills. The other pages cover technological disciplines,
spell colleges and automatic advancement. The caller determines what the player can edit
and how far a minus button can undo a purchase.

| Opening the sheet | What the game remembers |
|---|---|
| First visit during creation | Records the starting investments and clears damage to health and fatigue on entry and exit. |
| Back from the shop | Keeps the original investments so choices made before shopping can still be revised. |
| During play | Records a new set of opening values. After closing and reopening, earlier spending is accepted. |
| Inspecting a character | Allows browsing. With several followers of the player, arrows can switch between their sheets. |

Raising an attribute normally costs one point. Health and fatigue each have their own
investment. One point adds four to the corresponding maximum before effects. Refunding
an attribute can fail if it would invalidate a skill, spell or technological degree.
The game checks the effective attribute after the proposed reduction.

A skill has separate paid points, effective level and training. Its bar shows the
effective level out of 20. A single purchased point usually adds four levels, subject
to modifiers and the governing stat. The spell and technology pages offer sequential
purchases. The technology page shows the product of each degree and the two components
used to build it. Selecting an automatic advancement scheme records the choice for
later level-ups. Scheme 0 turns automatic spending off.

## Teaching followers

An Educator can teach direct followers up to one training tier below the player's
own. An Expert can teach Apprentice. A Master can also teach Expert. Each step
requires the usual effective skill level, including any active modifiers.

The game checks all twelve basic and four technical skills after the player trains
successfully and after it updates follower levels. A follower who falls short can
qualify on a later check. Existing higher training stays in place.

## Shopping and starting play

The player can proceed with unspent points. On entering the shop, the game rebuilds
the custom character's inventory. The default background supplies 400 coins. Other
backgrounds can specify equipment or repeated item numbers. The game identifies those
items, provides clothing when needed, and supplies crude lockpicks or bandages for
points invested in Pick Locks or Heal respectively.

This explains why going back to change skills also changes the next shopping visit.
The character keeps the opportunity to revise point purchases, while the pack is
generated anew. The shop uses the usual [barter](barter.md) window and
[stock generation](generated-inventories.md). On departure the game chooses equipment
for empty weapon and armor slots.

Pre-generated characters use their own prototypes. The chosen character sets a
corresponding story flag, receives the prototype's inventory and equips the best items
before entering play. The game can offer eight or twelve choices depending on the
available assets.

## Source references

- `ui/mainmenu_ui.c` 3649–4486 and 6034–6056 cover identity, the pre-generated
  characters, navigation and the shop. The common exit starts at `0x5412D0`.
- `ui/charedit_ui.c` 894–1224, 1400–1500 and 2818–2887 cover the four sheet modes,
  attribute changes and scheme selection. The return visit skips the snapshot at
  `0x559E2D`.
- `game/background.c` 275–382 and 497–525, `game/item.c` 207–316 and
  `game/player.c` 290–292 cover eligibility and starting items. See
  [Combat and characters](combat-and-characters.md) for stat and pool calculations.
