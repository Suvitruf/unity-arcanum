using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public static class CritterMovement
    {
        public const int Walk = 1, StealthWalk = 3, Run = 6;

        /// <summary>Tiles in a second, for a clip that does not say.</summary>
        internal const float WalkSpeed = 4f, RunSpeed = 7f;

        // sub_42B940 (anim.c:8450) and the other run gates: from the "significant" load on — 60% of the
        // carry weight — a critter only walks.
        public static bool CanRun(WorldObject actor, Critter critter)
            => actor && critter != null && Encumbrance.Level(actor, critter) < Encumbrance.Significant;

        public static int ItemWeight(WorldObject item, Critter owner)
        {
            if (!item || item.Type == ObjectType.Gold) return 0;
            int adjustment = owner != null ? item.MagicWeightAdjustment : 0;
            int complexity = item.ItemComplexity;
            if (adjustment != 0 && complexity != 0)
            {
                int scaled = adjustment * ItemPower.EffectivePower(complexity, owner.MagickAptitude) / complexity;
                adjustment = complexity > 0 ? scaled : adjustment - scaled;
            }
            int amount = item.Weight + adjustment;
            // Retail multiplies first and divides after (0x4613ED: imul, then the signed /4); arcanum-ce's
            // "weight *= qty / 4" (item.c:383) loses up to three rounds of every stack.
            if (item.Type == ObjectType.Ammo && item.AmmoItemType >= 0 && item.AmmoItemType < 4)
                amount = amount * item.AmmoQuantity / 4;
            return amount;
        }

        public static int Gait(WorldObject actor, Critter critter, bool canRun)
        {
            if (critter == null) return Walk;
            if ((actor.CritterFlags & 1) != 0)
            {
                SkillTraining prowling = critter.Skills.BasicTraining(BasicSkill.Prowling);
                if (prowling < SkillTraining.Expert) return StealthWalk;
                if (prowling < SkillTraining.Master) return Walk;
            }
            return canRun && critter.Stats.Fatigue > 0 ? Run : Walk;
        }

        // object_inc_current_aid moves by each frame's screen offsets. The interpolating mover uses the
        // distance of the complete stride at authored FPS. Its animator applies the native speed stat.
        internal static float Speed(ArtFrame[] frames, float fps, int facing, float fallback)
        {
            if (frames == null || frames.Length == 0) return fallback;
            float sx = 0f, sy = 0f;
            foreach (ArtFrame frame in frames) { sx += frame.OffsetX; sy += frame.OffsetY; }
            float dx = (sy / IsoProjection.HalfHeight - sx / IsoProjection.HalfWidth) * 0.5f;
            float dy = (sy / IsoProjection.HalfHeight + sx / IsoProjection.HalfWidth) * 0.5f;
            float stride = Mathf.Abs(Vector2.Dot(new Vector2(dx, dy), ((Vector2)IsoProjection.DirDelta[facing]).normalized));
            return stride > 0f ? stride * fps / frames.Length : fallback;
        }
    }
}
