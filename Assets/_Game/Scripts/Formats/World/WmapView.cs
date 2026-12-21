namespace Arcanum.Formats.World
{
    /// <summary>
    /// The arithmetic of the engine's map window (<c>ui/wmap_ui.c</c>): where a view sits over the map it
    /// scrolls, how far one input scrolls it, and how the 365×365 continent picture maps onto the world
    /// map. Everything is in whole pixels, as in the engine.
    /// </summary>
    public static class WmapView
    {
        /// <summary>The scrolling canvas of the world and town modes (<c>wmap_ui_mode_info[].rect</c>).</summary>
        public const int CanvasX = 150, CanvasY = 52, CanvasWidth = 501, CanvasHeight = 365;

        /// <summary>The continent picture's place in the window ({218,52,365,365}).</summary>
        public const int ContinentX = 218, ContinentY = 52, ContinentSize = 365;

        /// <summary>One scroll unit (<c>wmap_ui_scroll_speed_x/y</c>); every input scrolls a multiple.</summary>
        public const int ScrollUnit = 5;

        /// <summary>Arrow keys: scale 4 (<c>wmap_ui_scroll_with_kb</c>).</summary>
        public const int KeyStep = 4 * ScrollUnit;

        /// <summary>Screen edges and the navigate button: scale 8 (<c>wmap_ui_scroll</c>, <c>wmap_ui_navigate</c>).</summary>
        public const int EdgeStep = 8 * ScrollUnit;

        /// <summary>The cursor near the canvas edge while a waypoint is held: scale 10 (<c>sub_562AF0</c>).</summary>
        public const int HoldStep = 10 * ScrollUnit;

        /// <summary>How close to the canvas edge the held cursor must be (<c>sub_562AF0</c>).</summary>
        public const int HoldMargin = 23;

        /// <summary>A note answers the cursor within this many map pixels on the continent view
        /// (<c>find_note_by_coords_mode</c>, WMAP_UI_MODE_CONTINENT).</summary>
        public const int ContinentHitHalfSize = 20;

        /// <summary>The scroll offset that centres <paramref name="coord"/> in a view (<c>sub_563590</c>),
        /// kept inside the map. The engine clamps only at zero, so near the far edges it shows black
        /// beyond the map until the next scroll; the limit of <see cref="ClampOffset"/> is used instead.</summary>
        public static int CenterOffset(int coord, int viewSize, int mapSize)
            => ClampOffset(coord - viewSize / 2, viewSize, mapSize);

        /// <summary>A scroll offset held inside the map (<c>wmap_ui_scroll_internal</c>: 0 … map − view).</summary>
        public static int ClampOffset(int offset, int viewSize, int mapSize)
        {
            int max = mapSize - viewSize;
            if (max < 0) max = 0;
            return offset < 0 ? 0 : offset > max ? max : offset;
        }

        /// <summary>The party's place on the world map from a location (<c>sub_561490</c> +
        /// <c>sub_561430</c>): x is mirrored, one pixel is one sector; a coordinate of 0 or beyond 99999
        /// falls back to 200 / 180.</summary>
        public static void TokenPosition(int mapSectorsWide, long tileX, long tileY, out int x, out int y)
        {
            long px = mapSectorsWide - (tileX >> 6);
            long py = tileY >> 6;
            x = px > 99999 || px == 0 ? 200 : (int)px;
            y = py > 99999 || py == 0 ? 180 : (int)py;
        }

        /// <summary>A pixel of the continent picture → the world-map pixel it stands for
        /// (<c>sub_563B10</c>).</summary>
        public static int ContinentToMap(int picturePixel, int mapSize)
            => (int)((long)picturePixel * mapSize / ContinentSize);

        /// <summary>A world-map pixel → its pixel on the continent picture (<c>sub_5656B0</c>; a
        /// coordinate of 0 is taken as 1).</summary>
        public static int MapToContinent(int mapPixel, int mapSize)
        {
            if (mapPixel == 0) mapPixel = 1;
            return (int)((long)mapPixel * ContinentSize / mapSize);
        }

        /// <summary>Which way the cursor pushes a held waypoint's view along one axis (<c>sub_562AF0</c>):
        /// −1 within <see cref="HoldMargin"/> of the canvas start, +1 of its end, else 0.</summary>
        public static int HoldDirection(int cursor, int canvasStart, int canvasSize)
            => cursor < canvasStart + HoldMargin ? -1 : cursor > canvasStart + canvasSize - HoldMargin ? 1 : 0;

        /// <summary>Which way the navigate button scrolls along one axis (<c>wmap_ui_navigate</c>): the
        /// cursor against the button's dead zone ({391,403,10,12} on screen).</summary>
        public static int NavigateDirection(int cursor, int zoneStart, int zoneSize)
            => cursor < zoneStart ? -1 : cursor > zoneStart + zoneSize ? 1 : 0;
    }
}
