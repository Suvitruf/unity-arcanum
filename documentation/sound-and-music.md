# Sound & music

Arcanum's audio is **entirely data-driven**: the engine code contains no sound filenames, only integer
sound ids and the *key math* that picks an id for a game moment. Ids resolve to WAV files through a chain
of `.mes` tables — even the list of tables is itself a `.mes` file. Three subsystems cooperate:

1. **Selection** (`sfx.c`) — an event plus world state (materials, armor, tile surface) → an integer id.
2. **Playback** (`gsound.c` + TIG `sound.c`) — id → file, with an isometric positional volume/pan model.
3. **Schemes** (`gsound.c`) — the music/ambience playlist language, per map and sector, plus combat music.

Sources: `arcanum-ce` `src/game/gsound.c`, `src/game/sfx.c`, `src/game/snd.h`, `src/game/sfx.h`;
all values below verified against the shipped data files.

## Sound tables — id → file

| Data file | Role |
|---|---|
| `sound/snd_00index.mes` | manifest naming the SFX tables to load (`gsound.c:406`) |
| `sound/snd_critter.mes`, `snd_interface.mes`, `snd_item.mes`, `snd_melee.mes`, `snd_misc.mes`, `snd_spell.mes` | id → WAV filename |
| module `sound/snd_user.mes` | module-supplied table, loaded **last** |

Lookup searches the tables **in manifest order, first hit wins** (`gsound.c:361-388`) — a module can add
new ids in `snd_user.mes` but cannot shadow a stock id. SFX are WAVs inside the `.dat` archives; music is
**loose MP3s** under `modules/Arcanum/sound/music/`, streamed rather than preloaded.

⚠ Several shipped WAVs have malformed headers — chunk sizes that are negative or run past the end of the
file. The retail sound library tolerated them; any reader must clamp chunk sizes to the remaining bytes.

## Selection key math (`sfx.c`)

The id spaces are part of the format — the engine hardcodes these same constants:

| Event | Id formula | Source |
|---|---|---|
| Footstep, plate armor | base **2900** `+ rand(0,3)` | `sfx.c:298-359` |
| Footstep, by tile surface | DIRT 2904 · SAND 2912 · SNOW 2916 · STONE 2920 · WATER 2928 · WOOD 2932, `+ rand(0,3)`; chainmail adds **+4** on wood/stone/dirt | `sfx.c:331-351` |
| Melee hit fallback | `7000 + weaponMaterial·20 + targetMaterial·3 + rand(0,1)` | `sfx.c:277` |
| Item pickup / drop | `5950 / 5960 + materialClass` (8 classes); gold uses 5958 / 5968 | `sfx.c:84-99` |
| Interface | fixed ids **3000–3028** (`SND_INTERFACE_*`) → `snd_interface.mes` | `snd.h:4-32` |

Details that bite:

- A **footstep** sounds when the frame 3 or 8 of a walk or run clip gives way to the next (`anim.c:11477-11485`): twice in a stride of ten
  frames, which is what ordinary critters have, however many tiles the stride covers. A few unique NPCs have clips of
  another length: one of 8 frames sounds once in a stride. The stealth walk is another clip and is silent, and so is every monster.
- The **tile surface** comes from the tile-name table's sound suffix (`a_name.c:467-503`), the **armor
  class** from bits 20–23 of the walker's critter art id (chain = 3, plate = 4/6).
- The melee **target material** is the victim's **worn armor's** material when it wears one, else its body
  material (`sfx.c:252-256`); a metal weapon lighter than 2000 weight units demotes from heavy to light.
- **Object-authored sounds**: every object can carry a personal sound bank base in `OBJ_F_SOUND_EFFECT`
  (common object field 33); the actual id is `base + offset`, with offsets per type (`sfx.h`): critters
  {critically-hit 0, dying 1, gruesome 2, fidget 3, attack 4, alert 5, agitated 6}, weapons {use 0, busted 1,
  destroyed 2, miss 3, hit1 4, hit2 5, crit 6, out-of-ammo 7}, portals/containers {open 0, close 1, locked 2}.
  A base of 0 means unauthored — fall back to the material math above. `OBJ_F_MATERIAL` (field 30) holds the
  material (materials.h order: Stone, Brick, Wood, Plant, Flesh, Metal, Glass, Cloth, Liquid, Paper, Gas,
  Force, Fire, Powder).

## Positional model (`gsound.c:862-945`)

- Distance is isometric screen distance with the **y delta doubled** before the Euclidean mix.
- Four positional **size classes** (SMALL / MEDIUM / LARGE / EXTRA_LARGE): scenery picks its class from
  `OSCF_SOUND_*` flags; critters and items default to LARGE (`gsound_size`).
- Per class, `sound/soundparams.mes` supplies `{min radius, max radius, max volume}` plus two global pan
  distances (`gsound.c:452-561`). Volume is **max** inside the min radius, **0** beyond the max radius,
  linear between. Stereo balance centers (64) while `|dx|` is under the min pan distance and saturates
  (0 or 127) at the max.
- `radius / 40` converts to tiles (`gsound.c:1148`); full volume is 127 (`GSOUND_VOLUME_MAX`).

## Music & ambience schemes

Two schemes are heard at a time, as a rule one with the music and one with the surroundings. A pair is named by:

- **the map**, in `mapinfo.txt` (`SoundScheme: music,ambient`, `map.c:1626`), when it opens;
- **the sector**, in its `.sec` file, when the player comes into it (`0x4F2330`). A sector with 0 and 0 changes nothing. 628 of the 2,094 shipped sectors have a pair, among them most templates of wilderness terrain;
- **a script** (action 87). Script 30286 lies on tiles at the gates and in the houses of the towns and plays the pair stored in the counters of the tile.

A scheme that is already heard goes on, and only the other one is replaced (`gsound_play_scheme`, `0x41BD50`). Songs fade in and out in 2.5 seconds.

`sound/schemeindex.mes` maps a scheme name to `#N`, the start line of up to 100 consecutive entries in
`sound/schemelist.mes` (`gsound.c:1382-1397`). Each entry is `file [options]` in a small option language:

| Option | Meaning |
|---|---|
| `/loop` | looping track (music) |
| `/vol:50` | volume percent |
| `/time:5-19` | only between those game hours, both included. A window over midnight never opens: with `/time:19-0` the engine looks for an hour that is 19 or later and 0 or earlier, so the night loops of fifteen schemes begin only at midnight, with their second entry `/time:0-5`. The pub's `/time:24-4` never opens at all |
| `/freq:30` | ambient one-shot: every 250 ms tick, play when `rand(0,999) < freq`; one at most in a scheme, the entries after it wait for the next tick (0x41BCAE) |
| `/bal:1-100` | range of the stereo balance of a one-shot, 50 = middle |
| `/scatter:N` | both at random: volume from 100−N to 100, balance N/2 to either side of the middle |
| `/anchor` | plays once when the scheme is taken up |
| `/over` | the same, and when it ends, the schemes that were heard before come back |

No shipped entry uses `/anchor` or `/over`. The scheme of the wastes names `wastland_day.wav` and `wastland_night.wav`, but the files are spelt `wasteland_…`: there the original is silent.

**Combat music** (`gsound.c:1718-1786`): entering combat saves the active schemes and starts a random
`music/combat <1..6>.mp3` stinger together with the loop `combatmusic.mp3`; leaving combat restores the schemes.

## Voices

The main characters are voiced. The recordings are MP3s inside the module's archive, one folder for each dialog script: `sound/speech/<script, 5 digits>/v<number>_<m|f>.mp3`. The number is written in the `test` field of the line (see [Dialog](dialog.md#the-voice-over-id-hides-in-the-test-field)).

| Shipped with version 1.0.7.4 | Count |
|---|---:|
| Recordings as said to a man (`_m`) | 2,513 |
| Recorded again for a woman (`_f`) | 117 |
| Narration of the slides (`sound/speech/slide/`) | 48 |
| Lines that name a recording | 2,716 in 109 dialogs |
| Lines that name a file that was never shipped | 204 |
| Recordings that no line names | 5 |

Four of the five recordings without a line belong to lines that were cut: 65 and 66 of K'an Hua (1092), 30 and 52 of Arronax (1116). The fifth, recording 1 of dialog 2701, fits Torian Kel's "That's my family's ancestral sword!", whose `test` field was left blank, so the original shows that line in silence.

- **One voice at a time.** A new recording cuts off the one before it. It has no position: a voice is equally loud wherever the speaker stands (`gsound_play_voice`, 0x41C370).
- **A woman hears the `_m` file** when there is no `_f` one, which is nearly always (`dialog_ui_speech_start`, 0x5688D0).
- **A line without a recording leaves the voice alone.** One that names a missing file silences it.
- **Choosing a reply interrupts the speaker.** The end of the conversation does not, so a parting line is heard to its end. Nor does a fight, a death or the Esc menu.
- **Companions are voiced in the field as well.** Twelve of them have their own dialog for orders, warnings, farewells and remarks in a fight, and its lines name recordings like any other.
- **Generated lines are silent:** ordinary greetings, rumors, remarks about the player's reputation and what merchants say.
- **Loading another map cuts every sound,** voices included. A slide show and a journey over the world map let everything die away in 2.5 seconds, while their own music rises as long (`gsound_stop_all`, 0x5616E4 and 0x569695). Neither brings the earlier schemes back: after a journey it is silent until the player comes to a sector or a map that names a scheme.

The Options page has separate sliders for effects, voice and music, and all three start in the middle. Effects and music are played at 80 % of what the slider says and a voice at all of it (0x41C8B0, 0x41C980, 0x41C930), so with equal sliders a voice is louder than the music of a fight or of a journey. The sounds of a scheme and the effects are not quieter than a voice: their volume is stored as 0…127 and divided by 100 when it is played (0x41C18B, 0x41BBB7, 0x41B318), so a full volume counts as 127 %.
