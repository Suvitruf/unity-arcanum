# Dialog (conversations)

How *Arcanum: Of Steamworks and Magick Obscura* stores NPC conversations and decides what gets shown.
A conversation lives in a plain-text `.dlg` file as a flat list of numbered records; the engine walks
that list, deciding for each record whether it is **something the NPC says** or **an option the player can
pick**, and filtering player options by who the talking PC is (gender, intelligence) and by gated
**condition** codes. Picking an option can jump to another record and run **effect** codes that touch the
world (gold, quests, reaction, party membership, combat). Reverse-engineered from `arcanum-ce src/game/dialog.c`
and `reaction.c`, validated against the shipped `dlg/*.dlg`.

## Contents

- [Which dialog runs](#which-dialog-runs)
- [Speaking to someone](#speaking-to-someone)
- [Speech and follower orders](#speech-and-follower-orders)
- [The `.dlg` record format](#the-dlg-record-format)
- [NPC line vs player option — the IQ rule](#npc-line-vs-player-option)
- [Gender variants & gates](#gender)
- [`@name@` text codes](#name-codes)
- [Condition codes (tests)](#condition-codes)
- [Effect codes (actions)](#effect-codes)
- [Reaction](#reaction)

## Which dialog runs

A critter carries **two** dialog scripts in its script-slot field, each a `.dlg` file:

| Slot | Holds | Entered at |
|---|---|---|
| **`SAP_DIALOG`** | the **main conversation** — what you get when you talk to the NPC | line 1 |
| **`SAP_DIALOG_OVERRIDE`** | a *generated / state* dialog (`*override.dlg`): healing menus, follower join/leave prompts, combat barks, store messages | high-numbered entries (10000+) reached only by jumping in |

The main conversation is the one a normal "talk" starts — through the NPC's dialog script, which picks
the line to open it at (see [Speaking to someone](#speaking-to-someone)); most begin at **line 1**. The override
file has **no line-1 entry** — its records are high-numbered and are only reached when the engine jumps in
for a specific generated situation, so you cannot start a conversation there. (For example, Virgil's
override file contains only 10000+ entries; trying to open a conversation against it yields no greeting and
no options.)

## Speaking to someone

Out of combat mode, a click on **any living NPC** is an order to speak to it — whether or not it has a
dialog. (So is a click on a dead one that Conjure Spirit has made speak; any other corpse is looted.)

**The approach.** A player character speaks from **under five tiles** away (`ai_max_dialog_distance`),
with no regard for walls in between. Clicked from five tiles or more, it first walks right up to the
NPC. Nothing happens if the NPC is switched off, or if either of the two is turned to stone, paralysed
or stunned. Speaking costs no action points.

**What comes of it.** The NPC's dialog script (`SAP_DIALOG`) is run from its first line, and decides:

| Situation | Outcome |
|---|---|
| The script opens a conversation and ends "skip the default" | the conversation |
| The script does something else — floats a line, say — and skips the default | just that |
| The NPC has no dialog script, or its script ends "run the default" | the default, below |
| The NPC is dead and the script is not flagged *death speech*; or it has surrendered and the script is not flagged *surrender speech* | the script is not run; the default |
| The NPC is mind-controlled | script 2188 (the mind-control dialog) is run in place of its own |
| The slot names a script that does not exist | nothing at all |

**The default** is one of two things. An NPC that has surrendered to someone of the speaker's party
**runs away** from the speaker. Any other NPC says its **generic greeting**: it turns to face the
speaker (unless it is in the middle of doing something) and a line appears over its head, replacing
whatever line was there.

The line is [the generated greeting](#the-generated-greeting-sub_419260) of a conversation, used on its
own: the same order of checks, the same tables, the same one-in-five chance of a remark on a
reputation. Three things differ from a greeting inside a conversation:

- the NPC must be able to speak (see [Who can speak](#who-can-speak-ai_can_speak)) — a mute animal, a
  sleeper, an NPC busy fighting says nothing, though it may still turn its head;
- a **follower of the speaker** leaves out the remarks on the company kept, on spells and on dress, and
  goes straight to the greeting by reaction;
- the line is never voiced, and having heard it does not count as having met the NPC.

## Speech and follower orders

The game keeps eight speech bubbles. A speaker's new words replace the previous line. A conversation holds the current line until the player answers. Ordinary speech uses the Text Duration setting, initially six seconds of real time. Changing the setting also affects temporary lines already on screen.

The text buffer is 200 by 200 pixels. The speaker's position divides the view into nine regions, each with a preferred order for the eight possible placements around the speaker. The game takes the first placement that fits inside the world view and keeps that side as the speaker moves. It does not ask about the box of the replies, which lies in the same view. Player speech appears in green and ordinary NPC speech in white.

Enter opens the text editor in the lower interface. A message without an address is ordinary speech. A leading `#` addresses every direct follower within ten tiles. A name addresses the first nearby follower whose known name matches the start of the message. Matching ignores case and skips spaces before the command. The rest of the text must match a complete entry in `mes/broadcast.mes`. The corresponding row of `rules/broadcastrules.mes` selects the operation.

The portrait menu sends the follower's name and the chosen row. F1 through F6 send entries 500 through 505. The last entry lacks the group prefix, so the player says “Follow” without ordering the group to move. A sleeping or unconscious speaker's words pass through the sleep filter.

## The `.dlg` record format

A file is a stream of brace-wrapped fields in **Windows-1252**; line breaks mean nothing to the parser, and
`//` between two records starts a comment to the end of the line. A record is
seven brace-delimited fields in order (`dialog_parse_field`, `dialog.c:2737`):

```
{num}{text1}{text2}{iq}{test}{goto}{effect}
```

`//` begins a line comment (the rest of the line is skipped). Parsing is done by `dialog_parse_entry`
(`dialog.c:2641`). The meaning of three of the fields depends on whether the record is an NPC line or a
player option (see the IQ rule below):

| Field | NPC line (`iq` blank) | Player option (`iq` non-zero) |
|---|---|---|
| `num` | line number (records are sorted/searched by this) | line number |
| `text1` | speech shown to a **male** PC | the option text the player reads |
| `text2` | speech shown to a **female** PC (blank ⇒ reuse `text1`) | a **gender gate** number (blank = any) |
| `iq` | blank (⇒ 0) | min IQ (`> 0`) or max IQ (`< 0`); must not be 0 |
| `test` | (ignored on NPC lines) | condition string — all codes must pass (AND) |
| `goto` | (the "response value": often the line whose options follow) | line to jump to when the option is chosen |
| `effect` | actions run when the NPC line is reached | actions run when the option is chosen |

The `iq` field is validated at parse time: it must be **blank for an NPC line** or **non-zero for a player
option**. A literal `0` that isn't blank is rejected as an error (`dialog.c:2668`). If an NPC line's
`text1` is non-blank but its `text2` (female) variant is blank, the parser logs a "missing female response"
warning (`dialog.c:2728`) — but still accepts the record. A female PC is then shown the blank: there is
no fallback to `text1` (retail 0x416A7A; 32 shipped lines).

### The response number's sign (`goto`)

An option's `goto` field carries the conversation's exit protocol in its sign (`dialog.c sub_417590`):

| value | meaning |
|---|---|
| `> 0` | continue — jump to that NPC line |
| `0` | end the conversation, then resume the NPC's `SAP_DIALOG` **script** at `script_line + 1` (the entry after the `SAT_DIALOG` that opened the dialog) |
| `< 0` | end the conversation, then jump the script to line `−goto` |

This is how a dialog hands quest logic back to the `.scr`: talking runs the SAP_DIALOG script, the script's
`SAT_DIALOG` opens the conversation at a branch, and the chosen exit resumes the script
(`ui/dialog_ui.c dialog_ui_execute_script`, 0x568480).

### Response tokens & generated dialog

Much of what is said in a conversation is not written in the `.dlg` at all. A text that is just a
`<letter>:` **token** (optionally followed by parameters) tells the engine to produce the line — and often
a whole sub-conversation — from the **generated-dialog tables**, 32 `mes/gd_*.mes` files
(`dialog_gd_mes_file_names`, `dialog.c:239`). At most **5 options** show per node
(`DialogState.options[5]`); the cap is applied before tokens are resolved, and if nothing is left the
engine substitutes a generated goodbye (`sub_414E60`) so the player can always leave.

#### The tables

| Lines | Tables | Chosen by | Key |
|---|---|---|---|
| PC generic | `gd_pc2m`, `gd_pc2f` (`gd_dumb_pc2m/f` for a dumb PC) | the NPC's gender | random key in a range |
| PC class-specific | `gd_cls_pc2m/f` (`gd_cls_dumb_pc2m/f`) | the NPC's gender | random key in `num + 50 × NPC social class … +49` |
| NPC class-specific | `gd_cls_{m2m,m2f,f2m,f2f}` (`gd_cls_dumb_*` for a dumb NPC, no class offset) | NPC gender → PC gender | same 50-key class blocks |
| NPC race-specific | `gd_rce_*` (`gd_rce_dumb_*`, no offset) | NPC gender → PC gender | `num`, or `num + 50 × (PC race + 1)` when the races differ |
| NPC generic | `gd_npc_*` | NPC gender → PC gender | random key in a range |
| NPC story | `gd_sto_*` | NPC gender → PC gender | `NPC race + 100 × story state` |

A "dumb" speaker is one with Intelligence ≤ 4 (or an idiot background). Every NPC line can be replaced per
NPC: if the NPC has a `SAP_DIALOG_OVERRIDE` dialog, the engine first looks there for line
`num/1000 + 9999` (class), `num/1000 + 10999` (race), `start/100 + 11999` (generic) or
`story state + 10000` (story), and uses its male or female text.

#### Player option tokens (`sub_416C10`)

| Token | Shown text | What picking it does |
|---|---|---|
| `y:` `n:` `s:` `e:` `f:` `k:` `w:` | PC generic 1–99 yes, 100–199 no, 200–299 "sounds good", 400–499 goodbye, 800–899 "forget it", 1500–1599, 1800–1899 | follows the line's response number |
| `a:` | PC class-specific 1000 ("Thank you, sir.") | follows the response number |
| `b:` | PC generic 300–399 (1600–1699 to a follower) | opens barter, which ends the conversation (the response line is never shown) — see [barter.md](barter.md) |
| `c:` | PC generic `1700 + story state` | the NPC's story remark, then "thank you" |
| `d:$cost,areas` | PC generic 1300–1399 | **directions** to an area the PC does not know yet (hidden if all are known) |
| `x:$cost,areas` | PC generic 1400–1499 | **marks** an unknown area on the world map |
| `h:` | PC generic 700–799 | the **healing** menu |
| `i:` | PC class-specific 3000 (an insult) | reaction −10; above 20 the dialog carries on, otherwise the NPC's race-specific 1000 retort ends it |
| `l:` | PC generic 2300–2399 | closes the dialog and opens the world map |
| `p:` | PC generic 1900–1999 | the **newspaper** menu |
| `q:N` | — | replaced by another line: quest `N`'s dialog line for its current state (the dumb bank for INT ≤ 4, the bad-reaction bank below reaction 20) — hidden when there is none |
| `r:$cost,rumors` | PC class-specific 2000 | buys a **rumor** |
| `t:skills` | PC generic 500–599 | apprentice **training** |
| `u:N` | "[<skill> Skill]" (PC generic 900–999) | the NPC uses skill `N` on the PC — hidden when it cannot |
| `z:N` | "[<spell> Spell]" (PC generic 1000–1099) | the NPC casts spell `N` on the PC |

Parameter lists are comma-separated numbers and `a-b` ranges (`dialog_parse_params`, at most 100 values).
The single-letter tokens must be exactly two characters; `c d q r t u x z` take what follows as parameters.

#### NPC line tokens (`sub_416840`)

| Token | Meaning |
|---|---|
| `g:` | the **generated greeting** (below) — used by most shopkeepers and townsfolk |
| `i:` | the race-specific 1000 insult |
| `m:$amount,response` | the NPC asks for money outright; paying goes to `response`, declining to the line's own response |
| `r:$cost,rumors` | the NPC offers a rumor straight away |

#### The sub-conversations

Each of these is built by the engine: the NPC's reply and the player's options come from the tables.

- **Paying** (`dialog_ask_money`). The price is scaled by the NPC's reaction (the same curve barter uses; a
  price of 1 becomes 2). NPC: class-specific 1000 "It will cost you %d coins". Options: yes / no. Without
  the money the NPC says class-specific 2000 and a "[continue]" option (600–699) leads back.
- **Training** (`dialog_offer_training`). NPC class 3000, one option per offered skill plus "forget it".
  Already trained → class 4000; not skilled enough for apprentice → class 5000; otherwise 100 coins, then
  the PC becomes an apprentice and the NPC says class 6000.
- **Rumors** (`dialog_ask_money_for_rumor`). Rumors already known or already resolved are discarded and
  one of the rest is picked at random. None left → class 7000. The rumor text comes from
  `mes/game_rd_npc_{m2m,m2f,f2m,f2f}.mes`, key `social class + 20 × rumor + 1`, falling back to
  `20 × rumor + 1`.
- **Healing** (`dialog_offer_healing`). NPC class 14000. The menu depends on the NPC's White Necromancy
  level: a heal-skill option if it can use one, "[Magickal Healing]" at level 1 (Minor Healing, plus Major
  at level 3), "[Magickal Poison Healing]" at level 2 (Halt Poison), Resurrect at level 5. A spell costs
  100 coins, a skill `(training + 1) × (skill level + 2)`; a follower does it for free. Afterwards: class
  15000 "It is done."
- **Directions / mark area** (`dialog_offer_directions`). NPC generic 100–199 (500–599 for marking), up
  to four area names per page with "[continue]" for more. The answer is NPC generic
  `base + 10 × compass rotation`, where the base depends on the distance in leagues (tiles / 3168):
  directions 200 near (< 2), 300 medium (< 100), 400 far; marking 600 near, 700 otherwise (with the league
  count). Marking also reveals the area. A follower charges nothing.
- **Story** (`dialog_check_story`). The NPC's `gd_sto_*` remark for the current story state.
- **Newspapers** (`dialog_ask_about_buying_newspapers`). NPC generic 4200–4299; options to buy today's
  issue, hear its headline, or browse up to four older issues; a paper costs 2 coins (up to 4 from an NPC
  who dislikes the PC). The issues come from the newspaper queue —
  see [world-maps-quests.md](world-maps-quests.md#newspapers).

#### The generated greeting (`sub_419260`)

`g:` checks the situation in a fixed order and stops at the first that applies: the NPC is dead (generic
1500–1599), has surrendered (generic 3000–3099), the PC has a summoned creature in tow (class 18000), is
invisible (22000), has an elemental body (19000), is polymorphed (20000), is shrunk (race 6000), is in
underwear (class 16000) or barbarian armour (17000). The first four of the spell/associate cases also
**end the conversation** unless the NPC is a wizard. Otherwise comes the ordinary greeting: one time in
five the NPC may bring up one of the PC's reputations (below), else a line chosen by reaction and by
whether the two have met —

| Reaction | First meeting | Met before |
|---|---|---|
| love (> 100) | class 8000 | class 11000 |
| amiable / courteous (61–100) | class 9000 | class 12000 |
| neutral (41–60) | class 10000 | class 13000 |
| suspicious / dislike (1–40) | race 2000 | race 4000 |
| hatred (≤ 0) | race 3000 | race 5000 |

The author can steer each check with parameters, `g:<check> <line>, …`: a line number jumps to that line
instead, `0` skips the check, and `fl <line>` says that line and ends the dialog. Checks are numbered 0
dead, 1 associates, 2 invisible, 3 elemental body, 4 polymorphed, 6 shrunk, 7 underwear, 8 barbarian, 9
the ordinary greeting.

**The reputation remark** (`reputation_pick`, `reputation_copy_greeting`). A reputation qualifies when one
of its reaction effects applies to this NPC (its origin and faction filters match) *and* agrees with the
NPC's mood: a negative effect while the NPC is suspicious or worse (reaction ≤ 40), a positive one while it
is courteous or better (> 60). A neutral NPC never makes the remark. One qualifying reputation is picked at
random and its line read from `mes/game_rp_npc_<npc gender>2<pc gender>.mes`, keyed by the reputation
number (1000–1069). More than half of the shipped entries are empty — then the ordinary greeting follows
after all. The line is used verbatim: no name codes, no voice-over, and the NPC's override dialog is not
consulted.

Before every exchange the engine also checks that the NPC has not turned hostile; if it has, it says the
race-specific 1000 line and the conversation is over.

### The voice-over id hides in the `test` field

The leading integer of an NPC line's `test` field is NOT a condition. It is the number of the recording, packed with the script number into a voice id (`sub_4189C0`) that resolves to `sound/speech/<script#>/v<number>_<m|f>.mp3` (falling back `_f` → `_m`). Condition parsing skips leading non-letters, so the number is inert for gating. A line whose field is blank has no recording.

What is heard and when is described in [Sound & music](sound-and-music.md#voices).

## NPC line vs player option

**The role of a record is decided purely by `iq`** (`dialog.c:1343`, `2696`):

- `iq == 0` (blank) ⇒ the record is **a line the NPC speaks**.
- `iq != 0` ⇒ the record is **a player option**.

When the conversation is sitting on an NPC line numbered *N*, the player options offered are the
**consecutive higher-numbered records following *N***, stopping at the next NPC line (the option scan in
`dialog.c:1341` returns as soon as it hits an entry with `iq == 0`). At most five options are collected per
turn. If, after filtering, no option survives, the engine substitutes a generic "goodbye/leave" option.

## Gender

There are two distinct uses of gender, both keyed on the **player character's** gender (the NPC is
addressing *you* — "sir" / "madam"), never on the NPC's:

- **NPC speech variant.** When an NPC line is shown, a non-male PC gets `text2` (the female variant) and a
  male PC gets `text1`; a blank `text2` is shown as it is — empty (`dialog.c:2332`, retail 0x416A7A).
- **Option gender gate.** On a player option, `text2` is **not** text — it holds a number that gates the
  option by PC gender (`dialog.c:1347`). The value is parsed at load time: blank ⇒ `-1` meaning "any
  gender"; otherwise it is matched against the PC's raw `STAT_GENDER` — **`GENDER_FEMALE = 0`,
  `GENDER_MALE = 1`** (stat.h:42), so `{0}` marks a female-only option and `{1}` a male-only one (check any
  "…buying a lady a drink?" option in the shipped data: it carries `{0}`). An option whose gate doesn't
  match is filtered out. Because `text2` on an option is a gate, it is never displayed.

## Name codes

An NPC's override line is copied literally, even if it is blank. Shared bark tables substitute the listener for `@pcname@` and the speaker for `@npcname@`.

Speech and option text may contain inline substitution codes delimited by `@` (`dialog.c:2362`):

| Code | Expands to |
|---|---|
| `@pcname@` | the player character's name |
| `@npcname@` | the speaking NPC's own name, known or not to the PC (retail examines the NPC as itself, 0x416B9F) |

Substitution scans for paired `@…@` markers and replaces recognised codes; an unrecognised code between two
`@` is effectively dropped (only `pcname`/`npcname` are handled). A stray unmatched `@` crashes the
original (it writes through a null pointer, retail 0x416B54) — one shipped line has one
(`01957game_of_witt` 525, an e-mail address).

## Condition codes

A player option's `test` field is a list of **2-character codes**, each followed by one or two integer
arguments. **Every** listed condition must pass for the option to be shown (logical AND). Evaluated by
`sub_4150D0` (`dialog.c:1361`); an unknown code causes the option to fail (be hidden). Codes are compared
without regard to case — the shipped files write many in capitals (`QU1125 2`, `Ch 15`).

**Sign convention for comparative codes:** a **positive** argument means "actual value **≥** arg"; a
**negative** argument means "actual value **≤** |arg|". So `ch4` requires Charisma ≥ 4, while `ch-4`
requires Charisma ≤ 4. Codes that aren't comparative (flags, quests, items, race, "in area") use the
argument's sign differently, noted below.

| Code | Tests | Sign / argument behaviour |
|---|---|---|
| `ps` | Persuasion skill level (0–20) | comparative |
| `ch` | Charisma | comparative |
| `pe` | Perception | comparative |
| `al` | Alignment (good ↔ evil axis) | comparative |
| `ma` | Magick aptitude | comparative |
| `ta` | Tech aptitude (negated magick aptitude) | comparative |
| `gv` | Global variable == value | `gv<idx> <value>` equality |
| `gf` | Global flag == value | equality |
| `qu` | Quest state == value | equality |
| `re` | **Reaction** toward this PC | comparative |
| `$$` | Gold (PC + followers) | comparative |
| `in` | Item in inventory | `+`: the PC or a direct follower has it; `-`: the NPC, or the store it sells from, has it |
| `ha` | Haggle skill level (0–20) | comparative |
| `lf` | Local flag (dialog slot) == value | equality |
| `lc` | Local counter (dialog slot) == value | equality |
| `tr` | Skill training level | comparative |
| `sk` | Skill level | comparative |
| `ru` | Rumor known | `+`: known; `-`: not known |
| `rq` | Rumor quest-state | `+`: set; `-`: not set |
| `fo` | Following — is the PC this NPC's leader | `1` = it is, `0` = it is not (any other value passes) |
| `le` | PC level | comparative |
| `qb` | Quest state ≤ value ("quest below/at") | `≤` |
| `me` | Met this PC before — true once a conversation has ended, or the NPC's reaction to the PC was changed outside one | `0` = not met, `1` = met |
| `ni` | **Not** in inventory | inverse of `in` |
| `qa` | Quest state ≥ value ("quest at/above") | `≥` |
| `ra` | PC race | `+N` = race is N; `-N` = race is not N |
| `pa` | A specific party member present (by name) | `+` present, `-` absent |
| `ss` | Story state | comparative |
| `wa` | NPC "wait here" flag | `0` / `1` |
| `wt` | NPC "jilted" flag | `0` / `1` |
| `pv` | PC variable == value | equality |
| `pf` | PC flag == value | equality |
| `na` | Alignment, opposite axis to `al` | comparative |
| `ar` | Area known to the PC | `+N` known, `-N` not known |
| `rp` | Reputation held | `+N` has it, `-N` does not |
| `ia` | PC currently in area | `+N` is in area N, `-N` is not |
| `sc` | Spell-college level | second argument `> 0`: at least that level; `<= 0`: at most its negation — `sc N 0` means "no spell of the college" |

## Effect codes

A player option's `effect` field (and an NPC line's `effect`) is a list of **2-character action codes**,
each with arguments, run in order when the option is chosen / the line is reached. Evaluated by
`sub_415BA0` (`dialog.c:1862`); an unknown code stops processing the rest of the string.

Three codes — `$$`, `re`, `al` — read a leading **operator** before their value to choose how to apply it
(`dialog.c:1942`, `1988`):

| Operator | Meaning |
|---|---|
| `+` / `-` | adjust by the (signed) amount |
| `>` | clamp **up** to the value (set only if currently lower) |
| `<` | clamp **down** to the value (set only if currently higher) |
| *(none)* | set exactly to the value |

| Code | Action |
|---|---|
| `$$` | Give / take gold (operator modes above; takes from PC then followers) |
| `re` | Adjust **reaction** toward the PC (operator modes above) |
| `qu` | Set a quest's state |
| `fl` | "Final line": that line becomes the NPC's last word (its own effects run); it is floated over the NPC and the conversation ends at once, with no reply to pick and no script resumed |
| `co` | Start **combat** — NPC attacks the PC (applied after the whole effect string) |
| `gv` / `gf` | Set global variable / global flag |
| `mm` | Mark an area as known on the map |
| `al` | Set / adjust **alignment** (operator modes above) |
| `in` | Transfer an item found by name: `+` from the PC (or a direct follower) to the NPC, `-` from the NPC (or its store) to the PC. If the receiver cannot hold it, it is dropped at the PC's feet — or, given to an NPC that no PC leads, destroyed |
| `lf` / `lc` | Set local flag / local counter (dialog slot) |
| `tr` | Set a skill's training level |
| `ru` | Mark a rumor as known to the PC |
| `rq` | Set a rumor quest-state |
| `jo` | `jo <force> <line>` — joins after admission and continues at `<line>`, or shows a refusal |
| `wa` | Tell the NPC to wait here |
| `lv` | NPC **leaves** the party (disband) |
| `ss` | Set the global **story state** |
| `sc` / `so` | Party formation: stay close / spread out |
| `uw` | `uw <force> <line>` — rejoins a waiting follower after admission and continues at `<line>`, or shows a refusal |
| `pv` / `pf` | Set PC variable / PC flag |
| `xp` | Award quest XP (looked up by quest id) |
| `nk` | **Kill** the NPC |
| `rp` | Add / remove a reputation (`+N` add, `-N` remove) |
| `np` | Enqueue a newspaper article |
| `ce` / `su` / `ii` / `ri` | End the conversation and open a screen: the NPC's character sheet, the schematics list, NPC identify, NPC repair — see [Service screens](#service-screens-ce-ii-ri) |
| `fp` | Grant the PC a fate point |
| `or` | Set the NPC's origin / faction |
| `et` | Train a skill to **Expert** (gated by current level / training) |

Join and unwait first call the NPC's follow-admission check. The force operand skips only its
capacity gate; reaction, alignment and level checks still apply unless an earlier native bypass
accepts the follower. Mind-control ownership and master Persuasion bypass checks first; competing
leader charisma is checked before the existing forced-follower flag bypasses the ordinary rules.
Reaction, alignment gaps and level tolerances come from the NPC's AI parameters. Accepted forced
requests then use forced follow. Success redirects to the effect's continuation line.

A refusal generates one of seven NPC reply families: too good (1600–1699), too bad (1700–1799),
dislike (1800–1899), another group (2600–2699), full follower capacity (2700–2799), not allowed
(2800–2899), or leader level too low (2900–2999). The generated PC acknowledgement (600–699) retains
the originally selected response's target, not the success continuation (`dialog_copy_npc_wont_follow_msg`,
`dialog.c:751`; `ai_check_follow`, `ai.c`).

**Author typos in the shipped data.** Five codes appear in the retail `.dlg` files that do **not
exist** in the engine's tables, so they hit the unknown-code paths above: the *tests* `mm`, `st` and
`be` (`01823citizen.dlg` 635–638, `01066thorvalddialogue.dlg` 676–677, `01076myrthdialogue.dlg` 270 —
those options can never appear in retail) and the *effects* `ma` / `ta` (`01511trainer.dlg` 151–160,
a debug dialog trying to "set aptitude" — the effect string just stops there). `ma`/`ta` are real
**test** codes (aptitude comparisons) but were never effect codes, and `mm` is a real **effect**
("mark map") but never a test — the writers mixed the two tables up. A faithful reimplementation must
reproduce the unknown-code behaviour rather than invent semantics for these.

### Party gold (`$$`)

The `$$` **test** counts the gold of the PC *and of their direct followers* (`sub_4150D0`, retail
0x415335). A positive operand means "at least N"; a negative one "at most N". The `$$` **effect** with a
positive operand creates gold on the PC; with a negative one the party pays the NPC — the PC first, then
the followers in order (`sub_415BA0`, retail 0x415CC6).

Two caveats. The engine-generated price prompts ("it will cost you N coins" for training, healing,
rumors, newspapers…) look only at the PC's own purse — a PC whose money sits on a follower passes a
scripted `$$` test but cannot pay a generated price. And retail's `$$ -N` loop asks each payer for the
*whole* remaining amount through an all-or-nothing transfer while subtracting what the payer *holds*, so
a payer with less than the remainder pays nothing (PC 30 + follower 100, price 50: the NPC receives 20).

### Service screens (`ce`, `ii`, `ri`)

Three effects end the conversation and open a screen (`dialog_ui_process_option`). The option's other
effects still run, but its response number is not followed, and closing the screen returns to the game,
not to the dialog. The engine prepares the NPC's "as you wish" line (generic 2100–2199) for them and
never shows it.

| Effect | Screen | Rules |
|---|---|---|
| `ce` | The NPC's character sheet, read-only (`CHAREDIT_MODE_PASSIVE`): no stat, skill, spell or tech buttons. A follower's sheet has previous / next buttons to cycle through the party. | — |
| `ii` | The inventory in **NPC identify** mode | A flat **100 coins** per item, whatever the reaction or haggle skill; the NPC needs no spell or skill. Only items that have a magick/tech complexity and are not yet identified qualify. |
| `ri` | The inventory in **NPC repair** mode | Price = `damage × (sell price / 2) / max hit points`, at least 2 coins, where *sell price* is what the NPC would pay for the item in its current state. A broken item counts as fully damaged and only a **Master** of Repair takes it. |

Both inventory modes use the plain inventory layout — paperdoll and backpack; the NPC's goods are not
shown — with dragging and item use switched off. Hovering an item makes the NPC answer in the message box
(rect 180, 29, 155 × 65) with a generated line: 5700–5799 already identified, 5800–5899 the identify price,
5900–5999 won't repair a broken item, 6000–6099 not damaged, 6100–6199 the repair price. A click on the
item buys the service; worn items count too.

A repair is a *forced* use of the NPC's Repair skill: it always works, but mends only
`effectiveness × max hit points / 100` (at least 1), so a poor repairer needs several paid clicks, and it
permanently lowers the item's maximum hit points by 10 % (untrained), 5 % (apprentice) or 1 % (expert) —
nothing for a Master, except 5 % for bringing a broken item back.

Retail has two bugs here: the last quoted price survives when the cursor slides onto an item the NPC
will not work on (a click then pays for nothing), and the NPC's "not enough money" reply is cleared
before it is drawn.

### Who can speak (`ai_can_speak`)

A conversation opens only if the NPC can speak, and the engine re-checks before every reply the player
picks (`sub_413130`). An NPC cannot speak when it is switched off, mute, paralyzed, stunned, asleep,
unconscious, turned to stone, a raised corpse (Create Undead), fighting or fleeing — or dead, unless it
was the target of Conjure Spirit. The refusal is always silent: no caller distinguishes the reasons.

An NPC in the middle of something does not speak either. The check stops whatever the NPC is doing that has a priority below 3 (`sub_424070`, `0x424070`): a walk, a turn, a fidget. A blow, a wince, a spell, a fall, getting up or treating somebody has priority 3 or more, is not stopped and makes the check fail. As it is made again before every reply, a reply picked while a healer still treats the character ends the conversation.

## Reaction

**Reaction** is a disposition number an NPC holds toward a particular PC — 50 is neutral — and it gates
which option variants appear. It has **no bounds**: nothing in the engine clamps what the adjustments add
up to (`reaction_adj`, `reaction.c:237`; `sub_4C1490`, `:535`), so it can sink below 0 and climb over
100, which is the "love" band below. It is computed by `reaction_get` (`reaction.c:193` → `sub_4C0D00`): the NPC's **base**
disposition plus remembered per-PC adjustments and a few modifiers. Important defaults and clamps
(`reaction.c:215`):

- If the target isn't actually a PC, reaction returns **50**.
- If the speaker isn't actually an NPC, reaction returns **50**.
- If the PC is on the NPC's "shit list", reaction is **0** (hatred), regardless of base.
- The NPC's base disposition comes from its reaction-base object field; the engine treats a missing/neutral
  base as **50 = neutral**.

The base maps to named bands via `reaction_translate` (`reaction.c:318`):

| Reaction value | Band |
|---|---|
| ≤ 0 | Hatred |
| 1–20 | Dislike |
| 21–40 | Suspicious |
| 41–60 | Neutral |
| 61–80 | Courteous |
| 81–100 | Amiable |
| > 100 | Love |

**How it gates dialog.** Options carry reaction conditions via the `re` test code (comparative sign rule):
`re62` shows the option only when reaction ≥ 62; `re-61` only when reaction ≤ 61. A greeting commonly lists
two near-mirror options — one gated `re62`, one gated `re-61` — so the NPC presents a friendlier or curter
set of choices depending on disposition; with a real reaction value only one of the pair passes. The `re`
**effect** code (with `+`/`-`/`>`/`<` operators) is how a conversation nudges that disposition.
