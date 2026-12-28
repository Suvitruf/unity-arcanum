using System;

namespace Arcanum.Formats.Art
{
    /// <summary>The picture of a missile. It is drawn for 32 directions: four arts with numbers in a row, eight rotations
    /// in each.</summary>
    public static class MissileArt
    {
        /// <summary>The direction from one tile to another (<c>combat_projectile_rot</c>, 0x4B6A00): 0 is up the screen,
        /// the others follow clockwise.</summary>
        /// <param name="dx">How far the other tile is along the x axis of the map.</param>
        /// <param name="dy">And along the y axis.</param>
        public static int Direction(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return 0;
            double angle = Math.Atan2(20 * (dx + dy), 40 * (dy - dx)); // on the screen, y down
            if (angle < 0) angle += 2 * Math.PI;
            return ((int)(angle * 32 / (2 * Math.PI)) + 8) % 32;
        }

        /// <summary>Which of the four arts, counted from the one that is named for the missile.</summary>
        public static int Part(int direction) => direction / 8;

        public static int Rotation(int direction) => direction % 8;

        /// <summary><c>combat_projectile_art_id_rotation_set</c> (0x4B6B10). A thrown item keeps its picture, for the art of
        /// an item has no rotations.</summary>
        public static uint Turn(uint artId, int direction)
        {
            if (ArtId.Type(artId) == ArtId.TypeItem) return artId;
            artId = ArtId.NumSet(artId, (uint)(ArtId.Num(artId) + Part(direction)));
            return CritterArtResolver.WithRotation(artId, Rotation(direction));
        }
    }
}
