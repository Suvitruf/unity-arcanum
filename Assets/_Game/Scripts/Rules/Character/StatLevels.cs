using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Character
{
    /// <summary>The 28 stats of a creature by their number (<c>stat_level_get</c>, stat.c:336): the primary ones, what follows from
    /// them, and what is only kept.</summary>
    public static class StatLevels
    {
        public const int Intelligence = 4, Alignment = 19, MagickPoints = 22, TechPoints = 23;
        private const uint MaleArt = 0x08000000;

        /// <summary>The level as the game itself reads it. 0 for no such stat (<c>STAT_IS_VALID</c>) and for what is no
        /// creature.</summary>
        public static int Of(object obj, int stat)
        {
            if (!(obj is WorldObject body) || !body || !(body.EnsureCritter() is Critter critter)) return 0;
            var player = critter as PlayerCharacter;
            switch (stat)
            {
                case int primary when primary >= 0 && primary < CritterStats.BasicCount: return critter.Stats.Effective((Stat)primary);
                case 8: return DerivedStats.CarryWeight(critter.Stats);
                case 9: return CombatStats.DamageBonus(critter);
                case 10: return Mathf.Clamp(CombatStats.AcAdjustment(critter), -9, 95); // stat.c:50, 86
                case 11: return CombatStats.Speed(critter);
                case 12: return DerivedStats.HealRate(critter);
                case 13: return PoisonEffects.PoisonRecovery(critter);
                case 14: return DerivedStats.ReactionModifier(critter);
                case 15: return DerivedStats.MaxFollowers(critter);
                case 16: return critter.MagickAptitude;
                case 17: return critter.Level;
                case 18: return player != null ? critter.Xp : Stored(body, 18);
                case Alignment: return SkillActions.EffectiveAlignment(critter);
                case 20: return player != null ? player.Story.FatePoints : Stored(body, 20);
                case 21: return critter.UnspentPoints;
                case MagickPoints: return critter.MagickPoints;
                case TechPoints: return critter.TechPoints;
                case 24: return critter.Stats.PoisonLevel;
                case 25: return Mathf.Clamp(critter.Effects.Adjust("age", player != null ? player.BaseAge : Stored(body, 25)), 20, 1000); // stat.c:65, 101
                case 26: return HasStored(body, 26) ? Mathf.Clamp(body.StatBase[26], 0, 1) : (body.ArtId & MaleArt) != 0 ? 1 : 0; // GENDER_FEMALE 0, GENDER_MALE 1
                case 27: return HasStored(body, 27) ? Mathf.Clamp(body.StatBase[27], 0, 11) : (int)critter.Race;
                default: return 0;
            }
        }

        private static bool HasStored(WorldObject body, int stat) => body.StatBase != null && body.StatBase.Length > stat;

        private static int Stored(WorldObject body, int stat) => HasStored(body, stat) ? body.StatBase[stat] : 0;
    }
}
