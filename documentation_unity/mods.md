# Mods

The game plays your own Arcanum with the mods you choose, in the order you choose. The files of the original are never changed: a mod is a layer over them.

## For players

Open **Mods** on the title.

1. Press **Add** and choose the folder of a mod or its `.zip`. An installer (`.exe`) has to be unpacked first, for example with 7-Zip or innoextract. **Copy** puts the mod among the files of this game, so the download can be deleted. **Read there** leaves a large mod where it is.
2. The list begins with Arcanum itself. Each mod is laid over everything above it in the list, so of two mods that change the same file the lower one in the list counts. **Up** and **Down** change the order, and the page tells which files two mods share.
3. Leave the page. The game reads its files again.

| Kind | What it means |
|---|---|
| Addition | Its files lie over the game and over the mods before it |
| Whole game | It has everything a game needs, so nothing before it in the list is used |
| Module | A story of its own, played in place of that of Arcanum |

The game finds the kind out by itself. **Kind** changes it if it is wrong.

**Other stories.** Arcanum was sold with a second one, Vormantown, and fans have made more. Choose "Arcanum" at the top of the list and press **Story** to go through those you have, or add a module and it is chosen at once. A story has saves of its own, so the game you left goes on where it was when you choose Arcanum again.

Some mods the game knows: the Unofficial Arcanum Patch, its Hotfixes, Grand Fix, Arcanum Multiverse Edition and the High Resolution Patch. It says what such a mod needs, what it does not go with and whether it wants a new game. A mod with "(!)" in the list has such a trouble; the page tells which. Multiverse Edition has two languages, and **Language** changes between them.

**Letters.** A translation may be written in Cyrillic or Central European letters. The game tells them by the texts. If words look like noise, **Letters** goes through the choices: by the texts, Western European, Central European, Cyrillic, Unicode. With "Arcanum" chosen in the list it is the letters of your own game.

What a mod changes in the program of the original (`Arcanum.exe`) does not reach this game. Only its files do.

A save remembers the mods it was made with. When they differ, the page Load Game says how, and you may go on all the same. When the game does not start with your mods, a key starts it without them, and they stay out until you change the list.

## For developers

| Part | Type |
|---|---|
| The list, `Mods/mods.json` in the player's data folder | `ModLibrary`, `Mod` |
| What lies in a folder or a `.zip`, and its copying | `ModSource` |
| What a mod brings: kind, files, damaged archives | `ModContents` |
| The letters of the texts, one page for each layer | `CodePage`, `DatVirtualFileSystem.ReadText` |
| What is known of a mod beforehand | `ModCatalog`, read from `Configs/Resources/known-mods.json` |
| Mounting the mods and the original under them, the story that is played | `GameFiles`, `InstallLayers` |
| The saves of a story, `Stories/<name>/` | `SaveSystem.PathFor` |
| The page | `ModsPage`, built by `MainMenuBuilder` |

`InstallLayers.MountMod` lays a mod as an installation is laid: the folder of the module, its patches, its archive, `data/`, the archives `arcanum*.dat`. A mod may also have the inside of `data/` alone. Every layer of a mod lies over every layer of what is before it in the list.

To make the game know one more mod, add an entry to `known-mods.json`: `Files` and `Holds` recognise it, `Needs` and `Excludes` name other entries, `Variants` are folders of which one is laid over the rest.

In the Editor the `SessionState` key `Arcanum.ModsFolder` names another folder of mods for the next play session. A session that writes no saves (`Arcanum.ReadOnlySaves`) has no mods without it.
