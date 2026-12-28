using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The pieces a roof is laid of, against the tables of the original (arcanum-ce roof.c).</summary>
    public sealed class RoofPieceTests
    {
        // The rows of the block from the first one on (byte_5A53A4).
        [TestCase(RoofPiece.NorthWestOutside, "0000 0000 1110 1110")]
        [TestCase(RoofPiece.West, "1110 1110 1110 1110")]
        [TestCase(RoofPiece.North, "0000 0000 1111 1111")]
        [TestCase(RoofPiece.NorthWestInside, "1110 1110 1111 1111")]
        [TestCase(RoofPiece.SouthWestOutside, "1110 1110 1110 0000")]
        [TestCase(RoofPiece.SouthWestInside, "1111 1111 1111 1110")]
        [TestCase(RoofPiece.NorthEastInside, "0011 0011 1111 1111")]
        [TestCase(RoofPiece.NorthEastOutside, "0000 0000 0011 0011")]
        [TestCase(RoofPiece.Center, "1111 1111 1111 1111")]
        [TestCase(RoofPiece.SouthEastOutside, "0011 0011 0011 0000")]
        [TestCase(RoofPiece.South, "1111 1111 1111 0000")]
        [TestCase(RoofPiece.East, "0011 0011 0011 0011")]
        [TestCase(RoofPiece.SouthEastInside, "1111 1111 1111 0011")]
        public void APieceCoversItsPartOfTheBlock(RoofPiece piece, string expected)
        {
            string[] rows = expected.Split(' ');
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    Assert.AreEqual(rows[y][x] == '1', RoofPieces.Covers(piece, 64 + x, y - 64), $"{piece} {x},{y}");
        }

        // roof_fill (0x43A1A0) names the pieces it stops at for each way it comes.
        [TestCase(1, 0, RoofPiece.SouthEastOutside, RoofPiece.East, RoofPiece.NorthEastOutside)]
        [TestCase(-1, 0, RoofPiece.NorthWestOutside, RoofPiece.West, RoofPiece.SouthWestOutside)]
        [TestCase(0, 1, RoofPiece.NorthWestOutside, RoofPiece.North, RoofPiece.NorthEastOutside)]
        [TestCase(0, -1, RoofPiece.SouthWestOutside, RoofPiece.South, RoofPiece.SouthEastOutside)]
        public void AHouseEndsBeforeTheOuterPiecesOfTheNext(int dx, int dy, RoofPiece first, RoofPiece second, RoofPiece third)
        {
            for (RoofPiece piece = 0; piece <= RoofPiece.SouthEastInside; piece++)
                Assert.AreEqual(piece != first && piece != second && piece != third, RoofPieces.GoesOnInto(piece, dx, dy), piece.ToString());
        }

        [TestCase(0u, RoofPiece.NorthWestOutside)]
        [TestCase(8u << 14, RoofPiece.Center)]
        [TestCase(0u << 14 | 1u, RoofPiece.SouthEastOutside)]
        [TestCase(3u << 14 | 1u, RoofPiece.SouthEastInside)]
        public void TheLastPiecesAreTheFirstOnesMirrored(uint artId, RoofPiece piece)
        {
            Assert.AreEqual(piece, RoofPieces.Of(artId));
        }

        // roof_draw (0x439140): the corners from the top left one clockwise, 0 for a whole one.
        [TestCase(RoofPiece.Center, 0, 0, 0, 0)]
        [TestCase(RoofPiece.South, 0, 1, 2, 1)]
        [TestCase(RoofPiece.North, 2, 1, 0, 1)]
        [TestCase(RoofPiece.West, 1, 0, 1, 2)]
        [TestCase(RoofPiece.East, 1, 2, 1, 0)]
        public void ASeeThroughPieceFadesTowardsTheEaves(RoofPiece piece, params int[] shades)
        {
            for (int corner = 0; corner < 4; corner++) Assert.AreEqual(shades[corner], RoofPieces.Shade(piece, corner));
        }
    }
}
