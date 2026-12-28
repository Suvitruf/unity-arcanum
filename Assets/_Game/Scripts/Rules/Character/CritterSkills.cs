using System.Collections.Generic;

namespace Arcanum.Runtime.Character
{
    /// <summary>Arcanum's basic skills — order matches the engine's <c>BASIC_SKILL_*</c> enum (skill.h).</summary>
    public enum BasicSkill { Bow, Dodge, Melee, Throwing, Backstab, PickPocket, Prowling, SpotTrap, Gambling, Haggle, Heal, Persuasion }

    /// <summary>Arcanum's tech skills — order matches the engine's <c>TECH_SKILL_*</c> enum (skill.h).</summary>
    public enum TechSkill { Repair, Firearms, PickLocks, DisarmTraps }

    /// <summary>Skill training tiers (skill.h <c>TRAINING_*</c>) — earned from NPC trainers (the dialog
    /// <c>tr</c> effect), not bought with character points.</summary>
    public enum SkillTraining { None, Apprentice, Expert, Master }

    /// <summary>
    /// A critter's skill ranks: 12 basic + 4 tech, from the object's <c>OBJ_F_CRITTER_BASIC_SKILL</c> /
    /// <c>OBJ_F_CRITTER_TECH_SKILL</c> sparse arrays. Shared by players and NPCs (lives on <see cref="Critter"/>).
    /// Fresh characters start at 0 (no points spent — chargen/level-up assigns them).
    /// </summary>
    public sealed class CritterSkills
    {
        public const int BasicCount = 12;
        public const int TechCount = 4;

        public const int MaxPoints = 5; // skill points 0–5; effective LEVEL = 4×points (skill.c)

        private readonly int[] _basic = new int[BasicCount];
        private readonly int[] _tech = new int[TechCount];
        private readonly int[] _basicTraining = new int[BasicCount]; // TRAINING_* per skill (bits 6–7 in the engine field)
        private readonly int[] _techTraining = new int[TechCount];
        private readonly int[] _basicAdj = new int[BasicCount]; // race/item/spell adjustment layer (engine effects)
        private readonly int[] _techAdj = new int[TechCount];
        private static readonly string[] BasicCodes =
            { "bow", "dodge", "melee", "throwing", "backstab", "pickpocket", "prowling", "spottrap", "gambling", "haggle", "heal", "persuasion" };
        private static readonly string[] TechCodes = { "repair", "firearms", "picklock", "armtrap" };
        internal CritterEffects EffectSource;

        /// <summary>A basic skill's LEVEL before its limits (engine <c>basic_skill_level</c>, retail
        /// 0x4C5EB0): four times the points, then the effects on the level's own scale — an effect's
        /// <c>haggle +2</c> is two levels, not two points.</summary>
        public int BasicLevel(BasicSkill skill) => BasicLevelFrom(skill, 4 * _basic[(int)skill]);

        /// <summary>The same from a given base level — a monstrous creature's Melee starts at 20
        /// whatever its points (skill.c:522, retail 0x4C5EF4).</summary>
        public int BasicLevelFrom(BasicSkill skill, int level)
        {
            return EffectSource != null
                ? EffectSource.Adjust(BasicCodes[(int)skill], level, _basicAdj[(int)skill])
                : level + _basicAdj[(int)skill];
        }

        /// <summary>The same for a tech skill (engine <c>tech_skill_level</c>, 0x4C65E0).</summary>
        public int TechLevel(TechSkill skill)
        {
            int level = 4 * _tech[(int)skill];
            return EffectSource != null
                ? EffectSource.Adjust(TechCodes[(int)skill], level, _techAdj[(int)skill])
                : level + _techAdj[(int)skill];
        }

        public int Basic(BasicSkill s) => _basic[(int)s];   // BASE rank (what advancement raises/caps)
        public void SetBasic(BasicSkill s, int v) => _basic[(int)s] = v;

        public int Tech(TechSkill s) => _tech[(int)s];
        public void SetTech(TechSkill s, int v) => _tech[(int)s] = v;

        public SkillTraining BasicTraining(BasicSkill s) => (SkillTraining)_basicTraining[(int)s];
        public void SetBasicTraining(BasicSkill s, SkillTraining t) => _basicTraining[(int)s] = (int)t;

        public SkillTraining TechTraining(TechSkill s) => (SkillTraining)_techTraining[(int)s];
        public void SetTechTraining(TechSkill s, SkillTraining t) => _techTraining[(int)s] = (int)t;

        public void AddBasicAdjustment(BasicSkill s, int delta) => _basicAdj[(int)s] += delta;
        public void AddTechAdjustment(TechSkill s, int delta) => _techAdj[(int)s] += delta;
        public void ClearAdjustments()
        {
            for (int i = 0; i < BasicCount; i++) _basicAdj[i] = 0;
            for (int i = 0; i < TechCount; i++) _techAdj[i] = 0;
        }

        public int[] BasicRanks => _basic;
        public int[] TechRanks => _tech;

        // Load from the engine's packed field ints (OBJ_F_CRITTER_*_SKILL_IDX / our saves): points in
        // bits 0–5, training tier in bits 6–7. Points clamp to MaxPoints — legacy saves stored 0–20
        // "ranks", and raw .pro values for trained NPCs carry the training bits (e.g. 69 = 5 pts,
        // Apprentice), which used to inflate the rank.
        public void LoadBasic(IReadOnlyList<int> packed) => Unpack(packed, _basic, _basicTraining);
        public void LoadTech(IReadOnlyList<int> packed) => Unpack(packed, _tech, _techTraining);

        /// <summary>Skills + training as the engine's packed ints (points | training &lt;&lt; 6) — the save format.</summary>
        public int[] PackedBasic() => Pack(_basic, _basicTraining);

        public int[] PackedTech() => Pack(_tech, _techTraining);

        private static void Unpack(IReadOnlyList<int> src, int[] points, int[] training)
        {
            if (src == null) return;
            for (int i = 0; i < points.Length && i < src.Count; i++)
            {
                int pts = src[i] & 63;
                points[i] = pts > MaxPoints ? MaxPoints : pts;
                training[i] = (src[i] >> 6) & 3;
            }
        }

        private static int[] Pack(int[] points, int[] training)
        {
            var packed = new int[points.Length];
            for (int i = 0; i < points.Length; i++) packed[i] = (points[i] & 63) | (training[i] & 3) << 6;
            return packed;
        }
    }
}
