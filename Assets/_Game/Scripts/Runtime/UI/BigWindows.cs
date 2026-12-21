namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The engine's "big windows" — the ones that take the interface's 800×400 middle and its mode
    /// (<c>intgame_mode_set</c>, intgame.c:4872): inventory in all its modes, the character sheet, the
    /// logbook, the map, the schematic book and the reading screen. Only one is up at a time: each opens
    /// through <c>intgame_mode_set(INTGAME_MODE_MAIN)</c>, which closes whichever is up (intgame.c:4940),
    /// and the interface's buttons and keys keep working under it.
    /// </summary>
    public static class BigWindows
    {
        public static bool IsBig(BaseWindow window)
            => window is InventoryWindow || window is CharacterSheetWindow || window is LogbookWindow
                || window is WorldMapWindow || window is LocalMapWindow || window is CraftingWindow
                || window is WrittenWindow;

        /// <summary>A big window is the topmost window — the interface's window keys act under it.</summary>
        public static bool IsOnTop(WindowsManager windows)
        {
            if (!windows) return false;
            BaseWindow top = windows.GetTopmostWindow();
            return top && IsBig(top);
        }

        /// <summary>A window is up under which the engine does not scroll the view
        /// (<c>intgame_mode_scrolling</c>, intgame.c:724-746): the inventory in every mode, the sheet,
        /// the logbook, the schematic book, the reading screen. The map is not one of them — it takes
        /// the drag and the keys itself.</summary>
        public static bool StopsScrolling(WindowsManager windows)
        {
            if (!windows) return false;
            for (int i = 0; i < windows.ActiveWindows.Count; i++)
            {
                BaseWindow window = windows.ActiveWindows[i];
                if (window && IsBig(window) && !(window is WorldMapWindow) && !(window is LocalMapWindow)) return true;
            }

            return false;
        }

        /// <summary>Closes every big window that is up (engine <c>intgame_mode_set(MAIN)</c>) before
        /// another one opens.</summary>
        public static void CloseAll(WindowsManager windows) => CloseAll(windows, false);

        /// <summary>The same, optionally leaving the world map up — it carries a journey across the
        /// change of map that ends it, and closes itself.</summary>
        public static void CloseAll(WindowsManager windows, bool keepWorldMap)
        {
            if (!windows) return;
            for (int i = windows.ActiveWindows.Count - 1; i >= 0; i--)
            {
                if (i >= windows.ActiveWindows.Count) continue; // closing one may close another
                BaseWindow window = windows.ActiveWindows[i];
                if (!window || !IsBig(window) || (keepWorldMap && window is WorldMapWindow)) continue;
                windows.CloseWindow(window);
            }
        }
    }
}
