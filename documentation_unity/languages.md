# Languages

The game can speak another language than the player's install does. Choose it under **Options → Display → Language**; it changes with the next load. "As installed" takes the texts of the install as they are. The list has the languages whose files are in the build. The code knows Russian, but its files are not in this repository, so a build made from it offers "As installed" alone.

Until the player has chosen, the game speaks the language of the system if it has that one, and otherwise as the install does. "As installed" is a choice like any other: once it is picked, the system is not asked again.

The choice belongs to the player and not to a save (PlayerPrefs, `text.language`). Voices, pictures and films stay those of the install.

## How a text gets its language

| Piece | What it does |
|---|---|
| `CodePage` | Turns the bytes of a text into letters. The original knows no letters, only numbers of pictures in its fonts, and every translated release drew other pictures. The install and every [mod](mods.md) has a page of its own (Western, Central European, Cyrillic or Unicode), for its texts and for the fonts it brings. It is told by the texts themselves, and the page "Mods" has a button to choose it. |
| `Translation` | The words of one language from the files of the project. |
| `TextLanguage` | A line of the translation where there is one, otherwise the line of the install or of the mod. |
| `GameTexts`, `DialogLocator` | The readers of message files and dialogs. Everything the game shows goes through them. |
| `LanguageSettings` | The known languages, the player's choice, and the language of the system before there is one. A language whose `own.txt` is not in the build is neither offered nor spoken. |

A translation holds nothing but words. The conditions, targets and actions of a dialog always come from the player's install, so a translation cannot break a quest, and a correction of the game's data works in every language.

A line is replaced only while it reads in the install exactly as it did when it was translated. `originals.bytes` keeps a 16-bit sum of every original line for that, and no text. A module or a patch that brings its own text for a number therefore shows its own text, in its own language, and never a translation of something else. With an English mod such as UAP a translated game has English lines where the mod changed them. The engine's own commands among the answers (`b:`, `e:` and the like) are never replaced.

## The files

All of them are in `Assets/_Game/Languages/Resources/Languages`, the texts in UTF-8. A language has a folder named by its code.

| File | What it holds |
|---|---|
| `originals.bytes` | The sums of the original lines, one table for all languages, made from the English release 1.0.7.4. |
| `<code>/own.txt` | The texts of our own interface, which no file of the original has: `{English}{translation}`. `%1` and `%2` are the places of values. |
| `<code>/mes/<name>.txt` | A message file: `{number}{text}`. |
| `<code>/dlg/<five digits>.txt` | A dialog: `{number}{text}{text for a woman}`. The third field is what is said to a woman, or what a woman says, and empty when it is the same. |
| `<code>/letters.bytes` | The letters that the bitmap fonts of an English install lack, if the language needs any. `FontLetters` tells the format. |

In code, ask for a text of our own with `GameTexts.Own("Level %1", level)`. What is told of the known mods stands in `known-mods.json` in English and is asked for in the same way. The captions of the prefabs are translated once, when the scene loads.

## Letters

Three kinds of fonts draw the texts. Liberation Sans has Latin, Greek, Cyrillic and Hebrew letters, and the two open fonts of the messages, conversations and the logbook ([UI skins](ui-skins.md#the-originals-fonts)) have Latin, Greek and Cyrillic ones. The original's own fonts, which the player can choose for the same texts and which draw the newspaper and the notes on the map, have Western letters only. A translation can bring the missing ones in `letters.bytes`: `TigFont` adds them to the pictures of the install, and from there both ways of drawing find them. Languages with thousands of characters, such as Chinese, need more than this: a font of their own, and those places drawn in another way.

## Saves

A save keeps the names of things and people as they were shown. `CharacterSaveData.Language` says in which language that was. When the game speaks another one now, `SavedNames` gives every name that is a line of the game the same line of the new language. What the player typed stays, and so does a name that a script made up.

## Adding a language

1. Make a folder with its code and begin with `own.txt`: without that file the game does not offer the language.
2. Add the code to `LanguageSettings.Known` and the name to `LanguageSettings.Names`, unless they are there, and the language of the system it belongs to to `LanguageSettings.OfSystems`.
3. Translate the lines of the English release under their numbers. Lines may be left out: they stay as in the install. Keep the numbers and codes such as `@pcname@` in a line.
4. The orders to the followers are words that the followers must recognise. Lines 100 to 117 of `mes/broadcast` have to contain the first six lines of `mes/follower_ui`.

Texts are longer in most languages than in English. The captions of the menu get smaller when they do not fit their line.

`TranslationTests`, `FontLettersTests`, `CodePageTests` and `LanguageSettingsTests` check the rules above with texts of their own.
