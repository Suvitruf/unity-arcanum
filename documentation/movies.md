# Movies

The films of the original are Bink files (`.bik`, signature `BIKi`), played by RAD's `binkw32.dll`. Eight belong to the module and lie loose in `modules/Arcanum/movies/`; two logos are in `arcanum3.dat`. They have stereo sound at 44.1 kHz and run at 15 frames a second, only the first logo at 27.8.

## Which film is shown when

`movies/movies.mes` gives a number to each file. Number 0 means "no film" to a script.

| Number | File | Size | Length | Shown |
|---|---|---|---|---|
| 1 | `00069.bik` | 720×346 | 1:37 | at the start of a new game and by View Intro in the menu, first: the attack on the IFS Zephyr |
| 7 | `01138.bik` | 720×346 | 1:31 | the same, second: the dying passenger and the ring |
| 8 | `50000.bik` | 800×600 | 0:11 | at the start of the game, before the menu |
| 4 | `02112.bik` | 800×400 | 2:20 | by scripts 1109 and 1093: Nasrudin and K'an Hua tell of the past. The film has a sound track for each of them |
| 2 | `51169.bik` | 800×400 | 0:20 | by scripts 1105, 2863 and 3061: the death of the last enemy. The comment in `movies.mes` says Arronax, the scripts show it for Kerghan |
| 3 | `91568.bik` | 800×400 | 0:24 | by scripts 1105 and 2862: his death by the Vendigroth device |
| 5 | `G0021.bik` | 800×400 | 0:28 | by scripts 2862, 2863 and 3061, right after 2 or 3: a gate opens |
| 6 | `A0021.bik` | 800×400 | 2:42 | by script 1105: Kerghan tells his story, and the conversation goes on |

The logos are `movies/SierraLogo.bik` (7 s) and `movies/TroikaLogo.bik` (15 s), both 800×400. They have no number and are shown while the game starts.

A script shows a film with one of two actions.

| Action | Order |
|---|---|
| `SAT_FADE` | the screen goes black, the clock moves on, the film, the picture comes back (at once or after so many seconds of the game) |
| `SAT_FADE_AND_TELEPORT` | the screen goes black, the sound, the film, the clock moves on, the move to the other place, the picture comes back |

`SAT_FADE` has an operand for a sound. With a film it is the number of the film's sound track instead: script 1093 asks for film 4 with sound 1, which is K'an Hua's voice.

## How a film is shown

- The film stands at its own size in the middle of a black screen of 800×600.
- The game stands still, and the script goes on after the film. That is how a conversation can follow it.
- The music and the surroundings are cut before the film and begin again after it. No other sound can begin meanwhile. The music of a fight, an effect or a voice that is heard already goes on.
- The film has its own volume. The settings for effects, voice and music do not change it.
- Pressing a key ends the film. The mouse does not.

## The file

All numbers are little-endian.

| Offset | Size | What |
|---|---|---|
| 0 | 4 | `BIKi` |
| 4 | 4 | size of the file less 8 |
| 8 | 4 | number of frames |
| 12 | 4 | size of the largest frame |
| 16 | 4 | number of frames again |
| 20, 24 | 4 + 4 | width, height |
| 28, 32 | 4 + 4 | frame rate as a fraction |
| 36 | 4 | flags: bit 20 transparency, bit 17 no colours (neither is used) |
| 40 | 4 | number of sound tracks |

Then come, for all tracks in turn: a 32-bit buffer size each; the sample rate and the flags each (16 + 16 bits; 0x2000 stereo, 0x1000 the cosine variant); the track number each (32 bits). The table of frames follows, one 32-bit offset for each and one for the end. Bit 0 of an offset marks a key frame and does not belong to the offset.

A frame holds the sound of every track, a 32-bit length and the data, and then the picture.

### The picture

The picture is brightness and two colour planes of half the width and height, in the range of television (16 is black, 235 is white, ITU-R BT.601). The bits of a byte are read from the lowest. The first 32 bits are skipped, then the planes follow in the order brightness, second colour, first colour. Each ends at a multiple of 32 bits.

A plane is coded in blocks of 8×8 pixels, row by row. What the blocks need lies in nine streams: the kinds of the blocks, the kinds inside doubled blocks, colours, masks, moves across, moves down, constant parts for the two kinds of transformed blocks, and lengths of runs. A stream that is used up is filled again at the start of a row of blocks. The values are coded with one of sixteen fixed code trees, whose leaves are given their values at the start of the plane.

| Kind | Block |
|---|---|
| 0 | as in the frame before |
| 1 | 16×16 pixels: a block of one of the kinds 3, 5, 6, 8 and 9 with every pixel doubled |
| 2 | copied from another place of the frame before |
| 3 | runs of one colour or of single pixels along one of sixteen paths |
| 4 | moved, with corrections for single pixels |
| 5 | a cosine transform |
| 6 | one colour |
| 7 | moved, with a cosine transform added |
| 8 | two colours and a mask |
| 9 | 64 colours |

The coefficients of the transform are sent from the highest bit down, with a list of groups that still have only zeros. They are multiplied by one of sixteen tables for each of the kinds 5 and 7. The weights in these tables are 16ths, stretched by the scale of the transform. The transform itself has to be computed with the same integers as in the library, for every frame builds on the one before.

### The sound

The sound of the shipped films is a real Fourier transform. A block holds 4096 values for stereo at 44.1 kHz. The two channels are treated as one of twice the rate, sample by sample in turn. The first two values are floating-point numbers of 29 bits. The others are whole numbers in groups of eight with a common width, multiplied by a step for each of the 25 critical bands of hearing. The last sixteenth of a block runs into the first sixteenth of the next.

## See also

- [Sound and music](sound-and-music.md) for the schemes that a film interrupts
- [Scripting](scripting.md) for the actions
