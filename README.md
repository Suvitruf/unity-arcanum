# Arcanum — Unity Reimplementation

A fan-made reimplementation of the engine behind **Arcanum: Of Steamworks and Magick Obscura** (Troika Games,
2001), built from scratch in **Unity 6** (C#, URP/2D).

The engine reads maps, sprites, dialog, scripts and sound from your installation of Arcanum. You need a copy of the game from [Steam](https://store.steampowered.com/app/500810/Arcanum_Of_Steamworks_and_Magick_Obscura/) or [GOG](https://www.gog.com/en/game/arcanum_of_steamworks_and_magick_obscura). Game data is not included.

**Work in progress.** You can create a character, explore, recruit companions and save a game. Campaign paths and script interactions still need testing. Keep separate manual saves when comparing versions.

## Run in the Unity Editor

1. Open the repository root with **Unity 6000.3.15f1**. Let Unity resolve the packages and finish importing.
2. Open [DataBoot.unity](Assets/_Game/Scenes/DataBoot.unity) and press **Play**.
3. When prompted, enter your install directory and choose **Apply folder**. The loader looks for `arcanum1.dat`, `arcanum2.dat` and `modules/Arcanum.dat`. Keep `arcanum3.dat` and `arcanum4.dat` available when present.
4. Choose **Single Player** on the title screen. For an existing character, use Load Game or Last Save. [Unity saves](documentation_unity/saves.md) have their own format.

For a player build, open **File → Build Profiles** and keep `DataBoot` first and `ArcanumSector` second. Install the build support module for your target in Unity Hub. The player reads the same external game data. For Android, see the [device setup guide](documentation_unity/android.md).

## Testing

Choose **Window → General → Test Runner → EditMode → Run All**. The EditMode suite uses generated test data and temporary profiles. No game installation is required to run it. The [gallery scenes](documentation_unity/test-scenes.md) let you inspect art, dialog, terrain and spell effects with installed game data.

Keep archives, local configuration edits and player saves out of commits. The project also searches an ignored `GameData/` folder next to `Assets/` when **Search Common Locations** is enabled.

---

## 😺 Fan project

![Lighting](https://cdn.arcanum.aapanasik.com/github/point-light.gif)

- This is an **unofficial, non-commercial fan project**, made out of love for the original game.
- It is **not affiliated with, endorsed by, or associated with** Troika Games, Activision, Microsoft, or any current
  rights holder of the *Arcanum* intellectual property. All trademarks and copyrights belong to their
  respective owners.
- **No original game assets are included** in this repository — no art, audio, text, maps, or data from
  *Arcanum*. The project only contains C# source code and Unity assets. To run it you must **own a legitimate copy** of
  *Arcanum* (e.g. from GOG or Steam); the engine loads the data from your own installation.
- If you are a rights holder and have any concerns, please get in touch and they will be addressed promptly. I've tried to reach Activision and Microsoft several times, was ignored.

---

## Systems and guides

| Area | Implementation guides |
|---|---|
| World | [Terrain and streaming](documentation_unity/terrain-rendering.md), [light and shadows](documentation_unity/lighting.md), [roofs and near walls](documentation_unity/roofs-and-walls.md), [town maps and travel](documentation_unity/world-travel.md), [clocks and events](documentation_unity/timed-systems.md) |
| Characters | [Creation and advancement](documentation_unity/character-editor.md), [skills](documentation_unity/skill-bar.md), [companions](documentation_unity/followers.md) |
| Encounters | [Combat and AI](documentation_unity/combat.md), [magic](documentation_unity/magick-spells.md), [fate points](documentation_unity/fate-points.md) |
| Conversations | [Scripts and dialog](documentation_unity/scripting.md), [quests and journal](documentation_unity/quests.md) |
| Items | [Inventory](documentation_unity/inventory.md), [barter](documentation_unity/barter.md), [crafting](documentation_unity/crafting-and-messages.md), [locks](documentation_unity/locks.md) |
| Interface | [Controls](documentation_unity/controls.md), [windows and skins](documentation_unity/ui-skins.md), [films](documentation_unity/movies.md), [mods](documentation_unity/mods.md), [languages](documentation_unity/languages.md), [gameplay options](documentation_unity/gameplay-options.md) |

Use the [original engine reference](documentation/README.md) to look up game rules and file formats. The [Unity guide](documentation_unity/README.md) maps those systems to assemblies, scenes and tests.

---

## 🎯 Goals

- The project is and will remain **free**.
- If it ever reaches a state worth releasing — and if it's possible to do so properly — I'd love to put it on
  **Steam**. In that case the aim would be to support the **Workshop** (mods/custom content) and **local
  co-op**. These are aspirations, not promises — nothing here is guaranteed.

---

## 🙏 Credits & references

- **Troika Games** — for *Arcanum: Of Steamworks and Magick Obscura*, the game this project exists out of love for.
- [`arcanum-ce`](https://github.com/alexbatalov/arcanum-ce) and the `tig` library — the community decompilation
  that made reverse-engineering the formats and behaviours possible.

---

## 🤖 A note on AI

Parts of this project's code (and documentation) are written with the help of AI coding tools. Everything is
reviewed, integrated, and tested by me before it lands — AI speeds up the work, but it isn't a substitute for
understanding the engine or the original game's formats. It will not be possible to make this project in a reasonable time by 1 person.

---

## 📄 License

The **source code** in this repository is released under its accompanying license (see `LICENSE`). This license
covers *only this project's original code* — it does **not** grant any rights to *Arcanum* or its assets, which
remain the property of their respective owners.

The fonts in `Assets/_Game/Fonts` are Alegreya Sans and Alegreya SC by Huerta Tipográfica, under the SIL Open Font License 1.1. The licences lie beside them.

## 💬 Support and community

- **Join on Discord** — chat about the project, follow progress, ask questions, share ideas, or help
  test: **[Discord](https://discord.gg/3aDtVmNRMY)**. Everyone curious about Arcanum or the
  reimplementation is welcome.
- **Support development** — this is a free, non-commercial labour of love built in my spare time. If you'd
  like to help it move along faster, you can support me on
  **[Patreon](https://www.patreon.com/apanasik)**. Entirely optional — it
  funds the *time* spent on the engine, not the game itself (you still need your own legitimate copy of
  *Arcanum*).
