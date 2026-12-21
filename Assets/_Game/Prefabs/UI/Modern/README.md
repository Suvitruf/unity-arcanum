# Modern UI skin

Prefabs of the redrawn interface. The original interface lives next door in `../Classic/` and is the
default; the player switches in the main menu's Options page ("Modern interface").

How a prefab becomes part of this skin:

- Save it in this folder. `UiSkinCatalog.asset` is rescanned automatically (or run
  `Arcanum/UI/Refresh UI Skin Catalog`).
- Its ROOT object must carry the same component as its classic counterpart — `InterfaceHud` for the
  HUD, or the window's `BaseWindow` subclass (`InventoryWindow`, `LogbookWindow`, …). That component
  type is what pairs it with the classic prefab it replaces; the file name does not matter.
- Lay it out for a 1920×1080 design space (the canvas scales its height to the screen; wider screens
  get extra width, so anchor to edges or the centre). Author art at 2× for 4K.

Anything this folder does not provide yet falls back to the classic prefab, shown at its usual size,
so the skin is playable while it is being built window by window.

See `documentation_unity/ui-skins.md`.
