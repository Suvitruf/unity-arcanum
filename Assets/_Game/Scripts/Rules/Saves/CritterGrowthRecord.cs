using Arcanum.Runtime.World;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// The numbers auto-levelling changed on an NPC (a follower who gained levels with the player): the
    /// engine's object field arrays, saved whole. Present only for critters that actually grew.
    /// </summary>
    public sealed class CritterGrowthRecord
    {
        [JsonProperty] public int[] StatBase;    // OBJ_F_CRITTER_STAT_BASE_IDX (stats, level, unspent points)
        [JsonProperty] public int[] BasicSkills; // OBJ_F_CRITTER_BASIC_SKILL_IDX (points + training bits)
        [JsonProperty] public int[] TechSkills;  // OBJ_F_CRITTER_TECH_SKILL_IDX
        [JsonProperty] public int[] SpellTech;   // OBJ_F_CRITTER_SPELL_TECH_IDX (college levels, tech degrees)
        [JsonProperty] public int HpPoints;      // OBJ_F_HP_PTS
        [JsonProperty] public int FatiguePoints; // OBJ_F_CRITTER_FATIGUE_PTS

        // OBJ_F_CRITTER_EFFECTS_IDX / _EFFECT_CAUSE_IDX as the object was made: a follower rebuilt from
        // its prototype would otherwise take the prototype's race and class (Sebastian's prototype says
        // half-orc, his own object human). Null in a save from before 2026-12-09.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] Effects;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] EffectCauses;

        /// <summary>The record for a critter that auto-levelled, else null. <paramref name="always"/>
        /// records the current numbers whether or not they changed.</summary>
        public static CritterGrowthRecord Capture(WorldObject body, bool always = false)
        {
            if (!body || (!body.HasGrown && !always)) return null;
            if (body.Critter == null && !body.HasGrown) return null; // nothing was ever built from the arrays
            if (body.Critter != null) body.StoreCritterGrowth(); // pick up anything changed since the level-up
            return new CritterGrowthRecord
            {
                StatBase = Copy(body.StatBase),
                BasicSkills = Copy(body.BasicSkills),
                TechSkills = Copy(body.TechSkills),
                SpellTech = Copy(body.SpellTech),
                HpPoints = body.HpPoints,
                FatiguePoints = body.FatiguePoints,
                Effects = Copy(body.AuthoredEffects),
                EffectCauses = Copy(body.AuthoredEffectCauses),
            };
        }

        public CritterGrowthRecord Clone()
        {
            var copy = (CritterGrowthRecord)MemberwiseClone();
            copy.StatBase = Copy(StatBase);
            copy.BasicSkills = Copy(BasicSkills);
            copy.TechSkills = Copy(TechSkills);
            copy.SpellTech = Copy(SpellTech);
            copy.Effects = Copy(Effects);
            copy.EffectCauses = Copy(EffectCauses);
            return copy;
        }

        public void Restore(WorldObject body)
        {
            if (!body) return;
            if (Effects != null) body.SetAuthoredEffects(Copy(Effects), Copy(EffectCauses));
            body.RestoreCritterGrowth(StatBase, BasicSkills, TechSkills, SpellTech, HpPoints, FatiguePoints);
        }

        private static int[] Copy(int[] values) => values != null ? (int[])values.Clone() : null;
    }
}
