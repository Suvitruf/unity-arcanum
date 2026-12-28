namespace Arcanum.Formats.World
{
    /// <summary>What a roof is laid of: one piece over each block of 4x4 tiles (TIG_ART_ROOF_PIECE_*). An outer piece
    /// covers a part of its block only, and the house ends there.</summary>
    public enum RoofPiece
    {
        NorthWestOutside,
        West,
        North,
        NorthWestInside,
        SouthWestOutside,
        SouthWestInside,
        NorthEastInside,
        NorthEastOutside,
        Center,
        SouthEastOutside,
        South,
        East,
        SouthEastInside,
    }

    /// <summary>The rules of <c>roof.c</c> for the pieces of a roof.</summary>
    public static class RoofPieces
    {
        public const int BlockSize = 4;

        // roof_draw (0x439140): how a see-through piece fades towards the corners of its picture, from the top left one
        // clockwise. 0 to 2 are the lines of art/roof/roofshade.mes: whole, less, least.
        private static readonly string[] Shades =
            { "2112", "1012", "2101", "1001", "1122", "0011", "1100", "2211", "0000", "1221", "0121", "1210", "0110" };

        /// <summary>The frame of the art shows the piece; the last four are the first four mirrored.</summary>
        public static RoofPiece Of(uint artId) => (RoofPiece)(Frame(artId) + (IsMirrored(artId) ? 9 : 0));

        public static int Frame(uint artId) => (int)(artId >> 14) & 0x1F;

        public static bool IsMirrored(uint artId) => (artId & 1) != 0;

        /// <summary>Taken away already (<c>tig_art_roof_id_fill_get</c>). No shipped roof is.</summary>
        public static bool IsFilled(uint artId) => (artId >> 13 & 1) != 0;

        /// <summary>Whether the piece lies over this tile of its block: the <c>switch</c> of <c>roof_recalc</c>
        /// (0x439D30) and the table of <c>roof_is_covered_loc</c> (0x5A53A4), which say the same.</summary>
        public static bool Covers(RoofPiece piece, int x, int y)
        {
            int column = x & 3, row = y & 3;
            bool north = row > 1, south = row < 3, west = column < 3, east = column > 1;
            return piece switch
            {
                RoofPiece.NorthWestOutside => north && west,
                RoofPiece.West => west,
                RoofPiece.North => north,
                RoofPiece.NorthWestInside => north || west,
                RoofPiece.SouthWestOutside => south && west,
                RoofPiece.SouthWestInside => south || west,
                RoofPiece.NorthEastInside => north || east,
                RoofPiece.NorthEastOutside => north && east,
                RoofPiece.SouthEastOutside => south && east,
                RoofPiece.South => south,
                RoofPiece.East => east,
                RoofPiece.SouthEastInside => south || east,
                _ => true,
            };
        }

        /// <summary>Whether a house goes on into this piece from the block before it, one step of (dx, dy) away: not
        /// where the piece leaves that side of its block bare (the <c>switch</c> of <c>roof_fill</c>, 0x43A1A0).</summary>
        public static bool GoesOnInto(RoofPiece piece, int dx, int dy)
        {
            for (int i = 0; i < BlockSize; i++)
                if (dx != 0 ? Covers(piece, dx > 0 ? 0 : 3, i) : Covers(piece, i, dy > 0 ? 0 : 3)) return true;
            return false;
        }

        /// <summary>The line of <c>roofshade.mes</c> for a corner of a see-through piece, 0 to 3 from the top left one
        /// clockwise.</summary>
        public static int Shade(RoofPiece piece, int corner) => Shades[(int)piece][corner] - '0';
    }
}
