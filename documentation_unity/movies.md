# Movies

The films of the original play from the player's own installation: the logos and the short film before the menu, the two films of a new game and of **View Intro**, and the films of the story. The rules of the original and the file format are in [Movies](../documentation/movies.md).

A key ends a film, as in the original. On a touch screen a tap does it, on a gamepad any button. A click of the mouse does nothing.

## Parts

| Class | What it does |
|---|---|
| `BinkFile` | The header, the table of frames and the packets of one frame |
| `BinkVideo` with `BinkCoefficients`, `BinkTables`, `BinkBits` | One picture after another, as brightness and colours or as RGBA |
| `BinkAudio` | The sound of one packet |
| `BinkPictures` | Decodes a few pictures ahead on a thread of its own and hands out the one that belongs to a moment |
| `BinkSound` | A sound track as a stream of samples, decoded when they are asked for |
| `MoviePlayer` | The black screen, the picture, the sound and the input. `Play(vfs, path, soundTrack, onOver)` |
| `Cutscenes` | The fades and films of the scripts, View Intro and the films at the start |

The first five are in `Arcanum.Formats.Video` and do not use Unity. The decoder was written for this project from the description of the format and the tables of the game's own library. It does not contain code of another decoder.

The sound sets the pace. `MoviePlayer` asks the audio source how far it is and takes the picture of that moment. Without sound it counts the time itself.

## In a script

The original stops the script, and with it the whole game, until the film is over. Here the script runs on in the same frame. To get the same result:

- fades and films stand in a queue and are shown one after another;
- the time of the game is held while one is ahead, and the game cannot be saved;
- a conversation, a slide show, a sound or a delayed call that the script asks for next waits for the end.

`GameEvents.World.MovieChanged` tells the sound services, which cut the music and let no other sound begin.

## At the start of the game

A built game shows the two logos and film 8 before the menu, once for each start. The editor leaves them out.

A new game shows films 1 and 7 after the character is made, in the editor as well. `Cutscenes.BeginsWithIntro` switches them off for a session.

## Trying and checking

- **View Intro** on the title screen plays films 1 and 7 again.
- The decoder was compared with ffmpeg on every installed film: all 9,035 pictures of the ten films and their sound are equal to the last bit.
- `BinkTests` checks the decoder on films of a few pixels made in the test.
- In Play Mode, start a new game, watch both films, then start another and skip them with a key.
