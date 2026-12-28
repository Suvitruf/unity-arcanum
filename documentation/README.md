# The original Arcanum — data & engine reference

Notes on how *Arcanum: Of Steamworks and Magick Obscura* stores its data and runs its systems, reconstructed by
reverse-engineering the [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce) decompilation of the retail
engine and cross-checking the shipped game files.

This is a description of **the original game** — its binary formats, the rules its engine applies, and the
quirks that bite anyone trying to read its data. It is not about any particular reimplementation. Source
references point at files/lines in `arcanum-ce` so claims can be verified.

## Contents

- **[Data formats](data-formats.md)** — the binary file formats: `.dat` archives, `.art` sprites, `.mes`
  message tables, `.pro` prototypes (and the object-field engine), `.sec`/`.mob` sectors & objects, `.dlg`
  dialog, `.scr` scripts.
- **[Art & graphics](art-and-graphics.md)** — art-id bit layouts, the 8-bit palette system, and how
  tiles / walls / roofs / facades / lighting & day-night are drawn.
- **[Dialog](dialog.md)** — how conversations are stored and gated (the IQ rule, gender variants, condition &
  effect codes, reaction).
- **[The inventory](inventory.md)** — packs of 10 × 12 and 10 × 96 cells, the insert test and its
  refusals, stacks, the test of a worn slot, the window's seven modes and what the mouse does.
- **[Barter](barter.md)** — trading with NPCs: the substitute-inventory store, the exact buy/sell price
  formulas (haggle, markup, reaction), and what merchants refuse to trade.
- **[Generated inventories and restock](generated-inventories.md)** — `rules/InvenSource.mes`, how a
  shop's stock and a chest's loot are rolled, and when a shop gets new stock.
- **[Scripting](scripting.md)** — the `.scr` script VM (conditions, actions, control flow) and the object
  heartbeat / `ai_timeevent` cadence.
- **[The game clock and timed events](game-clock.md)** — the three clocks (real, game, animation), what
  stops them, and every delayed event with its delay: AI ticks, spells, poison, healing, restock, decay.
- **[Character creation and the character sheet](character-editor.md)** — identity, pre-generated
  characters, advancement, inspection and the starting shop.
- **[Combat & characters](combat-and-characters.md)** — to-hit / damage / armour-class / resistance formulas,
  the "damage-taken" HP model, and the stat / skill / effect / level-up systems.
- **[Weight and encumbrance](weight-and-encumbrance.md)** — carry weight, the seven levels of a load,
  what each costs in speed and fatigue, and when the load is weighed again.
- **[Dead bodies and their decay](death-and-decay.md)** — the game day after which a body is taken
  away, what happens to its things, the pool of blood.
- **[Dynamite and the time bomb](laid-explosives.md)** — the explosives that are laid: which items,
  how they are used on a tile or an object, the 88-second fuse and what the blast is.
- **[Monster generators](monster-generators.md)** — the switched-off NPCs that make copies of
  themselves: their packed orders, the shared count, when they work, the shipped ones.
- **[Idle fidgets](idle-fidgets.md)** — why a standing creature stands still, the four-second timer
  that has one of them move, and the original's bug that stops it.
- **[Magick](magick.md)** — the spell system: colleges, fatigue-cost casting, and the eye-candy (visual-effect)
  data chain.
- **[The skill bar](skill-bar.md)** — the four skills the player uses by hand. Prowling: what
  concealment is, how far an NPC sees and hears and what the skill, light, cover and armour do to
  that, what ends it, the backstab. Pick Pocket: the steal window, the roll and what eases it, when a
  thief is caught. Repair: what is mended and what the item loses, why a repair never fails.
- **[Schematics and crafting](crafting.md)** — the eight disciplines and their degrees, expertise
  and what lowers it, technical manuals, the 126 schematics, the book, the combine step, a
  follower's book.
- **[The message window](message-window.md)** — the panel of the bottom bar: the fourteen kinds of
  message, which are kept and which are hints, the ten-entry history, what scripts print.
- **[Fate points](fate-points.md)** — where they come from, how a fate is armed and used up, the
  twelve fates and exactly what each forces, the window.
- **[The hotkey bar](hotkey-bar.md)** — the ten slots: what they hold and how it gets there, what a
  press does, the number on a slot, what empties one.
- **[Using an item](using-items.md)** — the one routine behind scrolls, potions, kits, lockpicks,
  books and traps: its order, aiming, charged items, healing kits, the traps that are set.
- **[Locks, keys and lockpicks](locks-and-keys.md)** — when a lock holds, who gets through, what a key
  does and does not do, picking and jamming, the hour after which a picked lock locks itself again.
- **[Rest, sleep and beds](rest-and-beds.md)** — where the party may sleep or only wait, what an hour of
  sleep heals, how a bed and an inn's payment work, sleeping NPCs.
- **[Followers](followers.md)** — companions: who may join, when they warn and leave, what they do on
  their own, orders and the follower panel, the lines they speak, each companion's limits.
- **[World, maps & quests](world-maps-quests.md)** — sector layout, map transitions (jump points & teleporters),
  the world map, and the quest/journal system.
- **[Movies](movies.md)** — which film is shown when, how the game behaves meanwhile, and the Bink format of
  the shipped files.
- **[Sound & music](sound-and-music.md)** — the data-driven audio pipeline: sound-id tables, the `sfx.c`
  selection key math, the positional model, and the music/ambience scheme language.

## Reproducing these findings

- **Engine source:** `arcanum-ce` (`src/game`, `src/tig`) is a clean, hand-named decompilation of the retail
  binary; its `// 0x…` comments are the real `Arcanum.exe` addresses.
- **Game data:** the shipped `.dat` archives (zlib-compressed with a trailing table of contents) hold the
  `.art`, `.mes`, `.dlg`, `.pro`, `.sec`/`.mob` files described here.
